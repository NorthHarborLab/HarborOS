"""Run by the isolated MistyBerry kernel integration test, never against a real host."""
import base64
import hashlib
import json
import os
from pathlib import Path
import socket
import sqlite3
import ssl
import subprocess
import sys
import tempfile
import zipapp


def run_device(action, port):
    """Use the packaged client in a fresh process, routing the one test host to loopback."""
    home = Path.home()
    sys.path.insert(0, str(home / "mistyberry-photos.pyz"))
    import backup

    connect = socket.create_connection

    def local_only(address, *args, **kwargs):
        if address != ("transfers.test", 443):
            raise AssertionError("unexpected destination")
        return connect(("127.0.0.1", port), *args, **kwargs)

    socket.create_connection = local_only
    # Keep the normal client CA and hostname checks. Only the ephemeral server's
    # public certificate is trusted in this process, without changing the OS store.
    if action == "interrupt":
        with connect(("127.0.0.1", port), timeout=5) as sock:
            try:
                ssl.create_default_context().wrap_socket(sock, server_hostname="wrong.test")
            except ssl.SSLCertVerificationError:
                pass
            else:
                raise AssertionError("mismatched host accepted")

    post = backup.post

    def observed(host, key, body):
        status = post(host, key, body)
        if body[:4] == b"HBK0":
            position = "probe"
        elif body[:4] == b"HBK1":
            position = int.from_bytes(body[56:60], "big")
        else:
            raise AssertionError("unknown upload frame")
        with (home / "wire").open("a") as receipt:
            receipt.write(f"{position} {status}\n")
        # The server stored the second chunk but its ACK never reached SQLite.
        if action == "interrupt" and position == backup.STEP and status == 204:
            os._exit(75)
        return status

    backup.post = observed
    sys.argv = [str(home / "mistyberry-photos.pyz"), "run"]
    return backup.main()


def verify(command):
    port = command["port"]
    assert isinstance(port, int) and 0 < port < 65536
    assert command["url"].startswith("https://transfers.test/public-transfer#backup/")
    assert command["mode"] in ("backup", "backup-revoked")
    with tempfile.TemporaryDirectory(prefix="mistyberry-phone-") as folder:
        home = Path(folder)
        private = home / ".mistyberry-photo-backup"
        private.mkdir(mode=0o700)
        photos = home / "camera"
        photos.mkdir()
        cert = home / "local.pem"
        cert.write_text(command["certificate"])
        (home / "empty").mkdir()
        env = dict(os.environ, HOME=folder, SSL_CERT_FILE=str(cert), SSL_CERT_DIR=str(home / "empty"))
        archive = home / "mistyberry-photos.pyz"
        zipapp.create_archive(Path(__file__).resolve().parents[1] / "client", archive)
        config = private / "device.json"
        config.write_text(json.dumps(dict(link=command["url"], code=command["code"], roots=[str(photos)])))
        config.chmod(0o400)
        image = base64.b64decode(command["photo"], validate=True)
        sample = photos / "mobile.jpg"
        sample.write_bytes(image)
        os.utime(sample, (1, 1))

        def launch(action, exit_code, expected):
            wire = home / "wire"
            wire.write_text("")
            process = subprocess.run(
                [sys.executable, "-I", "-B", __file__, action, str(port)], env=env,
                stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, timeout=25, check=False,
            )
            if process.returncode != exit_code or wire.read_text().splitlines() != expected:
                raise AssertionError(f"unexpected client result for {action}: "
                                     f"{process.returncode}, {wire.read_text().splitlines()}")

        if command["mode"] == "backup-revoked":
            launch("revoked", 1, ["probe 404"])
            return
        assert 2097152 < len(image) < 3145728
        launch("interrupt", 75, ["probe 204", "0 204", "1048576 204"])
        db = sqlite3.connect(private / "progress.db")
        try:
            assert db.execute("SELECT offset,state FROM uploads").fetchall() == [(1048576, "sending")]
            launch("resume", 0, ["probe 204", "1048576 204", "2097152 204"])
            assert db.execute("SELECT digest,offset,state FROM uploads").fetchall() == [
                (hashlib.sha256(image).digest(), len(image), "delivered")
            ]
            duplicate = photos / "renamed.jpeg"
            duplicate.write_bytes(image)
            os.utime(duplicate, (1, 1))
            launch("deduplicate", 0, ["probe 204"])
            report = json.loads((private / "last.json").read_text())
            assert report["duplicate"] == 1 and report["cached"] == 1
            assert sample.read_bytes() == duplicate.read_bytes() == image
        finally:
            db.close()


if __name__ == "__main__":
    if len(sys.argv) == 3:
        raise SystemExit(run_device(sys.argv[1], int(sys.argv[2])))
    verify(json.load(sys.stdin))
