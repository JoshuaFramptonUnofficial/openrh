using System.Globalization;
using OpenRH.API.Diagnostics;
using OpenRH.API.Patching;

namespace OpenRH.Overlay.Logic;

/// <summary>Says what the loader's states mean for the player.</summary>
internal static class PlainWords
{
    public static string Module(ModuleSummary module) => module.Status switch
    {
        "Active" => "Running",
        "Dormant" => "Not running: the game mod it belongs to is turned off",
        "Disabled" => "Switched off",
        "IncompatibleVersion" => "Not running: it needs a newer OpenRH",
        _ => "Failed to start"
    };

    public static string ModuleDetail(ModuleSummary module)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(module.Author))
        {
            parts.Add($"By {module.Author}");
        }

        parts.Add(Module(module));
        var text = string.Join(". ", parts) + ".";
        return module.Status is "Active" or "Dormant" || string.IsNullOrWhiteSpace(module.Note)
            ? text
            : $"{text} {module.Note}";
    }

    /// <summary>The same, with the time it takes and what the next start will do.</summary>
    public static string ModuleDetail(ModuleSummary module, ModuleTime? time, bool runsNextStart)
    {
        var text = ModuleDetail(module);
        if (module.Status == "Active" && time is { } t)
        {
            text += $" Takes {Milliseconds(t.AverageMs)} of a frame, {Milliseconds(t.WorstMs)} at worst.";
        }

        return (module.Status == "Disabled", runsNextStart) switch
        {
            (false, false) => $"{text} Off from the next start of the game.",
            (true, true) => $"{text} On again from the next start of the game.",
            _ => text
        };
    }

    private static string Milliseconds(double ms) => ms < 0.01
        ? "less than 0.01 ms"
        : ms.ToString(ms < 1 ? "0.00" : "0.0", CultureInfo.InvariantCulture) + " ms";

    /// <summary>A, B and C. A long list ends with how many more there are.</summary>
    public static string Names(IReadOnlyList<string> names) => names.Count switch
    {
        0 => string.Empty,
        1 => names[0],
        <= 5 => $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}",
        _ => $"{string.Join(", ", names.Take(4))} and {names.Count - 4} more"
    };

    public static bool IsProblem(PatchState state) => state is not (PatchState.Applied or PatchState.AppliedUncheckedBuild);

    public static string Patch(SafePatchResult patch) => patch.State switch
    {
        PatchState.DisabledByConfig => "Switched off in OpenRH.cfg.",
        PatchState.DisabledUncheckedBuild => "Off, because it was not tested with this game version and OpenRH.cfg only allows tested ones.",
        PatchState.DisabledMissingType or PatchState.DisabledMissingMethod or PatchState.DisabledAmbiguousMethod =>
            "Off, because a game update changed the part it works on. The mod needs an update.",
        _ => $"Off, because of an error: {patch.Reason ?? "no details"}"
    };

    public static string PatchTotals(IReadOnlyList<SafePatchResult> patches)
    {
        var working = 0;
        var untested = 0;
        foreach (var patch in patches)
        {
            working += IsProblem(patch.State) ? 0 : 1;
            untested += patch.State == PatchState.AppliedUncheckedBuild ? 1 : 0;
        }

        if (patches.Count == 0)
        {
            return "No mod changes the game's code.";
        }

        var text = working == patches.Count
            ? $"All {patches.Count} changes to the game are working."
            : $"{working} of {patches.Count} changes to the game are working.";
        return untested switch
        {
            0 => text,
            1 => $"{text} One of them was not tested with this game version.",
            _ => $"{text} {untested} of them were not tested with this game version."
        };
    }
}
