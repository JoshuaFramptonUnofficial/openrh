# Third-Party Notices

OpenRH packages and builds on top of the following open-source and vendor runtime components. Upstream licences, notices, and attribution are preserved intact in distributed Overlay archives.

## MelonLoader
- **Upstream:** https://github.com/LavaGang/MelonLoader (pinned release `v0.7.5`)
- **Licence:** Apache License 2.0 (one-way compatible with GPL-3.0-only)
- **Usage:** Native proxy bootstrap (`winhttp.dll`), managed loader host, `MelonPreferences`, `Il2CppAssemblyGenerator`, and compatibility with existing MelonLoader mods. Upstream `LICENSE.md` and `NOTICE.txt` are included in `MelonLoader/Documentation/`.

## Il2CppInterop
- **Upstream:** https://github.com/BepInEx/Il2CppInterop (bundled with MelonLoader `v0.7.5`, `1.6.0-ci.1191`)
- **Licence:** GNU Lesser General Public License v3.0 (LGPL-3.0)
- **Usage:** IL2CPP interop assembly generation and runtime type injection (`ClassInjector`).

## HarmonyX
- **Upstream:** https://github.com/BepInEx/HarmonyX (bundled with MelonLoader `v0.7.5`)
- **Licence:** MIT License
- **Usage:** Runtime method patching used behind OpenRH's safe-patch layer.

## Cpp2IL
- **Upstream:** https://github.com/SamboyCoding/Cpp2IL (pinned `development` build `aa09dc95` with Unity 6000.7 / IL2CPP metadata v112 support)
- **Licence:** MIT License
- **Usage:** Generates IL2CPP dummy assemblies during first boot after a game update.

## Unity Runtime Libraries
- **Upstream:** https://github.com/LavaGang/MelonLoader.UnityDependencies (pinned tag `6000.7.0`)
- **Usage:** Unstripped Unity 6000.7.0 managed reference assemblies required by `Il2CppAssemblyGenerator`.

## .NET 6 Runtime
- **Upstream:** Microsoft Corporation (`dotnet-runtime-6.0.36-win-x64.zip`, `https://builds.dotnet.microsoft.com/`)
- **Licence:** MIT License (with Microsoft third-party notices bundled in `MelonLoader/Dependencies/dotnet/ThirdPartyNotices.txt`)
- **Usage:** Self-contained portable .NET 6 runtime for Windows players so MelonLoader never downloads runtime installers at game launch.

## Acknowledgements
- **Ztmy** — Credit for the per-subsystem runtime fault-isolation / circuit-breaker design pattern (`RhFaultGuard`), prefab marker-transform gating ideas, and the independent discovery of the game's `clean_walk` Root speaker volume attenuation from *Ztmy Loader 0.9.0*.

