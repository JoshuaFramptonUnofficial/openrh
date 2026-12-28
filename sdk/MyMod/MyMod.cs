using OpenRH.API;

[OpenRhModule(ModInfo.Id, ModInfo.Name, ModInfo.Version, ModInfo.Author)]
public sealed class MyMod : OpenRhModule
{
    public override void OnInitialize(IRhContext context)
    {
        context.CreateLogger(ModInfo.Name).Info("Hello from my mod!");

        context.Overlay.AddPage(ModInfo.Id, ModInfo.Name)
            .Text("My mod is running.")
            .Button("Say hello", () => context.Overlay.Toast("Hello!"));
    }
}
