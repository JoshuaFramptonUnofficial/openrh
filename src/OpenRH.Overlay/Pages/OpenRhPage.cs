using OpenRH.API;
using OpenRH.API.Settings;

namespace OpenRH.Overlay.Pages;

internal static class OpenRhPage
{
    public static void Add(IRhContext context, RhSetting<string> key, RhSetting<float> textSize, RhSetting<bool> pleaseWait)
    {
        var logs = Path.Combine(context.Game.GameDirectory, "MelonLoader");
        context.Overlay.AddPage(OverlayModule.Id, "OpenRH", 40)
            .KeyCombination("Open and close this overlay", key, "One key, or a key together with Ctrl, Shift or Alt. Esc also closes the overlay.")
            .Slider("Text size", textSize, 0.8f, 1.4f, 0.05f, "0%")
            .Toggle("Please wait window", pleaseWait, "A small window while OpenRH gets ready and mods are unpacked or loaded at the start of the game. Works from the next start.")
            .Section("Versions")
            .Text($"OpenRH {OpenRhVersion.CurrentString}, running on {context.Loaded.RuntimeHost}")
            .Text($"Game build {context.Game.SteamBuildId?.ToString() ?? "unknown"}, Unity {context.Game.UnityVersion ?? "unknown"}")
            .Section("When something goes wrong")
            .Button("Open logs folder", () => Folders.Open(logs), "Latest.log is the current session. Send it along when you report a problem.");
    }
}
