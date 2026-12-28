namespace OpenRH.API.Components;

/// <summary>
/// Registers managed MonoBehaviour / custom component types into IL2CPP safely.
/// </summary>
public interface IRhComponentRegistry
{
    /// <summary>True when the game already knows this component.</summary>
    bool IsRegistered(Type componentType);

    /// <summary>Makes your own MonoBehaviour known to the game, once, before it is added to an object. False, with the reason, when it does not work.</summary>
    bool RegisterInIl2Cpp(Type componentType, out string? error);

    /// <summary>Makes your own MonoBehaviour known to the game, once, before it is added to an object. False, with the reason, when it does not work.</summary>
    bool RegisterInIl2Cpp<T>(out string? error);
}
