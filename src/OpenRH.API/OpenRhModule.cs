using OpenRH.API.Assets;
using OpenRH.API.Components;
using OpenRH.API.Diagnostics;
using OpenRH.API.Events;
using OpenRH.API.Game;
using OpenRH.API.Overlay;
using OpenRH.API.Patching;
using OpenRH.API.Settings;
using OpenRH.API.Toolbox;

namespace OpenRH.API;

/// <summary>
/// Metadata describing an OpenRH code module.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class OpenRhModuleAttribute : Attribute
{
    /// <summary>A name that never changes, such as <c>yourname.your-mod</c>. Settings, assets and other mods refer to it.</summary>
    public string Id { get; }

    /// <summary>The name players see.</summary>
    public string Name { get; }

    /// <summary>The mod's version, such as <c>1.0.0</c>.</summary>
    public string Version { get; }

    /// <summary>Who made it.</summary>
    public string Author { get; }

    /// <summary>
    /// Optional base .wotwmod IDs; when non-empty, OpenRH only activates the module
    /// if at least one listed data mod is active in the player's profile.
    /// </summary>
    public string[] RequiredDataModIds { get; set; } = Array.Empty<string>();

    /// <summary>Describes the module. Every module needs this.</summary>
    public OpenRhModuleAttribute(string id, string name, string version, string author)
    {
        Id = id;
        Name = name;
        Version = version;
        Author = author;
    }
}

/// <summary>
/// The start of every mod: inherit from it and override what you need. A mod that uses the loader
/// directly can reach OpenRH through <see cref="OpenRhRuntime.Current"/> instead.
/// </summary>
public abstract class OpenRhModule
{
    /// <summary>Comes once, at the start of the game, before this module's patches are applied. Read settings and add pages here. An error here switches the whole module off.</summary>
    public virtual void OnInitialize(IRhContext context) { }

    /// <summary>Comes once, when all modules have started and their patches are applied.</summary>
    public virtual void OnGameReady(IRhContext context) { }

    /// <summary>Comes when the game closes normally.</summary>
    public virtual void OnShutdown() { }

    // Unity callbacks on the main thread. A callback that keeps throwing is switched off for the
    // rest of the session; the module's other callbacks go on.
    /// <summary>Comes every frame. Keep it short.</summary>
    public virtual void OnUpdate() { }

    /// <summary>Comes at the fixed pace of the game's physics.</summary>
    public virtual void OnFixedUpdate() { }

    /// <summary>Comes every frame, after all <c>Update</c> calls. The place for cameras and for moving bones.</summary>
    public virtual void OnLateUpdate() { }

    /// <summary>Comes several times a frame, for drawing with Unity's <c>GUI</c>. For settings use an overlay page instead.</summary>
    public virtual void OnGui() { }

    /// <summary>Comes when a scene has finished loading.</summary>
    public virtual void OnSceneLoaded(int buildIndex, string sceneName) { }

    /// <summary>Comes when a scene was removed.</summary>
    public virtual void OnSceneUnloaded(int buildIndex, string sceneName) { }
}

/// <summary>
/// Everything OpenRH offers your mod. You get it in <see cref="OpenRhModule.OnInitialize"/>.
/// </summary>
public interface IRhContext
{
    /// <summary>The running version of OpenRH.</summary>
    Version ApiVersion { get; }

    /// <summary>The game folder, its build, and which mods are on.</summary>
    IRhGameInfo Game { get; }

    /// <summary>What became of every patch. Patches marked with <see cref="RhSafePatchAttribute"/> are applied for you.</summary>
    ISafePatchRegistry Patches { get; }

    /// <summary>What happens in the game.</summary>
    IRhEventBus Events { get; }

    /// <summary>Makes your own components known to the game.</summary>
    IRhComponentRegistry Components { get; }

    /// <summary>Your mod's files and Unity asset bundles.</summary>
    IRhAssetLoader Assets { get; }

    /// <summary>Saved settings. <see cref="RhSetting{T}"/> is the easier way to use them.</summary>
    IRhSettingsStore Settings { get; }

    /// <summary>Pages and messages in the in-game overlay.</summary>
    IRhOverlay Overlay { get; }

    /// <summary>What is loaded in this session, for display. Complete once OnGameReady runs.</summary>
    IRhLoadedMods Loaded => RhNoLoadedMods.Instance;

    // The toolbox. Each group works or fails on its own.
    /// <summary>What kind of game is running: main menu, alone, host or guest, paused.</summary>
    IRhSession Session => RhToolbox.Empty.Session;

    /// <summary>The people who play, and where this player looks.</summary>
    IRhPlayers Players => RhToolbox.Empty.Players;

    /// <summary>The tripods in the world.</summary>
    IRhTripods Tripods => RhToolbox.Empty.Tripods;

    /// <summary>The aliens outside of their tripods.</summary>
    IRhAliens Aliens => RhToolbox.Empty.Aliens;

    /// <summary>Time, weather and ground.</summary>
    IRhWorld World => RhToolbox.Empty.World;

    /// <summary>Changes the world: time, weather, vehicles, tripods, items. Only the host can.</summary>
    IRhChange Change => RhToolbox.Empty.Change;

    /// <summary>Messages in the game's chat.</summary>
    IRhSay Say => RhToolbox.Empty.Say;

    /// <summary>Plays the sound files of your mod.</summary>
    IRhSound Sound => RhToolbox.Empty.Sound;

    /// <summary>Runs something later, or again and again.</summary>
    IRhTimers Timers => RhNoTimers.Instance;

    /// <summary>A log of your own. Its lines carry <paramref name="scope"/> as their source.</summary>
    IRhLogger CreateLogger(string scope);
}

/// <summary>
/// Global entry point initialized by OpenRH.Core before any game mods load.
/// </summary>
public static class OpenRhRuntime
{
    private static IRhContext? _current;

    /// <summary>The running OpenRH, or null before it has started.</summary>
    public static IRhContext? Current => _current;

    /// <summary>True once OpenRH has started.</summary>
    public static bool IsInitialized => _current is not null;

    /// <summary>The running OpenRH. Throws when it is not there.</summary>
    public static IRhContext RequireCurrent()
    {
        return _current ?? throw new InvalidOperationException(
            "OpenRH runtime is not initialized. Ensure OpenRH.Core is installed in Plugins/.");
    }

    /// <summary>Called once at the start. For OpenRH itself; a mod does not need it.</summary>
    public static void Initialize(IRhContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _current = context;
    }

    /// <summary>Used by tests. For OpenRH itself; a mod does not need it.</summary>
    public static void Reset()
    {
        _current = null;
    }
}
