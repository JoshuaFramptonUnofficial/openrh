#!/usr/bin/env python3
"""A public release of OpenRH: the package for players and the SDK for modders, always together.

    python -I packaging/release.py --set-version 0.4.0   # 1. the new number everywhere, and a section in whats-new.md
    python -I packaging/release.py                       # 2. tests, guides, SDK and package; publishes nothing
    python -I packaging/release.py --publish OWNER/REPO  # 3. both on one GitHub release, only with the owner's go

Step 3 needs WOTW_PUBLISH=yes in front, a committed tree, and packages from step 2 that were built from
that very commit. It never marks the release as the repository's "latest": that may be another program.
Afterwards commit docs/released-api.txt, which it writes: the next version is compared with it.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from build_overlay import LOCK_PATH, REPO_ROOT, resolve_cache_dir, sha256_file  # noqa: E402
from build_sdk import DEFAULT_GAME_DIR  # noqa: E402

PYTHON = [sys.executable, "-X", "utf8", "-I"]
NEWS = REPO_ROOT / "docs" / "whats-new.md"
VERSION_PLACES = {
    REPO_ROOT / "Directory.Build.props": r"(?<=<OpenRHVersion>)[\d.]+",
    REPO_ROOT / "src" / "OpenRH.API" / "OpenRhVersion.cs": r'(?<=CurrentString = ")[\d.]+',
    LOCK_PATH: r'(?<="openrhVersion": ")[\d.]+',
}


def current_version() -> str:
    return json.loads(LOCK_PATH.read_text(encoding="utf-8"))["openrhVersion"]


def number(version: str) -> tuple[int, ...]:
    return tuple(map(int, version.split(".")))


def packages(dist: Path, version: str) -> list[Path]:
    return [dist / f"OpenRH-v{version}-win-x64.zip", dist / f"OpenRH-SDK-{version}.zip"]


def git(*args: str) -> str:
    done = subprocess.run(["git", "-c", "safe.directory=*", *args], cwd=REPO_ROOT, capture_output=True, text=True, encoding="utf-8", check=True)
    return done.stdout.strip()


def set_version(version: str) -> int:
    if not re.fullmatch(r"\d+\.\d+\.\d+", version) or number(version) <= number(current_version()):
        print(f"The version must be three numbers and higher than {current_version()}.")
        return 2
    for path, pattern in VERSION_PLACES.items():
        text, count = re.subn(pattern, version, path.read_text(encoding="utf-8"))
        if count != 1:
            raise RuntimeError(f"{path.name}: found the version {count} times")
        path.write_text(text, encoding="utf-8", newline="\n")
    news = NEWS.read_text(encoding="utf-8")
    first = re.search(r"^## (\S+)$", news, re.M)
    remembered = REPO_ROOT / "docs" / "released-api.txt"
    was_public = remembered.is_file() and remembered.read_text(encoding="utf-8").startswith(f"# {first[1]}\n")
    # A version that never went public gives its section to the next one.
    news = f"{news[:first.start()]}## {version}\n{chr(10) + '- ' + chr(10) * 2 + first[0] if was_public else ''}{news[first.end() + (0 if was_public else 1):]}"
    NEWS.write_text(news, encoding="utf-8", newline="\n")
    subprocess.run([*PYTHON, "packaging/docs.py"], cwd=REPO_ROOT)
    print(f"Version {version}. Write what is new for modders in docs/whats-new.md.")
    return 0


def build(cache: Path, game_dir: str) -> int:
    if not (Path(game_dir) / "MelonLoader" / "Il2CppAssemblies" / "Assembly-CSharp.dll").is_file():
        print("A release needs a game folder where OpenRH has run once: pass --game-dir.")
        return 2
    folders = ["--cache-dir", str(cache), "--game-dir", game_dir]
    for step in (
        ["dotnet", "test", "OpenRH.sln", "-c", "Release", "--nologo", f"-p:OpenRHCacheDir={cache}"],
        [*PYTHON, "-m", "unittest", "discover", "-s", "packaging/tests"],
        [*PYTHON, "packaging/build_sdk.py", *folders],
        [*PYTHON, "packaging/build_overlay.py", "--build", *folders],
    ):
        if subprocess.run(step, cwd=REPO_ROOT).returncode != 0:
            print("Stopped. Nothing here is ready for a release.")
            return 1

    version, dist = current_version(), cache / "dist"
    files = {p.name: sha256_file(p) for p in packages(dist, version)}
    commit = None if git("status", "--porcelain") else git("rev-parse", "HEAD")
    (dist / f"release-{version}.json").write_text(json.dumps({"commit": commit, "files": files}, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"\nReady in {dist}:")
    for name, digest in files.items():
        print(f"{digest}  {name}")
    if commit is None:
        print("There are changes that are not committed, so this build is for testing and cannot be published.")
    return 0


def publish(cache: Path, repo: str, target: str | None) -> int:
    version, dist = current_version(), cache / "dist"
    record_path = dist / f"release-{version}.json"
    record = json.loads(record_path.read_text(encoding="utf-8")) if record_path.is_file() else {}
    files = packages(dist, version)
    news = re.search(rf"^## {re.escape(version)}\n(.*?)(?=^## |\Z)", NEWS.read_text(encoding="utf-8"), re.S | re.M)
    problems = []
    if os.environ.get("WOTW_PUBLISH") != "yes":
        problems.append("Publishing needs the owner's go: WOTW_PUBLISH=yes in front of the command.")
    if git("status", "--porcelain"):
        problems.append("There are changes that are not committed.")
    if not record or record["commit"] != git("rev-parse", "HEAD"):
        problems.append("The packages were not built from this commit. Run release.py without options first.")
    elif any(not p.is_file() or sha256_file(p) != record["files"].get(p.name) for p in files):
        problems.append("A package is missing or has changed since it was built and tested.")
    if not news or not re.search(r"\w", news[1]):
        problems.append(f"docs/whats-new.md says nothing about {version}.")
    if problems:
        print("\n".join(["Not published:", *problems]))
        return 1

    tag = f"openrh-v{version}"
    with tempfile.TemporaryDirectory() as tmp:
        notes, sums = Path(tmp) / "notes.md", Path(tmp) / "SHA256SUMS.txt"
        notes.write_text(news[1].strip() + "\n", encoding="utf-8")
        sums.write_text("".join(f"{record['files'][p.name]}  {p.name}\n" for p in files), encoding="utf-8", newline="\n")
        # A draft until every file is there: nobody sees a release without its SDK.
        subprocess.run(["gh", "release", "create", tag, *map(str, files), str(sums), "--repo", repo, "--title", f"OpenRH {version}",
                        "--notes-file", str(notes), "--latest=false", "--draft", *(["--target", target] if target else [])], check=True)
    found = json.loads(subprocess.run(["gh", "release", "view", tag, "--repo", repo, "--json", "assets"], check=True, capture_output=True, text=True, encoding="utf-8").stdout)
    online = {a["name"]: a.get("digest") for a in found["assets"]}
    if any(online.get(p.name) != "sha256:" + record["files"][p.name] for p in files):
        print(f"The files on GitHub are not the ones built here. {tag} was left as a draft.")
        return 1
    subprocess.run(["gh", "release", "edit", tag, "--repo", repo, "--draft=false", "--latest=false"], check=True)
    print(f"Published {tag} with its SDK. The website follows within half an hour.")
    subprocess.run([*PYTHON, "packaging/docs.py", "--release"], cwd=REPO_ROOT, check=True)
    print("Now commit docs/released-api.txt.")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="Build or publish a release of OpenRH together with its SDK.")
    parser.add_argument("--set-version", metavar="X.Y.Z")
    parser.add_argument("--publish", metavar="OWNER/REPO")
    parser.add_argument("--target", help="with --publish: the commit or branch in that repository the tag points to")
    parser.add_argument("--cache-dir")
    parser.add_argument("--game-dir", default=DEFAULT_GAME_DIR)
    args = parser.parse_args()
    if args.set_version:
        return set_version(args.set_version)
    cache = resolve_cache_dir(args.cache_dir)
    return publish(cache, args.publish, args.target) if args.publish else build(cache, args.game_dir)


if __name__ == "__main__":
    sys.exit(main())
