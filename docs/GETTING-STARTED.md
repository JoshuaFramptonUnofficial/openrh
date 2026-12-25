# Building an OpenRH Code Mod

An OpenRH code mod is a `.NET 6` DLL that references `UserLibs/OpenRH.API.dll` (and optionally the game's generated IL2CPP interop assemblies from `MelonLoader/Il2CppAssemblies/`).

## Minimal Module

```csharp
using OpenRH.API;
using OpenRH.API.Patching;

[assembly: RequiresOpenRh("0.1.0")]

[OpenRhModule(
    id: "example.my-mod",
    name: "My Example Mod",
    version: "1.0.0",
    author: "CreatorName",
    RequiredDataModIds = new[] { "legacy05.module3-active-26369083" })]
public sealed class MyMod : OpenRhModule
{
    public override void OnInitialize(IRhContext context)
    {
        var log = context.CreateLogger("MyMod");
        log.Info($"Running on Steam build {context.Game.SteamBuildId}");
    }
}

[RhSafePatch(
    id: "example.my-mod.horn-route",
    targetTypeName: "TripodAIController",
    targetMethodName: "UsesLegacy2005CloseHornRoute",
    27615308)]
internal static class HornRoutePatch
{
    public static void Postfix(ref bool __result)
    {
        // Patch logic here
    }
}
```

## Installing Locally

- Place pure `OpenRhModule` DLLs in `Mods/OpenRH/`.
- Place mod-local AssetBundles or audio files under `Mods/OpenRH/Assets/<moduleId>/`.
- Legacy code mods continue to live in `Mods/` and load normally alongside OpenRH.

## Vanilla Toggle

To run the game 100% vanilla (for testing or external inspection) without uninstalling OpenRH, close the game and run:

```powershell
powershell -ExecutionPolicy Bypass -File OpenRH/openrh-toggle.ps1 off
powershell -ExecutionPolicy Bypass -File OpenRH/openrh-toggle.ps1 on
powershell -ExecutionPolicy Bypass -File OpenRH/openrh-toggle.ps1 status
```

This reversibly renames `winhttp.dll` <-> `winhttp.dll.disabled` and deletes nothing. If another MelonLoader install is present (for example through `version.dll`), the script says so: the game is not vanilla until that is removed too.

## Kill-Switches and Diagnostics

- Any safe patch can be disabled without rebuilding by adding its ID to `DisabledPatches` in `UserData/OpenRH.cfg`.
- Every run writes `OpenRH/last-session.json` summarizing the Steam build, active `.wotwmod` IDs, loaded modules, and each patch's state.
- Launch with `--openrh.dump-types` (or set `DumpTypesOnStart = true` in `UserData/OpenRH.cfg`) to dump matching game type and method signatures to `OpenRH/dumps/`.
