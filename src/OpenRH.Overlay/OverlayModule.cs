using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Overlay;
using OpenRH.API.Settings;
using OpenRH.Overlay.Game;
using OpenRH.Overlay.Logic;
using OpenRH.Overlay.Pages;
using OpenRH.Overlay.Ui;

[assembly: RequiresOpenRh("0.2.0")]

namespace OpenRH.Overlay;

[OpenRhModule(Id, "OpenRH Overlay", OpenRhVersion.CurrentString, "OpenRH Contributors")]
public sealed class OverlayModule : OpenRhModule, IRhOverlayRenderer
{
    internal const string Id = "openrh.overlay";
    private const string DefaultKey = "Insert";

    private readonly ToastQueue _toasts = new();
    private IRhLogger _logger = null!;
    private RhSetting<string> _key = null!;
    private RhSetting<float> _textSize = null!;
    private OverlayWindow _window = null!;
    private InputLock _lock = null!;
    private SoundsPage? _sounds;
    private RhFaultGuard _drawGuard = null!;
    private RhFaultGuard _paintGuard = null!;
    private RhFaultGuard _updateGuard = null!;
    private Action _draw = null!;
    private Action _update = null!;
    private Exception? _lastError;
    private bool _escape;
    private bool _toldGameWeType;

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

        _key = new RhSetting<string>(context.Settings, Id, "OverlayKey", DefaultKey, "Opens and closes the overlay. A Unity Input System key name.");
        _textSize = new RhSetting<float>(context.Settings, Id, "TextSize", 1f, "Makes the whole overlay larger or smaller.");
        if (!Keys.IsKnown(_key.Value))
        {
            _logger.Warn($"There is no key named '{_key.Value}'. The overlay opens with {DefaultKey}.");
            _key.Reset();
        }

        _window = new OverlayWindow(context, registry, _logger);
        _window.CloseRequested += Close;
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
        AddPage("OpenRH", () => OpenRhPage.Add(context, _key, _textSize));
        registry.AttachRenderer(this);
    }

    public override void OnGameReady(IRhContext context) => _sounds?.Start();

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
        if (!IsOpen)
        {
            if (Keys.Pressed(_key.Value) && !Keys.GameIsTyping() && !IsBroken)
            {
                Open();
            }

            return;
        }

        _lock.Maintain();
        _window.TextSize = Math.Clamp(_textSize.Value, 0.5f, 2f);
        _window.KeyName = _key.Value;
        _window.RunPending();
        SetTyping(_window.SearchFocused);

        // The game tells us when it runs its Escape action; in the main menu it may not have one.
        var escape = _escape || Keys.EscapePressed();
        _escape = false;
        if (_window.Capturing is not null)
        {
            var pressed = escape ? null : Keys.AnyPressed();
            if (escape || pressed is not null)
            {
                _window.FinishCapture(pressed);
            }
        }
        else if (escape || (Keys.Pressed(_key.Value) && !(_window.SearchFocused && Keys.Writes(_key.Value))))
        {
            Close();
        }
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
            if (IsOpen)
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
        _window.KeyName = _key.Value;
        _window.Opened();
    }

    private void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        IsOpen = false;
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
