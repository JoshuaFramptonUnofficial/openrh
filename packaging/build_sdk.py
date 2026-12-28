#!/usr/bin/env python3
"""Build the SDK package for modders, and test it the way a modder would use it.

    python -I packaging/build_sdk.py [--game-dir DIR]

Packs sdk/, the guides, OpenRH.API with its descriptions, and the patch check. The finished ZIP is
unpacked into an empty folder and every project in it is built there. Projects that use the game's
classes need a game folder where OpenRH has run once; without one the check fails.
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
import tempfile
import zipfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from build_overlay import LOCK_PATH, REPO_ROOT, resolve_cache_dir, sha256_file  # noqa: E402

DEFAULT_GAME_DIR = r"C:\Program Files (x86)\Steam\steamapps\common\The War of the Worlds Red Horizon"
SKIPPED_DIRS = {"bin", "obj", "lib", "check"}
# The only programs in the package. Anything else would be a file of the game or of the loader.
OWN_DLLS = {"openrh/lib/OpenRH.API.dll", "openrh/check/OpenRH.API.dll", "openrh/check/OpenRH.Preflight.dll"}


def run(cmd: list[str], cwd: Path = REPO_ROOT) -> None:
    print("Running:", " ".join(str(c) for c in cmd))
    subprocess.run(cmd, cwd=cwd, check=True)


def collect(files: dict[str, Path]) -> None:
    sdk = REPO_ROOT / "sdk"
    for path in sorted(sdk.rglob("*")):
        rel = path.relative_to(sdk)
        if path.is_file() and not SKIPPED_DIRS & set(rel.parts) and path.suffix != ".zip" and not path.name.startswith("Directory.Build."):
            files[rel.as_posix()] = path

    for path in sorted((REPO_ROOT / "docs").glob("*.md")):
        files[f"docs/{path.name}"] = path

    api = REPO_ROOT / "src" / "OpenRH.API" / "bin" / "Release" / "net6.0"
    check = REPO_ROOT / "tools" / "OpenRH.Preflight" / "bin" / "Release" / "net6.0"
    files["openrh/LICENSE"] = REPO_ROOT / "LICENSE"
    for name in ("OpenRH.API.dll", "OpenRH.API.xml"):
        files[f"openrh/lib/{name}"] = api / name
    for name in ("OpenRH.Preflight.dll", "OpenRH.Preflight.runtimeconfig.json", "OpenRH.Preflight.deps.json", "OpenRH.API.dll"):
        files[f"openrh/check/{name}"] = check / name


def check_contents(files: dict[str, Path]) -> None:
    problems = [f"unexpected program: {rel}" for rel in files if Path(rel).suffix in {".dll", ".exe"} and rel not in OWN_DLLS]
    home = str(Path.home())
    for rel, path in files.items():
        data = path.read_bytes()
        for word in {home, home.replace("\\", "/"), str(REPO_ROOT), REPO_ROOT.as_posix()}:
            if word.encode() in data or word.encode("utf-16-le") in data:
                problems.append(f"{rel} contains a folder of this PC")
    if problems:
        raise RuntimeError("\n  ".join(["The SDK package is not clean:", *sorted(set(problems))]))


def build_like_a_modder(zip_path: Path, game_dir: Path) -> None:
    with tempfile.TemporaryDirectory(prefix="openrh-sdk-", ignore_cleanup_errors=True) as tmp:
        with zipfile.ZipFile(zip_path) as zf:
            zf.extractall(tmp)
        projects = sorted(Path(tmp).rglob("*.csproj"))
        env = {k: v for k, v in os.environ.items() if not k.upper().startswith("OPENRH_")}

        def build(project: Path) -> tuple[Path, subprocess.CompletedProcess]:
            cmd = ["dotnet", "build", "-t:Zip", f"-p:GameDir={game_dir}", "-p:UseInstalledOpenRh=false", "-warnaserror", "-nodeReuse:false"]
            return project, subprocess.run(cmd, cwd=project.parent, capture_output=True, text=True, encoding="utf-8", errors="replace", env=env)

        with ThreadPoolExecutor(3) as pool:
            for project, done in pool.map(build, projects):
                if done.returncode != 0 or not list(project.parent.glob("*.zip")):
                    raise RuntimeError(f"{project.stem} does not build from the package:\n{done.stdout[-3000:]}{done.stderr[-1000:]}")
                print(f"Built {project.stem} from the unpacked SDK")


def main() -> int:
    parser = argparse.ArgumentParser(description="Build and test the OpenRH SDK package.")
    parser.add_argument("--cache-dir")
    parser.add_argument("--game-dir", default=os.environ.get("OPENRH_GAME_DIR", DEFAULT_GAME_DIR))
    args = parser.parse_args()

    version = json.loads(LOCK_PATH.read_text(encoding="utf-8"))["openrhVersion"]
    run(["dotnet", "build", "tools/OpenRH.Preflight", "-c", "Release", "--nologo", "-v", "quiet"])

    # Guides that are out of step with the code are not packed. The samples in them are compiled first.
    run(["dotnet", "build", "tools/GuideSamples", f"-p:GameDir={args.game_dir}", "--nologo", "-v", "quiet"])
    run([sys.executable, "-X", "utf8", "-I", "packaging/docs.py", "--check"])

    files: dict[str, Path] = {}
    collect(files)
    check_contents(files)

    zip_path = resolve_cache_dir(args.cache_dir) / "dist" / f"OpenRH-SDK-{version}.zip"
    zip_path.parent.mkdir(parents=True, exist_ok=True)
    building = zip_path.with_suffix(".tmp")
    with zipfile.ZipFile(building, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for rel, path in sorted(files.items()):
            zf.write(path, rel)

    try:
        build_like_a_modder(building, Path(args.game_dir))
    except Exception:
        building.unlink(missing_ok=True)
        raise
    shutil.move(building, zip_path)
    print(f"Packed {zip_path} ({len(files)} files, {zip_path.stat().st_size:,} B, sha256={sha256_file(zip_path)})")
    return 0


if __name__ == "__main__":
    sys.exit(main())
