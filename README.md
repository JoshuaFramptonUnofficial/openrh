# OpenRH

OpenRH is an open-source code loader and modding API for *The War of the Worlds: Red Horizon*, built to ship cleanly through Redline while staying compatible with existing MelonLoader mods.

## Architecture

OpenRH separates the **public mod API** from the **underlying loader runtime** so mods remain clean and portable as the loader evolves:

- **`src/OpenRH.API/` (`UserLibs/OpenRH.API.dll`)** — Public contract referenced by code mods. Exposes safe patching, game-build and base-`.wotwmod` detection, game lifecycle events, component registration, runtime asset loading, settings, and structured logging without coupling mods to loader internals.
- **`src/OpenRH.Core/` (`Plugins/OpenRH.Core.dll`)** — Runtime host (`MelonPlugin`) that discovers OpenRH modules, verifies safe-patch targets before applying Harmony patches, handles per-patch kill-switches, emits game lifecycle events, and writes `OpenRH/last-session.json` diagnostics.
- **`packaging/`** — Deterministic Redline Overlay packager pinning verified upstream MelonLoader, Cpp2IL, Unity runtime libraries, and Microsoft portable .NET 6 runtime assets (`upstream.lock.json`).

## Building

Requires the .NET 6 (or newer) SDK and Python 3.10+.

```bash
# 1. Fetch verified upstream runtime files (cached locally) and build reference libs
python packaging/build_overlay.py --fetch-only

# 2. Build and run unit tests
dotnet test OpenRH.sln -c Release

# 3. Assemble the Redline-ready Overlay ZIP
python packaging/build_overlay.py --build
```

## Licence

OpenRH is licensed under **GPL-3.0-only** with an additional permission under GPL section 7 allowing mods that only reference the OpenRH API (and include no OpenRH source code) to use any licence. See [`LICENSE`](LICENSE) and [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
