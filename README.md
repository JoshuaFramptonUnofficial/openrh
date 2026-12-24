# OpenRH

OpenRH is an open-source code loader and modding API for *The War of the Worlds: Red Horizon*, built to ship cleanly through Redline while keeping legacy community code mods working.

## Architecture

OpenRH separates the **public mod API** from the **underlying loader runtime** so mods remain clean and portable as the loader evolves:

- **`src/OpenRH.API/` (`UserLibs/OpenRH.API.dll`)** — Public contract referenced by code mods. Exposes safe patching, game-build and base-`.wotwmod` detection, game lifecycle events, component registration, runtime asset/audio loading, settings, fault-isolation guards, and structured diagnostics without coupling mods to loader internals.
- **`src/OpenRH.Core/` (`Plugins/OpenRH.Core.dll`)** — Runtime host that discovers OpenRH modules, verifies safe-patch targets before patching, handles per-patch kill-switches, emits game lifecycle events, brands the loader console as `OpenRH`, and writes `OpenRH/last-session.json` diagnostics.
- **`packaging/`** — Deterministic Redline Overlay packager (`upstream.lock.json`, `build_overlay.py`) and the reversible `openrh-toggle.ps1` (`winhttp.dll` <-> `winhttp.dll.disabled`) switch for launching 100% vanilla without uninstalling.

## Building

Requires the .NET 6 (or newer) SDK and Python 3.10+.

```bash
# 1. Fetch verified runtime dependencies (cached locally)
python packaging/build_overlay.py --fetch-only

# 2. Build and run unit tests
dotnet test OpenRH.sln -c Release

# 3. Assemble the Redline-ready Overlay ZIP
python packaging/build_overlay.py --build

# 4. Toggle OpenRH on/off for vanilla launches (game must be closed)
powershell -File packaging/openrh-toggle.ps1 status
powershell -File packaging/openrh-toggle.ps1 off
powershell -File packaging/openrh-toggle.ps1 on
```

## Licence

OpenRH is licensed under **GPL-3.0-only** with an additional permission under GPL section 7 allowing mods that only reference the OpenRH API (and include no OpenRH source code) to use any licence. See [`LICENSE`](LICENSE) and [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) for full upstream credits.
