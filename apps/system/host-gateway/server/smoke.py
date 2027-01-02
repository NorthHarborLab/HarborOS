"""Exercise the published Native AOT app over a private UDS with a loopback upstream."""
import http.client
import http.server
import json
import os
from pathlib import Path
import socket
import socketserver
import sqlite3
import subprocess
import tempfile
import threading
import time

ROOT = Path(__file__).resolve().parent
BINARY = ROOT / "bin/Release/net11.0/linux-x64/publish/mistyberry-gateway-server"


class Upstream(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        self.send_response(204)
        self.end_headers()


class Kernel(http.server.BaseHTTPRequestHandler):
    commands = []
    audits = []
    deny = True

    def log_message(self, *args):
        pass

    def reply(self, status, body):
        raw = json.dumps(body).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

    def do_GET(self):
        assert self.path == "/sdk/v1/secrets"
        assert self.headers["Authorization"] == "Bearer test"
        if self.deny:
            self.reply(403, {"code": "denied", "message": "test"})
        else:
            self.reply(200, {"items": [{"secretKey": "dns/key", "name": "DNS",
                                       "category": "app", "description": "", "updatedAtMs": 42}]})

    def do_POST(self):
        if self.headers.get("Transfer-Encoding") == "chunked":
            body = bytearray()
            while length := int(self.rfile.readline(), 16):
                body.extend(self.rfile.read(length))
                self.rfile.readline()
            self.rfile.readline()
        else:
            body = self.rfile.read(int(self.headers["Content-Length"]))
        data = json.loads(body)
        if self.path == "/sdk/v1/audit":
            self.audits.append(data)
            self.reply(403, {"code": "denied", "message": "test"})
        else:
            assert self.path == "/sdk/v1/host/exec"
            self.commands.append(data)
            self.reply(200, {"exitCode": 1, "stdout": "", "stderr": "test", "timedOut": False})


def check(path, method="GET", data=None, expected=200, caller=True, sudo=False):
    headers = {"Content-Type": "application/json", "Accept-Language": "en-US"}
    if caller:
        headers["X-MistyBerry-Account-Id"] = "17"
    if sudo:
        headers["X-MistyBerry-Sudo-Active"] = "1"
    with socket.socket(socket.AF_UNIX) as sock:
        sock.settimeout(10)
        sock.connect("app.sock")
        client = http.client.HTTPConnection("localhost")
        client.sock = sock
        client.request(method, path, json.dumps(data) if data is not None else None, headers)
        response = client.getresponse()
        raw = response.read()
        assert response.status == expected, (method, path, response.status, raw[:250])
        return json.loads(raw)


def exercise(upstream):
    check("/overview", expected=403, caller=False)
    overview = check("/status")
    assert overview["sites"] == [] and overview["secretOptions"] == []
    Kernel.deny = False
    assert check("/overview")["secretOptions"] == [{"reference": "dns/key", "label": "DNS", "path": "dns/key"}]
    print("Engines", overview["builtinVersion"], overview["nginxVersion"], overview["caddyVersion"])
    site = dict(name="Demo", domain="Example.test", listenPort=8181, upstreamUrl=upstream,
                domainAliases=["alias.test"], allowCidrs=["127.0.0.1/32"],
                routes=[dict(pathPrefix="/api", upstreams=[upstream], stripPrefix=True)])
    for key, value in [("listenPort", 8081), ("domain", "bad;example"), ("upstreamUrl", "file:///")]:
        check("/sites", "POST", {**site, key: value}, 400)
    saved = check("/sites", "POST", site)
    assert saved["enabled"] and saved["domain"] == "example.test" and saved["version"] == 1
    sid = saved["id"]
    for other, code in [({"domain": "alias.test"}, "gateway_site_exists"),
                        ({"domain": "tls.test", "enableTls": True}, "gateway_port_protocol_conflict")]:
        assert check("/sites", "POST", {**site, **other}, 409)["code"] == code
    check("/sites/" + sid, "PUT", {**site, "version": 1})
    check("/sites/" + sid, "PUT", saved, 409)
    check("/sites/" + sid + "?version=1", "DELETE", expected=409)
    probe = check("/routes/" + sid + "/probe", "POST")
    assert probe["healthy"] and probe["statusCode"] == 204
    assert check("/sites")["items"][0]["lastHealthStatus"].startswith("healthy:")
    legacy = check("/routes", "POST", dict(name="Old", domain="old.test", pathPrefix="/v1",
                                          upstreamUrl=upstream, tlsMode="none", enabled=False), 201)
    route = "/routes/" + legacy["id"]
    assert check(route, "PUT", {**legacy, "name": "changed"})["name"] == "changed"
    assert len(check("/routes")["items"]) == 2
    for engine in ["nginx", "caddy", "builtin"]:
        preview = check("/render-config", "POST", {"engine": engine})
        assert preview == check("/config-preview?engine=" + engine)
        assert preview["activeSiteCount"] == 1 and "old.test" not in preview["content"]
        assert upstream in preview["content"]
        if engine != "builtin":
            assert check("/apply", "POST", {"engine": engine}, 403)["code"] == "sudo_elevation_required"
        else:
            assert "1/1" in check("/apply", "POST", {"engine": engine})["message"]
    assert not Kernel.commands
    assert [audit["outcome"] for audit in Kernel.audits] == ["denied", "denied", "probe_only"]
    if overview["nginxInstalled"]:
        result = check("/apply", "POST", {"engine": "nginx"}, sudo=True)
        assert not result["applied"] and not result["reloaded"]
        assert len(Kernel.commands) == 1 and Kernel.commands[0]["arguments"][:2] == ["-t", "-c"]
        assert Kernel.audits[-1]["outcome"] == "failed"
    check(route, "PUT", {**check(route), "enabled": True})
    assert "location / { return 404; }" in check("/config-preview?engine=nginx")["content"]
    check(route, "DELETE")
    cert = check("/certificates/self-signed", "POST", dict(name="test", domains=["example.test", "127.0.0.1"]))
    assert len(cert["domains"]) == 2 and "privateKeyPem" not in cert
    prefix = Path("tls") / (cert["id"] + "-" + cert["thumbprintSha256"])
    assert prefix.with_suffix(".key").stat().st_mode & 0o077 == 0
    cert2 = check("/certificates/import", "POST", dict(name="copy",
                  certificatePem=prefix.with_suffix(".crt").read_text(),
                  privateKeyPem=prefix.with_suffix(".key").read_text()))
    assert cert2["thumbprintSha256"] == cert["thumbprintSha256"]
    check("/certificates/" + cert2["id"] + "?version=1", "DELETE")
    key = "/certificates/" + cert["id"]
    check(key + "/renewal", "PUT", {"autoRenew": True, "renewBeforeDays": 12, "version": 1})
    assert check(key + "/renew", "POST", {"version": 2})["version"] == 3
    tls = check("/sites/" + sid, "PUT", {**site, "version": 2, "enableTls": True, "certificateId": cert["id"]})
    assert tls["certificateName"] == "test"
    assert check(key + "?version=3", "DELETE", expected=409)["code"] == "gateway_certificate_in_use"
    assert "ssl_certificate_key" in check("/config-preview?engine=nginx")["content"]
    check("/sites/" + sid + "?version=3", "DELETE")
    check(key + "?version=3", "DELETE")
    assert not list(Path("tls").glob("*.key"))
    schedule = check("/renewal-schedule")
    updated = check("/renewal-schedule", "PUT", {**schedule, "enabled": True})
    assert check("/renewal-schedule") == updated
    check("/renewal-schedule", "PUT", schedule, 409)
    with sqlite3.connect("host-gateway.db") as db:
        assert db.execute("pragma integrity_check").fetchone() == ("ok",)
    print("Native gateway smoke checks passed")


with tempfile.TemporaryDirectory(dir=ROOT / "obj", prefix="gw") as temp:
    os.chdir(temp)
    with (http.server.HTTPServer(("127.0.0.1", 0), Upstream) as upstream,
          socketserver.UnixStreamServer("sdk.sock", Kernel) as sdk):
        threading.Thread(target=sdk.serve_forever, daemon=True).start()
        threading.Thread(target=upstream.serve_forever, daemon=True).start()
        env = dict(os.environ, MISTYBERRY_APP_SOCKET="app.sock", MISTYBERRY_APP_DATA_DIR=temp,
                   MISTYBERRY_APP_INSTANCE_TOKEN="test", MISTYBERRY_KERNEL_SDK_SOCKET="sdk.sock",
                   Logging__LogLevel__Default="Warning")
        with subprocess.Popen([BINARY], env=env) as server:
            try:
                for _ in range(100):
                    if Path("app.sock").exists():
                        break
                    time.sleep(0.05)
                exercise(f"http://127.0.0.1:{upstream.server_port}")
            finally:
                server.terminate()
                upstream.shutdown()
                sdk.shutdown()
                os.chdir(ROOT)
