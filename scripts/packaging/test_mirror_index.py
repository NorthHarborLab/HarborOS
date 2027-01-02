"""在临时目录和回环 HTTP 上检验离线镜像。用模拟 CLI 检查验签调用顺序，不替代原生验签。"""

from contextlib import contextmanager
import hashlib
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
from pathlib import Path
import subprocess
import sys
import tempfile
from threading import Thread
import time
import unittest
from urllib.parse import quote


@contextmanager
def server(routes):
    requests = []

    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            requests.append(self.path)
            status, body, headers = routes.get(self.path, (404, b"", {}))
            self.send_response(status)
            for name, value in headers.items():
                self.send_header(name, value)
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, *args):
            pass

    with HTTPServer(("127.0.0.1", 0), Handler) as httpd:
        thread = Thread(target=httpd.serve_forever, kwargs={"poll_interval": 0.05})
        thread.start()
        try:
            yield f"http://127.0.0.1:{httpd.server_port}/repo/index.json", requests
        finally:
            httpd.shutdown()
            thread.join()


class MirrorTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.source = self.root / "source"
        self.destination = self.root / "offline"
        self.key = self.root / "public.pem"
        self.key.write_text("fixture public key")
        self.packager = self.root / "mock packager"
        self.packager.write_text("""#!/usr/bin/env python3
from pathlib import Path
import hashlib
import sys

_, command, path, key = sys.argv
index, key = Path(path), Path(key)
assert command == "verify-index"
assert sorted(p.name for p in index.parent.iterdir()) == ["index.json", "index.json.sig"]
assert key.read_text() == "fixture public key"
(key.parent / "verified").touch()
if (key.parent / "race").exists():
    (key.parent / "offline").mkdir()
signature = hashlib.sha256(index.read_bytes()).hexdigest().encode() + b"\\r\\n"
sys.exit(0 if Path(path + ".sig").read_bytes() == signature else 1)
""")
        self.packager.chmod(0o700)
        self.index = self.source / "index.json"
        self.signature = self.source / "index.json.sig"
        self.package = self.source / "pool" / "演示 1.mbpkg"
        self.icon = self.source / "icons" / "demo.svg"
        self.package.parent.mkdir(parents=True)
        self.icon.parent.mkdir()
        data = b"sample package" * 15000
        self.package.write_bytes(data)
        self.icon.write_bytes(b'<svg xmlns="http://www.w3.org/2000/svg"/>')
        (self.source / "private.pem").write_bytes(b"-----BEGIN PRIVATE KEY-----")
        (self.source / "other.mbpkg").write_bytes(b"unlisted")
        self.item = {
            "appId": "demo", "version": "1.0.0", "name": "演示", "publisherKeyId": "0123456789abcdef",
            "fileName": self.package.name, "downloadUrl": "pool/" + quote(self.package.name),
            "iconUrl": "icons/demo.svg", "sizeBytes": len(data), "sha256": hashlib.sha256(data).hexdigest(),
        }
        self.now = time.time_ns() // 1_000_000
        self.catalog = {
            "schemaVersion": 1, "updatedAtMs": self.now, "expiresAtMs": self.now + 86_400_000,
            "packages": [self.item],
        }
        self.sign()

    def sign(self, raw=None):
        raw = raw or (json.dumps(self.catalog, ensure_ascii=False, indent=2) + "\n").encode()
        self.index.write_bytes(raw)
        self.signature.write_bytes(hashlib.sha256(raw).hexdigest().encode() + b"\r\n")

    def mirror(self, source=None, success=False):
        result = subprocess.run([
            sys.executable, Path(__file__).with_name("mirror-index.py"),
            source or self.index, self.destination, "--public-key", self.key, "--packager", self.packager,
        ], capture_output=True, text=True, timeout=15)
        self.assertEqual(result.returncode == 0, success, result.stderr)
        self.assertNotIn("Traceback", result.stderr)
        self.assertFalse(list(self.root.glob(".mirror-*")))

    def assert_exact(self):
        source = (self.index, self.signature, self.package, self.icon)
        expected = {p.relative_to(self.source): p.read_bytes() for p in source}
        actual = {p.relative_to(self.destination): p.read_bytes()
                  for p in self.destination.rglob("*") if p.is_file()}
        self.assertEqual(actual, expected)
        self.assertTrue((self.root / "verified").exists())

    def routes(self):
        return {"/repo/" + quote(str(p.relative_to(self.source))):
                (200, p.read_bytes(), {"Content-Length": str(p.stat().st_size)})
                for p in (self.index, self.signature, self.package, self.icon)}

    def test_directory_preserves_raw_bytes_and_lists_only_signed_resources(self):
        self.mirror(self.source, success=True)
        self.assert_exact()
        self.mirror()
        self.assert_exact()

    def test_file_name_fallback_and_shared_icon(self):
        self.package.rename(self.source / self.package.name)
        del self.item["downloadUrl"]
        second = dict(self.item, version="2.0.0", downloadUrl="pool/new.mbpkg")
        del second["fileName"]
        (self.package.parent / "new.mbpkg").write_bytes((self.source / self.package.name).read_bytes())
        self.catalog["packages"].append(second)
        self.sign()
        self.mirror(success=True)
        self.assertTrue((self.destination / self.package.name).is_file())
        self.assertTrue((self.destination / "pool/new.mbpkg").is_file())

    def test_racing_destination_is_not_replaced_even_when_empty(self):
        (self.root / "race").touch()
        self.mirror()
        self.assertTrue(self.destination.is_dir())
        self.assertEqual(list(self.destination.iterdir()), [])

    def test_rejects_private_input_key_and_symlinked_destination_parent(self):
        self.key = self.source / "private.pem"
        self.mirror()
        self.assertFalse((self.root / "verified").exists())
        self.key = self.root / "public.pem"
        alias = self.root / "alias"
        alias.symlink_to(self.source, target_is_directory=True)
        self.destination = alias / "offline"
        self.mirror()
        self.assertFalse(self.destination.exists())

    def test_rejects_tampered_package_and_oversized_or_private_files_atomically(self):
        original = self.package.read_bytes()
        self.package.write_bytes(b"X" + original[1:])
        self.mirror()
        self.package.write_bytes(original[:-1])
        self.mirror()
        self.package.write_bytes(original)
        for data in (b"", b"x" * 262145, b"-----BEGIN EC PRIVATE KEY-----"):
            self.icon.write_bytes(data)
            self.mirror()
        self.signature.write_bytes(b"x" * 1025)
        self.mirror()
        self.sign(b"x" * (4 * 1024 * 1024 + 1))
        self.mirror()
        self.assertFalse(self.destination.exists())

    def test_rejects_symlinks_in_source_components_and_index(self):
        external = self.root / "outside"
        self.package.parent.rename(external)
        self.package.parent.symlink_to(external, target_is_directory=True)
        self.mirror()
        self.package.parent.unlink()
        self.package.parent.mkdir()
        self.package.symlink_to(external / self.package.name)
        self.mirror()
        self.package.unlink()
        (external / self.package.name).rename(self.package)
        saved = self.root / "moved.json"
        self.index.rename(saved)
        self.index.symlink_to(saved)
        self.mirror()
        self.index.unlink()
        saved.rename(self.index)
        shortcut = self.root / "shortcut"
        shortcut.symlink_to(self.source, target_is_directory=True)
        self.mirror(shortcut)
        self.assertFalse(self.destination.exists())

    def test_rejects_malformed_or_expired_signed_indexes(self):
        for updates in (
            {"updatedAtMs": self.now + 400_000}, {"expiresAtMs": self.now - 1},
            {"updatedAtMs": self.now + 5000, "expiresAtMs": self.now + 3000},
            {"expiresAtMs": self.now + 91 * 86_400_000}, {"updatedAtMs": True},
            {"expiresAtMs": None}, {"schemaVersion": True}, {"packages": [self.item, self.item]},
        ):
            with self.subTest(fields=list(updates)):
                self.sign(json.dumps({**self.catalog, **updates}).encode())
                self.mirror()
        self.sign(json.dumps(self.catalog).replace('"packages":', '"packages": [], "packages":').encode())
        self.mirror()
        self.assertFalse(self.destination.exists())

    def test_rejects_unsafe_resources_before_downloading(self):
        cases = [
            {"iconUrl": path} for path in (
                "http://localhost/a.svg", "//localhost/a.svg", "/a.svg", "x/../demo.svg", "x//demo.svg",
                "%2e%2e/demo.svg", "%252e%252e/demo.svg", "icons%2Fdemo.svg", "icons\\demo.svg",
                "a%00.svg", "a%5Cb.svg", "a%3Ab.svg", "x.svg?y", "x.svg#z", "private.pem",
            )
        ] + [
            {"downloadUrl": "../demo.mbpkg"}, {"fileName": "other.mbpkg"},
            {"sizeBytes": True}, {"sizeBytes": 256 * 1024 * 1024 + 1}, {"sha256": "a" * 63},
        ]
        routes = self.routes()
        with server(routes) as (url, requests):
            cases.append({"downloadUrl": url.rsplit("/", 1)[0] + "/" + self.item["downloadUrl"]})
            for changes in cases:
                with self.subTest(changes=changes):
                    self.catalog["packages"] = [{**self.item, **changes}]
                    self.sign()
                    routes.update(self.routes())
                    requests.clear()
                    self.mirror(url)
                    self.assertEqual(requests, ["/repo/index.json", "/repo/index.json.sig"])
        self.assertFalse(self.destination.exists())

    def test_remote_preserves_signed_bytes(self):
        with server(self.routes()) as (url, requests):
            self.mirror(url, success=True)
            self.assertEqual(requests, ["/repo/index.json", "/repo/index.json.sig",
                                        "/repo/" + self.item["downloadUrl"], "/repo/icons/demo.svg"])
        self.assert_exact()

    def test_verifies_before_parsing_or_download(self):
        routes = self.routes()
        routes["/repo/index.json"] = (200, b"broken JSON", {})
        with server(routes) as (url, requests):
            self.mirror(url)
            self.assertTrue((self.root / "verified").is_file())
            self.assertEqual(requests, ["/repo/index.json", "/repo/index.json.sig"])
        self.assertFalse(self.destination.exists())

    def test_rejects_redirects_and_overlong_or_truncated_responses(self):
        cases = [
            (302, b"", {"Location": "/redirected.svg"}),
            (200, b"", {"Content-Length": "262145"}),
            (200, b"x" * 262145, {}),
            (200, b"truncated", {"Content-Length": "40"}),
            (206, b"range", {"Content-Range": "bytes 0-4/10"}),
        ]
        routes = self.routes()
        with server(routes) as (url, requests):
            for response in cases:
                routes["/repo/icons/demo.svg"] = response
                self.mirror(url)
                self.assertNotIn("/redirected.svg", requests)
        self.assertFalse(self.destination.exists())


if __name__ == "__main__":
    unittest.main()
