# OpenRH SDK

Everything you need to make a code mod for *The War of the Worlds: Red Horizon*. None of the game's own files are in here; your mod is built against the game you have installed.

| Folder | What it is |
| --- | --- |
| `MyMod/` | A small mod that works. Copy it and make it yours. |
| `examples/SettingsPage/` | A page in the overlay with saved settings and a key |
| `examples/LightningBrightness/` | Changes one method of the game, and reacts to an event |
| `examples/WorldWatch/` | Shows live what OpenRH knows and what happens in the world, and spawns things. Uses none of the game's classes |
| `examples/SoundPack/` | Sounds and a loading picture, without any code |
| `openrh/` | What the projects share. For a newer SDK, replace this folder. |
| `docs/` | The guides, the same as on the website. Begin with `docs/first-mod.md`. |

You need Windows, the game with OpenRH installed (started once), and the [.NET SDK](https://dotnet.microsoft.com/download), version 8 or newer. Then, in the folder `MyMod`:

```powershell
dotnet build                # builds the mod and checks its patches against your game
dotnet build -t:Install     # also puts it into the game folder; close the game first
dotnet build -t:Zip         # also makes the ZIP for players and for Redline
```

Your own mods may have any licence: see `LICENSE.txt`.
