namespace OpenRH.API.Settings;

/// <summary>
/// Saves the settings of each module in <c>UserData/OpenRH/</c>.
/// </summary>
public interface IRhSettingsStore
{
    /// <summary>Reads a setting, or creates it with the default value. <typeparamref name="T"/> is a bool, a number, a text or an enum. The description is written into the file as a comment.</summary>
    T GetOrCreate<T>(string moduleId, string key, T defaultValue, string? description = null);

    /// <summary>Changes a setting in memory. Save it with <see cref="SaveSoon"/>.</summary>
    void Set<T>(string moduleId, string key, T value);

    /// <summary>Writes the module's settings file now.</summary>
    void Save(string moduleId);

    /// <summary>Saves a moment after the last call, and at the latest when the game closes.</summary>
    void SaveSoon(string moduleId) => Save(moduleId);
}

/// <summary>
/// Global OpenRH patch policy and per-patch kill-switch settings.
/// </summary>
public interface IRhPatchConfig
{
    /// <summary>True when patches may also run on a game build they were not tested on. That is the default.</summary>
    bool AllowUncheckedBuildPatches { get; }

    /// <summary>True when the player switched this patch off.</summary>
    bool IsPatchDisabled(string patchId);
}
