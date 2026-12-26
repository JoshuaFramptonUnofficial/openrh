using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using OpenRH.API.Diagnostics;
using UnityEngine;
using UnityEngine.Events;

namespace OpenRH.Overlay.Game;

/// <summary>
/// Keeps the game from reacting while the overlay is open, with the same steps as the game's own dev
/// menu (WotWDevMenu.LockInput): an empty input context, the "menu open" flag of WotWInput, the
/// look component switched off and a free cursor. Each step stands alone, so a game update that
/// breaks one leaves the others working, and releasing always gets to the end.
/// </summary>
internal sealed class InputLock
{
    private readonly IRhLogger _logger;
    private readonly HashSet<string> _failed = new();
    private readonly List<(string Name, IPart Part)> _parts = new();
    private bool _created;

    public InputLock(IRhLogger logger) => _logger = logger;

    public bool IsHeld { get; private set; }

    public event Action? Escape;

    public void Hold()
    {
        if (IsHeld)
        {
            return;
        }

        if (!_created)
        {
            _created = true;
            // The cursor goes first and is restored last: its state depends on the other parts.
            Create("cursor", () => new CursorPart());
            Create("menu clicks", () => new ClickGuardPart());
            Create("main menu", () => new MainMenuPart());
            Create("input context", () => new ContextPart(this));
            Create("game keys", () => new KeysPart());
            Create("looking around", () => new LookPart());
        }

        IsHeld = true;
        foreach (var (name, part) in _parts)
        {
            Try(name, part.Hold);
        }
    }

    /// <summary>Repeats what the game undoes by itself, such as on a scene change.</summary>
    public void Maintain()
    {
        if (!IsHeld)
        {
            return;
        }

        foreach (var (name, part) in _parts)
        {
            Try(name, part.Maintain);
        }
    }

    /// <summary>The game sets the cursor during its own updates, so this runs after them.</summary>
    public void MaintainCursor()
    {
        if (IsHeld && _parts.Count > 0 && _parts[0].Part is CursorPart cursor)
        {
            Try(_parts[0].Name, cursor.Maintain);
        }
    }

    public void Release()
    {
        if (!IsHeld)
        {
            return;
        }

        IsHeld = false;
        for (var i = _parts.Count - 1; i >= 0; i--)
        {
            Try(_parts[i].Name, _parts[i].Part.Release);
        }
    }

    private void Create(string name, Func<IPart> create) => Try(name, () => _parts.Add((name, create())));

    private void Try(string name, Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex)
        {
            if (_failed.Add(name))
            {
                _logger.Warn($"Input lock: '{name}' does not work with this game version: {ex}");
            }
        }
    }

    private interface IPart
    {
        void Hold();
        void Maintain();
        void Release();
    }

    private sealed class CursorPart : IPart
    {
        private CursorLockMode _lockState;
        private bool _visible;
        private bool? _wasGameplay;

        public void Hold()
        {
            (_lockState, _visible) = (Cursor.lockState, Cursor.visible);
            _wasGameplay = InGameplay();
            Maintain();
        }

        public void Maintain()
        {
            if (Cursor.lockState != CursorLockMode.None)
            {
                Cursor.lockState = CursorLockMode.None;
            }

            if (!Cursor.visible)
            {
                Cursor.visible = true;
            }
        }

        public void Release()
        {
            // If a menu, death or respawn happened meanwhile, the state from before no longer fits.
            var gameplay = InGameplay();
            if (gameplay is not null && _wasGameplay is not null && gameplay != _wasGameplay)
            {
                Cursor.lockState = gameplay.Value ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !gameplay.Value;
                return;
            }

            Cursor.lockState = _lockState;
            Cursor.visible = _visible;
        }

        private static bool? InGameplay()
        {
            try
            {
                return ReadContext();
            }
            catch
            {
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool? ReadContext()
        {
            var manager = Il2CppPolymindGames.InputSystem.InputManager.Instance;
            return manager == null ? null : manager.IsDefaultContext();
        }
    }

    /// <summary>An empty input context disables all of the character's input components.</summary>
    private sealed class ContextPart : IPart
    {
        private readonly InputLock _owner;
        private readonly UnityAction _onEscape;
        private Il2CppPolymindGames.InputSystem.InputContext? _context;
        private Il2CppPolymindGames.InputSystem.InputManager? _manager;
        private int _pushed;
        private bool _listening;

        public ContextPart(InputLock owner)
        {
            _owner = owner;
            _onEscape = DelegateSupport.ConvertDelegate<UnityAction>((Action)OnEscape)!;
        }

        public void Hold() => Maintain();

        public void Maintain()
        {
            // Null in the main menu until a game starts, and a different one may follow.
            var manager = Il2CppPolymindGames.InputSystem.InputManager.Instance;
            if (manager == null)
            {
                return;
            }

            if (_manager is null || _manager.Pointer != manager.Pointer)
            {
                Release();
                _manager = manager;
            }

            if (_pushed == 0 || manager.IsDefaultContext())
            {
                manager.PushContext(Context());
                _pushed++;
            }

            if (!_listening)
            {
                manager.PushEscapeCallback(_onEscape);
                _listening = true;
            }
        }

        public void Release()
        {
            if (_manager != null)
            {
                for (; _pushed > 0; _pushed--)
                {
                    _manager.PopContext(_context);
                }

                if (_listening)
                {
                    _manager.PopEscapeCallback(_onEscape);
                }
            }

            _manager = null;
            _pushed = 0;
            _listening = false;
        }

        private Il2CppPolymindGames.InputSystem.InputContext Context()
        {
            if (_context == null)
            {
                _context = ScriptableObject.CreateInstance(Il2CppType.Of<Il2CppPolymindGames.InputSystem.InputContext>())
                    .Cast<Il2CppPolymindGames.InputSystem.InputContext>();
                _context.name = "OpenRH overlay";
                _context.hideFlags = HideFlags.HideAndDontSave;
            }

            return _context;
        }

        // The game removes a callback before it calls it; Maintain adds it again if the overlay stays open.
        private void OnEscape()
        {
            _listening = false;
            try
            {
                _owner.Escape?.Invoke();
            }
            catch
            {
                // Must not travel into the game's input code.
            }
        }
    }

    /// <summary>Tripods, vehicles and hotkeys ask WotWInput instead of the input context.</summary>
    private sealed class KeysPart : IPart
    {
        private bool _ours;

        public void Hold() => Maintain();

        // Another menu that closes meanwhile clears the flag for everyone.
        public void Maintain()
        {
            if (!Il2Cpp.WotWInput.MultiplayerMenuBlocksInput)
            {
                Il2Cpp.WotWInput.SetMultiplayerMenuBlocked(true);
                _ours = true;
            }
        }

        public void Release()
        {
            if (_ours)
            {
                _ours = false;
                Il2Cpp.WotWInput.SetMultiplayerMenuBlocked(false);
            }
        }
    }

    /// <summary>The main menu reads the keyboard and gamepad itself and only listens to its own lock.</summary>
    private sealed class MainMenuPart : IPart
    {
        // Runs on a little after closing, so the key that closed the overlay does not reach the menu.
        private const float Seconds = 0.25f;

        public void Hold() => Maintain();

        public void Maintain()
        {
            var menu = Il2CppWotW.MainMenu.WotWMainMenu.Current;
            if (menu != null)
            {
                menu.lockInputUntil = Math.Max(menu.lockInputUntil, Time.unscaledTime + Seconds);
            }
        }

        public void Release()
        {
        }
    }

    private sealed class LookPart : IPart
    {
        private Il2CppPolymindGames.InputSystem.Behaviours.FPSLookInput? _look;

        public void Hold()
        {
            var look = Il2Cpp.WotWDevMenu.ResolveLocalLookInput();
            if (look != null && look.enabled)
            {
                look.enabled = false;
                _look = look;
            }
        }

        public void Maintain()
        {
        }

        public void Release()
        {
            if (_look != null)
            {
                _look.enabled = true;
            }

            _look = null;
        }
    }

    /// <summary>An invisible canvas on top, so clicks do not reach the game's menus behind the overlay.</summary>
    private sealed class ClickGuardPart : IPart
    {
        private GameObject? _guard;

        public void Hold()
        {
            if (_guard == null)
            {
                _guard = new GameObject("OpenRH overlay click guard");
                UnityEngine.Object.DontDestroyOnLoad(_guard);
                _guard.hideFlags = HideFlags.HideAndDontSave;
                var canvas = _guard.AddComponent(Il2CppType.Of<Canvas>()).Cast<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = short.MaxValue;
                _guard.AddComponent(Il2CppType.Of<UnityEngine.UI.GraphicRaycaster>());
                var image = _guard.AddComponent(Il2CppType.Of<UnityEngine.UI.Image>()).Cast<UnityEngine.UI.Image>();
                image.color = new Color(0f, 0f, 0f, 0f);
            }

            _guard.SetActive(true);
            var events = UnityEngine.EventSystems.EventSystem.current;
            if (events != null)
            {
                // Otherwise Enter or Space would press the menu button that was used last.
                events.SetSelectedGameObject(null);
            }
        }

        public void Maintain()
        {
        }

        public void Release()
        {
            if (_guard != null)
            {
                _guard.SetActive(false);
            }
        }
    }
}
