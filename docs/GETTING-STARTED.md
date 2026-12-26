# Building an OpenRH Code Mod

An OpenRH code mod is a `.NET 6` DLL that references `UserLibs/OpenRH.API.dll` (and optionally the game's generated IL2CPP interop assemblies from `MelonLoader/Il2CppAssemblies/`).

## Minimal Module

```csharp
using OpenRH.API;
using OpenRH.API.Patching;

[assembly: RequiresOpenRh("0.2.0")]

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
    27615308, 27655002)]
internal static class HornRoutePatch
{
    public static void Postfix(ref bool __result)
    {
        // Patch logic here
    }
}
```

## Settings and Overlay Pages

A setting is saved in `UserData/OpenRH/<moduleId>.cfg`. A page shows it in the in-game overlay (key: Insert, unless the player chose another); you describe the controls and OpenRH draws them.

```csharp
public sealed class MyMod : OpenRhModule
{
    private RhSetting<float> _volume = null!;

    public override void OnInitialize(IRhContext context)
    {
        _volume = new RhSetting<float>(context.Settings, "example.my-mod", "HornVolume", 1f, "How loud the horn is.");
        _volume.Changed += value => Horn.SetVolume(value);

        context.Overlay.AddPage("example.my-mod", "Sounds")
            .Slider("Horn volume", _volume, 0f, 2f, 0.05f, "0%")
            .Button("Play the horn", Horn.Play, "Plays it once, at the volume above.",
                disabledReason: () => Horn.IsReady ? null : "Start a game first.");
    }
}
```

- The `RhSetting` versions of `Toggle`, `Slider` and `KeyBind` get a Reset button when the value is not the default.
- `KeyBind` gives you one key. `KeyCombination` also lets the player add Ctrl, Shift and Alt; the value may then be `Ctrl+Insert`, which `RhKeyCombo.TryParse` takes apart. The game may still react to the key itself.
- Getters, texts and `disabledReason` run every frame while the page is visible, so keep them cheap. Clicks and changes run on the main thread, outside of drawing.
- `Choice` picks from a list, `List` shows rows with buttons, `Picture` shows a texture. `WhenShown` runs each time the page is opened; use it to look things up again.
- `context.Overlay.Toast("...")` shows a short message, also while the overlay is closed. Without the overlay module all of these calls still work and show nothing.
- Ignore your own hotkeys while `context.Overlay.IsOpen` is true.

Override `OnUpdate`, `OnFixedUpdate`, `OnLateUpdate`, `OnGui`, `OnSceneLoaded` or `OnSceneUnloaded` for Unity's callbacks. One that throws five times in a row is switched off for the session; the rest of your mod goes on.

To offer loading pictures, ship PNG or JPG files in `Mods/OpenRH/Assets/<moduleId>/LoadingScreens/`. Players then find them on the overlay's *Loading screens* page.

## Shipping Sounds

Put a sound set in `Mods/OpenRH/Assets/<moduleId>/Sounds/<Set name>/`. Players choose it on the overlay's *Sounds* page, next to "Game default". A mod can ship several sets, and it needs no code for this. WAV and OGG are best: MP3 only works where Windows can decode it, and it adds a short silence at the start, which is heard in loops.

- A file named exactly like a game clip replaces that clip (`Click.wav` replaces `Click`). The names are in `Documentation/Reference/GameSounds.txt` of the game's Mod SDK, and the *Sounds* page can save a list of what is loaded.
- For other file names add the `sounds.json` of the game's sound packs. OpenRH also reads an optional `gainDb` in an entry; it never makes a sound so loud that it distorts.

```json
{ "replace": [ { "clip": "Hover", "with": "my_hover", "gainDb": -3 } ] }
```

- Replacing works by name, **everywhere in the game**. If your mod has a clip with a name the game uses too, rename yours, or a set changes both.
- The game ties some timing and loudness to clip names; its `SoundPacks.md` explains which. As in a sound pack, a clip mapped in `sounds.json` does not get the name of the game's clip, so none of that applies to it.
- Changes apply within seconds, also during a game. Order: the game's own sound packs win, then the player's files in `UserData/OpenRH/Sounds/`, then sound sets.
- Sounds are kept decoded in memory, about 23 MB for a minute of 48 kHz stereo. What was used once stays there until the game closes, because spawned objects may still refer to it; switching back and forth needs no more. A file can be 10 minutes and 200 MB, all sounds of a session together 1 GB. A file mapped to several clips counts once for each.
- Some names belong to several game clips. When such a replacement is switched off, objects that spawned while it was on keep it until they are gone.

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
