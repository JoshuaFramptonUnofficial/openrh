using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Events;
using OpenRH.API.Patching;
using OpenRH.API.Settings;

/// <summary>Changes one method of the game, and reacts to an event. Only you see the difference in multiplayer.</summary>
[OpenRhModule(ModInfo.Id, ModInfo.Name, ModInfo.Version, ModInfo.Author)]
public sealed class LightningBrightness : OpenRhModule
{
    internal static RhSetting<float>? Brightness;

    private IRhLogger _log = null!;
    private int _uberpods;

    public override void OnInitialize(IRhContext context)
    {
        _log = context.CreateLogger(ModInfo.Name);
        Brightness = new RhSetting<float>(context.Settings, ModInfo.Id, "Brightness", 0.5f, "How bright a flash of lightning is.");

        #region event
        context.Events.Subscribe<UberpodConvertedEvent>(_ =>
        {
            _uberpods++;
            _log.Info($"Uberpod number {_uberpods}.");
        });

        // A new level starts the count again.
        context.Events.Subscribe<SceneLoadedEvent>(_ => _uberpods = 0);
        #endregion

        #region patch-state
        const string patch = "example.lightning.flash";
        context.Overlay.AddPage(ModInfo.Id, "Lightning")
            .Slider("Brightness", Brightness, 0f, 2f, 0.05f, "0%",
                disabledReason: () => context.Patches.GetResult(patch) is { State: PatchState.Applied or PatchState.AppliedUncheckedBuild }
                    ? null
                    : "This does not work with your version of the game.")
            .Text(() => $"Uberpods in this level: {_uberpods}");
        #endregion
    }
}

#region patch
[RhSafePatch(
    "example.lightning.flash",                      // a name that never changes
    "LightningStrikeFlash", "SetIntensity",         // the game's class and method
    27720280)]                                      // the Steam builds it was tried on
internal static class FlashPatch
{
    // "value" is the name of the method's own parameter. With "ref" it can be changed.
    public static void Prefix(ref float value)
    {
        value *= LightningBrightness.Brightness?.Value ?? 1f;
    }
}
#endregion
