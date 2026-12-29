#!/usr/bin/env python3
"""Report what a Steam update changed for OpenRH, without starting the game.

Reads the game folder only and never writes to it. Exit codes:
  0  every patch resolves (an in-game test is still needed)
  1  something needs fixing: a patch failed, or Unity or the IL2CPP metadata changed
  2  the check could not be completed
  3  start the game once with OpenRH enabled, then run this again
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import subprocess
import sys
from collections import Counter
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
LOCK_PATH = REPO_ROOT / "packaging" / "upstream.lock.json"
PREFLIGHT = REPO_ROOT / "tools" / "OpenRH.Preflight"
STEAM_APP_ID = 5266200
GAME_EXE = "War of the Worlds.exe"
APPLIED_STATES = {"Applied", "AppliedUncheckedBuild"}


def line(label: str, text: object) -> None:
    print(f"{label + ':':<15}{text}")


def read_manifest(game_dir: Path) -> dict[str, str]:
    path = game_dir.parent.parent / f"appmanifest_{STEAM_APP_ID}.acf"
    if not path.is_file():
        return {}
    text = path.read_text(encoding="utf-8", errors="replace")
    fields = {}
    for key in ("buildid", "TargetBuildID", "StateFlags"):
        match = re.search(rf'"{key}"\s+"(\d+)"', text, re.IGNORECASE)
        if match:
            fields[key] = match[1]
    return fields


def read_unity_version(data_dir: Path) -> str | None:
    try:
        with (data_dir / "globalgamemanagers").open("rb") as fh:
            match = re.search(rb"\d+\.\d+\.\d+[a-z]\d+", fh.read(256))
    except OSError:
        return None
    return match[0].decode("ascii") if match else None


def read_metadata_version(data_dir: Path) -> int | None:
    try:
        with (data_dir / "il2cpp_data" / "Metadata" / "global-metadata.dat").open("rb") as fh:
            header = fh.read(8)
    except OSError:
        return None
    return int.from_bytes(header[4:], "little") if header[:4] == b"\xaf\x1b\xb1\xfa" else None


def interop_problem(game_dir: Path) -> str | None:
    """Return why the generated assemblies are out of date, or None. Uses the loader's own hash test."""
    game_assembly = game_dir / "GameAssembly.dll"
    interop = game_dir / "MelonLoader" / "Il2CppAssemblies" / "Assembly-CSharp.dll"
    if not interop.is_file():
        return "not generated yet"

    config = game_dir / "MelonLoader" / "Dependencies" / "Il2CppAssemblyGenerator" / "Config.cfg"
    text = config.read_text(encoding="utf-8", errors="replace") if config.is_file() else ""
    recorded = re.search(r'GameAssemblyHash\s*=\s*"([0-9A-Fa-f]{128})"', text)
    if recorded:
        digest = hashlib.sha512()
        with game_assembly.open("rb") as fh:
            for chunk in iter(lambda: fh.read(1024 * 1024), b""):
                digest.update(chunk)
        if digest.hexdigest().lower() != recorded[1].lower():
            return "generated from a different GameAssembly.dll"
    elif interop.stat().st_mtime < game_assembly.stat().st_mtime:
        return "older than GameAssembly.dll"
    return None


def sha256_file(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def report_last_session(game_dir: Path, build: int | None, core: Path, modules: list[Path]) -> bool:
    """Print the last session's results. True if they show a failure of a DLL that is still installed."""
    path = game_dir / "OpenRH" / "last-session.json"
    try:
        report = json.loads(path.read_text(encoding="utf-8"))
        session_build = report.get("steamBuildId")
        patches = [(p["id"], p.get("moduleId"), p["state"], p.get("reason")) for p in report["patches"]]
        loaded = [(m["id"], m["status"], m.get("note"), m.get("dllSha256")) for m in report["openRhModules"]]
        core_hash = report.get("coreDllSha256")
    except FileNotFoundError:
        line("Last session", "no last-session.json")
        return False
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as ex:
        line("Last session", f"last-session.json is unreadable ({type(ex).__name__}: {ex})")
        return False

    if build is None or session_build != build:
        line("Last session", f"was on build {session_build}, so it says nothing about this one")
        return False

    states = Counter(state for _, _, state, _ in patches)
    line("Last session", ", ".join(f"{n} {s}" for s, n in sorted(states.items())) or "no patches recorded")
    if not patches or (modules and not loaded):
        missing = "patches" if not patches else "modules"
        print(f"  WARNING: it recorded no {missing}, so startup probably crashed. See MelonLoader/Latest.log.")

    installed = {sha256_file(dll) for dll in (core, *modules)}
    hashes = {module_id: digest for module_id, _, _, digest in loaded}
    hashes["openrh.core"] = core_hash

    def origin(module_id: str | None) -> str:
        digest = hashes.get(module_id)
        if not digest:
            return "DLL version unknown, may be older"
        return "installed DLL" if digest in installed else "a different DLL than the installed one"

    problems = [
        (f"module {module_id}", status, note, origin(module_id))
        for module_id, status, note, _ in loaded
        if status in ("Error", "IncompatibleVersion")
    ]
    problems += [
        (patch_id, state, reason, origin(module_id))
        for patch_id, module_id, state, reason in patches
        if state not in APPLIED_STATES and state != "DisabledByConfig"
    ]
    for name, state, reason, source in problems:
        print(f"  {name}  {state}: {reason} [{source}]")

    if not core_hash:
        print("  The report does not say which DLLs it used, so these results may be from older ones.")
    elif core_hash not in installed:
        print("  It ran a different OpenRH.Core.dll than the installed one.")
    return any(source == "installed DLL" for *_, source in problems)


def run_preflight(game_dir: Path, dlls: list[Path]) -> tuple[int, list[str]]:
    """Run the preflight; return its exit code and the DLLs that declare no patches to check."""
    print("Preflight:")
    options = {"cwd": REPO_ROOT, "check": False, "text": True, "encoding": "utf-8", "errors": "replace"}
    try:
        # Built separately because a failed build and a failed patch would both exit with 1.
        build = subprocess.run(
            ["dotnet", "build", str(PREFLIGHT), "-c", "Release", "--nologo", "-v", "quiet"],
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, **options,
        )
        if build.returncode != 0:
            print(build.stdout.rstrip())
            return 2, []

        cmd = ["dotnet", "run", "--no-build", "--project", str(PREFLIGHT), "-c", "Release", "--"]
        cmd += [str(game_dir / "MelonLoader" / "Il2CppAssemblies"), *map(str, dlls)]
        cmd += ["--lib", str(game_dir / "UserLibs")]
        proc = subprocess.run(cmd, stdout=subprocess.PIPE, **options)
    except OSError as ex:
        print(f"  could not run dotnet: {ex}")
        return 2, []
    print(proc.stdout.rstrip())

    # Results come in the order the DLLs were given, each under an unindented line with its name.
    index, empty, failures = -1, [], 0
    for text in proc.stdout.splitlines():
        if text and not text[0].isspace():
            index += 1
        elif text.startswith("  FAIL"):
            if "no [RhSafePatch] classes found" in text and 0 <= index < len(dlls):
                empty.append(dlls[index].name)
            else:
                failures += 1
    # The preflight also fails a DLL that declares no patches; that is "not checked", not "broken".
    return (0 if proc.returncode == 1 and empty and not failures else proc.returncode), empty


def verdict(code: int, text: str) -> int:
    print(f"\nVERDICT: {text}")
    return code


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("modules", nargs="*", help="Module DLLs to check (default: every DLL in Mods/OpenRH).")
    parser.add_argument(
        "--game-dir",
        default=r"C:\Program Files (x86)\Steam\steamapps\common\The War of the Worlds Red Horizon",
        help="Game folder (read only).",
    )
    args = parser.parse_args()
    for stream in (sys.stdout, sys.stderr):
        # Redirected output may use a code page that cannot hold every module or patch name.
        stream.reconfigure(errors="backslashreplace")

    game_dir = Path(args.game_dir).resolve()
    if not (game_dir / GAME_EXE).is_file() or not (game_dir / "GameAssembly.dll").is_file():
        return verdict(2, f"could not check: not a Red Horizon game folder: {game_dir}")

    core = game_dir / "Plugins" / "OpenRH.Core.dll"
    modules = [Path(m).resolve() for m in args.modules] or sorted((game_dir / "Mods" / "OpenRH").glob("*.dll"))
    missing = [str(p) for p in (core, *modules) if not p.is_file()]
    if missing:
        return verdict(2, f"could not check: file not found: {', '.join(missing)}")

    lock = json.loads(LOCK_PATH.read_text(encoding="utf-8"))
    line("Game folder", game_dir)

    manifest = read_manifest(game_dir)
    build = int(manifest["buildid"]) if "buildid" in manifest else None
    if build is None:
        line("Steam build", "unknown (no readable Steam appmanifest beside this library)")
    else:
        checked = build in lock["checkedGameBuilds"]
        line("Steam build", f"{build} ({'in' if checked else 'NOT in'} checkedGameBuilds {lock['checkedGameBuilds']})")
    target = manifest.get("TargetBuildID", "0")
    flags = int(manifest.get("StateFlags", "4"))
    # Steam state bits: 4 = fully installed, 2 = update required.
    if not flags & 4 or flags & 2 or (build is not None and target not in ("0", str(build))):
        return verdict(2, "could not check: Steam has not finished updating the game. Let it finish, then run this again.")

    data_dir = game_dir / f"{Path(GAME_EXE).stem}_Data"
    runtime_changed = False
    unity = read_unity_version(data_dir)
    metadata = read_metadata_version(data_dir)
    for label, actual, pinned, same in (
        ("Unity", unity, lock["unityVersion"], unity is not None and re.split("[a-z]", unity)[0] == lock["unityVersion"]),
        ("Metadata", metadata, lock["il2cppMetadataVersion"], metadata == lock["il2cppMetadataVersion"]),
    ):
        status = "matches the pin" if same else "could not be read" if actual is None else "CHANGED"
        line(label, f"{actual or 'unknown'} (pinned {pinned}: {status})")
        runtime_changed |= not same and actual is not None

    stale = interop_problem(game_dir)
    line("Interop", f"OUT OF DATE: {stale}" if stale else "generated from the installed GameAssembly.dll")

    dlls = [core, *modules]
    session_failed = report_last_session(game_dir, build, core, modules)

    if runtime_changed:
        return verdict(1, "Unity or the IL2CPP metadata changed. Review the pins in packaging/upstream.lock.json first.")
    if stale:
        hint = "" if (game_dir / "winhttp.dll").is_file() else " OpenRH is toggled off or not installed, so enable it first."
        return verdict(3, f"start the game once so the loader regenerates its assemblies, then run this again.{hint}")

    code, unchecked = run_preflight(game_dir, dlls)
    if code not in (0, 1):
        return verdict(2, "could not check: the preflight did not build or run.")
    if code == 1:
        return verdict(1, "at least one patch does not resolve on this build (see FAIL above).")
    if session_failed:
        return verdict(1, "patches resolve, but the last session had failures with the installed DLLs (see above).")

    # Since 0.4 the loader itself changes nothing in the game; its patches are in OpenRH.Game.dll.
    unchecked = [name for name in unchecked if name != core.name]
    if unchecked:
        return verdict(
            2,
            f"NOT checked, no [RhSafePatch] classes: {', '.join(unchecked)}. "
            "Patches in the other DLLs resolve; in-game test still needed.",
        )
    if None in (build, unity, metadata):
        return verdict(2, "patches resolve, but some version details could not be read (see above); in-game test still needed.")
    return verdict(0, "patches resolve; in-game test still needed.")


if __name__ == "__main__":
    sys.exit(main())
