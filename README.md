# OpenRH

OpenRH is an open-source code loader and modding API for *The War of the Worlds: Red Horizon*, built to ship cleanly through Redline while keeping legacy community code mods working.

## Architecture

OpenRH separates the **public mod API** from the **underlying loader runtime** so mods remain clean and portable as the loader evolves:

- **`src/OpenRH.API/` (`UserLibs/OpenRH.API.dll`)** — Public contract referenced by code mods. Exposes safe patching, game-build and base-`.wotwmod` detection, game lifecycle events, component registration, runtime asset/audio loading, settings, fault-isolation guards, and structured diagnostics without coupling mods to loader internals.
- **`src/OpenRH.Core/` (`Plugins/OpenRH.Core.dll`)** — Runtime host that discovers OpenRH modules, verifies safe-patch targets before patching, handles per-patch kill-switches, brands the loader console as `OpenRH`, and writes `OpenRH/last-session.json` diagnostics.
- **`src/OpenRH.Game/` (`Mods/OpenRH/OpenRH.Game.dll`)** — Fills the API's toolbox (ask and change the world without the game's classes) and sends the events. The only part besides the overlay that knows the game's classes, so a game update can break one answer without breaking the loader.
- **`src/OpenRH.Overlay/` (`Mods/OpenRH/OpenRH.Overlay.dll`)** — The in-game overlay, itself an ordinary OpenRH module. The loader and all other mods work without it.
- **`packaging/`** — Deterministic Redline Overlay packager (`upstream.lock.json`, `build_overlay.py`) and the reversible `openrh-toggle.ps1` (`winhttp.dll` <-> `winhttp.dll.disabled`) switch for launching 100% vanilla without uninstalling.

## In-Game Overlay

At the first start, OpenRH asks in the main menu which key opens the overlay: one key, or a key together with Ctrl, Shift or Alt. Skipping the question with Esc keeps **Insert**. The same key or Esc closes the overlay, and its *OpenRH* page changes the key at any time. While it is open the game keeps running but does not react to the mouse or keyboard.

- **Mods**: which mods are running, a switch for each code mod, how much time each takes, which ones change the same thing, and what is switched off and why. After a crash, the main menu asks about code mods that are new or changed since the game last closed normally; when the game does not reach the menu twice in a row, those are left out of the next start.
- **Mod options**: the switches of the `.wotwmod` mods that are turned on. The game only allows changes in the main menu.
- **Loading screens**: show your own PNG or JPG pictures from `UserData/OpenRH/LoadingScreens/`, or those a mod ships.
- **Sounds**: pick a sound set that a mod ships, or put your own WAV, OGG or MP3 files in `UserData/OpenRH/Sounds/`, named like the game sounds they replace.
- **OpenRH**: overlay key (it warns about keys that the game, other mods, Steam or ReShade use), text size, the please wait window, versions and the logs folder.

The overlay also protects the game from one kind of `.wotwmod` that crashes it: a mod that points at effects in the game's own files by their number, after a game update has moved those numbers. Such a mod is marked as unusable, with the reason in the game's Mods menu, and is neither loaded nor switched on. Mods that fail in other ways can still close the game; the game then switches them off itself.

Mods can add their own pages; see the guide [Settings and overlay pages](docs/settings-and-pages.md).

## Please Wait Window

At the first start and after every game update, the loader reads the game's code for some minutes, before the game has a window at all. And with a big `.wotwmod`, the game does not respond for a minute or longer while it starts, and Windows may offer to close it. OpenRH shows a small window that says what is going on: at once when the game's code has to be read, otherwise after two seconds without a frame. It says so when a wait only happens once. It shows a percentage only while the game unpacks a new version of a mod and the size is known, never takes the keyboard, and closes at the game's first frame. The overlay's *OpenRH* page switches it off (`PleaseWaitWindow` in `UserData/OpenRH/openrh.overlay.cfg`).

To see it without the game (`pictures` puts nothing on the screen and saves a PNG of each state):

```bash
dotnet run --project tools/OpenRH.WaitWindow -c Release -- demo
dotnet run --project tools/OpenRH.WaitWindow -c Release -- pictures <folder>
```

## Making a mod

The guides are in [`docs/`](docs/README.md). `sdk/` is the starter project with four examples; `python -I packaging/build_sdk.py` packs it for modders, together with the API, its descriptions, the patch check and the guides.

Everything public in `OpenRH.API` is a promise to modders, so a build stops when

- a public type or member has no description (compiler error),
- a guide shows code that is not in the source, or a new part of the API is in no guide (`packaging/docs.py --check`),
- something was changed or removed without a line in [What's new](docs/whats-new.md), or without having been marked `[Obsolete]` for a version (the same check, against `docs/released-api.txt`),
- the starter project or an example does not build from the unpacked SDK (`packaging/build_sdk.py`).

After a change to the API, run `python -I packaging/docs.py`: it fills in the samples and the API reference.

### A public release

The SDK belongs to every public release and has the same version. `packaging/release.py` therefore does both in one go:

1. `--set-version X.Y.Z` writes the number everywhere and starts a section in *What's new*.
2. Without options it tests everything and builds the package and the SDK.
3. `--publish OWNER/REPO` puts both on one GitHub release, `openrh-vX.Y.Z`. It refuses when the SDK is missing, when the packages were not built from the committed code, and without `WOTW_PUBLISH=yes`. Then it writes `docs/released-api.txt`, which the next version is compared with; commit that file. If it was forgotten, the next build stops.

## Building

Requires the .NET 6 (or newer) SDK and Python 3.10+.

```bash
# 1. Fetch verified runtime dependencies (cached locally)
python packaging/build_overlay.py --fetch-only

# 2. Build and run unit tests
dotnet test OpenRH.sln -c Release

# 3. Assemble the Redline-ready Overlay ZIP
python packaging/build_overlay.py --build

# 4. For a release: tests, guides, SDK and package in one go
python -I packaging/release.py

# 5. Toggle OpenRH on/off for vanilla launches (game must be closed)
powershell -ExecutionPolicy Bypass -File packaging/openrh-toggle.ps1 status
powershell -ExecutionPolicy Bypass -File packaging/openrh-toggle.ps1 off
powershell -ExecutionPolicy Bypass -File packaging/openrh-toggle.ps1 on
```

The toolbox and the overlay are not part of `OpenRH.sln`, because they compile against the interop assemblies of an installed game. `--build` includes them when it finds those in `--game-dir`; to build one alone, run `dotnet build src/OpenRH.Overlay -c Release -p:GameDir="<GameDir>"`.

The toggle only renames OpenRH's own `winhttp.dll`. It warns when another MelonLoader proxy (such as `version.dll`) is present, because the game is then not vanilla even with OpenRH off, and refuses `on` in that case.

`OpenRH/openrh-manifest.json` lists `loaderRewrittenFiles`: shipped files the loader changes at run time. A launcher should not treat those changes as player edits.

## The first start needs the internet

MelonLoader downloads Unity's own libraries (4.3 MB) at the first start, because nobody may pass them on in a package. It does so again when OpenRH was removed and put back.

## Offline Patch Preflight

Checks every `[RhSafePatch]` in one or more DLLs against the game's generated interop assemblies, without starting the game. It verifies that the target type, method, overload and Prefix/Postfix/Finalizer parameters resolve; no game code is executed. OpenRH's own patches are in `OpenRH.Game.dll` and `OpenRH.Overlay.dll`.

```bash
dotnet run --project tools/OpenRH.Preflight -c Release -- "<GameDir>/MelonLoader/Il2CppAssemblies" "<GameDir>/Mods/OpenRH/MyMod.dll"
```

The exit code is 0 when everything resolves, 1 on any failure (including a DLL with no patches) and 2 on bad arguments. Other dependencies are taken from the `net6` folder next to the interop folder; add more with `--lib <dir>`. It does not check tested builds, config kill-switches or transpilers, and passing is not a substitute for an in-game test.

## After a Game Update

Once Steam has finished updating, run the check below. It only reads the game folder.

```bash
python packaging/check_game_update.py --game-dir "<GameDir>" [<module.dll>...]
```

It reports the installed Steam build and whether it is in `checkedGameBuilds`, whether the Unity and IL2CPP metadata versions still match the pins, whether the generated interop assemblies belong to the installed `GameAssembly.dll`, and the last session's module and patch results for this build. The session report records the SHA-256 of each DLL it used, so a failure only counts against the DLLs that are installed now. It then runs the preflight above on the installed `OpenRH.Core.dll` and the given modules (default: every DLL in `Mods/OpenRH`).

The last line is the verdict. Exit code 0 means every patch resolves and an in-game test is still needed, 1 means something needs fixing, 2 means the check could not be completed or a DLL has no `[RhSafePatch]` classes to check, and 3 means the game has to be started once first so the loader can regenerate its assemblies.

## Licence

OpenRH is licensed under **GPL-3.0-only** with an additional permission under GPL section 7 allowing mods that only reference the OpenRH API (and include no OpenRH source code) to use any licence. See [`LICENSE`](LICENSE) and [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) for full upstream credits.
