"""Exercise the published Linux application using only private Unix sockets."""
import base64
import contextlib
import http.client
import http.server
import json
import os
from pathlib import Path
import socket
import socketserver
import subprocess
import tempfile
import threading
import time

SERVER = Path(__file__).resolve().parents[1]
BINARY = SERVER / "bin/Release/net11.0/linux-x64/publish/mistyberry-terminal-server"
CALLER = {"X-MistyBerry-Account-Id": "42", "X-MistyBerry-Username": "tester"}


class Kernel(http.server.BaseHTTPRequestHandler):
    events = []
    secret = ""

    def log_message(self, *args):
        pass

    def respond(self):
        assert self.headers["Authorization"] == "Bearer fixture"
        data = self.rfile.read(int(self.headers.get("Content-Length", 0)))
        path = self.path.split("?")[0]
        self.events.append((path, json.loads(data or "{}")))
        if path.endswith("/pty"):
            result = {"sessionId": "pty1"}
        elif path.endswith("/read"):
            done = any(k.endswith("/input") for k, _ in self.events)
            result = dict(data="你好" if done else "", nextOffset=2 if done else 0, exited=done, exitCode=7)
        elif path.endswith("/secrets/test"):
            result = dict(secretKey="test", plaintext=Kernel.secret)
        elif path.endswith("/secrets"):
            result = dict(items=[dict(name="Test", secretKey="test", category="ssh", description="", updatedAtMs=0)])
        else:
            result = None
        body = json.dumps(result).encode() if result else b""
        self.send_response(200 if result else 204)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    do_GET = do_DELETE = do_POST = respond


def connect():
    sock = socket.socket(socket.AF_UNIX)
    sock.settimeout(15)
    sock.connect("app.sock")
    return sock


def request(method, path, body=None, status=200, headers=CALLER):
    conn = http.client.HTTPConnection("localhost")
    conn.sock = connect()
    conn.request(method, path, json.dumps(body) if body is not None else None,
                 {**headers, "Content-Type": "application/json"})
    res = conn.getresponse()
    data = res.read()
    conn.close()
    assert res.status == status, (path, res.status, data[:300])
    return json.loads(data) if "application/json" in res.getheader("Content-Type", "") else data


def send(sock, data):
    raw = json.dumps(data).encode()
    mask = os.urandom(4)
    assert len(raw) < 126
    sock.sendall(bytes([129, 128 + len(raw)]) + mask + bytes(c ^ mask[i % 4] for i, c in enumerate(raw)))


def frame(reader):
    head = reader.read(2)
    assert len(head) == 2 and head[0] == 129, head
    n = head[1]
    if n >= 126:
        n = int.from_bytes(reader.read(2 if n == 126 else 8), "big")
    return json.loads(reader.read(n))


@contextlib.contextmanager
def websocket(path, expected=101, owner=42):
    with connect() as sock, sock.makefile("rb") as reader:
        key = base64.b64encode(os.urandom(16)).decode()
        sock.sendall((f"GET {path} HTTP/1.1\r\nHost: localhost\r\nX-MistyBerry-Account-Id: {owner}\r\n"
                      "Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Version: 13\r\n"
                      f"Sec-WebSocket-Key: {key}\r\n\r\n").encode())
        status = reader.readline()
        assert status.split()[1] == str(expected).encode(), status
        while reader.readline() not in (b"\r\n", b""):
            pass
        yield sock, reader


def test_local():
    request("GET", "/hosts", status=403, headers={})
    assert request("GET", "/hosts")["total"] == 0
    assert request("GET", "/secrets") == [{"label": "Test", "reference": "test"}]
    body = dict(name="Test", host="example.invalid", username="test", authType="password", tags=["group"])
    item = request("POST", "/hosts", body)
    assert item["groupName"] == "group"
    url = "/hosts/" + item["id"]
    assert request("GET", "/hosts", headers={"X-MistyBerry-Account-Id": "99"})["total"] == 0
    request("PUT", url, {**body, "version": item["version"], "name": "Changed"})
    request("PUT", url, {**body, "version": item["version"]}, 409)
    request("DELETE", url)
    denied = request("POST", "/ticket", dict(targetKind="local", sudo=True), 403)
    assert denied["code"] == "sudo_elevation_required"
    request("POST", "/ticket", dict(targetKind="local", cols=-1), 400)
    ticket = request("POST", "/ticket", dict(targetKind="local", cols=95, rows=25))
    with websocket(ticket["wsPath"], 401, owner=73):
        pass
    sudo = request("POST", "/ticket", dict(targetKind="local", sudo=True),
                   headers={**CALLER, "X-MistyBerry-Sudo-Active": "1"})
    with websocket(sudo["wsPath"], 403):
        pass
    with websocket("/ws?targetKind=local&cols=999999999999", 400):
        pass
    with websocket(ticket["wsPath"]) as (sock, reader):
        ready = frame(reader)
        assert ready["type"] == "ready" and ready["cols"] == 95, ready
        send(sock, dict(type="ping", timestamp=123))
        assert frame(reader)["timestamp"] == 123
        send(sock, dict(type="resize", cols=90, rows=33))
        send(sock, dict(type="input", data="exit\r"))
        assert frame(reader)["data"] == "你好"
        assert frame(reader)["exitCode"] == 7
        reader.read(2)
    with websocket(ticket["wsPath"], 401):
        pass
    assert any(k.endswith("/resize") and v["rows"] == 33 for k, v in Kernel.events)
    assert any(k.endswith("/pty1") for k, _ in Kernel.events)
    with websocket("/ws?targetKind=local&cols=120&rows=20") as (_, reader):
        assert frame(reader)["cols"] == 120
        assert frame(reader)["data"] == "你好"
        assert frame(reader)["exitCode"] == 7
    root = request("GET", "/local/places")["homePath"]
    api = "/sftp/hosts/local/"
    request("POST", api + "mkdir", dict(path=root + "/sub"))
    path = root + "/sub/a.txt"
    request("PUT", api + "text", dict(path=path, content="first"))
    text = request("GET", api + "text?path=" + path)
    assert text["content"] == "first"
    request("PUT", api + "text", dict(path=path, content="second", expectedEtag=text["etag"]))
    request("PUT", api + "text", dict(path=path, content="third", expectedEtag=text["etag"]), 409)
    request("POST", api + "permissions", dict(path=path, permissionsOctal="600"))
    assert request("GET", api + "entries?path=" + root + "/sub")["items"][0]["permissionsOctal"] == "600"
    request("POST", api + "rename", dict(fromPath=path, toPath=path+"1"))
    assert request("GET", api + "download?path=" + path+"1") == b"second"
    request("GET", api + "entries?path=" + root + "/../", status=403)
    Path(root + "/link").symlink_to(Path(root).parent)
    request("GET", api + "entries?path=" + root + "/link", status=403)
    assert request("GET", "/local/entries?page=1&pageSize=1")["total"] == 2
    transfer("local", path+"1", root+"/copy")
    assert Path(root+"/copy").read_bytes() == b"second"
    request("POST", api + "delete", dict(path=root+"/sub", recursive=True))
    source = Path(root) / "many"
    source.mkdir()
    for i in range(200):
        (source / str(i)).touch()
    job = request("POST", "/sftp/transfers", dict(hostId="local", direction="upload",
                  localPath=str(source), remotePath=root + "/dest"))
    cancel = "/sftp/transfers/" + job["id"] + "/cancel"
    request("POST", cancel, status=404, headers={"X-MistyBerry-Account-Id": "73"})
    assert request("POST", cancel)["status"] == "cancelled"
    print("Local profiles, SDK relay, tickets and file operations passed")


def transfer(host, local, remote, direction="upload"):
    job = request("POST", "/sftp/transfers", dict(hostId=host, direction=direction, localPath=local, remotePath=remote))
    for _ in range(150):
        item = next(t for t in request("GET", "/sftp/transfers")["items"] if t["id"] == job["id"])
        if item["status"] in ("failed", "completed"):
            assert item["status"] == "completed", item
            return
        time.sleep(.1)
    raise TimeoutError(job["id"])


def run(test):
    with tempfile.TemporaryDirectory(dir=SERVER / "obj") as tmp, contextlib.chdir(tmp):
        with socketserver.UnixStreamServer("sdk.sock", Kernel) as sdk:
            threading.Thread(target=sdk.serve_forever, daemon=True).start()
            env = dict(os.environ, MISTYBERRY_APP_DATA_DIR=tmp, MISTYBERRY_APP_SOCKET="app.sock",
                       MISTYBERRY_KERNEL_SDK_SOCKET="sdk.sock", MISTYBERRY_APP_INSTANCE_TOKEN="fixture",
                       Logging__LogLevel__Default="Warning")
            proc = subprocess.Popen([BINARY], env=env)
            try:
                for _ in range(100):
                    if Path("app.sock").exists() or proc.poll() is not None:
                        break
                    time.sleep(.05)
                test()
            finally:
                proc.terminate()
                proc.wait(timeout=5)
                sdk.shutdown()


if __name__ == "__main__":
    run(test_local)
