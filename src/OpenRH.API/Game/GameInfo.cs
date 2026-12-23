using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenRH.API.Game;

/// <summary>
/// Read-only view of the running game installation, Steam build, and active .wotwmod profile.
/// </summary>
public interface IRhGameInfo
{
    string GameDirectory { get; }
    string DataDirectory { get; }
    string UserDataDirectory { get; }
    long? SteamBuildId { get; }
    string? UnityVersion { get; }
    IReadOnlyCollection<string> ActiveDataModIds { get; }

    bool IsDataModActive(string modId);
    bool IsAnyDataModActive(params string[] modIds);
}

/// <summary>
/// Parses Steam appmanifest ACF files to read the installed game build ID.
/// </summary>
public static partial class SteamManifestParser
{
    public const int RedHorizonSteamAppId = 5266200;

    private static readonly Regex BuildIdRegex = new(
        "\"buildid\"\\s+\"(\\d+)\"",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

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
