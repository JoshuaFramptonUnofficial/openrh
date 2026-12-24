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
using OpenRH.API.Patching;
using OpenRH.API.Settings;

namespace OpenRH.Core;

internal sealed class OpenRhContext : IRhContext
{
    public OpenRhContext(
        IRhGameInfo game,
        ISafePatchRegistry patches,
        IRhEventBus events,
        IRhComponentRegistry components,
        IRhAssetLoader assets,
        IRhSettingsStore settings)
    {
        Game = game;
        Patches = patches;
        Events = events;
        Components = components;
        Assets = assets;
        Settings = settings;
    }

    public Version ApiVersion => OpenRhVersion.Current;
    public IRhGameInfo Game { get; }
    public ISafePatchRegistry Patches { get; }
    public IRhEventBus Events { get; }
    public IRhComponentRegistry Components { get; }
    public IRhAssetLoader Assets { get; }
    public IRhSettingsStore Settings { get; }
    public IRhLogger CreateLogger(string scope) => new MelonRhLogger(scope);
}

/// <summary>
/// MelonLoader plugin host for OpenRH. Initializes the OpenRH API before any mods load,
/// keeps existing MelonLoader mods working untouched, and writes diagnostic state for Redline.
/// </summary>
public sealed class OpenRhCorePlugin : MelonPlugin
{
    private const string CoreModuleId = "openrh.core";

    private MelonRhLogger _logger = null!;
    private OpenRhConfig _config = null!;
    private OpenRhContext _context = null!;
    private OpenRhModuleLoader _moduleLoader = null!;
    private string _openRhRoot = string.Empty;
    private string _startedAtUtc = string.Empty;

    public override void OnPreInitialization()
    {
        OpenRhBranding.ShowOpenRhBanner(OpenRhVersion.CurrentString);
        OpenRhBranding.EnsureLoaderBrandingConfig(MelonEnvironment.UserDataDirectory);
    }

    public override void OnApplicationEarlyStart()
    {
        OpenRhBranding.ApplyConsoleTitle();
    }

    public override void OnPreModsLoaded()
    {
        OpenRhBranding.ApplyConsoleTitle();
        _startedAtUtc = DateTime.UtcNow.ToString("O");
        _logger = new MelonRhLogger("OpenRH");

        var gameDir = MelonEnvironment.GameRootDirectory;
        var dataDir = MelonEnvironment.UnityGameDataDirectory;
        var userDataDir = MelonEnvironment.UserDataDirectory;
        _openRhRoot = Path.Combine(gameDir, "OpenRH");
        var openRhModsDir = Path.Combine(MelonEnvironment.ModsDirectory, "OpenRH");
        Directory.CreateDirectory(_openRhRoot);
        Directory.CreateDirectory(openRhModsDir);

        _config = new OpenRhConfig(userDataDir);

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
        var settings = new MelonSettingsStore(userDataDir);

        _context = new OpenRhContext(gameInfo, patches, events, components, assets, settings);
        OpenRhRuntime.Initialize(_context);

        _moduleLoader = new OpenRhModuleLoader(_context, _logger);

        _logger.Info(
            $"OpenRH v{OpenRhVersion.CurrentString} initialized — Steam build: {steamBuildId?.ToString() ?? "unknown"}, " +
            $"Unity: {unityVersion ?? "unknown"}, active .wotwmod count: {activeModIds.Count}");

        WireMelonEvents();
    }

    public override void OnApplicationStarted()
    {
        OpenRhBranding.ApplyConsoleTitle();
        var openRhModsDir = Path.Combine(MelonEnvironment.ModsDirectory, "OpenRH");

        WireCoreLifecycleHooks();
        _moduleLoader.DiscoverAndInitialize(openRhModsDir);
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
        MelonEvents.OnSceneWasLoaded.Subscribe((buildIndex, sceneName) =>
        {
            _context.Events.Publish(new SceneLoadedEvent(buildIndex, sceneName ?? string.Empty));
        });

        MelonEvents.OnSceneWasUnloaded.Subscribe((buildIndex, sceneName) =>
        {
            _context.Events.Publish(new SceneUnloadedEvent(buildIndex, sceneName ?? string.Empty));
        });

        MelonEvents.OnApplicationQuit.Subscribe(() =>
        {
            _moduleLoader.NotifyShutdown();
            FlushSessionReport();
        });
    }

    private void WireCoreLifecycleHooks()
    {
        // Safe core event hooks — if a game update renames one of these methods,
        // SafePatch disables only that hook and logs it cleanly.
        var risePostfix = typeof(CoreEventBridge).GetMethod(
            nameof(CoreEventBridge.OnRiseFinishedPostfix),
            BindingFlags.Static | BindingFlags.NonPublic);

        _context.Patches.Apply(new SafePatchDescriptor(
            Id: "openrh.core.event.tripod-rise-finished",
            ModuleId: CoreModuleId,
            TargetTypeName: "TripodRiseManager",
            TargetMethodName: "AIGo",
            TestedBuilds: new long[] { 27615308 },
            Postfix: risePostfix,
            Description: "Emits TripodRiseFinishedEvent when TripodRiseManager.AIGo hands control to tripod AI."));

        var uberPostfix = typeof(CoreEventBridge).GetMethod(
            nameof(CoreEventBridge.OnConvertToUberPostfix),
            BindingFlags.Static | BindingFlags.NonPublic);

        _context.Patches.Apply(new SafePatchDescriptor(
            Id: "openrh.core.event.uberpod-converted",
            ModuleId: CoreModuleId,
            TargetTypeName: "UberPodSwitcher",
            TargetMethodName: "ConvertToUber",
            TestedBuilds: new long[] { 27615308 },
            Postfix: uberPostfix,
            Description: "Emits UberpodConvertedEvent when a tripod converts to an Uberpod."));

        var probePostfix = typeof(CoreEventBridge).GetMethod(
            nameof(CoreEventBridge.OnProbeBuildPostfix),
            BindingFlags.Static | BindingFlags.NonPublic);

        _context.Patches.Apply(new SafePatchDescriptor(
            Id: "openrh.core.event.probe-built",
            ModuleId: CoreModuleId,
            TargetTypeName: "ProbeSnakeRigBinder",
            TargetMethodName: "Build",
            TestedBuilds: new long[] { 27615308 },
            Postfix: probePostfix,
            Description: "Emits ProbeBuiltEvent when a probe snake rig is built."));
    }

    private void FlushSessionReport()
    {
        var legacyMods = MelonMod.RegisteredMelons
            .Select(m => $"{m.Info.Name} v{m.Info.Version} ({m.Info.Author})")
            .ToArray();

        var report = new OpenRhSessionReport(
            OpenRhVersion: OpenRhVersion.CurrentString,
            RuntimeHost: $"MelonLoader {MelonLoader.Properties.BuildInfo.Version}",
            StartedAtUtc: _startedAtUtc,
            SteamBuildId: _context.Game.SteamBuildId,
            UnityVersion: _context.Game.UnityVersion,
            AllowUncheckedBuildPatches: _config.AllowUncheckedBuildPatches,
            ActiveDataModIds: _context.Game.ActiveDataModIds.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            OpenRhModules: _moduleLoader.Modules.Select(m => m.Summary).ToArray(),
            LegacyMelonMods: legacyMods,
            Patches: _context.Patches.Results.Select(SafePatchSummary.FromResult).ToArray());

        DiagnosticsTools.WriteSessionReport(_openRhRoot, report, _logger);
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

internal static class CoreEventBridge
{
    internal static void OnRiseFinishedPostfix(object __instance)
    {
        OpenRhRuntime.Current?.Events.Publish(new TripodRiseFinishedEvent(null, __instance));
    }

    internal static void OnConvertToUberPostfix(object __instance)
    {
        OpenRhRuntime.Current?.Events.Publish(new UberpodConvertedEvent(null, __instance));
    }

    internal static void OnProbeBuildPostfix(object __instance)
    {
        OpenRhRuntime.Current?.Events.Publish(new ProbeBuiltEvent(null, __instance));
    }
}
