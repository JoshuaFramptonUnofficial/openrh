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
