using System.Diagnostics;
using System.Runtime.CompilerServices;
using OpenRH.API.Diagnostics;
using OpenRH.API.Patching;
using OpenRH.Overlay.Logic;

namespace OpenRH.Overlay.Game;

/// <summary>
/// Keeps .wotwmod files off that would crash the game while loading. It gives them an error like the
/// game does for a damaged mod: the Mods menu then shows the reason, does not switch them on, and
/// leaves them out at the start.
/// </summary>
internal sealed class ModGuard
{
    private const string Reason = "Made for an older version of the game and would crash it. OpenRH keeps it off. Get a newer version of the mod.";

    private readonly string _gameDataDirectory;
    private readonly IRhLogger _logger;
    private readonly Dictionary<(string Path, long Size, DateTime Written), bool> _known = new();

    public ModGuard(string gameDataDirectory, IRhLogger logger) => (_gameDataDirectory, _logger) = (gameDataDirectory, logger);

    public static ModGuard? Active { get; set; }

    /// <summary>Names of the mods that were kept off since the last call.</summary>
    public List<string> News { get; } = new();

    public void Check(object found)
    {
        try
        {
            CheckAll(found);
        }
        catch (Exception ex)
        {
            _logger.Warn($"Mods could not be checked for this game version: {ex}");
        }
    }

    /// <summary>For the mods the game listed before OpenRH was there.</summary>
    public void CheckListed()
    {
        try
        {
            if (Listed() is { } found)
            {
                CheckAll(found);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"The list of mods could not be read: {ex}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object? Listed() => Il2CppWotW.Mods.TripodModRegistry.entries;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CheckAll(object found)
    {
        var entries = (Il2CppSystem.Collections.Generic.List<Il2CppWotW.Mods.ModEntry>)found;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry is null || !entry.IsValid || string.IsNullOrEmpty(entry.Directory) || string.IsNullOrEmpty(entry.Manifest.bundleFile))
            {
                continue;
            }

            if (WouldCrash(Path.GetFullPath(Path.Combine(entry.Directory, entry.Manifest.bundleFile))))
            {
                entry.Error = Reason;
                News.Add(entry.Label);
                _logger.Warn($"'{entry.Label}' ({entry.Manifest.id} {entry.Manifest.version}) is kept off: it would crash this version of the game.");
            }
        }
    }

    private bool WouldCrash(string bundle)
    {
        var file = new FileInfo(bundle);
        if (!file.Exists)
        {
            return false;
        }

        var key = (file.FullName, file.Length, file.LastWriteTimeUtc);
        if (_known.TryGetValue(key, out var known))
        {
            return known;
        }

        var watch = Stopwatch.StartNew();
        var wrong = 0;
        try
        {
            var result = ModBundle.CountWrongEffects(bundle, _gameDataDirectory);
            wrong = result ?? 0;
            _logger.Info($"Checked {file.Name}: {(result is null ? "format not known" : $"{wrong} wrong links into the game's files")} ({watch.ElapsedMilliseconds} ms).");
        }
        catch (Exception ex)
        {
            // Not being able to read it is no proof against the mod.
            _logger.Warn($"{file.Name} could not be checked: {ex.Message}");
        }

        return _known[key] = wrong > 0;
    }
}

/// <summary>The game lists the installed mods at the start and when its Mods menu is refreshed, before it loads any.</summary>
[RhSafePatch("openrh.overlay.mod-guard", "Il2CppWotW.Mods.ModCatalog", "Discover", 27696340, 27720280, 27748924,
    Description = "Keeps mods off that would crash this version of the game.")]
internal static class ModGuardPatch
{
    internal static void Postfix(object __result) => ModGuard.Active?.Check(__result);
}
