using OpenRH.API.Assets;
using OpenRH.API.Components;
using OpenRH.API.Diagnostics;
using OpenRH.API.Events;
using OpenRH.API.Game;
using OpenRH.API.Overlay;
using OpenRH.API.Patching;
using OpenRH.API.Settings;

namespace OpenRH.API;

/// <summary>
/// Metadata describing an OpenRH code module.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class OpenRhModuleAttribute : Attribute
{
    public string Id { get; }
    public string Name { get; }
    public string Version { get; }
    public string Author { get; }

    /// <summary>
    /// Optional base .wotwmod IDs; when non-empty, OpenRH only activates the module
    /// if at least one listed data mod is active in the player's profile.
    /// </summary>
    public string[] RequiredDataModIds { get; set; } = Array.Empty<string>();

    public OpenRhModuleAttribute(string id, string name, string version, string author)
    {
        Id = id;
        Name = name;
        Version = version;
        Author = author;
    }
}

/// <summary>
/// Base class for pure OpenRH code modules. Mods may inherit this class to stay
/// completely decoupled from the underlying loader runtime, or access
/// <see cref="OpenRhRuntime.Current"/> directly from a standard MelonMod.
/// </summary>
public abstract class OpenRhModule
{
    public virtual void OnInitialize(IRhContext context) { }
    public virtual void OnGameReady(IRhContext context) { }
    public virtual void OnShutdown() { }

    // Unity callbacks on the main thread. A callback that keeps throwing is switched off for the
    // rest of the session; the module's other callbacks go on.
    public virtual void OnUpdate() { }
    public virtual void OnFixedUpdate() { }
    public virtual void OnLateUpdate() { }
    public virtual void OnGui() { }
    public virtual void OnSceneLoaded(int buildIndex, string sceneName) { }
    public virtual void OnSceneUnloaded(int buildIndex, string sceneName) { }
}

/// <summary>
/// Services exposed by OpenRH to loaded modules.
/// </summary>
public interface IRhContext
{
    Version ApiVersion { get; }
    IRhGameInfo Game { get; }
    ISafePatchRegistry Patches { get; }
    IRhEventBus Events { get; }
    IRhComponentRegistry Components { get; }
    IRhAssetLoader Assets { get; }
    IRhSettingsStore Settings { get; }
    IRhOverlay Overlay { get; }

    /// <summary>What is loaded in this session, for display. Complete once OnGameReady runs.</summary>
    IRhLoadedMods Loaded => RhNoLoadedMods.Instance;

    IRhLogger CreateLogger(string scope);
}

/// <summary>
/// Global entry point initialized by OpenRH.Core before any game mods load.
/// </summary>
public static class OpenRhRuntime
{
    private static IRhContext? _current;

    public static IRhContext? Current => _current;
    public static bool IsInitialized => _current is not null;

    public static IRhContext RequireCurrent()
    {
        return _current ?? throw new InvalidOperationException(
            "OpenRH runtime is not initialized. Ensure OpenRH.Core is installed in Plugins/.");
    }

    public static void Initialize(IRhContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _current = context;
    }

    public static void Reset()
    {
        _current = null;
    }
}
