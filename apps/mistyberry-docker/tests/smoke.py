"""Run the staged Native AOT binary against a local SDK double, without touching Docker."""
import base64
import hashlib
import http.client
import http.server
import json
import os
from pathlib import Path
import socket
import socketserver
import struct
import subprocess
import tempfile
import threading
import time
from urllib.parse import parse_qs, urlsplit

ROOT = Path(__file__).resolve().parents[1]
SERVER = ROOT / "stage/server/linux-x64/mistyberry-docker-server"
audits, tasks, calls, processes = [], [], [], []
offline = True


def recv_frame(stream):
    kind, length = stream.read(2)
    masked = length & 128
    length &= 127
    if length == 126:
        length = int.from_bytes(stream.read(2), "big")
    mask = stream.read(4) if masked else bytes(4)
    return kind & 15, bytes(b ^ mask[i % 4] for i, b in enumerate(stream.read(length)))


def frame(payload, kind=1, masked=False):
    assert len(payload) < 126
    size = len(payload)
    if masked:
        mask = os.urandom(4)
        payload = mask + bytes(b ^ mask[i % 4] for i, b in enumerate(payload))
    return bytes([128 + kind, size + (128 if masked else 0)]) + payload


class Gateway(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *args):
        pass

    def reply(self, data, status=200):
        binary = isinstance(data, bytes)
        raw = data if binary else json.dumps(data).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/octet-stream" if binary else "application/json")
        self.send_header("Content-Length", str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

    def do_POST(self):
        assert self.headers["Authorization"] == "Bearer fixture"
        if self.headers.get("Transfer-Encoding") == "chunked":
            body = bytearray()
            while True:
                size = int(self.rfile.readline(), 16)
                body.extend(self.rfile.read(size))
                self.rfile.read(2)
                if not size:
                    break
        else:
            body = self.rfile.read(int(self.headers["Content-Length"]))
        data = json.loads(body)
        if self.path == "/sdk/v1/audit":
            audits.append(data)
            return self.reply(b"", 204)
        if self.path == "/sdk/v1/tasks":
            tasks.append(data)
            return self.reply(dict(data, appId="mistyberry-docker", updatedAtMs=1, cancelRequested=False))
        path = data["path"]
        calls.append(path)
        if offline:
            return self.reply(dict(code="docker_unavailable", message="offline"), 502)
        if self.path == "/sdk/v1/host/docker/stream":
            if path.startswith("/images/create"):
                if "broken" in path:
                    return self.reply(b'{"error":"pull failed"}\n')
                return self.reply(b'{"status":"pulling","progressDetail":{"current":2,"total":10}}\n{"status":"done"}\n')
            line = b"2026-01-01T01:02:03.123456789Z sample\n"
            return self.reply(struct.pack(">B3xI", 2, len(line)) + line)
        assert self.path == "/sdk/v1/host/docker"
        values = {
            "/info": {"Containers": 1, "ServerVersion": "27"},
            "/networks": [{"Id": "n", "Name": "bridge"}],
            "/volumes": {"Volumes": [{"Name": "cache"}]},
            "/images/json": [{"Id": "sha256:abc", "RepoTags": ["test:v1"]}],
            "/containers/json": [{"Id": "abc", "Names": ["/test"], "State": "running",
                                  "Labels": {"com.docker.compose.project": "demo"}}],
            "/containers/abc/stats": {"memory_stats": {"usage": 256, "limit": 1024}},
            "/containers/abc/exec": {"Id": "exec1"},
            "/containers/prune": {"ContainersDeleted": ["a"], "SpaceReclaimed": 100},
            "/images/sha256:abc": [{"Deleted": "abc"}],
        }
        result = values.get(path.split("?")[0], {})
        self.reply(dict(statusCode=200, body=json.dumps(result)))

    def do_GET(self):
        assert self.headers["Authorization"] == "Bearer fixture"
        assert self.headers["X-MistyBerry-Trace-Id"] == "trace1"
        key = self.headers["Sec-WebSocket-Key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
        self.send_response(101)
        self.send_header("Connection", "Upgrade")
        self.send_header("Upgrade", "websocket")
        self.send_header("Sec-WebSocket-Accept", base64.b64encode(hashlib.sha1(key.encode()).digest()).decode())
        self.end_headers()
        self.close_connection = True
        if self.path == "/sdk/v1/host/process/ws":
            processes.append(json.loads(recv_frame(self.rfile)[1]))
            self.wfile.write(frame(b'{"kind":"stdout","isBase64":true,"data":"b2sK"}'))
            self.wfile.write(frame(b'{"kind":"exit","exitCode":0}'))
        else:
            assert parse_qs(urlsplit(self.path).query)["path"] == ["/exec/exec1/start"]
            self.wfile.write(frame(b"$ ", 2))
            assert recv_frame(self.rfile) == (2, b"pwd\r")
            self.wfile.write(frame(b"/app", 2))
        self.wfile.write(frame(b"\x03\xe8", 8))


class UnixServer(socketserver.ThreadingMixIn, socketserver.UnixStreamServer):
    daemon_threads = True


def connect():
    sock = socket.socket(socket.AF_UNIX)
    sock.settimeout(6)
    sock.connect("app.sock")
    return sock


def call(path, body=None, method="GET", sudo=False, status=200, user=1):
    conn = http.client.HTTPConnection("localhost")
    conn.sock = connect()
    headers = {"X-MistyBerry-Account-Id": str(user), "X-MistyBerry-Sudo-Active": str(int(sudo)),
               "X-MistyBerry-Trace-Id": "trace1", "Content-Type": "application/json"}
    try:
        conn.request(method, path, None if body is None else json.dumps(body), headers)
        response = conn.getresponse()
        raw = response.read()
        assert response.status == status, (path, response.status, raw)
        return raw if "event-stream" in response.getheader("Content-Type", "") else json.loads(raw)
    finally:
        conn.close()


def exercise():
    global offline
    call("/overview", user=0, status=401)
    assert not call("/overview")["engineAvailable"]
    assert call("/containers")["items"] == []
    offline = False
    assert call("/overview")["containersTotal"] == 1
    assert call("/containers?sortBy=memory")["items"][0]["memoryPercent"] == 25
    assert call("/images")[0]["repoTags"] == ["test:v1"]
    assert call("/networks")[0]["builtin"] and call("/volumes")[0]["name"] == "cache"
    assert not call("/stacks")[0]["managed"]
    assert call("/containers/abc/logs")["items"][0]["stream"] == "stderr"
    assert b"sample" in call("/containers/abc/logs/stream")
    before = len(calls)
    for method, path in [("POST", "/containers/abc/action"), ("DELETE", "/images/abc"),
                         ("POST", "/images/pull"), ("POST", "/prune/system"), ("PUT", "/stacks/demo"),
                         ("POST", "/stacks/demo/jobs"), ("GET", "/containers/abc/terminal/")]:
        assert call(path, {}, method, status=403)["code"] == "sudo_elevation_required"
    assert len(calls) == before
    call("/containers/abc/action", {"action": "invalid"}, "POST", True, 400)
    call("/containers/abc/action", {"action": "restart"}, "POST", True)
    assert call("/images/sha256:abc", method="DELETE", sudo=True)["deleted"] == ["abc"]
    assert call("/prune/containers", {}, "POST", True)["reclaimedBytes"] == 100
    draft = {"content": "services:\n  app:\n    image: test\n", "envContent": "PORT=123"}
    call("/stacks/-bad", draft, "PUT", True, 400)
    call("/stacks/demo", draft, "PUT", True)
    assert call("/stacks/demo")["content"] == Path("stacks/demo/compose.yaml").read_text() == draft["content"]
    assert Path("stacks/demo/.env").read_text() == "PORT=123"
    assert call("/stacks")[0]["managed"]
    for path, body in [("/images/pull", {"reference": "test:v1"}), ("/images/pull", {"reference": "broken"}),
                       ("/stacks/demo/jobs", {"action": "up"})]:
        job = call(path, body, "POST", True)
        url = "/jobs/" + job["jobId"]
        call(url, user=2, status=404)
        for _ in range(60):
            job = call(url)
            if job["status"] != "running":
                break
            time.sleep(.05)
        assert job["status"] == ("failed" if "broken" in body.values() else "succeeded"), job
        assert job["logs"] and not call(url + "?afterSeq=" + str(job["nextSeq"]))["logs"]
    assert processes[0]["arguments"][-2:] == ["up", "-d"]
    with connect() as sock:
        sock.sendall(b"GET /containers/abc/terminal HTTP/1.1\r\nHost: localhost\r\nConnection: Upgrade\r\n"
                     b"Upgrade: websocket\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: MTIzNDU2Nzg5MDEyMzQ1Ng==\r\n"
                     b"X-MistyBerry-Account-Id: 1\r\nX-MistyBerry-Sudo-Active: 1\r\nX-MistyBerry-Trace-Id: trace1\r\n\r\n")
        with sock.makefile("rb") as stream:
            assert b"101" in stream.readline()
            while stream.readline().strip():
                pass
            assert recv_frame(stream) == (2, b"$ ")
            sock.sendall(frame(b'{"type":"resize","cols":90,"rows":24}', masked=True))
            sock.sendall(frame(b'{"type":"input","data":"pwd\\r"}', masked=True))
            assert recv_frame(stream) == (2, b"/app")
    time.sleep(.15)
    assert "/exec/exec1/resize?w=90&h=24" in calls
    assert sum(item["outcome"] == "denied" for item in audits) == 7
    assert "PORT=123" not in str(audits)
    assert {"running", "failed", "completed"} <= {item["status"] for item in tasks}
    assert any(item.get("progress") == 20 for item in tasks)
    print("Native app and SDK socket smoke tests passed")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(dir=ROOT / "server/obj") as temp:
        os.chdir(temp)
        with UnixServer("sdk.sock", Gateway) as gateway:
            threading.Thread(target=gateway.serve_forever, daemon=True).start()
            env = dict(os.environ, MISTYBERRY_APP_DATA_DIR=temp, MISTYBERRY_APP_SOCKET="app.sock",
                       MISTYBERRY_KERNEL_SDK_SOCKET="sdk.sock", MISTYBERRY_APP_INSTANCE_TOKEN="fixture",
                       Logging__LogLevel__Default="Warning")
            server = subprocess.Popen([SERVER], env=env)
            try:
                for _ in range(100):
                    if Path("app.sock").exists():
                        break
                    time.sleep(.03)
                exercise()
            finally:
                server.terminate()
                server.wait(timeout=10)
                gateway.shutdown()
