"""No user files, real domains, credentials, schedulers or system trust changes."""
from contextlib import redirect_stdout
import hashlib
import http.server
import io
import json
import os
from pathlib import Path
import socket
import ssl
import stat
import struct
import subprocess
import sys
import tempfile
import threading
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "client"))
import backup


HOST = "photos.test"
KEY = "A" * 64
CODE = "B" * 12
TAG = "C" * 32
URL = f"https://{HOST}/public-transfer#backup/{KEY}/code/{TAG}"


class LocalTest(unittest.TestCase):
    def setUp(self):
        root = tempfile.TemporaryDirectory()
        self.addCleanup(root.cleanup)
        self.home = Path(root.name)
        self.private = self.home / ".device"
        self.private.mkdir(mode=0o700)
        self.root = self.home / "camera"
        self.root.mkdir()
        files = patch.multiple(backup, HOME=self.home, PRIVATE=self.private,
                               CONFIG=self.private / "config", PAUSE=self.private / "paused",
                               REPORT=self.private / "report")
        files.start()
        self.addCleanup(files.stop)
        self.config([self.root])
        output = redirect_stdout(io.StringIO())
        output.__enter__()
        self.addCleanup(output.__exit__, None, None, None)

    def config(self, roots, url=URL):
        data = dict(roots=[str(path) for path in roots], link=url, code=CODE)
        backup.write_private(backup.CONFIG, json.dumps(data))

    def sample(self, path, data=b"synthetic"):
        path.write_bytes(data)
        os.utime(path, (1, 1))
        return path

    def test_credentials_and_private_config(self):
        self.assertEqual(backup.parse(URL, CODE.lower()), (HOST, KEY + CODE, TAG))
        for bad in (URL.replace("https:", "http:"), URL.replace(HOST, "user@photos.test"),
                    URL.replace(HOST, "127.0.0.1"), URL.replace(HOST, "photos.test:80"),
                    URL.replace(HOST, "localhost"), URL.replace("/public-", "/extra/public-"),
                    URL.replace("backup", "drop"), URL + "?extra", URL + "\n", URL[:-1]):
            with self.assertRaises(backup.Stop):
                backup.parse(bad, CODE)
        with self.assertRaises(backup.Stop):
            backup.parse(URL, "")
        self.assertEqual(stat.S_IMODE(backup.CONFIG.stat().st_mode), 0o400)
        backup.CONFIG.chmod(0o640)
        with self.assertRaises(backup.Stop):
            backup.load_config()
        with self.assertRaises(backup.Stop):
            backup.root_path(str(self.home))

    def test_new_setup_replaces_readonly_config_only_after_scoped_probe(self):
        previous = backup.CONFIG.read_bytes()
        rotated = URL.replace(KEY, "D" * 64)
        for status in (403, 204):
            with patch.object(sys.stdin, "isatty", return_value=True), \
                    patch.object(backup.getpass, "getpass", side_effect=[rotated, CODE]), \
                    patch("builtins.input", side_effect=[str(self.root), "", HOST]), \
                    patch.object(backup, "post", return_value=status) as remote:
                if status == 403:
                    with self.assertRaises(backup.Stop):
                        backup.setup()
                    self.assertEqual(backup.CONFIG.read_bytes(), previous)
                else:
                    backup.setup()
                    self.assertEqual(backup.load_config(), (HOST, "D" * 64 + CODE, TAG, [str(self.root)]))
                remote.assert_called_once_with(HOST, "D" * 64 + CODE, b"HBK0" + bytes.fromhex(TAG))

    def test_interrupted_upload_resume_and_dedup_across_folders(self):
        image = os.urandom(backup.STEP + 19)
        other = self.home / "camera2"
        other.mkdir()
        self.config([self.root, other])
        local = self.sample(self.root / "unused-name.jpg", image)
        self.sample(other / "renamed.HEIC", image)
        with patch.object(backup, "post", side_effect=[204, 204, 429]) as first:
            with self.assertRaises(backup.Stop):
                backup.dispatch("run")
        self.assertEqual(first.call_args_list[0].args[-1], b"HBK0" + bytes.fromhex(TAG))
        part = first.call_args_list[1].args[-1]
        self.assertEqual(part[:4], b"HBK1")
        self.assertEqual(part[20:52], hashlib.sha256(image).digest())
        self.assertEqual(struct.unpack(">II", part[52:60]), (len(image), 0))
        self.assertEqual(part[60:], image[:backup.STEP])
        lost = first.call_args_list[2].args[-1]
        self.assertEqual(lost[60:], image[backup.STEP:])
        with patch.object(backup, "post", return_value=204) as second:
            backup.dispatch("run")
            self.assertEqual(second.call_count, 2)
            self.assertEqual(second.call_args.args[-1], lost)
        self.assertEqual(json.loads(backup.REPORT.read_text())["duplicate"], 1)
        self.config([self.root, other], URL.replace(KEY, "D" * 64))
        with patch.object(backup, "post", return_value=204) as renew:
            backup.dispatch("run")
            self.assertEqual(renew.call_count, 1)
        self.assertEqual(local.read_bytes(), image)
        self.assertNotIn("unused-name", backup.REPORT.read_text())
        self.assertNotIn(KEY, backup.REPORT.read_text())
        self.config([self.root], URL.replace(TAG, "E" * 32))
        with patch.object(backup, "post", return_value=204) as different:
            backup.dispatch("run")
            self.assertEqual(different.call_count, 3)

    def test_reclaimed_partial_restarts_without_losing_original(self):
        source = self.sample(self.root / "test.MOV", os.urandom(backup.STEP + 13))
        with patch.object(backup, "post", side_effect=[204, 204, 429]):
            with self.assertRaises(backup.Stop):
                backup.dispatch("run")
        with patch.object(backup, "post", side_effect=[204, 409, 204, 204]) as remote:
            backup.dispatch("run")
        parts = [c.args[-1] for c in remote.call_args_list[1:]]
        self.assertEqual([int.from_bytes(p[56:60], "big") for p in parts], [backup.STEP, 0, backup.STEP])
        self.assertEqual(parts[-1], parts[0])
        self.assertEqual(parts[1][60:] + parts[2][60:], source.read_bytes())

    def test_remote_denial_pause_and_permanent_failure(self):
        self.sample(self.root / "a.webp")
        backup.PAUSE.touch()
        with patch.object(backup, "post") as remote:
            with self.assertRaises(backup.Stop):
                backup.dispatch("run")
            remote.assert_not_called()
        backup.dispatch("resume")
        for failure in (404, 301, 307, 401, 403):
            with patch.object(backup, "post", return_value=failure) as remote:
                with self.assertRaises(backup.Stop):
                    backup.dispatch("run")
                self.assertEqual(remote.call_count, 1)
                self.assertEqual(len(remote.call_args.args[-1]), 20)
        with patch.object(backup, "post", side_effect=[204, 422, 204]) as remote:
            backup.dispatch("run")
            backup.dispatch("run")
            self.assertEqual(remote.call_count, 3)
        backup.dispatch("retry")
        with patch.object(backup, "post", return_value=204) as remote:
            backup.dispatch("run")
            self.assertEqual(remote.call_count, 2)

    def test_ignore_symlinks_hidden_and_oversize(self):
        outside = self.sample(self.home / "outside.mp4")
        (self.root / "escape.mp4").symlink_to(outside)
        (self.root / "escape").symlink_to(self.home)
        self.sample(self.root / ".ignored.jpg")
        self.sample(self.root / "unsafe.py")
        for marker in (".nomedia", ".mistyberryignore"):
            folder = self.root / marker[1:]
            folder.mkdir()
            self.sample(folder / marker)
            self.sample(folder / "private.png")
        huge = self.root / "large.mp4"
        with huge.open("wb") as handle:
            handle.truncate(backup.LIMIT + 1)
        self.sample(self.root / "visible.avif")
        with patch.object(backup, "post", return_value=204) as remote:
            backup.dispatch("run")
        self.assertEqual(remote.call_count, 2)
        self.assertEqual(remote.call_args.args[-1][60:], b"synthetic")
        self.assertEqual(json.loads(backup.REPORT.read_text())["oversize"], 1)

    def test_backoff_and_isolated_scheduler(self):
        with patch.object(backup, "post", side_effect=[OSError(), 503, 204]), patch.object(backup.time, "sleep") as delay:
            backup.check_target(HOST, KEY + CODE, TAG)
            self.assertEqual([call.args[0] for call in delay.call_args_list], [2, 8])
        tool = self.home / "client app.pyz"
        tool.touch()
        with patch.object(sys, "argv", [str(tool)]), patch.object(subprocess, "run") as command:
            backup.schedule(False)
            args = command.call_args.args[0]
            self.assertEqual(args[0], "termux-job-scheduler")
            self.assertIn("unmetered", args)
            self.assertIn("900000", args)
            job = args[2]
            wrapper = (self.private / "run.sh").read_text()
            self.assertNotIn(KEY, wrapper)
            self.assertNotIn(CODE, wrapper)
            self.assertIn(" -I ", wrapper)
            backup.schedule(True)
            self.assertEqual(command.call_args.args[0], ["termux-job-scheduler", "--job-id", job, "--cancel"])

    def test_https_checks_host_and_never_follows_redirects(self):
        # The client still performs normal TLS verification. Only socket routing
        # points the reserved test hostname to this ephemeral loopback listener.
        cert, key = self.home / "test.pem", self.home / "key.pem"
        subprocess.run(["openssl", "req", "-newkey", "rsa:2048", "-nodes", "-x509",
                        "-days", "1", "-keyout", str(key), "-out", str(cert),
                        "-subj", "/CN=photos.test", "-addext", "subjectAltName=DNS:photos.test"],
                       stderr=subprocess.DEVNULL, check=True)
        received = []

        class Handler(http.server.BaseHTTPRequestHandler):
            def do_POST(self):
                received.append((self.path, self.headers, self.rfile.read(int(self.headers["Content-Length"]))))
                self.send_response(307 if len(received) > 2 else 204)
                self.send_header("Location", "https://elsewhere.test/denied")
                self.end_headers()

            def log_message(self, *_):
                pass

        with http.server.HTTPServer(("127.0.0.1", 0), Handler) as server:
            tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            tls.load_cert_chain(cert, key)
            server.socket = tls.wrap_socket(server.socket, server_side=True)
            worker = threading.Thread(target=server.serve_forever, daemon=True)
            worker.start()
            create = socket.create_connection

            def connect(address, *args, **kwargs):
                self.assertIn(address, [(HOST, 443), ("wrong.test", 443)])
                return create(server.server_address, *args, **kwargs)

            try:
                with patch.object(socket, "create_connection", connect):
                    with self.assertRaises(backup.Stop):
                        backup.check_target(HOST, KEY + CODE, TAG)
                    with patch.dict(os.environ, {"SSL_CERT_FILE": str(cert)}):
                        with self.assertRaises(backup.Stop):
                            backup.check_target("wrong.test", KEY + CODE, TAG)
                        self.sample(self.root / "photo.jpg")
                        backup.dispatch("run")
                        with self.assertRaises(backup.Stop):
                            backup.check_target(HOST, KEY + CODE, TAG)
            finally:
                server.shutdown()
                worker.join()
        self.assertEqual(len(received), 3)
        path, headers, payload = received[1]
        self.assertEqual(path, "/public-transfer")
        self.assertEqual(headers["Origin"], "https://photos.test")
        self.assertEqual(headers["X-Transfer-Key"], KEY + CODE)
        self.assertNotIn("Cookie", headers)
        self.assertNotIn("Authorization", headers)
        self.assertEqual(payload[60:], b"synthetic")


if __name__ == "__main__":
    unittest.main()
