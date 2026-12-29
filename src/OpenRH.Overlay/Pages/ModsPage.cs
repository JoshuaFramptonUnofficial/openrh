using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Overlay;
using OpenRH.Overlay.Logic;

namespace OpenRH.Overlay.Pages;

internal static class ModsPage
{
    private const long RefreshMs = 500;

    public static void Add(IRhContext context)
    {
        IReadOnlyList<RhListRow> modules = Array.Empty<RhListRow>();
        IReadOnlyList<RhListRow> problems = Array.Empty<RhListRow>();
        IReadOnlyList<RhListRow> overlaps = Array.Empty<RhListRow>();
        IReadOnlyList<RhListRow> others = Array.Empty<RhListRow>();
        var totals = string.Empty;
        var refreshAt = 0L;

        // The times go on changing while the page is open.
        IReadOnlyList<RhListRow> Modules()
        {
            if (Environment.TickCount64 >= refreshAt)
            {
                refreshAt = Environment.TickCount64 + RefreshMs;
                modules = context.Loaded.Modules.Select(m => Row(context.Loaded, m, () => refreshAt = 0)).ToArray();
            }

            return modules;
        }

        context.Overlay.AddPage(OverlayModule.Id, "Mods", 10)
            .WhenShown(() =>
            {
                refreshAt = 0;
                var loaded = context.Loaded.Modules;
                string NameOf(string id) => loaded.FirstOrDefault(m => m.Id == id)?.Name ?? id;
                problems = context.Patches.Results
                    .Where(p => PlainWords.IsProblem(p.State))
                    .Select(p => new RhListRow($"{NameOf(p.ModuleId)}: {p.Id}") { Detail = PlainWords.Patch(p) })
                    .ToArray();
                overlaps = context.Loaded.Overlaps
                    .Select(o => new RhListRow(PlainWords.Names(o.ModuleIds.Select(NameOf).ToArray())) { Detail = $"Both change {o.Method}. That is allowed; only look here when something is odd." })
                    .ToArray();
                others = context.Loaded.LegacyMelonMods.Select(m => new RhListRow(m)).ToArray();
                totals = PlainWords.PatchTotals(context.Patches.Results);
            })
            .Section("OpenRH mods")
            .Text("Game slow or odd? Switch one off and start the game again. The times are of the last 5 seconds, and leave out a mod's changes to the game's own code.")
            .List(Modules, "No OpenRH mods are installed.")
            .Section("Changes to the game")
            .Text(() => totals)
            .List(() => problems, "Nothing is switched off.")
            .Section("Mods that change the same thing")
            .List(() => overlaps, "None.")
            .Section("Other code mods")
            .List(() => others, "None. Mods made for MelonLoader itself would be listed here.");
    }

    private static RhListRow Row(IRhLoadedMods mods, ModuleSummary module, Action changed)
    {
        var runs = mods.RunsNextStart(module.Id);
        var detail = PlainWords.ModuleDetail(module, mods.TimeOf(module.Id), runs);

        // Without the overlay nobody could switch it on again; OpenRH's own parts stay out of this.
        var actions = module.Id.StartsWith("openrh.", StringComparison.OrdinalIgnoreCase) && runs
            ? Array.Empty<RhRowAction>()
            : new[]
            {
                new RhRowAction(runs ? "Switch off" : "Switch on", () =>
                {
                    mods.SetRunsNextStart(module.Id, !runs);
                    changed();
                })
            };
        return new RhListRow($"{module.Name} {module.Version}".Trim(), actions) { Detail = detail };
    }
}
