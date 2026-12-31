#!/usr/bin/env python3
"""Build, verify, and optionally stage the Redline-ready OpenRH Overlay ZIP.

Reads pinned upstream URLs and SHA-256 hashes from packaging/upstream.lock.json,
builds OpenRH.API, OpenRH.Core, the toolbox and the in-game overlay, verifies every asset, and packs a clean
game-folder-relative Overlay ZIP for Redline.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import urllib.request
import zipfile
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
LOCK_PATH = REPO_ROOT / "packaging" / "upstream.lock.json"

# Shipped files the loader rewrites at run time: a changed copy is not a player's edit.
# Config.cfg must ship: without its version entries the generator downloads Cpp2IL and the Unity
# dependencies again. At run time it gains GameAssemblyHash and OldFiles; overwriting it costs one
# interop regeneration on the next launch.
LOADER_REWRITTEN_FILES = ["MelonLoader/Dependencies/Il2CppAssemblyGenerator/Config.cfg"]

# Keep in step with $OtherProxyNames in openrh-toggle.ps1, which says where the list comes from.
OTHER_PROXY_NAMES = [
    "version.dll", "winmm.dll", "msacm32.dll", "dinput.dll", "dinput8.dll", "dsound.dll", "ddraw.dll",
    "d3d8.dll", "d3d9.dll", "d3d10.dll", "d3d11.dll", "d3d12.dll", "psapi.dll",
]


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest().lower()


def resolve_cache_dir(cli_cache: str | None) -> Path:
    if cli_cache:
        return Path(cli_cache).resolve()
    env_cache = os.environ.get("OPENRH_CACHE_DIR")
    if env_cache:
        return Path(env_cache).resolve()
    return (REPO_ROOT / ".cache").resolve()


def download_file(url: str, dest: Path) -> None:
    dest.parent.mkdir(parents=True, exist_ok=True)
    tmp = dest.with_suffix(dest.suffix + ".tmp")
    print(f"Downloading {url} -> {dest.name}")
    req = urllib.request.Request(url, headers={"User-Agent": "OpenRH-Packager/0.1"})
    with urllib.request.urlopen(req) as resp, tmp.open("wb") as out:
        shutil.copyfileobj(resp, out)
    tmp.replace(dest)


def ensure_verified_file(dest: Path, expected_sha256: str, url: str) -> Path:
    if dest.is_file():
        actual = sha256_file(dest)
        if actual == expected_sha256:
            return dest
        print(f"Hash mismatch on cached {dest.name} (re-downloading): {actual}")
        dest.unlink()

    download_file(url, dest)
    actual = sha256_file(dest)
    if actual != expected_sha256:
        dest.unlink(missing_ok=True)
        raise RuntimeError(
            f"SHA-256 verification failed for {dest.name}: expected {expected_sha256}, got {actual}"
        )
    return dest


def ensure_cpp2il_exe(downloads_dir: Path, spec: dict) -> Path:
    exe_dir = downloads_dir / "cpp2il-artifact"
    exe_path = exe_dir / spec["exeName"]
    expected = spec["exeSha256"].lower()

    if exe_path.is_file() and sha256_file(exe_path) == expected:
        return exe_path

    exe_dir.mkdir(parents=True, exist_ok=True)
    gh_exe = shutil.which("gh")
    if gh_exe:
        print(f"Fetching Cpp2IL artifact {spec['artifactName']} (run {spec['githubRunId']}) via gh...")
        proc = subprocess.run(
            [
                gh_exe,
                "run",
                "download",
                str(spec["githubRunId"]),
                "-R",
                spec["githubRepo"],
                "-n",
                spec["artifactName"],
                "-D",
                str(exe_dir),
            ],
            check=False,
        )
        if proc.returncode == 0 and exe_path.is_file() and sha256_file(exe_path) == expected:
            return exe_path

    zip_dest = downloads_dir / f"{spec['artifactName']}.zip"
    download_file(spec["fallbackUrl"], zip_dest)
    with zipfile.ZipFile(zip_dest, "r") as zf:
        zf.extractall(exe_dir)

    if not exe_path.is_file():
        raise RuntimeError(f"Expected {spec['exeName']} after extracting Cpp2IL artifact.")
    actual = sha256_file(exe_path)
    if actual != expected:
        raise RuntimeError(
            f"SHA-256 verification failed for {exe_path.name}: expected {expected}, got {actual}"
        )
    return exe_path


def extract_pinned(zip_path: Path, dest_dir: Path, sha256: str) -> None:
    """Extract unless dest_dir already came from this exact archive, so a new pin is never ignored."""
    stamp = dest_dir.with_name(dest_dir.name + ".sha256")
    if dest_dir.is_dir() and stamp.is_file() and stamp.read_text(encoding="utf-8").strip() == sha256:
        return
    stamp.unlink(missing_ok=True)
    if dest_dir.exists():
        shutil.rmtree(dest_dir)
    dest_dir.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(zip_path, "r") as zf:
        zf.extractall(dest_dir)
    stamp.write_text(sha256 + "\n", encoding="utf-8", newline="\n")


def fetch_and_extract_upstream(lock: dict, cache_dir: Path) -> dict[str, Path]:
    downloads = cache_dir / "downloads"
    upstream = cache_dir / "upstream"
    assets = lock["assets"]

    ml_zip = ensure_verified_file(
        downloads / assets["melonloader"]["filename"],
        assets["melonloader"]["sha256"],
        assets["melonloader"]["url"],
    )
    dn_zip = ensure_verified_file(
        downloads / assets["dotnetPortable"]["filename"],
        assets["dotnetPortable"]["sha256"],
        assets["dotnetPortable"]["url"],
    )
    cpp2il_exe = ensure_cpp2il_exe(downloads, assets["cpp2il"])
    scrs_dll = ensure_verified_file(
        downloads / assets["cpp2ilStrippedCodeRegPlugin"]["filename"],
        assets["cpp2ilStrippedCodeRegPlugin"]["sha256"],
        assets["cpp2ilStrippedCodeRegPlugin"]["url"],
    )

    ml_dir = upstream / "melonloader"
    dn_dir = upstream / "dotnet"
    c2_dir = upstream / "cpp2il"

    extract_pinned(ml_zip, ml_dir, assets["melonloader"]["sha256"])
    extract_pinned(dn_zip, dn_dir, assets["dotnetPortable"]["sha256"])
    c2_dir.mkdir(parents=True, exist_ok=True)
    c2_target = c2_dir / "Cpp2IL.exe"
    if not c2_target.is_file() or sha256_file(c2_target) != assets["cpp2il"]["exeSha256"]:
        shutil.copy2(cpp2il_exe, c2_target)

    return {
        "melonloader": ml_dir,
        "dotnet": dn_dir,
        "cpp2il_exe": c2_target,
        "cpp2il_scrs_dll": scrs_dll,
    }


def build_dotnet_projects(cache_dir: Path, configuration: str = "Release") -> tuple[Path, Path]:
    cmd = [
        "dotnet",
        "build",
        str(REPO_ROOT / "OpenRH.sln"),
        "-c",
        configuration,
        f"-p:OpenRHCacheDir={cache_dir}",
    ]
    print("Running:", " ".join(cmd))
    subprocess.run(cmd, cwd=REPO_ROOT, check=True)

    api_dll = REPO_ROOT / "src" / "OpenRH.API" / "bin" / configuration / "net6.0" / "OpenRH.API.dll"
    core_dll = REPO_ROOT / "src" / "OpenRH.Core" / "bin" / configuration / "net6.0" / "OpenRH.Core.dll"
    for path in (api_dll, core_dll):
        if not path.is_file():
            raise RuntimeError(f"Expected built assembly missing: {path}")
    return api_dll, core_dll


# OpenRH's own modules, which compile against the interop assemblies of an installed game.
GAME_MODULES = ["OpenRH.Game", "OpenRH.Overlay"]


def build_game_modules(cache_dir: Path, game_dir: Path, configuration: str = "Release") -> list[Path]:
    """Build the toolbox and the in-game overlay. An empty list when there are no interop assemblies."""
    interop_dir = game_dir / "MelonLoader" / "Il2CppAssemblies"
    if not (interop_dir / "Assembly-CSharp.dll").is_file():
        print(
            f"WARNING: no interop assemblies in {interop_dir}. The package will NOT contain the toolbox and the in-game overlay. "
            "Pass --game-dir with a game folder where OpenRH has run once."
        )
        return []

    dlls = []
    for name in GAME_MODULES:
        project_dir = REPO_ROOT / "src" / name
        cmd = [
            "dotnet",
            "build",
            str(project_dir / f"{name}.csproj"),
            "-c",
            configuration,
            f"-p:OpenRHCacheDir={cache_dir}",
            f"-p:GameDir={game_dir}",
        ]
        print("Running:", " ".join(cmd))
        subprocess.run(cmd, cwd=REPO_ROOT, check=True)

        dll = project_dir / "bin" / configuration / "net6.0" / f"{name}.dll"
        if not dll.is_file():
            raise RuntimeError(f"Expected built assembly missing: {dll}")
        dlls.append(dll)
    return dlls


def assemble_overlay_tree(
    lock: dict,
    upstream_paths: dict[str, Path],
    api_dll: Path,
    core_dll: Path,
    module_dlls: list[Path],
    stage_dir: Path,
) -> Path:
    if stage_dir.exists():
        shutil.rmtree(stage_dir)
    stage_dir.mkdir(parents=True, exist_ok=True)

    # 1. MelonLoader v0.7.5 base (winhttp.dll + MelonLoader/)
    shutil.copytree(upstream_paths["melonloader"], stage_dir, dirs_exist_ok=True)

    # 2. Portable Microsoft .NET 6.0.36 runtime -> MelonLoader/Dependencies/dotnet/
    dotnet_dest = stage_dir / "MelonLoader" / "Dependencies" / "dotnet"
    shutil.copytree(upstream_paths["dotnet"], dotnet_dest, dirs_exist_ok=True)

    # 3. The Cpp2IL build that reads this game (Unity 6000.7, metadata v112)
    gen_dir = stage_dir / "MelonLoader" / "Dependencies" / "Il2CppAssemblyGenerator"
    cpp2il_dest = gen_dir / "Cpp2IL" / "Cpp2IL.exe"
    cpp2il_dest.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(upstream_paths["cpp2il_exe"], cpp2il_dest)

    scrs_dest = gen_dir / "Cpp2IL" / "Plugins" / "Cpp2IL.Plugin.StrippedCodeRegSupport.dll"
    scrs_dest.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(upstream_paths["cpp2il_scrs_dll"], scrs_dest)

    # Unity's own libraries have no licence to pass on, so they never go into the package. "0.0.0.0" is
    # MelonLoader's word for "not here": it then downloads them itself at the first start.
    gen_cfg = (
        "[Il2CppAssemblyGenerator]\n"
        'UnityVersion = "0.0.0.0"\n'
        f'DumperVersion = "{lock["assets"]["cpp2il"]["version"]}"\n'
        f'DumperSCRSVersion = "{lock["assets"]["cpp2ilStrippedCodeRegPlugin"]["version"]}"\n'
    )
    (gen_dir / "Config.cfg").write_text(gen_cfg, encoding="utf-8", newline="\n")

    # 4. OpenRH managed libraries (API in UserLibs/, Core plugin in Plugins/)
    userlibs_dir = stage_dir / "UserLibs"
    plugins_dir = stage_dir / "Plugins"
    openrh_dir = stage_dir / "OpenRH"
    mods_openrh_dir = stage_dir / "Mods" / "OpenRH"
    for d in (userlibs_dir, plugins_dir, openrh_dir, mods_openrh_dir):
        d.mkdir(parents=True, exist_ok=True)

    shutil.copy2(api_dll, userlibs_dir / "OpenRH.API.dll")
    # The descriptions a modder's editor shows.
    shutil.copy2(api_dll.with_suffix(".xml"), userlibs_dir / "OpenRH.API.xml")
    shutil.copy2(core_dll, plugins_dir / "OpenRH.Core.dll")
    for dll in module_dlls:
        shutil.copy2(dll, mods_openrh_dir / dll.name)

    # Copy documentation, toggle helper, and machine-readable OpenRH overlay metadata
    shutil.copy2(REPO_ROOT / "LICENSE", openrh_dir / "LICENSE")
    shutil.copy2(REPO_ROOT / "THIRD-PARTY-NOTICES.md", openrh_dir / "THIRD-PARTY-NOTICES.md")
    shutil.copytree(REPO_ROOT / "licenses", openrh_dir / "licenses")
    shutil.copy2(REPO_ROOT / "packaging" / "openrh-toggle.ps1", openrh_dir / "openrh-toggle.ps1")
    manifest = {
        "schemaVersion": 1,
        "id": "openrh",
        "version": lock["openrhVersion"],
        "checkedGameBuilds": lock["checkedGameBuilds"],
        "unityVersion": lock["unityVersion"],
        "il2cppMetadataVersion": lock["il2cppMetadataVersion"],
        "proxyDll": "winhttp.dll",
        "disabledProxyDll": "winhttp.dll.disabled",
        "runtimeVersion": lock["assets"]["melonloader"]["version"],
        "cpp2ilCommit": lock["assets"]["cpp2il"]["commit"],
        "dotnetPortableVersion": lock["assets"]["dotnetPortable"]["version"],
        "loaderRewrittenFiles": LOADER_REWRITTEN_FILES,
    }
    (openrh_dir / "openrh-manifest.json").write_text(
        json.dumps(manifest, indent=2) + "\n", encoding="utf-8", newline="\n"
    )

    return stage_dir


def refuse_unity_files(stage_dir: Path) -> None:
    """Unity's libraries must not be passed on, whoever puts them there."""
    found = [p.relative_to(stage_dir).as_posix() for p in stage_dir.rglob("*")
             if p.name == "UnityDependencies" or (p.name.startswith(("UnityEngine.", "Unity."))
                                                  # MelonLoader's own helpers, Apache-2.0 like the rest of it.
                                                  and not p.name.startswith("UnityEngine.Il2Cpp"))]
    if found:
        raise RuntimeError(f"Unity's own files must not be in the package: {found[:5]}")


def pack_overlay_zip(stage_dir: Path, zip_path: Path) -> tuple[int, str]:
    refuse_unity_files(stage_dir)
    zip_path.parent.mkdir(parents=True, exist_ok=True)
    file_count = 0
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for path in sorted(stage_dir.rglob("*")):
            if path.is_file():
                rel = path.relative_to(stage_dir).as_posix()
                zf.write(path, arcname=rel)
                file_count += 1
    return file_count, sha256_file(zip_path)


def is_game_running() -> bool:
    if os.name != "nt":
        return False
    proc = subprocess.run(
        ["tasklist", "/FI", "IMAGENAME eq War of the Worlds.exe"],
        capture_output=True,
        text=True,
        check=False,
    )
    return "War of the Worlds.exe" in proc.stdout


def is_melonloader_proxy(path: Path) -> bool:
    data = path.read_bytes()
    return b"MelonLoader" in data or "MelonLoader".encode("utf-16-le") in data


def report_other_loaders(game_dir: Path) -> list[str]:
    """Print other proxy DLLs in the game folder and return those that load MelonLoader."""
    present = [name for name in OTHER_PROXY_NAMES if (game_dir / name).is_file()]
    loaders = [name for name in present if is_melonloader_proxy(game_dir / name)]
    if loaders:
        print(
            f"WARNING: {', '.join(loaders)} also loads MelonLoader and was not installed by OpenRH. "
            "The game will NOT launch vanilla while it is there, and OpenRH may still load through it."
        )
    unknown = [name for name in present if name not in loaders]
    if unknown:
        print(f"WARNING: {', '.join(unknown)} is not MelonLoader, but may belong to another mod tool.")
    return loaders


def stage_into_game_dir(stage_dir: Path, game_dir: Path) -> None:
    if not (game_dir / "War of the Worlds.exe").is_file():
        raise RuntimeError(f"Not a valid Red Horizon game folder: {game_dir}")
    if is_game_running():
        raise RuntimeError("War of the Worlds.exe is currently running! Close the game before staging.")
    if report_other_loaders(game_dir):
        raise RuntimeError("Staging would mix two MelonLoader installs. Remove the other loader first; nothing was copied.")

    active = game_dir / "winhttp.dll"
    disabled = game_dir / "winhttp.dll.disabled"
    for proxy in (active, disabled):
        if proxy.is_file() and not is_melonloader_proxy(proxy):
            raise RuntimeError(f"{proxy.name} belongs to another tool. Refusing to overwrite it.")
    # Update a toggled-off install in place: adding winhttp.dll would enable it and block the toggle.
    keep_disabled = disabled.is_file() and not active.is_file()

    copied = 0
    for src in sorted(stage_dir.rglob("*")):
        rel = src.relative_to(stage_dir)
        dst = disabled if keep_disabled and rel == Path("winhttp.dll") else game_dir / rel
        if src.is_dir():
            dst.mkdir(parents=True, exist_ok=True)
        else:
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src, dst)
            copied += 1

    print(f"Staged {copied} OpenRH files into {game_dir}" + (" (still toggled off)" if keep_disabled else ""))


def toggle_proxy(game_dir: Path, action: str) -> int:
    if not (game_dir / "War of the Worlds.exe").is_file():
        raise RuntimeError(f"Not a valid Red Horizon game folder: {game_dir}")

    active = game_dir / "winhttp.dll"
    disabled = game_dir / "winhttp.dll.disabled"
    has_active = active.is_file()
    has_disabled = disabled.is_file()
    running = is_game_running()

    foreign = None
    if has_active and not is_melonloader_proxy(active):
        foreign = active.name
    elif has_disabled and not has_active and not is_melonloader_proxy(disabled):
        foreign = disabled.name

    if has_active and has_disabled:
        state = "CONFLICT"
    elif foreign:
        state = "NOT_INSTALLED"
    elif has_active:
        state = "ENABLED"
    elif has_disabled:
        state = "DISABLED"
    else:
        state = "NOT_INSTALLED"

    if action == "status":
        print(f"OpenRH status: {state}")
        print(f"Game folder:   {game_dir}")
        print(f"Game running:  {'YES' if running else 'no'}")
        if foreign:
            print(f"Proxy file:    {foreign} is not OpenRH's and will not be touched")
        report_other_loaders(game_dir)
        return 1 if state == "CONFLICT" else 0

    if running:
        raise RuntimeError("War of the Worlds.exe is currently running! Close the game before toggling OpenRH.")
    if state == "CONFLICT":
        raise RuntimeError("Both winhttp.dll and winhttp.dll.disabled exist! Resolve manually before toggling.")
    if foreign:
        raise RuntimeError(f"{foreign} in {game_dir} is not OpenRH's loader. Refusing to touch it.")
    if state == "NOT_INSTALLED":
        raise RuntimeError(f"OpenRH is not installed in {game_dir}.")

    if action == "off":
        if state == "DISABLED":
            print("OpenRH is already DISABLED.")
        else:
            active.rename(disabled)
            print("OpenRH DISABLED: renamed winhttp.dll -> winhttp.dll.disabled.")
        report_other_loaders(game_dir)
        return 0

    if action == "on":
        if state == "ENABLED":
            print("OpenRH is already ENABLED.")
            report_other_loaders(game_dir)
            return 0
        if report_other_loaders(game_dir):
            raise RuntimeError("Enabling OpenRH would load MelonLoader twice. Remove the other loader first.")
        disabled.rename(active)
        print("OpenRH ENABLED: renamed winhttp.dll.disabled -> winhttp.dll.")
        return 0

    raise ValueError(f"Unsupported toggle action: {action}")


def main() -> int:
    parser = argparse.ArgumentParser(description="Build, package, and toggle OpenRH Overlay for Redline.")
    parser.add_argument("--cache-dir", help="Upstream cache directory (or set OPENRH_CACHE_DIR).")
    parser.add_argument("--fetch-only", action="store_true", help="Only fetch/verify upstream assets.")
    parser.add_argument("--build", action="store_true", help="Build OpenRH and pack Redline Overlay ZIP.")
    parser.add_argument("--stage", help="Copy built overlay into the specified game folder (game must be closed).")
    parser.add_argument("--toggle", choices=["on", "off", "status"], help="Toggle OpenRH proxy (winhttp.dll <-> winhttp.dll.disabled).")
    parser.add_argument(
        "--game-dir",
        default=r"C:\Program Files (x86)\Steam\steamapps\common\The War of the Worlds Red Horizon",
        help="Game folder used with --toggle, and by --build for the interop assemblies the overlay needs.",
    )
    parser.add_argument("--configuration", default="Release", choices=["Debug", "Release"])
    args = parser.parse_args()

    if args.toggle:
        return toggle_proxy(Path(args.game_dir), args.toggle)

    lock = json.loads(LOCK_PATH.read_text(encoding="utf-8"))
    cache_dir = resolve_cache_dir(args.cache_dir)
    upstream_paths = fetch_and_extract_upstream(lock, cache_dir)
    print(f"Verified all pinned upstream assets in {cache_dir}")

    if args.fetch_only and not args.build and not args.stage:
        return 0

    api_dll, core_dll = build_dotnet_projects(cache_dir, args.configuration)
    module_dlls = build_game_modules(cache_dir, Path(args.game_dir), args.configuration)
    stage_dir = cache_dir / "stage" / f"openrh-{lock['openrhVersion']}"
    assemble_overlay_tree(lock, upstream_paths, api_dll, core_dll, module_dlls, stage_dir)

    out_dir = cache_dir / "dist"
    zip_path = out_dir / f"OpenRH-v{lock['openrhVersion']}-win-x64.zip"
    file_count, zip_sha = pack_overlay_zip(stage_dir, zip_path)
    zip_size = zip_path.stat().st_size
    (out_dir / "SHA256SUMS.txt").write_text(
        f"{zip_sha}  {zip_path.name}\n", encoding="utf-8", newline="\n"
    )
    print(f"Packed {zip_path} ({file_count} files, {zip_size:,} B, sha256={zip_sha})")

    if args.stage:
        stage_into_game_dir(stage_dir, Path(args.stage))

    return 0


if __name__ == "__main__":
    sys.exit(main())
