"""What must never be in the player's package."""

import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
import build_overlay  # noqa: E402


class PackageTests(unittest.TestCase):
    def pack(self, *names: str) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            stage = Path(tmp) / "stage"
            for name in names:
                path = stage / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(b"x")
            build_overlay.pack_overlay_zip(stage, Path(tmp) / "out.zip")

    def test_unitys_files_stop_the_package(self):
        for name in ("MelonLoader/Dependencies/Il2CppAssemblyGenerator/UnityDependencies/a.dll",
                     "MelonLoader/net6/UnityEngine.CoreModule.dll", "UserLibs/Unity.TextMeshPro.dll"):
            with self.subTest(name), self.assertRaisesRegex(RuntimeError, "Unity's own files"):
                self.pack(name)

    def test_melonloaders_own_helpers_are_fine(self):
        self.pack("winhttp.dll", "MelonLoader/net6/UnityEngine.Il2CppAssetBundleManager.dll")


if __name__ == "__main__":
    unittest.main()
