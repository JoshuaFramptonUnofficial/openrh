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
using OpenRH.Core.StartWindow;

namespace OpenRH.Core;

internal sealed class OpenRhContext : IRhContext
{
    public OpenRhContext(
        IRhGameInfo game,
        ISafePatchRegistry patches,
        IRhEventBus events,
        IRhComponentRegistry components,
        IRhAssetLoader assets,
        IRhSettingsStore settings,
        IRhOverlay overlay)
    {
        Game = game;
        Patches = patches;
        Events = events;
        Components = components;
        Assets = assets;
        Settings = settings;
        Overlay = overlay;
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
    public IRhLogger CreateLogger(string scope) => new MelonRhLogger(scope);
}

/// <summary>
/// MelonLoader plugin host for OpenRH. Initializes the OpenRH API before any mods load,
/// keeps existing MelonLoader mods working untouched, and writes diagnostic state for Redline.
/// </summary>
public sealed class OpenRhCorePlugin : MelonPlugin
{
    private const string CoreModuleId = "openrh.core";

    // Kept with the overlay's settings, where its page shows it. The overlay loads too late to read it for us.
    private const string OverlayModuleId = "openrh.overlay";
    private const string PleaseWaitKey = "PleaseWaitWindow";

    private MelonRhLogger _logger = null!;
    private OpenRhConfig _config = null!;
    private OpenRhContext _context = null!;
    private OpenRhModuleLoader _moduleLoader = null!;
    private MelonSettingsStore _settings = null!;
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

        var events = new RhEventBus(err => _logger.Error(err));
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

        _context = new OpenRhContext(gameInfo, patches, events, components, assets, _settings, new RhOverlayRegistry());
        _moduleLoader = new OpenRhModuleLoader(_context, _logger);
        _context.Loaded = new LoadedMods(_moduleLoader);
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

        WireCoreLifecycleHooks();
        FlushSessionReport();
        _moduleLoader.DiscoverAndInitialize(openRhModsDir);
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

    private void WireMelonEvents()
    {
        var dispatch = _moduleLoader.Dispatcher;
        MelonEvents.OnUpdate.Subscribe(() =>
        {
            _startWatcher?.Frame();
            dispatch.Update();
            _settings.FlushDue();
        });
        MelonEvents.OnFixedUpdate.Subscribe(dispatch.FixedUpdate);
        MelonEvents.OnLateUpdate.Subscribe(dispatch.LateUpdate);
        MelonEvents.OnGUI.Subscribe(dispatch.Gui);

        MelonEvents.OnSceneWasLoaded.Subscribe((buildIndex, sceneName) =>
        {
            _startWatcher?.SceneLoaded();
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
            _settings.FlushAll();
            FlushSessionReport();
        });
    }

    private void WireCoreLifecycleHooks()
    {
        // Safe core event hooks (CoreEventPatches below) — if a game update renames one of these
        // methods, SafePatch disables only that hook and logs it cleanly.
        _context.Patches.RegisterAll(CoreModuleId, typeof(OpenRhCorePlugin).Assembly);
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

// Declared by attribute so the offline preflight can check them like module patches.
internal static class CoreEventPatches
{
    [RhSafePatch("openrh.core.event.tripod-rise-finished", "TripodRiseManager", "AIGo", 27615308, 27655002, 27696340, 27720280,
        Description = "Emits TripodRiseFinishedEvent when TripodRiseManager.AIGo hands control to tripod AI.")]
    internal static class TripodRiseFinished
    {
        internal static void Postfix(object __instance)
        {
            OpenRhRuntime.Current?.Events.Publish(new TripodRiseFinishedEvent(null, __instance));
        }
    }

    [RhSafePatch("openrh.core.event.uberpod-converted", "UberPodSwitcher", "ConvertToUber", 27615308, 27655002, 27696340, 27720280,
        Description = "Emits UberpodConvertedEvent when a tripod converts to an Uberpod.")]
    internal static class UberpodConverted
    {
        internal static void Postfix(object __instance)
        {
            OpenRhRuntime.Current?.Events.Publish(new UberpodConvertedEvent(null, __instance));
        }
    }

    [RhSafePatch("openrh.core.event.probe-built", "ProbeSnakeRigBinder", "Build", 27615308, 27655002, 27696340, 27720280,
        Description = "Emits ProbeBuiltEvent when a probe snake rig is built.")]
    internal static class ProbeBuilt
    {
        internal static void Postfix(object __instance)
        {
            OpenRhRuntime.Current?.Events.Publish(new ProbeBuiltEvent(null, __instance));
        }
    }
}
