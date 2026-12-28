#!/usr/bin/env python3
"""Everything a release of OpenRH needs, in one command: tests, guides, the package and the SDK.

    python -I packaging/release.py [--game-dir DIR]

It publishes nothing. Raise the version first in Directory.Build.props, OpenRhVersion.cs and
upstream.lock.json (a test compares them), and write its section in docs/whats-new.md. After the
release, run `python -I packaging/docs.py --release` and commit the file it writes.
"""

from __future__ import annotations

import argparse
import json
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from build_overlay import LOCK_PATH, REPO_ROOT, resolve_cache_dir, sha256_file  # noqa: E402
from build_sdk import DEFAULT_GAME_DIR  # noqa: E402


def main() -> int:
    parser = argparse.ArgumentParser(description="Test and build OpenRH and its SDK for a release.")
    parser.add_argument("--cache-dir")
    parser.add_argument("--game-dir", default=DEFAULT_GAME_DIR)
    args = parser.parse_args()
    if not (Path(args.game_dir) / "MelonLoader" / "Il2CppAssemblies" / "Assembly-CSharp.dll").is_file():
        print("A release needs a game folder where OpenRH has run once: pass --game-dir.")
        return 2

    cache = resolve_cache_dir(args.cache_dir)
    python = [sys.executable, "-X", "utf8", "-I"]
    folders = ["--cache-dir", str(cache), "--game-dir", args.game_dir]
    for step in (
        ["dotnet", "test", "OpenRH.sln", "-c", "Release", "--nologo", f"-p:OpenRHCacheDir={cache}"],
        [*python, "packaging/build_sdk.py", *folders],
        [*python, "packaging/build_overlay.py", "--build", *folders],
    ):
        if subprocess.run(step, cwd=REPO_ROOT).returncode != 0:
            print("Stopped. Nothing here is ready for a release.")
            return 1

    version = json.loads(LOCK_PATH.read_text(encoding="utf-8"))["openrhVersion"]
    dist = cache / "dist"
    packages = [dist / f"OpenRH-v{version}-win-x64.zip", dist / f"OpenRH-SDK-{version}.zip"]
    sums = "".join(f"{sha256_file(p)}  {p.name}\n" for p in packages)
    (dist / "SHA256SUMS.txt").write_text(sums, encoding="utf-8", newline="\n")
    print(f"\nReady in {dist}:\n{sums}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
