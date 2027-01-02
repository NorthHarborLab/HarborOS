"""Offline schema fixtures. Set SING_BOX_TEST_BINARY to run the loopback 1.14 integration test."""
from contextlib import closing
import http.client
import http.server
import json
import multiprocessing
import os
from pathlib import Path
import runpy
import select
import socket
import subprocess
import tempfile
import threading
import time
import unittest

SYSTEMD = Path(__file__).resolve().parents[3] / "deploy/systemd"
adapter = runpy.run_path(str(SYSTEMD / "mistyberry-ladder-adapters/sing-box/adapter"))
clash_counters = runpy.run_path(str(SYSTEMD / "mistyberry-ladder-stats"))["clash_counters"]
REAL_BINARY = os.getenv("SING_BOX_TEST_BINARY")
NODE = "1" * 32
UUID = "c583b28a-1dba-4450-bb3d-f6bbd16c1c72"


def fixture():
    policy = {
        "mistyberry-ladder-engine": "sing-box", "mistyberry-ladder-schema": 1, "mode": "rule",
        "allow-lan": False, "tun": {"enable": False}, "mixed-port": 20171, "ipv6": False,
        "external-controller-unix": "/run/mistyberry-ladder/control.sock",
        "dns": {"enable": True, "ipv6": False, "nameserver": ["223.5.5.5"], "enhanced-mode": "redir-host"},
        "rule-providers": {},
        "proxies": [{"type": "vless", "server": "127.0.0.1", "port": 443, "uuid": UUID, "name": NODE,
                     "tls": True, "servername": "test.invalid", "client-fingerprint": "chrome",
                     "network": "tcp", "udp": True, "flow": "xtls-rprx-vision", "packet-encoding": "xudp",
                     "reality-opts": {"public-key": "hddO3FevBkod415iZCr0-eM6Q01J3OLAcOmRmZPZNzY",
                                      "short-id": "cafe"}}],
        "proxy-groups": [
            {"name": "Auto", "type": "url-test", "proxies": [NODE], "interval": 30,
             "url": adapter["TEST_URL"], "empty-fallback": "REJECT"},
            {"name": "__ladder_0", "type": "fallback", "proxies": [NODE], "hidden": True,
             "use": ["__ladder_1"], "empty-fallback": "REJECT"},
            {"name": "__ladder_2", "type": "fallback", "proxies": ["Auto", NODE], "hidden": True,
             "use": ["__ladder_1"], "empty-fallback": "REJECT"}],
        "proxy-providers": {"__ladder_1": {"type": "inline", "payload": [{"name": "REJECT", "type": "reject"}],
                                           "health-check": {"enable": False}}},
        "rules": ["PROCESS-NAME,sshd,DIRECT", "DOMAIN-SUFFIX,blocked.invalid,REJECT",
                  "PROCESS-PATH,/bin/example,__ladder_0", "PROCESS-PATH,/bin/example,REJECT",
                  "AND,((DST-PORT,8080-8082/9090),(NOT,((DOMAIN,example.org)))),DIRECT",
                  "MATCH,__ladder_2", "MATCH,REJECT"],
    }
    return policy


class PolicyTest(unittest.TestCase):
    def test_vless_reality_auto_locked_and_logical_routes(self):
        result = adapter["translate"](fixture(), 20000, "test")
        self.assertEqual(result["inbounds"][0]["listen"], "127.0.0.1")
        self.assertEqual(result["outbounds"][0]["tls"]["reality"]["short_id"], "cafe")
        self.assertEqual(result["outbounds"][-1]["type"], "urltest")
        rules = result["route"]["rules"]
        self.assertEqual(rules[1]["action"], "reject")
        self.assertEqual(rules[2]["outbound"], NODE)
        self.assertEqual(rules[4]["rules"][0]["port_range"], ["8080:8082", "9090:9090"])
        self.assertTrue(rules[4]["rules"][1]["invert"])
        self.assertEqual(rules[-1]["outbound"], "Auto")
        self.assertEqual(result["dns"]["strategy"], "ipv4_only")

    def test_unknown_or_lossy_features_fail_closed(self):
        for key, value in (("mistyberry-ladder-schema", 2), ("mistyberry-ladder-engine", "xray"),
                           ("tun", {"enable": True}), ("allow-lan", True),
                           ("proxies", [{"type": "vmess"}]), ("rules", ["DOMAIN,a.org,DIRECT"]),
                           ("rules", ["GEOIP,CN,DIRECT", "MATCH,REJECT"]),
                           ("dns", {"enable": True, "nameserver": ["1.1.1.1"], "fallback": ["8.8.8.8"]})):
            with self.subTest(key=key), self.assertRaises(ValueError):
                adapter["translate"]({**fixture(), key: value}, 20000, "test")
        for field in ("ws-opts", "grpc-opts", "unsupported"):
            policy = fixture()
            policy["proxies"][0][field] = {}
            with self.assertRaises(ValueError):
                adapter["translate"](policy, 20000, "test")
        policy = fixture()
        policy["proxy-providers"]["__ladder_1"]["payload"] = [{"name": "DIRECT", "type": "direct"}]
        with self.assertRaises(ValueError):
            adapter["translate"](policy, 20000, "test")
        policy = fixture()
        other = "2" * 32
        policy["proxies"].append({**policy["proxies"][0], "name": other})
        policy["proxy-groups"][-1]["proxies"].append(other)
        with self.assertRaises(ValueError):
            adapter["translate"](policy, 20000, "test")

    def test_control_is_allowlisted(self):
        self.assertTrue(adapter["allowed"](f"DELETE /connections/{UUID}"))
        self.assertTrue(adapter["allowed"](f"GET /proxies/{NODE}/delay?timeout=3000&"
                                           "url=https%3A%2F%2Fwww.gstatic.com%2Fgenerate_204&expected=204"))
        for line in ("DELETE /connections", "GET /logs?level=debug&foo=x", "POST /configs",
                     f"GET /proxies/{NODE}/delay?timeout=3000&url=http://localhost"):
            self.assertFalse(adapter["allowed"](line))


def free_port():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def unix_request(path, target):
    with socket.socket(socket.AF_UNIX) as sock:
        sock.settimeout(3)
        sock.connect(path)
        sock.sendall(f"GET {target} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n".encode())
        with http.client.HTTPResponse(sock) as response:
            response.begin()
            return response.status, response.read()


def run_adapter(*args):
    adapter["execute"](*args)


class LocalTarget(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        self.send_response(200)
        self.end_headers()
        self.wfile.write(b"local destination")

    def log_message(self, *args):
        pass


@unittest.skipUnless(REAL_BINARY, "set SING_BOX_TEST_BINARY to a trusted sing-box 1.14 executable")
class BinaryTest(unittest.TestCase):
    def test_real_config(self):
        with tempfile.TemporaryDirectory() as cache:
            self.assertEqual(adapter["execute"]("check", fixture(), cache, "", REAL_BINARY), 0)
            policy = fixture()
            policy["dns"].update({"nameserver": ["1.1.1.1", "223.5.5.5"], "enhanced-mode": "fake-ip",
                                  "proxy-server-nameserver": ["223.5.5.5"], "nameserver-policy": {}})
            self.assertEqual(adapter["execute"]("check", policy, cache, "", REAL_BINARY), 0)
            self.assertFalse(os.listdir(cache))

    def test_vless_forwarding_rejection_and_controller(self):
        with tempfile.TemporaryDirectory() as cache, http.server.HTTPServer(("127.0.0.1", 0), LocalTarget) as target:
            threading.Thread(target=target.serve_forever, daemon=True).start()
            self.addCleanup(target.shutdown)
            server_port = free_port()
            target_port = target.server_port
            # The local VLESS peer permits only the local target, including during URL tests.
            peer_config = {
                "inbounds": [{"type": "vless", "listen": "127.0.0.1", "listen_port": server_port,
                              "tag": "peer", "users": [{"uuid": UUID}]}],
                "outbounds": [{"type": "direct", "tag": "local"}],
                "route": {"rules": [{"domain": ["peer-only.invalid", "blocked.invalid"], "port": [target_port],
                                     "action": "route", "outbound": "local", "override_address": "127.0.0.1"},
                                    {"inbound": "peer", "action": "reject"}]},
            }
            with subprocess.Popen([REAL_BINARY, "run", "-D", cache, "-c", "stdin"], stdin=subprocess.PIPE,
                                  stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) as peer:
                with peer.stdin:
                    peer.stdin.write(json.dumps(peer_config).encode())
                try:
                    adapter["wait_for_controller"](peer, server_port)
                    self.check_running(cache, server_port, target_port)
                finally:
                    peer.terminate()

    def check_running(self, cache, server_port, target_port):
        policy = fixture()
        policy["dns"]["enable"] = False
        policy["mixed-port"] = free_port()
        policy["proxies"] = [{"type": "vless", "name": NODE, "server": "127.0.0.1",
                              "port": server_port, "uuid": UUID}]
        policy["rules"] = ["DOMAIN,blocked.invalid,REJECT", "MATCH,__ladder_2", "MATCH,REJECT"]
        control = str(Path(cache) / "control.sock")
        process = multiprocessing.get_context("spawn").Process(
            target=run_adapter, args=("run", policy, cache, control, REAL_BINARY))
        process.start()
        try:
            for _ in range(150):
                if Path(control).is_socket() or not process.is_alive():
                    break
                time.sleep(.05)
            self.assertEqual(unix_request(control, "/configs")[0], 403)
            self.assertIn(b"sing-box", unix_request(control, "/version")[1])
            self.assertIn(NODE, json.loads(unix_request(control, "/proxies")[1])["proxies"])
            with socket.socket(socket.AF_UNIX) as logs:
                logs.settimeout(3)
                logs.connect(control)
                logs.sendall(b"GET /logs?level=debug HTTP/1.1\r\nHost: localhost\r\n\r\n")
                for _ in range(5):
                    with closing(http.client.HTTPConnection("127.0.0.1", policy["mixed-port"], timeout=3)) as proxy:
                        proxy.request("GET", f"http://peer-only.invalid:{target_port}/")
                        self.assertEqual(proxy.getresponse().read(), b"local destination")
                    if select.select([logs], [], [], .1)[0]:
                        break
                with http.client.HTTPResponse(logs) as stream:
                    stream.begin()
                    self.assertEqual(stream.status, 200)
                    entry = json.loads(stream.readline())
                    self.assertTrue(entry["payload"])
                    self.assertIn(entry["type"], ("debug", "info", "warning", "error"))
            counters = clash_counters(control)
            self.assertGreater(counters["download"], 0)
            self.assertGreater(counters["upload"], 0)
            self.assertIn(f":{process.pid}:", counters["generation"])
            with closing(http.client.HTTPConnection("127.0.0.1", policy["mixed-port"], timeout=3)) as proxy:
                proxy.request("GET", f"http://blocked.invalid:{target_port}/")
                try:
                    self.assertNotEqual(proxy.getresponse().status, 200)
                except (http.client.RemoteDisconnected, ConnectionResetError):
                    pass
        finally:
            process.terminate()
            process.join(5)
        self.assertFalse(process.is_alive())
        self.assertFalse(Path(control).exists())


if __name__ == "__main__":
    unittest.main()
