using MelonLoader;
using OpenRH.API.Settings;

namespace OpenRH.Core;

internal sealed class OpenRhConfig : IRhPatchConfig
{
    private readonly MelonPreferences_Category _category;
    private readonly MelonPreferences_Entry<bool> _allowUncheckedBuildPatches;
    private readonly MelonPreferences_Entry<List<string>> _disabledPatches;
    private readonly MelonPreferences_Entry<bool> _dumpTypesOnStart;
    private readonly MelonPreferences_Entry<List<string>> _dumpTypePrefixes;

    public OpenRhConfig(string userDataDir)
    {
        var cfgPath = Path.Combine(userDataDir, "OpenRH.cfg");
        _category = MelonPreferences.CreateCategory("OpenRH", "OpenRH Loader Settings");
        _category.SetFilePath(cfgPath, autoload: true, printmsg: false);

        _allowUncheckedBuildPatches = _category.CreateEntry(
            "AllowUncheckedBuildPatches",
            true,
            description: "When true, safe patches whose target signature still matches may run on newer game builds (logged as AppliedUncheckedBuild).");

        _disabledPatches = _category.CreateEntry(
            "DisabledPatches",
            new List<string>(),
            description: "Patch IDs to force-disable (kill-switch), e.g. [\"05revive.ho2.uberpod-close-horn\"].");

        _dumpTypesOnStart = _category.CreateEntry(
            "DumpTypesOnStart",
            false,
            description: "Developer aid: dump matching game type & method signatures to OpenRH/dumps/ on boot.");

        _dumpTypePrefixes = _category.CreateEntry(
            "DumpTypeKeywords",
            new List<string>
            {
                "Tripod",
                "UberPod",
                "Probe",
                "Alien",
                "Exterminator",
                "Legacy2005",
                "Cage",
                "Lightning",
                "Sinkhole"
            },
            description: "Substrings matched against Assembly-CSharp type names when DumpTypesOnStart is enabled.");

        if (!File.Exists(cfgPath))
        {
            _category.SaveToFile(printmsg: false);
        }
    }

    public bool AllowUncheckedBuildPatches => _allowUncheckedBuildPatches.Value;
    public bool DumpTypesOnStart => _dumpTypesOnStart.Value;
    public IReadOnlyList<string> DumpTypeKeywords => _dumpTypePrefixes.Value ?? new List<string>();

    public bool IsPatchDisabled(string patchId)
    {
        var list = _disabledPatches.Value;
        if (list is null || list.Count == 0)
        {
            return false;
        }

        return list.Any(id => string.Equals(id?.Trim(), patchId, StringComparison.OrdinalIgnoreCase));
    }
}

internal sealed class MelonSettingsStore : IRhSettingsStore
{
    private readonly string _settingsRoot;
    private readonly Dictionary<string, MelonPreferences_Category> _categories = new(StringComparer.OrdinalIgnoreCase);

    public MelonSettingsStore(string userDataDir)
    {
        _settingsRoot = Path.Combine(userDataDir, "OpenRH");
        Directory.CreateDirectory(_settingsRoot);
    }

    public T GetOrCreate<T>(string moduleId, string key, T defaultValue, string? description = null)
    {
        var category = GetCategory(moduleId);
        var entry = category.GetEntry<T>(key) ?? category.CreateEntry(key, defaultValue, description: description);
        return entry.Value;
    }

    public void Set<T>(string moduleId, string key, T value)
    {
        var category = GetCategory(moduleId);
        var entry = category.GetEntry<T>(key) ?? category.CreateEntry(key, value);
        entry.Value = value;
    }

    public void Save(string moduleId)
    {
        if (_categories.TryGetValue(moduleId, out var category))
        {
            category.SaveToFile(printmsg: false);
        }
    }

    private MelonPreferences_Category GetCategory(string moduleId)
    {
        if (_categories.TryGetValue(moduleId, out var existing))
        {
            return existing;
        }

        var safeId = SanitizeFileName(moduleId);
        var category = MelonPreferences.CreateCategory($"OpenRH_{safeId}", moduleId);
        category.SetFilePath(Path.Combine(_settingsRoot, $"{safeId}.cfg"), autoload: true, printmsg: false);
        _categories[moduleId] = category;
        return category;
    }

    private static string SanitizeFileName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = raw.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars);
    }
}
