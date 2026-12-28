#!/usr/bin/env python3
"""Keep the guides in step with the code.

    python -I packaging/docs.py             # fill in the code samples and the API reference
    python -I packaging/docs.py --check     # change nothing, and fail when something is out of step
    python -I packaging/docs.py --release   # after a public release: remember its API (release.py --publish does it)

--check fails when a guide shows code that is not in the source, a link leads nowhere, a public type or
a new member is in no guide, something was removed or changed without a line in whats-new.md, or the API of
the last public release was not remembered. Every section of whats-new.md is a public release, but the first
may still be ahead.
"""

from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
import tempfile
import textwrap
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DOCS = ROOT / "docs"
RELEASED = DOCS / "released-api.txt"
INTERNAL = DOCS / "reference-only.txt"
REFERENCE = "api-reference.md"
SAMPLE = re.compile(r"<!-- code: ([^#\s]+)(?:#([\w-]+))? -->\n```csharp\n(.*?)```", re.S)


def region(file: str, name: str | None) -> str:
    text = (ROOT / file).read_text(encoding="utf-8")
    if name is None:
        return text.strip() + "\n"
    found = re.search(rf"^[ \t]*#region {re.escape(name)}\n(.*?)^[ \t]*#endregion", text, re.S | re.M)
    if not found:
        raise SystemExit(f"{file} has no #region {name}")
    return textwrap.dedent(found[1]).strip("\n") + "\n"


def fill(text: str) -> str:
    def block(m: re.Match) -> str:
        head = f"<!-- code: {m[1]}{'#' + m[2] if m[2] else ''} -->"
        return f"{head}\n```csharp\n{region(m[1], m[2])}```"
    return SAMPLE.sub(block, text)


def current_version() -> str:
    return json.loads((ROOT / "packaging" / "upstream.lock.json").read_text(encoding="utf-8"))["openrhVersion"]


def shape(line: str) -> str:
    """What a built mod is tied to: everything but default values and question marks."""
    return re.sub(r" = (?:\"[^\"]*\"|[^,)]+)|\?|  \[going away\]$", "", line)


def reference() -> tuple[str, list[str]]:
    project = ROOT / "tools" / "OpenRH.ApiReference"
    subprocess.run(["dotnet", "build", str(project), "-c", "Release", "--nologo", "-v", "quiet"], check=True, stdout=subprocess.DEVNULL)
    with tempfile.TemporaryDirectory() as tmp:
        surface = Path(tmp) / "surface.txt"
        dll = project / "bin" / "Release" / "net6.0" / "OpenRH.ApiReference.dll"
        subprocess.run(["dotnet", str(dll), tmp, str(surface), str(INTERNAL)], check=True)
        return (Path(tmp) / REFERENCE).read_text(encoding="utf-8"), surface.read_text(encoding="utf-8").splitlines()


def words(text: str) -> set[str]:
    return set(re.findall(r"\w+", text))


def bare(line: str) -> tuple[str, str]:
    """The type and the member that a line of the API is about."""
    line = re.sub(r"\s+\[going away\]$", "", line)
    if " : " in line and "(" not in line.split(" : ")[0] and "{" not in line.split(" : ")[0]:
        return re.sub(r"`\d+", "", line.split(" : ")[0]).rsplit(".", 1)[1], ""
    owner = re.match(r"OpenRH\.API(?:\.[A-Z]\w+)*?\.([A-Z]\w+)(?:`\d+)?\.(?![A-Z]\w*(?:`\d+)?\.)", line)
    rest = line[owner.end():]
    name = re.match(r"new (\w+)", rest) or re.search(r"(\w+)(?:<[^()]*>)?\(", rest) or re.search(r"(\w+)(?: \{ get;.*)?$", rest)
    return owner[1], name[1]


def problems(files: dict[str, str], surface: list[str]) -> list[str]:
    out = []
    guides = {n: t for n, t in files.items() if n != REFERENCE}
    for name, text in files.items():
        if fill(text) != text:
            out.append(f"{name}: a code sample is not what the source says")
        loose = len(re.findall(r"^```csharp", text, re.M)) - len(SAMPLE.findall(text))
        if loose:
            out.append(f"{name}: {loose} C# sample(s) without a <!-- code: file#region --> line, so nobody compiles them")
        for link in re.findall(r"\]\(([^)\s]+)\)", re.sub(r"```.*?```", "", text, flags=re.S)):
            if not link.startswith("https://") and link not in files:
                out.append(f"{name}: the link {link} leads nowhere")
    linked = re.findall(r"^\d+\. \[[^\]]+\]\(([^)]+)\)", files["README.md"], re.M)
    out += [f"README.md does not list {n}" for n in files if n not in linked and n != "README.md"]

    known = words(" ".join(t for n, t in guides.items() if n != "whats-new.md"))
    internal = {l.strip() for l in INTERNAL.read_text(encoding="utf-8").splitlines() if l.strip() and l[0] != "#"}
    released = RELEASED.read_text(encoding="utf-8").splitlines() if RELEASED.is_file() else []
    remembered = released.pop(0).removeprefix("# ") if released else None
    version = current_version()
    versions = re.findall(r"^## (\d+\.\d+\.\d+)$", files["whats-new.md"], re.M)
    if versions[:1] != [version]:
        out.append(f"whats-new.md must begin with a section for {version}")
    elif len(versions) > 1 and remembered not in versions[:2]:
        out.append(f"{RELEASED.name} holds the API of {remembered or 'no release'}, not of {versions[1]}, the last public one. "
                   "Run docs.py --release on the code of that release")
    news = re.search(rf"^## {re.escape(version)}\n(.*?)(?=^## |\Z)", files["whats-new.md"], re.S | re.M)
    told = words(news[1]) if news else set()

    for line in surface:
        owner, member = bare(line)
        if owner in internal:
            continue
        if not member and owner not in known and owner.removesuffix("Attribute") not in known:
            out.append(f"{owner} is in no guide. Explain it, or add it to reference-only.txt")
        elif member and released and line not in released and member not in known:
            out.append(f"{owner}.{member} is new and in no guide")
    for line in released:
        owner, member = bare(line)
        now = {l.removesuffix("  [going away]") for l in surface}
        if owner in internal or line.removesuffix("  [going away]") in now:
            continue
        still_there = any(bare(l) == (owner, member) for l in surface)
        if (member or owner) not in told:
            out.append(f"{owner}.{member} was {'changed' if still_there else 'removed'} and whats-new.md does not say so")
        if shape(line) not in {shape(l) for l in surface} and not line.endswith("[going away]"):
            out.append(f"{owner}.{member}: mods that are already built stop working without it. Keep the old form, marked [Obsolete], for a version")
    return out


def main() -> int:
    parser = argparse.ArgumentParser(description="Keep the guides in step with the code.")
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--release", action="store_true")
    args = parser.parse_args()

    text, surface = reference()
    files = {p.name: p.read_text(encoding="utf-8") for p in sorted(DOCS.glob("*.md"))}
    if args.check:
        found = [] if files.get(REFERENCE) == text else [f"{REFERENCE} is out of date"]
    else:
        files = {n: fill(t) for n, t in files.items()} | {REFERENCE: text}
        for name, content in files.items():
            (DOCS / name).write_text(content, encoding="utf-8", newline="\n")
        found = []
    found += problems(files, surface)
    for problem in found:
        print(problem)
    if found:
        print(f"{len(found)} problem(s). To update samples and reference: python -I packaging/docs.py")
        return 1
    if args.release:
        RELEASED.write_text("\n".join([f"# {current_version()}", *surface]) + "\n", encoding="utf-8", newline="\n")
    print(f"{len(files)} pages, {len(surface)} public names: in step.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
