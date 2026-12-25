namespace OpenRH.API.Settings;

/// <summary>
/// Persistent per-module settings backed by UserData/OpenRH/.
/// </summary>
public interface IRhSettingsStore
{
    T GetOrCreate<T>(string moduleId, string key, T defaultValue, string? description = null);
    void Set<T>(string moduleId, string key, T value);
    void Save(string moduleId);

    /// <summary>Saves a moment after the last call, and at the latest when the game closes.</summary>
    void SaveSoon(string moduleId) => Save(moduleId);
}

/// <summary>
/// Global OpenRH patch policy and per-patch kill-switch settings.
/// </summary>
public interface IRhPatchConfig
{
    bool AllowUncheckedBuildPatches { get; }
    bool IsPatchDisabled(string patchId);
}
