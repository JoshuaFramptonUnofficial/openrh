# When it goes wrong

## Where to look

1. **The overlay's page *Mods*** lists every OpenRH mod and why one is not running.
2. **The log** is `MelonLoader/Latest.log` in the game folder. Redline shows it on its OpenRH page. What you write with `IRhLogger` (`Info`, `Warn`, `Error`) is there under your mod's name.
3. **`OpenRH/last-session.json`** has the Steam build, all mods and the state of every patch. `context.Loaded` (`IRhLoadedMods`) gives your code the same list of mods.

## What you may see

| What | Why |
| --- | --- |
| The mod is not on the page *Mods* | The DLL is not in `Mods/OpenRH/`, or no class in it has `OpenRhModule` above it |
| `Dormant` | The `.wotwmod` it belongs to is switched off |
| `IncompatibleVersion` | It was built with a newer OpenRH. Update OpenRH, or see below |
| `Error` | `OnInitialize` failed. The log has the details |
| `DisabledMissingType`, `DisabledMissingMethod` | The game has no such class or method (any more). See [After a game update](after-a-game-update.md) |
| `DisabledAmbiguousMethod` | Several methods have that name. Add `ParameterTypeNames` |
| `Patch signature mismatch` | A parameter of your patch does not exist in the game's method, or has another type |
| `Applied`, but nothing happens | The game does not call that method. See [Finding the right method](changing-the-game.md) |
| The game closes without a message | Usually an object of the game was used after the game removed it. Compare it with null first |

## An older OpenRH

A mod asks for at least the version of OpenRH it was built with, normally the one you have installed; `RequiresOpenRhAttribute` holds the number and OpenRH compares it with `OpenRhVersion`. If you use nothing new, you can state an older one in the `.csproj`, and then please try it there:

```xml
<MinimumOpenRh>0.3.0</MinimumOpenRh>
```

## Switching off a single patch

Add its id to the list `DisabledPatches` in `UserData/OpenRH.cfg`, and start the game again. This helps to find out which patch does something, and players can do it too.

```text
DisabledPatches = ["yourname.my-mod.some-patch"]
```

## The game without any mods

Close the game first. This only renames one file and can be undone with `on`:

```powershell
powershell -ExecutionPolicy Bypass -File OpenRH/openrh-toggle.ps1 off
```

## A list of the game's methods

Start the game with `--openrh.dump-types`. Classes that match the words in `UserData/OpenRH.cfg` are written to `OpenRH/dumps/` with their methods.
