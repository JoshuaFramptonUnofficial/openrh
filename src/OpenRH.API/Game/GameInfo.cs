using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenRH.API.Game;

/// <summary>
/// Read-only view of the running game installation, Steam build, and active .wotwmod profile.
/// </summary>
public interface IRhGameInfo
{
    /// <summary>The folder of the game, with <c>War of the Worlds.exe</c>.</summary>
    string GameDirectory { get; }

    /// <summary>The game's data folder, <c>War of the Worlds_Data</c>.</summary>
    string DataDirectory { get; }

    /// <summary>The folder <c>UserData</c> in the game folder, where mods keep their settings.</summary>
    string UserDataDirectory { get; }

    /// <summary>The installed Steam build, or null when it could not be read.</summary>
    long? SteamBuildId { get; }

    /// <summary>The Unity version of the game.</summary>
    string? UnityVersion { get; }

    /// <summary>The ids of the <c>.wotwmod</c> mods that were switched on when the game started.</summary>
    IReadOnlyCollection<string> ActiveDataModIds { get; }

    /// <summary>True when this <c>.wotwmod</c> was switched on when the game started. Upper and lower case do not matter.</summary>
    bool IsDataModActive(string modId);

    /// <summary>True when at least one of these <c>.wotwmod</c> mods was switched on when the game started.</summary>
    bool IsAnyDataModActive(params string[] modIds);
}

/// <summary>
/// Parses Steam appmanifest ACF files to read the installed game build ID.
/// </summary>
public static partial class SteamManifestParser
{
    /// <summary>The game's number on Steam.</summary>
    public const int RedHorizonSteamAppId = 5266200;

    private static readonly Regex BuildIdRegex = new(
        "\"buildid\"\\s+\"(\\d+)\"",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Reads the build number from the text of Steam's file about the game, or null.</summary>
    public static long? TryParseBuildId(string acfContent)
    {
        if (string.IsNullOrWhiteSpace(acfContent))
        {
            return null;
        }

        var match = BuildIdRegex.Match(acfContent);
        if (!match.Success)
        {
            return null;
        }

        return long.TryParse(match.Groups[1].Value, out var buildId) ? buildId : null;
    }

    /// <summary>Finds Steam's file about the game from the game folder and reads the build number, or null.</summary>
    public static long? TryReadBuildIdFromGameDirectory(
        string gameDirectory,
        int appId = RedHorizonSteamAppId)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory))
        {
            return null;
        }

        try
        {
            // Typical layout: <steamapps>/common/<GameFolder>
            var commonDir = Directory.GetParent(gameDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var steamAppsDir = commonDir?.Parent;
            if (steamAppsDir is null)
            {
                return null;
            }

            var manifestPath = Path.Combine(steamAppsDir.FullName, $"appmanifest_{appId}.acf");
            if (!File.Exists(manifestPath))
            {
                return null;
            }

            return TryParseBuildId(File.ReadAllText(manifestPath));
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>
/// Parses the game's WotWMods/profile.json to determine which .wotwmod data mods are enabled.
/// </summary>
public static class WotWProfileParser
{
    /// <summary>Reads the switched-on mods from the text of the game's <c>profile.json</c>. Empty when it is unreadable.</summary>
    public static IReadOnlySet<string> ParseEnabledModIds(string jsonContent)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(jsonContent))
        {
            return ids;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonContent);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return ids;
            }

            // Actual Red Horizon formatVersion 1 fields:
            // enabledTripodModId, enabledCreatureModIds, enabledContentModIds, enabledLocalModIds.
            foreach (var singleKey in new[] { "enabledTripodModId", "selectedTripodModId", "activeModId" })
            {
                if (root.TryGetProperty(singleKey, out var singleVal))
                {
                    AddIfModId(ids, singleVal);
                }
            }

            foreach (var arrayKey in new[] { "enabledCreatureModIds", "enabledContentModIds", "enabledLocalModIds", "enabledModIds" })
            {
                if (root.TryGetProperty(arrayKey, out var arrayVal) && arrayVal.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arrayVal.EnumerateArray())
                    {
                        AddIfModId(ids, item);
                    }
                }
            }

            // Legacy/fallback slot-keyed object: { "slots": { "tripod": "..." } }
            if (root.TryGetProperty("slots", out var slots) && slots.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in slots.EnumerateObject())
                {
                    AddIfModId(ids, prop.Value);
                }
            }
        }
        catch
        {
            // Malformed or empty profile should never crash mod startup.
        }

        return ids;
    }

    /// <summary>Where the game keeps <c>profile.json</c>.</summary>
    public static string GetDefaultProfilePath()
    {
        var localLow = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData",
            "LocalLow",
            "FlipSwitch Games",
            "War of the Worlds",
            "WotWMods",
            "profile.json");
        return localLow;
    }

    /// <summary>Reads the switched-on mods from the game's <c>profile.json</c>, or from another file. Empty when there is none.</summary>
    public static IReadOnlySet<string> TryReadEnabledModIds(string? profilePath = null)
    {
        var path = string.IsNullOrWhiteSpace(profilePath) ? GetDefaultProfilePath() : profilePath;
        try
        {
            if (!File.Exists(path))
            {
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            return ParseEnabledModIds(File.ReadAllText(path));
        }
        catch
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void AddIfModId(HashSet<string> ids, JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var value = element.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(value))
            {
                ids.Add(value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("modId", out var modIdProp))
            {
                AddIfModId(ids, modIdProp);
            }
            else if (element.TryGetProperty("id", out var idProp))
            {
                AddIfModId(ids, idProp);
            }
        }
    }
}
