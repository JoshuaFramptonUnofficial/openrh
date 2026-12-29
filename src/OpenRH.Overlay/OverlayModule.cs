using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Overlay;
using OpenRH.API.Settings;
using OpenRH.Overlay.Game;
using OpenRH.Overlay.Logic;
using OpenRH.Overlay.Pages;
using OpenRH.Overlay.Ui;

[assembly: RequiresOpenRh("0.3.0")]

namespace OpenRH.Overlay;

[OpenRhModule(Id, "OpenRH Overlay", OpenRhVersion.CurrentString, "OpenRH Contributors")]
public sealed class OverlayModule : OpenRhModule, IRhOverlayRenderer
{
    internal const string Id = "openrh.overlay";
    private const string DefaultKey = "Insert";
    private const string MainMenuScene = "MainMenu";
    private const float SecondsInMenuFirst = 3f;

    private readonly ToastQueue _toasts = new();
    private IRhLogger _logger = null!;
    private RhOverlayRegistry _registry = null!;
    private RhSetting<string> _key = null!;
    private RhSetting<bool> _keyChosen = null!;
    private RhSetting<float> _textSize = null!;
    private RhSetting<bool> _pleaseWait = null!;
    private OverlayWindow _window = null!;
    private InputLock _lock = null!;
    private SoundsPage? _sounds;
    private ModGuard _guard = null!;
    private RhFaultGuard _drawGuard = null!;
    private RhFaultGuard _paintGuard = null!;
    private RhFaultGuard _updateGuard = null!;
    private Action _draw = null!;
    private Action _update = null!;
    private Exception? _lastError;
    private bool _escape;
    private bool _toldGameWeType;
    private KeyPrompt? _prompt;
    private Question? _question;
    private Question? _toAsk;
    private float _secondsInMenu;

    public bool IsOpen { get; private set; }

    private bool IsBroken => _drawGuard.IsTripped || _paintGuard.IsTripped || _updateGuard.IsTripped;

    private static double Now => Environment.TickCount64 / 1000.0;

    public void ShowToast(string message) => _toasts.Add(message, Now);

    public override void OnInitialize(IRhContext context)
    {
        _logger = context.CreateLogger("OpenRH.Overlay");
        if (context.Overlay is not RhOverlayRegistry registry)
        {
            throw new NotSupportedException("This loader keeps its overlay pages in a way this overlay does not know.");
        }

        _registry = registry;
        _key = new RhSetting<string>(context.Settings, Id, "OverlayKey", DefaultKey, "Opens and closes the overlay. A Unity Input System key name, also with Ctrl, Shift or Alt: Ctrl+Insert.");
        _keyChosen = new RhSetting<bool>(context.Settings, Id, "OverlayKeyChosen", false, "Set to false to be asked for the key again at the next start.");
        _textSize = new RhSetting<float>(context.Settings, Id, "TextSize", 1f, "Makes the whole overlay larger or smaller.");

        // Only shown here: OpenRH.Core reads it, before any module is loaded. Key and default are the same there.
        _pleaseWait = new RhSetting<bool>(context.Settings, Id, "PleaseWaitWindow", true, "Shows a small window while OpenRH gets ready and mods are unpacked or loaded at the start.");
        if (!Keys.IsKnown(_key.Value))
        {
            _logger.Warn($"There is no key named '{_key.Value}'. The overlay opens with {DefaultKey}.");
            _key.Reset();
        }

        if (_key.Value != DefaultKey)
        {
            _keyChosen.Value = true;
        }

        _guard = ModGuard.Active = new ModGuard(context.Game.DataDirectory, _logger);
        _window = new OverlayWindow(context, registry, _logger);
        _window.CloseRequested += Close;
        _window.PromptAnswered += () => AnswerPrompt(useCandidate: true);
        _window.QuestionAnswered += Close;
        _lock = new InputLock(_logger);
        _lock.Escape += () => _escape = true;
        _draw = () => Remember(Draw);
        _update = () => Remember(Update);
        _drawGuard = new RhFaultGuard("overlay drawing", onTrip: SwitchOff);
        _paintGuard = new RhFaultGuard("overlay painting", onTrip: SwitchOff);
        _updateGuard = new RhFaultGuard("overlay", onTrip: SwitchOff);

        AddPage("Mods", () => ModsPage.Add(context));
        AddPage("Mod options", () => ModOptionsPage.Add(context, _logger));
        AddPage("Loading screens", () => _ = new LoadingScreensPage(context, _logger));
        AddPage("Sounds", () => _sounds = new SoundsPage(context, _logger));
        AddPage("OpenRH", () => OpenRhPage.Add(context, _key, _textSize, _pleaseWait));
        registry.AttachRenderer(this);
    }

    public override void OnGameReady(IRhContext context)
    {
        _guard.CheckListed();
        _toAsk = Question.After(context.Loaded);
        _sounds?.Start();
    }

    public override void OnUpdate()
    {
        _sounds?.Update();
        Guarded(_updateGuard, _update);
    }

    public override void OnLateUpdate() => _lock.MaintainCursor();

    public override void OnGui()
    {
        if (IsOpen || _toasts.Count > 0)
        {
            // Apart, because IMGUI alternates them: a layout pass that works would make the guard forget
            // that painting fails, and an invisible overlay would keep the game's input locked.
            Guarded(IsPainting() ? _paintGuard : _drawGuard, _draw);
        }
    }

    public override void OnShutdown() => Close();

    private void Update()
    {
        _toasts.Expire(Now);
        var inMenu = IsMenuReady();
        if (inMenu && _guard.News.Count > 0)
        {
            ShowToast($"Kept off, made for an older version of the game: {string.Join(", ", _guard.News.Distinct())}");
            _guard.News.Clear();
        }

        if (!IsOpen)
        {
            if (Keys.Pressed(_key.Value) && !Keys.GameIsTyping() && !IsBroken)
            {
                Open();
            }
            else if (!_keyChosen.Value && !IsBroken && inMenu && Keys.HasKeyboard)
            {
                _prompt = new KeyPrompt(_key.Value, combo => KeyAdvice.Warn(combo) ?? KeyAdvice.Clash(combo, OtherPages()));
                Open();
            }
            else if (_toAsk is not null && _keyChosen.Value && !IsBroken && inMenu)
            {
                (_question, _toAsk) = (_toAsk, null);
                Open();
            }

            return;
        }

        _lock.Maintain();
        _window.TextSize = Math.Clamp(_textSize.Value, 0.5f, 2f);
        _window.KeyName = Keys.Label(_key.Value);
        _window.HeldKeys = _prompt is not null || _window.Capturing is { AllowsCombination: true } ? Keys.HeldText() : string.Empty;
        _window.RunPending();
        SetTyping(_window.SearchFocused);

        // The game tells us when it runs its Escape action; in the main menu it may not have one.
        var escape = _escape || Keys.EscapePressed();
        _escape = false;
        if (_prompt is not null)
        {
            if (escape)
            {
                AnswerPrompt(useCandidate: false);
            }
            else if (Keys.PressedCombination() is { } combo && _prompt.Press(combo))
            {
                AnswerPrompt(useCandidate: true);
            }
        }
        else if (_question is not null)
        {
            if (escape)
            {
                Close();
            }
        }
        else if (_window.Capturing is { } control)
        {
            if (escape)
            {
                _window.FinishCapture(null);
            }
            else if (control.AllowsCombination)
            {
                CaptureCombination();
            }
            else if (Keys.AnyPressed() is { } pressed)
            {
                _window.FinishCapture(pressed);
            }
        }
        else if (escape || (Keys.Pressed(_key.Value) && !(_window.SearchFocused && Keys.Writes(_key.Value))))
        {
            Close();
        }
    }

    private void CaptureCombination()
    {
        if (Keys.PressedCombination() is not { } combo)
        {
            return;
        }

        if (KeyAdvice.Refuse(combo) is { } reason)
        {
            ShowToast(reason);
            return;
        }

        var own = _window.Capturing;
        _window.FinishCapture(combo.ToString());
        if ((KeyAdvice.Warn(combo) ?? KeyAdvice.Clash(combo, _registry.Pages, own)) is { } warning)
        {
            ShowToast(warning);
        }
    }

    private IEnumerable<RhOverlayPage> OtherPages() => _registry.Pages.Where(p => p.ModuleId != Id);

    // Questions and news wait for this: the menu's first frames take seconds and nobody is watching yet.
    private bool IsMenuReady()
    {
        if (_keyChosen.Value && _guard.News.Count == 0 && _toAsk is null)
        {
            return false;
        }

        if (!UnityEngine.Application.isFocused || UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != MainMenuScene)
        {
            return false;
        }

        _secondsInMenu += Math.Min(UnityEngine.Time.unscaledDeltaTime, 0.1f);
        return _secondsInMenu >= SecondsInMenuFirst;
    }

    private void AnswerPrompt(bool useCandidate)
    {
        if (_prompt is not { } prompt)
        {
            return;
        }

        if (useCandidate)
        {
            _key.Value = prompt.Candidate;
        }

        _keyChosen.Value = true;
        Close();
        ShowToast($"{Keys.Label(_key.Value)} opens OpenRH.");
    }

    private void Draw()
    {
        if (IsOpen)
        {
            _lock.MaintainCursor();
        }

        var (matrix, color, enabled) = (UnityEngine.GUI.matrix, UnityEngine.GUI.color, UnityEngine.GUI.enabled);
        UnityEngine.GUI.depth = -10000;
        UnityEngine.GUI.matrix = UnityEngine.Matrix4x4.identity;
        UnityEngine.GUI.color = UnityEngine.Color.white;
        UnityEngine.GUI.enabled = true;
        try
        {
            if (IsOpen && _prompt is not null)
            {
                _window.DrawKeyPrompt(_prompt);
            }
            else if (IsOpen && _question is not null)
            {
                _window.DrawQuestion(_question);
            }
            else if (IsOpen)
            {
                _window.DrawPanel();
            }

            _window.DrawToasts(_toasts);
        }
        finally
        {
            UnityEngine.GUI.enabled = enabled;
            UnityEngine.GUI.color = color;
            UnityEngine.GUI.matrix = matrix;
        }
    }

    private void Open()
    {
        IsOpen = true;
        _escape = false;
        _lock.Hold();
        _window.TextSize = Math.Clamp(_textSize.Value, 0.5f, 2f);
        _window.KeyName = Keys.Label(_key.Value);
        _window.Opened();
    }

    private void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        IsOpen = false;
        _prompt = null;
        _question = null;
        _lock.Release();
        SetTyping(false);
        _window.Closed();
    }

    // Also when the overlay itself is broken, the player must get the controls back.
    private void SwitchOff(string reason)
    {
        _logger.Error($"{reason} The overlay is off until the game restarts. {_lastError}");
        _toasts.Expire(double.MaxValue);
        Close();
    }

    private void Guarded(RhFaultGuard guard, Action action)
    {
        guard.Run(action);
        if (IsOpen && IsBroken)
        {
            Close();
        }
    }

    private static bool IsPainting()
    {
        try
        {
            return UnityEngine.Event.current.type == UnityEngine.EventType.Repaint;
        }
        catch
        {
            return false;
        }
    }

    private void Remember(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _lastError = ex;
            throw;
        }
    }

    private void SetTyping(bool typing)
    {
        if (typing)
        {
            Keys.SetTyping(true);
        }
        else if (_toldGameWeType)
        {
            Keys.SetTyping(false);
        }

        _toldGameWeType = typing;
    }

    private void AddPage(string title, Action add)
    {
        try
        {
            add();
        }
        catch (Exception ex)
        {
            _logger.Warn($"The page '{title}' is missing: {ex}");
        }
    }
}
