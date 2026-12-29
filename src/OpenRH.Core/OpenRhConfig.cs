using System.Security.Cryptography;
using System.Text;
using MelonLoader;
using OpenRH.API.Diagnostics;
using OpenRH.API.Settings;
using Tomlet;
using Tomlet.Models;

namespace OpenRH.Core;

internal sealed class OpenRhConfig : IRhPatchConfig
{
    private readonly MelonPreferences_Category _category;
    private readonly MelonPreferences_Entry<bool> _allowUncheckedBuildPatches;
    private readonly MelonPreferences_Entry<List<string>> _disabledPatches;
    private readonly MelonPreferences_Entry<List<string>> _disabledModules;
    private readonly MelonPreferences_Entry<bool> _askAfterCrash;
    private readonly MelonPreferences_Entry<bool> _dumpTypesOnStart;
    private readonly MelonPreferences_Entry<List<string>> _dumpTypePrefixes;

    public OpenRhConfig(string userDataDir, IRhLogger logger)
    {
        var cfgPath = Path.Combine(userDataDir, "OpenRH.cfg");
        var disabledAsText = ReadListWrittenAsText(cfgPath, "DisabledPatches", logger);
        var modulesAsText = ReadListWrittenAsText(cfgPath, "DisabledModules", logger);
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

        if (disabledAsText is not null)
        {
            _disabledPatches.Value = disabledAsText;
        }

        _disabledModules = _category.CreateEntry(
            "DisabledModules",
            new List<string>(),
            description: "Code mods that stay off, by their id, e.g. [\"yourname.your-mod\"]. The overlay's Mods page switches them.");

        if (modulesAsText is not null)
        {
            _disabledModules.Value = modulesAsText;
        }

        _askAfterCrash = _category.CreateEntry(
            "AskAfterCrash",
            true,
            description: "When the game did not close normally, ask in the main menu about code mods that are new or changed since it last did.");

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

    /// <summary>
    /// Reads a list such as DisabledPatches when it was written as text instead. MelonLoader ignores the
    /// wrong type without a word and later saves an empty list over it, losing the kill-switch.
    /// </summary>
    internal static List<string>? ReadListWrittenAsText(string cfgPath, string key, IRhLogger logger)
    {
        try
        {
            if (!File.Exists(cfgPath)
                || !TomlParser.ParseFile(cfgPath).TryGetValue("OpenRH", out var section)
                || section is not TomlTable table
                || !table.TryGetValue(key, out var value)
                || value is TomlArray)
            {
                return null;
            }

            if (value is not TomlString text)
            {
                logger.Warn($"{key} in OpenRH.cfg must be a list such as [\"the.id\"]. Nothing was disabled by it.");
                return null;
            }

            var ids = text.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            logger.Warn($"{key} in OpenRH.cfg should be a list; read the text as: {string.Join(", ", ids)}.");
            return ids;
        }
        catch (Exception ex)
        {
            logger.Warn($"OpenRH.cfg could not be read, so {key} is not in effect: {ex.Message}");
            return null;
        }
    }

    public bool AllowUncheckedBuildPatches => _allowUncheckedBuildPatches.Value;
    public bool DumpTypesOnStart => _dumpTypesOnStart.Value;
    public IReadOnlyList<string> DumpTypeKeywords => _dumpTypePrefixes.Value ?? new List<string>();

    public bool AskAfterCrash
    {
        get => _askAfterCrash.Value;
        set
        {
            _askAfterCrash.Value = value;
            _category.SaveToFile(printmsg: false);
        }
    }

    public bool IsPatchDisabled(string patchId) => Contains(_disabledPatches.Value, patchId);

    public bool IsModuleDisabled(string moduleId) => Contains(_disabledModules.Value, moduleId);

    public void SetModuleDisabled(string moduleId, bool disabled)
    {
        if (IsModuleDisabled(moduleId) == disabled)
        {
            return;
        }

        // A new list, because MelonLoader compares the old value with the new one.
        var ids = (_disabledModules.Value ?? new List<string>()).Where(id => !Same(id, moduleId)).ToList();
        if (disabled)
        {
            ids.Add(moduleId);
        }

        _disabledModules.Value = ids;
        _category.SaveToFile(printmsg: false);
    }

    private static bool Contains(List<string>? ids, string id) => ids is not null && ids.Any(other => Same(other, id));

    private static bool Same(string? a, string b) => string.Equals(a?.Trim(), b, StringComparison.OrdinalIgnoreCase);
}

internal sealed class MelonSettingsStore : IRhSettingsStore
{
    private readonly string _settingsRoot;
    private readonly Dictionary<string, MelonPreferences_Category> _categories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(MelonPreferences_Category Category, string EntryId), string> _entryKeys = new();

    private readonly SaveDebouncer _pending;

    public MelonSettingsStore(string userDataDir, IRhLogger? logger = null)
    {
        _pending = new SaveDebouncer(SaveNow, logger);
        _settingsRoot = Path.Combine(userDataDir, "OpenRH");
        Directory.CreateDirectory(_settingsRoot);
    }

    public T GetOrCreate<T>(string moduleId, string key, T defaultValue, string? description = null)
    {
        var category = GetCategory(moduleId);
        var entryId = GetEntryId(category, key);
        var entry = category.GetEntry<T>(entryId) ?? category.CreateEntry(entryId, defaultValue, key, description);
        return entry.Value;
    }

    public void Set<T>(string moduleId, string key, T value)
    {
        var category = GetCategory(moduleId);
        var entryId = GetEntryId(category, key);
        var entry = category.GetEntry<T>(entryId) ?? category.CreateEntry(entryId, value, key);
        entry.Value = value;
    }

    public void Save(string moduleId)
    {
        _pending.Forget(moduleId);
        SaveNow(moduleId);
    }

    public void SaveSoon(string moduleId) => _pending.Request(moduleId);

    internal void FlushDue() => _pending.FlushDue();

    internal void FlushAll() => _pending.FlushAll();

    private void SaveNow(string moduleId)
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
        var categoryId = GetCategoryId(moduleId);
        var cfgPath = Path.Combine(_settingsRoot, $"{safeId}.cfg");
        MoveOldSection(cfgPath, $"OpenRH_{safeId}", categoryId);

        var category = MelonPreferences.CreateCategory(categoryId, moduleId);
        category.SetFilePath(cfgPath, autoload: true, printmsg: false);
        _categories[moduleId] = category;
        return category;
    }

    /// <summary>
    /// TOML section name for a module. A dot in it would mean a nested table, which MelonLoader writes
    /// but never reads back. MelonLoader shares categories by name even across files, so the name also
    /// has to be unique: changed ids get another prefix, plus a hash when the change is ambiguous.
    /// </summary>
    internal static string GetCategoryId(string moduleId)
    {
        var bare = ToBareKey(moduleId, allowSpace: false);
        if (bare == moduleId)
        {
            return $"OpenRH_{moduleId}";
        }

        var onlyDotsChanged = bare == moduleId.Replace('.', '_') && !moduleId.Contains('_');
        return onlyDotsChanged ? $"OpenRH-{bare}" : $"OpenRH-{bare}_{ShortHash(moduleId)}";
    }

    // MelonLoader quotes setting keys with spaces correctly, but writes dotted ones as nested tables.
    private string GetEntryId(MelonPreferences_Category category, string key)
    {
        var entryId = ToBareKey(key, allowSpace: true);
        if (_entryKeys.TryGetValue((category, entryId), out var owner) && owner != key)
        {
            return $"{entryId}_{ShortHash(key)}";
        }

        _entryKeys[(category, entryId)] = key;
        return entryId;
    }

    private static string ToBareKey(string raw, bool allowSpace) =>
        new(raw.Select(c => (c < 128 && char.IsLetterOrDigit(c)) || c is '_' or '-' || (allowSpace && c == ' ') ? c : '_').ToArray());

    private static string ShortHash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..8].ToLowerInvariant();

    /// <summary>
    /// Earlier versions named the section after the raw module id. Moves whatever is there, including
    /// values typed in by hand that were never read, to the current section and drops the old one.
    /// </summary>
    internal static void MoveOldSection(string cfgPath, string oldId, string newId)
    {
        if (oldId == newId || !File.Exists(cfgPath))
        {
            return;
        }

        try
        {
            var document = TomlParser.ParseFile(cfgPath);
            var path = document.Entries.ContainsKey(oldId) ? new[] { oldId } : oldId.Split('.');
            var parents = new List<TomlTable>();
            TomlTable table = document;
            foreach (var part in path)
            {
                parents.Add(table);
                if (!table.Entries.TryGetValue(part, out var next) || next is not TomlTable nextTable)
                {
                    return;
                }

                table = nextTable;
            }

            if (table.Entries.Count > 0)
            {
                if (!document.Entries.TryGetValue(newId, out var existing) || existing is not TomlTable current)
                {
                    current = new TomlTable();
                    document.Entries[newId] = current;
                }

                current.ForceNoInline = true;
                foreach (var (key, value) in table.Entries)
                {
                    current.Entries.TryAdd(key, value);
                }
            }

            for (var i = path.Length - 1; i >= 0; i--)
            {
                parents[i].Entries.Remove(path[i]);
                if (parents[i].Entries.Count > 0)
                {
                    break;
                }
            }

            File.WriteAllText(cfgPath, document.SerializedValue);
        }
        catch (Exception)
        {
            // An unreadable file is left alone; MelonLoader reports it when it loads the category.
        }
    }

    private static string SanitizeFileName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = raw.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars);
    }
}
