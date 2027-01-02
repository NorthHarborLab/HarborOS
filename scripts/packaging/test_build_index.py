"""仅测试索引发布协议。使用模拟签名清单，不代替 mistyberry-packager verify。"""

import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from urllib.parse import unquote
import zipfile


class RepositoryTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.index = self.root / "index.json"

    def build(self, success=True, icons_dir=None):
        result = subprocess.run([
            sys.executable, Path(__file__).with_name("build-index.py"),
            self.root, "--name", "实验仓库", "--description", "测试软件中心",
            *(["--icons-dir", icons_dir] if icons_dir else []),
        ], capture_output=True, text=True)
        if success:
            self.assertEqual(result.returncode, 0, result.stderr)
            return json.loads(self.index.read_bytes())
        self.assertNotEqual(result.returncode, 0)
        self.assertNotIn("Traceback", result.stderr)

    def pack(self, name, version="1.0.0", icon="lucide:images", data=None, tamper=False):
        manifest = {
            "schemaVersion": 1, "id": "demo", "name": "演示", "description": "演示软件",
            "version": version, "icon": icon, "backend": {"entrypoint": "demo"},
            "locales": {"en-US": {"name": "Demo"}}, "capabilities": ["db.sqlite"],
            "aptDependencies": [{"package": "ffmpeg"}],
        }
        files = {"manifest.json": json.dumps(manifest).encode()}
        if data is not None:
            files["web/" + icon] = data
        signature = {
            "keyId": "0123456789abcdef", "algorithm": "ecdsa-p256-sha256", "signature": "test",
            "files": [{"path": path, "sizeBytes": len(content), "sha256": hashlib.sha256(content).hexdigest()}
                      for path, content in files.items()],
        }
        if tamper:
            files["manifest.json"] += b"\n"
        with zipfile.ZipFile(self.root / name, "w") as archive:
            for path, content in files.items():
                archive.writestr(path, content)
            archive.writestr("signature.json", json.dumps(signature))

    def test_static_index_preserves_metadata_and_versions(self):
        self.pack("demo-1.mbpkg")
        self.pack("demo-2 候选.mbpkg", "2.0.0")
        index = self.build()
        self.assertEqual(index["schemaVersion"], 1)
        self.assertEqual(index["name"], "实验仓库")
        self.assertEqual([row["version"] for row in index["packages"]], ["1.0.0", "2.0.0"])
        item = index["packages"][1]
        self.assertEqual(item["description"], "演示软件")
        self.assertEqual(item["publisherKeyId"], "0123456789abcdef")
        self.assertEqual(item["locales"]["en-US"]["name"], "Demo")
        self.assertEqual(item["capabilities"], ["db.sqlite"])
        self.assertTrue(item["hasBackend"])
        self.assertEqual(item["aptDependencies"][0]["package"], "ffmpeg")
        self.assertIsNone(item["iconUrl"])
        self.assertNotIn(" ", item["downloadUrl"])
        self.assertEqual(unquote(item["downloadUrl"]), "demo-2 候选.mbpkg")
        content = (self.root / item["fileName"]).read_bytes()
        self.assertEqual(item["sizeBytes"], len(content))
        self.assertEqual(item["sha256"], hashlib.sha256(content).hexdigest())

    def test_new_suffix_excludes_legacy_archives(self):
        self.pack("legacy.hpkg", "1.0.0")
        self.pack("current.mbpkg", "2.0.0")
        items = self.build()["packages"]
        self.assertEqual([item["fileName"] for item in items], ["current.mbpkg"])
        self.assertEqual(items[0]["sha256"], hashlib.sha256((self.root / "current.mbpkg").read_bytes()).hexdigest())

    def test_icons_are_relative_and_maintainer_can_override(self):
        data = b"\x89PNG\r\n\x1a\ntest"
        self.pack("demo.mbpkg", icon="assets/logo.png", data=data)
        item = self.build()["packages"][0]
        self.assertRegex(item["iconUrl"], r"^icons/demo-[a-f0-9]{16}\.png$")
        self.assertEqual((self.root / item["iconUrl"]).read_bytes(), data)
        (self.root / "icons/demo.svg").write_text("<svg/>")
        self.assertEqual(self.build()["packages"][0]["iconUrl"], "icons/demo.svg")

    def test_bad_package_or_duplicate_preserves_previous_index(self):
        self.pack("first.mbpkg")
        self.build()
        previous = self.index.read_bytes()
        self.pack("second.mbpkg")
        self.build(success=False)
        self.pack("second.mbpkg", "2.0.0", tamper=True)
        self.build(success=False)
        (self.root / "second.mbpkg").write_bytes(b"malformed")
        self.build(success=False)
        self.assertEqual(self.index.read_bytes(), previous)

    def test_only_maintainer_and_shell_can_supply_svg(self):
        self.pack("demo.mbpkg", icon="custom.svg", data=b"<svg/>")
        self.assertIsNone(self.build()["packages"][0]["iconUrl"])
        shell = self.root / "store-icons"
        shell.mkdir()
        (shell / "fallback.svg").write_bytes(b'<svg width="16"/>')
        fallback = self.build(icons_dir=shell)["packages"][0]["iconUrl"]
        self.assertEqual((self.root / fallback).read_bytes(), (shell / "fallback.svg").read_bytes())
        (shell / "demo.svg").write_bytes(b'<svg width="64"/>')
        url = self.build(icons_dir=shell)["packages"][0]["iconUrl"]
        self.assertNotEqual(url, fallback)
        self.assertEqual((self.root / url).read_bytes(), (shell / "demo.svg").read_bytes())
        (self.root / "icons/demo.svg").write_bytes(b'<svg width="32"/>')
        self.assertEqual(self.build(icons_dir=shell)["packages"][0]["iconUrl"], "icons/demo.svg")

    def test_rejects_links_unsafe_paths_and_oversized_icons(self):
        self.pack("demo.mbpkg", icon="../unsafe.png")
        self.build(success=False)
        self.pack("demo.mbpkg", icon="icon.png", data=b"A" * 262145)
        self.build(success=False)
        self.pack("demo.mbpkg")
        (self.root / "link.mbpkg").symlink_to("demo.mbpkg")
        self.build(success=False)
        (self.root / "link.mbpkg").unlink()
        (self.root / "icons").symlink_to(self.root)
        self.build(success=False)
        self.assertFalse(self.index.exists())
