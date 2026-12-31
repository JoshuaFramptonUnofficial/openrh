# Third-Party Notices

OpenRH: Copyright (C) 2026 the OpenRH contributors, GPL-3.0-only.

OpenRH packages and builds on top of the following open-source and vendor runtime components. The licence texts of the bundled components are in `licenses/` (`OpenRH/licenses/` in the Overlay); the table at the end lists where each one comes from. Known gaps are listed there too.

## MelonLoader
- **Upstream:** https://github.com/LavaGang/MelonLoader (pinned release `v0.7.5`)
- **Licence:** Apache License 2.0 (one-way compatible with GPL-3.0-only)
- **Usage:** Native proxy bootstrap (`winhttp.dll`), managed loader host, `MelonPreferences`, `Il2CppAssemblyGenerator`, and compatibility with existing MelonLoader mods. Upstream `LICENSE.md` and `NOTICE.txt` are included in `MelonLoader/Documentation/`.

## Il2CppInterop
- **Upstream:** https://github.com/BepInEx/Il2CppInterop (bundled with MelonLoader `v0.7.5`, `1.6.0-ci.1191`)
- **Licence:** GNU Lesser General Public License v3.0 (LGPL-3.0), which adds to the GPL-3.0 text in `LICENSE`. The libraries are unmodified and can be replaced in `MelonLoader/net6/`. Source: commit `0d422e3339dc68af78ed8c34361f551bf91717b7`.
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
- **Not part of OpenRH's package since 0.4.1.** At the first start MelonLoader downloads them to the player's PC from https://github.com/LavaGang/MelonLoader.UnityDependencies (tag `6000.7.0`, 4.3 MB).
- **Licence:** None of these files is open source. They are part of Unity Software and subject to the [Unity Terms of Service](https://unity3d.com/legal/terms-of-service) and [Unity Software Additional Terms](https://unity3d.com/legal/terms-of-service/software).
- **Usage:** Unstripped Unity 6000.7.0 managed reference assemblies required by `Il2CppAssemblyGenerator`.

## .NET 6 Runtime
- **Upstream:** Microsoft Corporation (`dotnet-runtime-6.0.36-win-x64.zip`, `https://builds.dotnet.microsoft.com/`)
- **Licence:** Microsoft .NET Library licence terms for the Windows binaries (`MelonLoader/Dependencies/dotnet/LICENSE.txt`), with Microsoft's third-party notices in `ThirdPartyNotices.txt` beside it. The source code is MIT.
- **Terms for you:** Microsoft allows passing these files on as part of a program (section 3 of its terms). They are unchanged, are not covered by OpenRH's GPL licence, and by using OpenRH you accept Microsoft's terms for them. Microsoft has nothing to do with OpenRH.
- **Usage:** Self-contained portable .NET 6 runtime for Windows players so MelonLoader never downloads runtime installers at game launch.

## Other bundled components
- **In MelonLoader's folders:** AsmResolver, AssetRipper.Primitives (with uTinyRipper code), AssetsTools.NET, bHapticsLib, Iced, IndexRange, Mono.Cecil, MonoMod, Newtonsoft.Json, Tomlet, TerraFX.Interop.Windows, ValueTupleBridge, WebSocketDotNet, and Microsoft's `Microsoft.*` and `System.*` libraries (`dotnet-runtime.txt`, `Microsoft.Diagnostics.*.txt`).
- **Built into MelonLoader's own files:** Dobby, plthook, Pastel, SharpZipLib, TinyJSON, Semver, mgGif, and compatibility code from IPA and MuseDashModLoader.
- **Built into `Cpp2IL.exe`:** the .NET 10 runtime (`dotnet-runtime*.txt`), AsmResolver, AssetRipper.CIL, AssetRipper.Primitives, Capstone, Capstone.NET, CommandLineParser, Disarm, Iced and Pastel.

## Licence text sources
Texts are copied unchanged apart from line endings.

| File in `licenses/` | Source |
| --- | --- |
| `Il2CppInterop.txt` | <https://raw.githubusercontent.com/BepInEx/Il2CppInterop/0d422e3339dc68af78ed8c34361f551bf91717b7/LICENSE> |
| `HarmonyX.txt` | <https://raw.githubusercontent.com/BepInEx/HarmonyX/v2.10.2/LICENSE> |
| `Harmony.txt` | <https://raw.githubusercontent.com/BepInEx/HarmonyX/v2.10.2/LICENSE.Harmony> |
| `Cpp2IL.txt` | <https://raw.githubusercontent.com/SamboyCoding/Cpp2IL/aa09dc95ed7f4857b4e59b25835480bb63081cf6/LICENSE> |
| `AsmResolver.txt` | <https://raw.githubusercontent.com/Washi1337/AsmResolver/5aa0629348c523458780846b54a51f23ab8afced/LICENSE.md> |
| `AssetRipper.Primitives.txt` | <https://raw.githubusercontent.com/AssetRipper/AssetRipper.Primitives/d759b3db98bf2a1cb8c2181faf5d405610aac585/License.md> |
| `AssetRipper.Primitives-uTinyRipper.txt` | <https://raw.githubusercontent.com/AssetRipper/AssetRipper.Primitives/d759b3db98bf2a1cb8c2181faf5d405610aac585/Licenses/uTinyRipper.md> |
| `AssetsTools.NET.txt` | <https://raw.githubusercontent.com/nesrak1/AssetsTools.NET/18d0b6f518c3755a85bf3db85e00a157da107a7c/LICENSE> |
| `bHapticsLib.txt` | <https://raw.githubusercontent.com/HerpDerpinstine/bHapticsLib/1.0.6/LICENSE.md> |
| `Iced.txt` | <https://raw.githubusercontent.com/icedland/iced/601c40570d6c986c8e1a6a2e483dd2fdf5ade552/LICENSE.txt> |
| `IndexRange.txt` | <https://raw.githubusercontent.com/bgrainger/IndexRange/1d6d96cd4289bbae7683e4e1495b99aa4982f2d7/LICENSE> |
| `Mono.Cecil.txt` | <https://raw.githubusercontent.com/jbevain/cecil/0.11.6/LICENSE.txt> |
| `MonoMod.txt` | <https://raw.githubusercontent.com/MonoMod/MonoMod/v22.07.31.01/LICENSE> |
| `Newtonsoft.Json.txt` | <https://raw.githubusercontent.com/JamesNK/Newtonsoft.Json/4e13299d4b0ec96bd4df9954ef646bd2d1b5bf2a/LICENSE.md> |
| `Tomlet.txt` | <https://raw.githubusercontent.com/SamboyCoding/Tomlet/7c5f4c7c65fd728850d424cd9da54aefd74fe5e2/LICENSE> |
| `WebSocketDotNet.txt` | <https://raw.githubusercontent.com/SamboyCoding/WebSocketDotNet/e1c3c33f40bfed34fd57b5a048540bcb1e8db26f/LICENSE> |
| `TerraFX.Interop.Windows.txt` | <https://raw.githubusercontent.com/terrafx/terrafx.interop.windows/fadce5a41fa5e6f0282e80e96f033d0a2c130991/LICENSE.md> |
| `TerraFX.Interop.Windows-notices.txt` | <https://raw.githubusercontent.com/terrafx/terrafx.interop.windows/fadce5a41fa5e6f0282e80e96f033d0a2c130991/THIRD-PARTY-NOTICES.md> |
| `Microsoft.Diagnostics.NETCore.Client.txt` | <https://raw.githubusercontent.com/dotnet/diagnostics/d7b455b46332b31fd9ba3a3f3e020387984c511a/LICENSE.TXT> |
| `Microsoft.Diagnostics.Runtime.txt` | <https://raw.githubusercontent.com/microsoft/clrmd/c9edb15ebd4c58a1f2db3e17693124b70235faa1/LICENSE> |
| `dotnet-runtime.txt` | <https://raw.githubusercontent.com/dotnet/runtime/v10.0.16/LICENSE.TXT> |
| `dotnet-runtime-notices.txt` | <https://raw.githubusercontent.com/dotnet/runtime/v10.0.16/THIRD-PARTY-NOTICES.TXT> |
| `ValueTupleBridge.txt` | <https://raw.githubusercontent.com/OrangeCube/MinimumAsyncBridge/3c4226e4ff6552dc8f2b064df0bb32e0a51312b7/LICENSE> |
| `Dobby.txt` | <https://raw.githubusercontent.com/LavaGang/MelonLoader/6accb4e133bb6d06169b39148ac1e9c89f109ef6/MelonLoader.Bootstrap/Deps/Dobby.LICENSE.md> |
| `plthook.txt` | <https://raw.githubusercontent.com/LavaGang/MelonLoader/6accb4e133bb6d06169b39148ac1e9c89f109ef6/MelonLoader.Bootstrap/Deps/plthook.LICENSE.md> |
| `mgGif.txt` | <https://raw.githubusercontent.com/LavaGang/MelonLoader/6accb4e133bb6d06169b39148ac1e9c89f109ef6/Dependencies/MelonStartScreen/mgGif/LICENSE.txt> |
| `SharpZipLib.txt` | <https://raw.githubusercontent.com/LavaGang/MelonLoader/6accb4e133bb6d06169b39148ac1e9c89f109ef6/MelonLoader/BackwardsCompatibility/ICSharpCode/SharpZipLib/LICENSE.txt> |
| `TinyJSON.txt` | <https://raw.githubusercontent.com/LavaGang/MelonLoader/6accb4e133bb6d06169b39148ac1e9c89f109ef6/MelonLoader/BackwardsCompatibility/TinyJSON/LICENSE.md> |
| `Semver.txt` | <https://raw.githubusercontent.com/LavaGang/MelonLoader/6accb4e133bb6d06169b39148ac1e9c89f109ef6/MelonLoader/Semver/License.txt> |
| `Pastel.txt` | <https://raw.githubusercontent.com/silkfire/Pastel/v8.0.0/LICENSE> |
| `CommandLineParser.txt` | <https://raw.githubusercontent.com/commandlineparser/commandline/v2.9.1/License.md> |
| `Disarm.txt` | <https://raw.githubusercontent.com/SamboyCoding/Disarm/9f2061e964875002deab31259b8c892ddf1f25ce/LICENSE> |
| `AssetRipper.CIL.txt` | <https://raw.githubusercontent.com/AssetRipper/AssetRipper.CIL/1.3.2/LICENSE> |
| `Capstone.NET.txt` | <https://raw.githubusercontent.com/AssetRipper/Capstone.NET/a5a284a72106ef9918ba314a3500367748c2c09c/LICENSE> |
| `Capstone.txt` | <https://raw.githubusercontent.com/capstone-engine/capstone/5.0/LICENSE.TXT> |
| `Capstone-LLVM.txt` | <https://raw.githubusercontent.com/capstone-engine/capstone/5.0/LICENSE_LLVM.TXT> |
| `IPA.txt` | <https://raw.githubusercontent.com/Eusth/IPA/96281951423963363834c99a19182f07360c0dcf/LICENSE> |
| `MuseDashModLoader.txt` | <https://raw.githubusercontent.com/mo10/MuseDashModLoader/b6fe6258c57faccb48f4c3a3e181f2242e1b8ae8/LICENSE> |
| `Mono.txt` | <https://raw.githubusercontent.com/Unity-Technologies/mono/4b21e5d607ddff5f77c71f2896d6f6ce61f6ea5f/LICENSE> |

Known gaps:
- AssetsTools.NET, ValueTupleBridge, Disarm, Capstone, Capstone.NET, IPA, MuseDashModLoader, Mono: the exact source revision of the bundled binary is not recorded, so the text comes from the upstream default branch at the commit shown.
- `MelonLoader/Dependencies/MonoBleedingEdgePatches/` and `NetStandardPatches/`: MelonLoader does not record where these class libraries were built. `Mono.txt` is Unity's Mono licence overview.
- MelonLoader credits Steam library parsing code to `SteamFinder.cs` by Umbranoxio and Dalet, whose repository states no licence.

## Acknowledgements
- **Ztmy** — Credit for the per-subsystem runtime fault-isolation / circuit-breaker design pattern (`RhFaultGuard`), prefab marker-transform gating ideas, and the independent discovery of the game's `clean_walk` Root speaker volume attenuation from *Ztmy Loader 0.9.0*.

