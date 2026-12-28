"""Publishing, with a stand-in for GitHub: python -I -m unittest discover -s packaging/tests"""
import json
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
import docs  # noqa: E402
import release  # noqa: E402


class Publish(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.cache = Path(folder.name)
        (self.cache / "dist").mkdir()
        self.version = release.current_version()
        self.files = release.packages(self.cache / "dist", self.version)
        for path in self.files:
            path.write_bytes(path.name.encode())
        self.digests = {p.name: release.sha256_file(p) for p in self.files}
        self.record("abc")
        self.calls, self.dirty, self.online = [], "", dict(self.digests)

    def record(self, commit):
        (self.cache / "dist" / f"release-{self.version}.json").write_text(json.dumps({"commit": commit, "files": self.digests}))

    def run_command(self, command, **_):
        self.calls.append([str(c) for c in command])
        assets = [{"name": n, "digest": f"sha256:{d}"} for n, d in self.online.items()]
        return SimpleNamespace(stdout=json.dumps({"assets": assets}), returncode=0)

    def publish(self, go="yes"):
        git = lambda *args: self.dirty if args[0] == "status" else "abc"  # noqa: E731
        with mock.patch.object(release, "git", git), mock.patch.object(subprocess, "run", self.run_command), \
                mock.patch.dict(os.environ, {"WOTW_PUBLISH": go}), mock.patch("builtins.print"):
            return release.publish(self.cache, "owner/repo", None)

    def test_both_packages_go_out_together_and_the_api_is_remembered(self):
        self.assertEqual(0, self.publish())
        create, view, edit, remember = self.calls
        self.assertEqual(["gh", "release", "create", f"openrh-v{self.version}"], create[:4])
        for path in self.files:
            self.assertIn(str(path), create)
        self.assertIn("--draft", create)
        self.assertIn("--latest=false", create)
        self.assertEqual("view", view[2])
        self.assertIn("--draft=false", edit)
        self.assertIn("--latest=false", edit)
        self.assertEqual("--release", remember[-1])

    def test_nothing_goes_out_when_something_is_wrong(self):
        def without_go(): return self.publish(go="")
        def with_changes(): self.dirty = " M file"; return self.publish()  # noqa: E702
        def from_another_commit(): self.dirty = ""; self.record("older"); return self.publish()  # noqa: E702
        def without_a_commit(): self.record(None); return self.publish()  # noqa: E702
        def without_the_sdk(): self.record("abc"); self.files[1].unlink(); return self.publish()  # noqa: E702
        for attempt in (without_go, with_changes, from_another_commit, without_a_commit, without_the_sdk):
            with self.subTest(attempt.__name__):
                self.assertEqual(1, attempt())
                self.assertEqual([], self.calls)

    def test_a_damaged_upload_stays_a_draft(self):
        self.online[self.files[1].name] = "0" * 64
        self.assertEqual(1, self.publish())
        self.assertFalse(any("--draft=false" in c for c in self.calls))


class Versions(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        (self.root / "docs").mkdir()
        self.lock, self.news = self.root / "lock.json", self.root / "docs" / "whats-new.md"
        self.lock.write_text('{"openrhVersion": "1.0.0"}')
        self.news.write_text("# What's new\n\n## 1.0.0\n\n- First.\n", newline="\n")

    def raise_to(self, version):
        places = {self.lock: release.VERSION_PLACES[release.LOCK_PATH]}
        with mock.patch.multiple(release, LOCK_PATH=self.lock, NEWS=self.news, REPO_ROOT=self.root, VERSION_PLACES=places), \
                mock.patch.object(subprocess, "run"), mock.patch("builtins.print"):
            return release.set_version(version), self.news.read_text()

    def test_a_version_that_was_never_public_gives_its_section_away(self):
        self.assertEqual((0, "# What's new\n\n## 1.0.1\n\n- First.\n"), self.raise_to("1.0.1"))

    def test_a_public_version_keeps_its_section(self):
        (self.root / "docs" / "released-api.txt").write_text("# 1.0.0\nx\n", newline="\n")
        self.assertEqual((0, "# What's new\n\n## 1.1.0\n\n- \n\n## 1.0.0\n\n- First.\n"), self.raise_to("1.1.0"))

    def test_only_upwards(self):
        for version in ("1.0.0", "0.9.9", "2.0"):
            self.assertEqual(2, self.raise_to(version)[0])


class Remembered(unittest.TestCase):
    def check(self, sections, remembered):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "released-api.txt"
            if remembered:
                path.write_text(f"# {remembered}\n")
            news = "# What's new\n\n" + "\n".join(f"## {v}\n\n- x\n" for v in sections)
            with mock.patch.object(docs, "RELEASED", path):
                found = docs.problems({"whats-new.md": news, "README.md": "1. [n](whats-new.md)"}, [])
            return bool(found)

    def test_the_last_public_api_must_be_known(self):
        now = docs.current_version()
        self.assertFalse(self.check([now], None))              # nothing public yet
        self.assertFalse(self.check([now], now))               # just released
        self.assertFalse(self.check([now, "0.0.2"], "0.0.2"))  # working on the next one
        self.assertTrue(self.check([now, "0.0.2"], None))      # forgotten
        self.assertTrue(self.check([now, "0.0.2", "0.0.1"], "0.0.1"))
        self.assertTrue(self.check(["9.9.9"], None))


if __name__ == "__main__":
    unittest.main()
