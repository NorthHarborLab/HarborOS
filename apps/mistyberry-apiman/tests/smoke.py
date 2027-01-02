"""Run the staged Native AOT service against disposable SDK and upstream sockets."""
import base64
import hashlib
import http.client
import http.server
import json
import os
from pathlib import Path
import socket
import socketserver
import sqlite3
import struct
import subprocess
import tempfile
import threading
import time

APP = Path(__file__).resolve().parents[1]
SECRET = "demo+key/0123"
AUDIT = []
FILES = {"sample": b"### Sample\nGET {{base}}/one\n\n### Another\nPOST {{base}}/two\n\nexample\n"}


def receive(stream):
    flags, size = stream.read(2)
    length = size & 127
    if length == 126:
        length = struct.unpack("!H", stream.read(2))[0]
    if length == 127:
        length = struct.unpack("!Q", stream.read(8))[0]
    key = stream.read(4) if size & 128 else bytes(4)
    return flags, bytes(b ^ key[i % 4] for i, b in enumerate(stream.read(length)))


class Fixture(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *args):
        pass

    def reply(self, data, mime="application/json"):
        payload = data if isinstance(data, bytes) else json.dumps(data).encode()
        self.send_response(200)
        self.send_header("Content-Type", mime)
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)

    def do_GET(self):
        if self.path == "/sdk/v1/secrets/demo":
            self.reply(dict(secretKey="demo", plaintext=SECRET))
        elif self.path.endswith("/info"):
            self.reply(dict(name="sample.rest", isDirectory=False, canWrite=True, sizeBytes=78))
        elif self.path.endswith("/read"):
            self.reply(FILES["sample"], "text/plain")
        elif self.path == "/events":
            self.reply(f"event: hello\nid: 42\ndata: {SECRET}\ndata: ready\n\n".encode(), "text/event-stream")
        elif self.path == "/ws":
            key = self.headers["Sec-WebSocket-Key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
            self.send_response(101)
            self.send_header("Upgrade", "websocket")
            self.send_header("Connection", "Upgrade")
            self.send_header("Sec-WebSocket-Accept", base64.b64encode(hashlib.sha1(key.encode()).digest()).decode())
            self.end_headers()
            flags, data = receive(self.rfile)
            self.wfile.write(bytes([flags, len(data)]) + data)
            self.close_connection = True
        else:
            self.send_error(404)

    def do_POST(self):
        if self.headers.get("Transfer-Encoding") == "chunked":
            body = b""
            while (size := int(self.rfile.readline(), 16)):
                body += self.rfile.read(size)
                self.rfile.read(2)
            self.rfile.readline()
        else:
            body = self.rfile.read(int(self.headers.get("Content-Length", "0")))
        if self.path == "/sdk/v1/audit":
            AUDIT.append(json.loads(body))
            self.reply({})
        elif self.path.endswith("/write"):
            FILES["output"] = body
            self.reply({})
        else:
            assert self.headers["Authorization"] == "Bearer " + SECRET
            assert body.decode() == SECRET
            assert self.path == "/echo?q=demo%2Bkey%2F0123", self.path
            self.reply({"body": body.decode(), "url": self.path, "message": "received"})

    do_PUT = do_POST


class UnixClient(http.client.HTTPConnection):
    def connect(self):
        self.sock = socket.socket(socket.AF_UNIX)
        self.sock.settimeout(8)
        self.sock.connect(str(self.host))


def exercise(folder, base):
    sock = folder / "app.sock"
    env = dict(os.environ, MISTYBERRY_APP_SOCKET=str(sock), MISTYBERRY_APP_DATA_DIR=str(folder),
               MISTYBERRY_APP_INSTANCE_TOKEN="test", MISTYBERRY_KERNEL_SDK_SOCKET=str(folder / "sdk.sock"))

    def call(path, data=None, method=None, status=200, account="1"):
        client = UnixClient(str(sock))
        client.request(method or ("POST" if data is not None else "GET"), path,
                       json.dumps(data) if data is not None else None,
                       {"Host": "localhost", "X-MistyBerry-Account-Id": account, "Content-Type": "application/json"})
        response = client.getresponse()
        raw = response.read().decode()
        client.close()
        assert response.status == status, (path, response.status, raw)
        assert SECRET not in raw and "demo%2Bkey" not in raw, path
        return raw if "event-stream" in response.getheader("Content-Type", "") else json.loads(raw)

    for restart in (False, True):
        proc = subprocess.Popen([APP / "stage/server/linux-x64/mistyberry-apiman-server"],
                                cwd=folder, env=env, stdout=subprocess.DEVNULL)
        try:
            for _ in range(200):
                if sock.exists() or proc.poll() is not None:
                    break
                time.sleep(0.025)
            assert call("/status")["version"] == "1.1.0"
            if restart:
                ws = call("/workspace")
                assert len(ws["history"]) == 1 and ws["collections"]
                call("/history", method="DELETE")
                assert not call("/history")
                break
            call("/status", account="", status=401)
            col = call("/collections", {"name": "Smoke"})
            path = "/collections/" + col["id"]
            col = call(path, dict(col, name="Updated"), "PUT")
            call(path, dict(col, version=1), "PUT", status=409)
            env_id = call("/environments", dict(name="Local", variables=[
                dict(key="base", value=base, enabled=True),
                dict(key="token", secretReference="demo", enabled=True)
            ]))["id"]
            spec = dict(url="{{base}}/echo", method="POST", authType="bearer", authToken="{{token}}",
                        queryParams=[dict(key="q", value="{{secret:demo}}", enabled=True)],
                        bodyMode="text", bodyText="{{secret:demo}}")
            saved = call("/requests", dict(spec, name="Echo", collectionId=col["id"]))
            assert call(path)["requests"][0]["id"] == saved["id"]
            edited = call("/requests/" + saved["id"], dict(saved, name="Echo 2"), "PUT")
            assert edited["version"] == 2
            exported = call("/export", dict(collectionId=col["id"]))["content"]
            assert "q={{secret:demo}}" in exported
            changed = call("/environments/" + env_id)
            assert call("/environments/" + env_id, dict(changed, name="Local 2"), "PUT")["version"] == 2
            assert not call("/workspace", account="2")["collections"]
            reply = call("/send", dict(spec, environmentId=env_id))
            assert reply["statusCode"] == 200 and "received" in reply["bodyText"] and "••••" in reply["bodyText"]
            call("/history/" + reply["historyId"])
            call(path + "?version=2", method="DELETE")
            assert not call("/requests")
            call("/environments/" + env_id + "?version=2", method="DELETE")
            assert not call("/environments")
            form = call("/import", {"content": "@host = https://example.com\n### Form\nPOST {{host}}/form\n"
                                             "Content-Type: application/x-www-form-urlencoded\n\na=1&a=hello+world"})
            assert form["requests"][0]["url"] == "https://example.com/form"
            assert [p["value"] for p in form["requests"][0]["formFields"]] == ["1", "hello world"]
            imported = call("/import", {"grantToken": "sample"})
            assert len(imported["requests"]) == 2
            out = call("/export", {"collectionId": imported["id"], "grantToken": "output"})
            assert out["content"] == FILES["output"].decode()
            ticket = call("/streams", dict(mode="sse", url=base + "/events",
                          headers=[dict(key="X-Key", value="{{secret:demo}}", enabled=True)]))
            target = "/streams/sse/" + ticket["token"]
            call(target, status=404, account="2")
            events = call(target)
            assert "sse-event" in events and "hello" in events and "ready" in events
            call(target, status=404)
            token = call("/streams", dict(mode="websocket", url=base.replace("http:", "ws:") + "/ws"))["token"]
            with socket.socket(socket.AF_UNIX) as conn:
                conn.settimeout(6)
                conn.connect(str(sock))
                conn.sendall((f"GET /streams/websocket/{token} HTTP/1.1\r\nHost: localhost\r\n"
                              "Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Version: 13\r\n"
                              "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nX-MistyBerry-Account-Id: 1\r\n\r\n").encode())
                stream = conn.makefile("rb")
                assert b"101" in stream.readline()
                while stream.readline().strip():
                    pass
                assert json.loads(receive(stream)[1])["type"] == "connected"
                data = b'{"type":"send","data":"ping"}'
                conn.sendall(bytes([129, 128 | len(data)]) + bytes(4) + data)
                assert json.loads(receive(stream)[1])["data"] == "ping"
                stream.close()
            assert any("/send" in record["action"] for record in AUDIT)
            assert SECRET not in json.dumps(AUDIT)
            with sqlite3.connect(folder / "apiman.db") as db:
                assert SECRET not in db.execute("select data from history").fetchone()[0]
        finally:
            proc.terminate()
            proc.wait(timeout=10)
            sock.unlink(missing_ok=True)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(dir=APP) as work:
        folder = Path(work)
        with socketserver.ThreadingUnixStreamServer(str(folder / "sdk.sock"), Fixture) as sdk, \
                http.server.ThreadingHTTPServer(("localhost", 0), Fixture) as upstream:
            for server in (sdk, upstream):
                threading.Thread(target=server.serve_forever, daemon=True).start()
            try:
                exercise(folder, "http://localhost:" + str(upstream.server_port))
            finally:
                sdk.shutdown()
                upstream.shutdown()
    print("ApiMan native smoke checks passed")
