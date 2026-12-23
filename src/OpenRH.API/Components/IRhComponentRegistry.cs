namespace OpenRH.API.Components;

/// <summary>
/// Registers managed MonoBehaviour / custom component types into IL2CPP safely.
/// </summary>
public interface IRhComponentRegistry
{
    bool IsRegistered(Type componentType);
    bool RegisterInIl2Cpp(Type componentType, out string? error);
    bool RegisterInIl2Cpp<T>(out string? error);
}
