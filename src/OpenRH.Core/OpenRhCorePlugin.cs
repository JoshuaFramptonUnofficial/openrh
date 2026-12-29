using System.Diagnostics;
using System.Reflection;
using MelonLoader;
using MelonLoader.InternalUtils;
using MelonLoader.Utils;
using OpenRH.API;
using OpenRH.API.Assets;
using OpenRH.API.Components;
using OpenRH.API.Diagnostics;
using OpenRH.API.Events;
using OpenRH.API.Game;
using OpenRH.API.Overlay;
using OpenRH.API.Patching;
using OpenRH.API.Settings;
using OpenRH.API.Toolbox;
using OpenRH.Core.StartWindow;

namespace OpenRH.Core;

internal sealed class OpenRhContext : IRhContext, IRhToolboxHost
{
    public OpenRhContext(
        IRhGameInfo game,
        ISafePatchRegistry patches,
        IRhEventBus events,
        IRhComponentRegistry components,
        IRhAssetLoader assets,
        IRhSettingsStore settings,
        IRhOverlay overlay,
        IRhTimers timers)
    {
        Game = game;
        Patches = patches;
        Events = events;
        Components = components;
        Assets = assets;
        Settings = settings;
        Overlay = overlay;
        Timers = timers;
    }

    public Version ApiVersion => OpenRhVersion.Current;
    public IRhGameInfo Game { get; }
    public ISafePatchRegistry Patches { get; }
    public IRhEventBus Events { get; }
    public IRhComponentRegistry Components { get; }
    public IRhAssetLoader Assets { get; }
    public IRhSettingsStore Settings { get; }
    public IRhOverlay Overlay { get; }
    public IRhLoadedMods Loaded { get; internal set; } = RhNoLoadedMods.Instance;
    public IRhTimers Timers { get; }

    /// <summary>OpenRH.Game fills it.</summary>
    public RhToolbox Toolbox { get; } = new();
    public IRhSession Session => Toolbox.Session;
    public IRhPlayers Players => Toolbox.Players;
    public IRhTripods Tripods => Toolbox.Tripods;
    public IRhAliens Aliens => Toolbox.Aliens;
    public IRhWorld World => Toolbox.World;
    public IRhChange Change => Toolbox.Change;
    public IRhSay Say => Toolbox.Say;
    public IRhSound Sound => Toolbox.Sound;
    public IRhLogger CreateLogger(string scope) => new MelonRhLogger(scope);
}

/// <summary>
/// MelonLoader plugin host for OpenRH. Initializes the OpenRH API before any mods load,
/// keeps existing MelonLoader mods working untouched, and writes diagnostic state for Redline.
/// </summary>
public sealed class OpenRhCorePlugin : MelonPlugin
{
    // Kept with the overlay's settings, where its page shows it. The overlay loads too late to read it for us.
    private const string OverlayModuleId = "openrh.overlay";
    private const string PleaseWaitKey = "PleaseWaitWindow";
    private const string MainMenuScene = "MainMenu";

    // A mod can also end the game in the first moments of the menu. Longer than the overlay waits with its question.
    private const double SecondsUntilStartIsGood = 10;

    private MelonRhLogger _logger = null!;
    private OpenRhConfig _config = null!;
    private OpenRhContext _context = null!;
    private OpenRhModuleLoader _moduleLoader = null!;
    private MelonSettingsStore _settings = null!;
    private ModuleBook _book = null!;
    private ModuleTimers _timers = null!;
    private StartNotes _notes = null!;
    private LoadedMods _loaded = null!;
    private long _lastFrame;
    private double? _secondsSinceMenu;
    private StartWatcher? _startWatcher;
    private string _openRhRoot = string.Empty;
    private string _startedAtUtc = string.Empty;
    private string? _coreDllSha256;
    private int _reportedPatchCount;

    public override void OnPreInitialization()
    {
        _logger = new MelonRhLogger("OpenRH");
        _settings = new MelonSettingsStore(MelonEnvironment.UserDataDirectory, _logger);
        OpenRhBranding.ShowOpenRhBanner(OpenRhVersion.CurrentString);
        OpenRhBranding.EnsureLoaderBrandingConfig(MelonEnvironment.UserDataDirectory);
        BeginStartWatcher();
    }

    public override void OnApplicationEarlyStart()
    {
        OpenRhBranding.ApplyConsoleTitle();
    }

    public override void OnPreModsLoaded()
    {
        OpenRhBranding.ApplyConsoleTitle();
        _startedAtUtc = DateTime.UtcNow.ToString("O");
        _startWatcher?.ModsBegin();

        var gameDir = MelonEnvironment.GameRootDirectory;
        var dataDir = MelonEnvironment.UnityGameDataDirectory;
        var userDataDir = MelonEnvironment.UserDataDirectory;
        _openRhRoot = Path.Combine(gameDir, "OpenRH");
        var openRhModsDir = Path.Combine(MelonEnvironment.ModsDirectory, "OpenRH");
        Directory.CreateDirectory(_openRhRoot);
        Directory.CreateDirectory(openRhModsDir);

        _config = new OpenRhConfig(userDataDir, _logger);
        _coreDllSha256 = DiagnosticsTools.TryHashFile(MelonAssembly?.Location);

        var steamBuildId = SteamManifestParser.TryReadBuildIdFromGameDirectory(gameDir);
        var unityVersion = TryGetUnityVersion();
        var activeModIds = WotWProfileParser.TryReadEnabledModIds();

        var gameInfo = new RuntimeGameInfo(
            gameDir,
            dataDir,
            userDataDir,
            steamBuildId,
            unityVersion,
            activeModIds);

        _book = new ModuleBook();
        _timers = new ModuleTimers(_book, _logger);
        _notes = new StartNotes(_openRhRoot, _logger);
        var events = new ModuleEventBus(_book, _logger);
        var patchEngine = new HarmonySafePatchEngine();
        var patches = new SafePatchCoordinator(
            patchEngine,
            () => gameInfo.SteamBuildId,
            _config.IsPatchDisabled,
            () => _config.AllowUncheckedBuildPatches,
            (msg, isWarn) =>
            {
                if (isWarn) _logger.Warn(msg);
                else _logger.Info(msg);
            });

        var components = new Il2CppComponentRegistry();
        var assets = new UnityAssetLoader(Path.Combine(openRhModsDir, "Assets"));

        _context = new OpenRhContext(gameInfo, patches, events, components, assets, _settings, new RhOverlayRegistry(), _timers);
        _moduleLoader = new OpenRhModuleLoader(_context, _logger, _book, _config.IsModuleDisabled);
        _loaded = new LoadedMods(_moduleLoader, patches, _book, _config, _notes);
        _context.Loaded = _loaded;
        OpenRhRuntime.Initialize(_context);

        _logger.Info(
            $"OpenRH v{OpenRhVersion.CurrentString} initialized — Steam build: {steamBuildId?.ToString() ?? "unknown"}, " +
            $"Unity: {unityVersion ?? "unknown"}, active .wotwmod count: {activeModIds.Count}");

        WireMelonEvents();

        // Replace the previous session's report now, so a crash during startup is not reported with old results.
        FlushSessionReport();
    }

    // As early as possible: after an install or a game update the loader now reads the game's code for
    // some minutes, without a window of any kind, and that looks like a game that does not start.
    private void BeginStartWatcher()
    {
        try
        {
            if (_settings.GetOrCreate(OverlayModuleId, PleaseWaitKey, true, "Shows a small window while OpenRH gets ready and mods are unpacked or loaded at the start.")
                && Path.GetDirectoryName(Path.GetDirectoryName(WotWProfileParser.GetDefaultProfilePath())) is { } gameDataDir)
            {
                _startWatcher = StartWatcher.Begin(
                    gameDataDir, MelonEnvironment.GameRootDirectory, WotWProfileParser.TryReadEnabledModIds().Count > 0, _logger);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"The please wait window is not available: {ex.Message}");
        }
    }

    public override void OnApplicationStarted()
    {
        OpenRhBranding.ApplyConsoleTitle();
        var openRhModsDir = Path.Combine(MelonEnvironment.ModsDirectory, "OpenRH");

        FlushSessionReport();
        _moduleLoader.DiscoverAndInitialize(openRhModsDir, NoteStart);
        FlushSessionReport();
        _moduleLoader.NotifyGameReady();
        _context.Events.Publish(new GameReadyEvent(_context.Game.SteamBuildId, _context.Game.UnityVersion));

        var shouldDump = _config.DumpTypesOnStart ||
            Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--openrh.dump-types", StringComparison.OrdinalIgnoreCase));
        if (shouldDump)
        {
            DiagnosticsTools.DumpMatchingGameTypes(
                _openRhRoot,
                _context.Game.SteamBuildId,
                _config.DumpTypeKeywords,
                _logger);
        }

        FlushSessionReport();
    }

    // Before the first module runs, so the note is there whatever happens next.
    private IReadOnlyList<NotedModule> NoteStart(IReadOnlyList<NotedModule> modules)
    {
        var dataMods = _context.Game.ActiveDataModIds.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
        var leftOut = _notes.Begin(_startedAtUtc, modules, dataMods, _config.AskAfterCrash);
        foreach (var module in leftOut)
        {
            _config.SetModuleDisabled(module.Id, true);
        }

        _loaded.LeftOut = leftOut.Select(m => m.Name).ToArray();
        return leftOut;
    }

    private void Frame()
    {
        _book.EndFrame();
        var now = Stopwatch.GetTimestamp();
        var seconds = _lastFrame == 0 ? 0 : (now - _lastFrame) / (double)Stopwatch.Frequency;
        _lastFrame = now;
        if (_secondsSinceMenu is { } since)
        {
            _secondsSinceMenu = since + seconds;
            if (_secondsSinceMenu >= SecondsUntilStartIsGood)
            {
                _secondsSinceMenu = null;
                _notes.ReachedMenu();
            }
        }

        _timers.Frame(seconds, _context.Session.IsPaused);
    }

    private void WireMelonEvents()
    {
        _context.Events.Subscribe<WorldLeftEvent>(_ => _timers.WorldLeft());
        var dispatch = _moduleLoader.Dispatcher;
        MelonEvents.OnUpdate.Subscribe(() =>
        {
            _startWatcher?.Frame();
            Frame();
            dispatch.Update();
            _settings.FlushDue();
        });
        MelonEvents.OnFixedUpdate.Subscribe(dispatch.FixedUpdate);
        MelonEvents.OnLateUpdate.Subscribe(dispatch.LateUpdate);
        MelonEvents.OnGUI.Subscribe(dispatch.Gui);

        MelonEvents.OnSceneWasLoaded.Subscribe((buildIndex, sceneName) =>
        {
            _startWatcher?.SceneLoaded();
            if (sceneName == MainMenuScene)
            {
                _secondsSinceMenu ??= 0;
                _timers.WorldLeft();
            }

            _context.Events.Publish(new SceneLoadedEvent(buildIndex, sceneName ?? string.Empty));
            dispatch.SceneLoaded(buildIndex, sceneName ?? string.Empty);

            // Patches applied after startup would otherwise only be saved on a clean exit.
            if (_context.Patches.Results.Count != _reportedPatchCount)
            {
                FlushSessionReport();
            }
        });

        MelonEvents.OnSceneWasUnloaded.Subscribe((buildIndex, sceneName) =>
        {
            _context.Events.Publish(new SceneUnloadedEvent(buildIndex, sceneName ?? string.Empty));
            dispatch.SceneUnloaded(buildIndex, sceneName ?? string.Empty);
        });

        MelonEvents.OnApplicationQuit.Subscribe(() =>
        {
            _startWatcher?.Stop();
            _moduleLoader.NotifyShutdown();
            if (_secondsSinceMenu is not null)
            {
                _notes.ReachedMenu();
            }

            _notes.ClosedNormally();
            _settings.FlushAll();
            FlushSessionReport();
        });
    }

    private void FlushSessionReport()
    {
        try
        {
            var report = BuildSessionReport();
            DiagnosticsTools.WriteSessionReport(_openRhRoot, report, _logger);
            _reportedPatchCount = report.Patches.Count;
        }
        catch (Exception ex)
        {
            // Diagnostics run between startup steps and must never stop them.
            _logger.Warn($"Could not build the session report: {ex.Message}");
        }
    }

    private OpenRhSessionReport BuildSessionReport()
    {
        return new OpenRhSessionReport(
            OpenRhVersion: OpenRhVersion.CurrentString,
            RuntimeHost: LoadedMods.HostName,
            StartedAtUtc: _startedAtUtc,
            SteamBuildId: _context.Game.SteamBuildId,
            UnityVersion: _context.Game.UnityVersion,
            AllowUncheckedBuildPatches: _config.AllowUncheckedBuildPatches,
            ActiveDataModIds: _context.Game.ActiveDataModIds.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            OpenRhModules: _moduleLoader.Modules.Select(m => m.Summary).ToArray(),
            LegacyMelonMods: LoadedMods.LegacyMods(),
            Patches: _context.Patches.Results.Select(SafePatchSummary.FromResult).ToArray())
        {
            CoreDllSha256 = _coreDllSha256
        };
    }

    private static string? TryGetUnityVersion()
    {
        try
        {
            return UnityInformationHandler.EngineVersion.ToString();
        }
        catch
        {
            return null;
        }
    }
}
