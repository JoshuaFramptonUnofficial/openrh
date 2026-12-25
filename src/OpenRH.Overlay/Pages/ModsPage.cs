using OpenRH.API;
using OpenRH.API.Overlay;
using OpenRH.Overlay.Logic;

namespace OpenRH.Overlay.Pages;

internal static class ModsPage
{
    public static void Add(IRhContext context)
    {
        IReadOnlyList<RhListRow> modules = Array.Empty<RhListRow>();
        IReadOnlyList<RhListRow> problems = Array.Empty<RhListRow>();
        IReadOnlyList<RhListRow> others = Array.Empty<RhListRow>();
        var totals = string.Empty;

        context.Overlay.AddPage(OverlayModule.Id, "Mods", 10)
            .WhenShown(() =>
            {
                var loaded = context.Loaded.Modules;
                modules = loaded
                    .Select(m => new RhListRow($"{m.Name} {m.Version}".Trim()) { Detail = PlainWords.ModuleDetail(m) })
                    .ToArray();
                problems = context.Patches.Results
                    .Where(p => PlainWords.IsProblem(p.State))
                    .Select(p => new RhListRow($"{loaded.FirstOrDefault(m => m.Id == p.ModuleId)?.Name ?? p.ModuleId}: {p.Id}")
                    {
                        Detail = PlainWords.Patch(p)
                    })
                    .ToArray();
                others = context.Loaded.LegacyMelonMods.Select(m => new RhListRow(m)).ToArray();
                totals = PlainWords.PatchTotals(context.Patches.Results);
            })
            .Section("OpenRH mods")
            .List(() => modules, "No OpenRH mods are installed.")
            .Section("Changes to the game")
            .Text(() => totals)
            .List(() => problems, "Nothing is switched off.")
            .Section("Other code mods")
            .List(() => others, "None. Mods made for MelonLoader itself would be listed here.");
    }
}
