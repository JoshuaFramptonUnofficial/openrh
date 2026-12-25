using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Overlay;
using OpenRH.Overlay.Game;

namespace OpenRH.Overlay.Pages;

internal static class ModOptionsPage
{
    private const string OnlyInMenu = "Can be changed in the main menu, while not connected to a game.";
    private const long LockCheckMs = 500;

    public static void Add(IRhContext context, IRhLogger logger)
    {
        var page = context.Overlay.AddPage(OverlayModule.Id, "Mod options", 20);
        page.WhenShown(() => Build(page, context, logger));
    }

    private static void Build(RhOverlayPage page, IRhContext context, IRhLogger logger)
    {
        page.Clear();
        IReadOnlyList<GameModOptions> mods;
        try
        {
            mods = ModOptions.OfEnabledMods();
        }
        catch (Exception ex)
        {
            logger.Warn($"Mod options do not work with this game version: {ex}");
            page.Text("Mod options do not work with this game version.");
            return;
        }

        page.Text("Options of the game mods that are turned on. They are the same as in the game's own Mods menu, and a change applies to the next game you start.");
        if (mods.Count == 0)
        {
            page.Text("None of your turned on mods has options.");
            return;
        }

        var locked = LockReason();
        foreach (var mod in mods)
        {
            page.Section(mod.ModName);
            foreach (var option in mod.Options)
            {
                page.Toggle(
                    option.Label,
                    option.IsOn,
                    on =>
                    {
                        var error = option.TrySet(on);
                        if (error is not null)
                        {
                            logger.Warn($"Mod option '{option.Label}' of {mod.ModName}: {error}");
                            context.Overlay.Toast(error);
                        }
                    },
                    option.Description,
                    locked);
            }
        }
    }

    // One check for all toggles, twice a second: the game compares scene names for each.
    private static Func<string?> LockReason()
    {
        var checkedAt = long.MinValue;
        string? reason = null;
        return () =>
        {
            var now = Environment.TickCount64;
            if (checkedAt == long.MinValue || now - checkedAt > LockCheckMs)
            {
                (checkedAt, reason) = (now, ModOptions.CanChange() ? null : OnlyInMenu);
            }

            return reason;
        };
    }
}
