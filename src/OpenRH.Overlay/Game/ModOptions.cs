using System.Runtime.CompilerServices;
using Il2CppWotW.Mods;

namespace OpenRH.Overlay.Game;

internal sealed record GameModOption(string Label, string? Description, Func<bool> IsOn, Func<bool, string?> TrySet);

internal sealed record GameModOptions(string ModName, IReadOnlyList<GameModOption> Options);

/// <summary>
/// The switches that .wotwmod mods declare, read and saved through the game's own code, so the game's
/// Mods menu and this page always agree.
/// </summary>
internal static class ModOptions
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IReadOnlyList<GameModOptions> OfEnabledMods()
    {
        var result = new List<GameModOptions>();
        var entries = TripodModRegistry.Entries?.TryCast<Il2CppSystem.Collections.Generic.List<ModEntry>>() ?? TripodModRegistry.entries;
        for (var i = 0; entries is not null && i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry?.Manifest is null || !entry.IsValid || !TripodModRegistry.IsEnabled(entry.Manifest.id))
            {
                continue;
            }

            var declared = ModOptions1118.For(entry);
            if (declared is null || declared.Length == 0)
            {
                continue;
            }

            var options = new List<GameModOption>();
            foreach (var option in declared)
            {
                if (option is null)
                {
                    continue;
                }

                options.Add(new GameModOption(
                    string.IsNullOrWhiteSpace(option.label) ? option.key : option.label,
                    string.IsNullOrWhiteSpace(option.description) ? null : option.description,
                    () => ModOptions1118.IsOn(entry, option),
                    on => ModOptions1118.TrySet(entry, option.key, on, out var error) ? null : error ?? "The game refused the change."));
            }

            result.Add(new GameModOptions(entry.Label ?? entry.Manifest.id, options));
        }

        return result;
    }

    /// <summary>The game only accepts changes in the main menu, while not connected.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool CanChange() => TripodModRegistry.CanChange;
}
