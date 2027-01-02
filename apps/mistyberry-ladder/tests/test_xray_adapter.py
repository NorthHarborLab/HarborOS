"""Offline policy tests. Set XRAY_TEST_BINARY to exercise a locally verified release."""
import json
import os
import runpy
import socket
import subprocess
import sys
import tempfile
import time
import unittest
from pathlib import Path

ADAPTER = Path(__file__).resolve().parents[3] / "deploy/systemd/mistyberry-ladder-adapters/xray/adapter"
MODULE = runpy.run_path(str(ADAPTER))
BINARY = os.environ.get("XRAY_TEST_BINARY")
COMPILE = MODULE["compile_config"]


def fixture():
    proxy = {
        "type": "vless", "server": "127.0.0.1", "port": 443, "network": "tcp", "tls": True,
        "flow": "xtls-rprx-vision", "uuid": "11111111-1111-4111-8111-111111111111",
        "servername": "example.test", "client-fingerprint": "chrome",
        "reality-opts": {"short-id": "0011", "public-key": "AQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQE"}
    }
    return {
        "mistyberry-ladder-schema": 1, "mistyberry-ladder-engine": "xray", "mode": "rule",
        "allow-lan": False, "mixed-port": 20171, "tun": {"enable": False},
        "dns": {"enable": True, "nameserver": ["1.1.1.1"], "enhanced-mode": "fake-ip"},
        "proxies": [dict(proxy, name=n) for n in ("one", "two", "three")],
        "proxy-groups": [
            {"name": "Auto", "type": "url-test", "proxies": ["one", "two", "three"]},
            {"name": "primary", "type": "fallback", "proxies": ["one", "Auto", "two", "three"], "use": ["deny"]},
            {"name": "locked", "type": "fallback", "proxies": ["one"], "use": ["deny"]},
        ],
        "proxy-providers": {"deny": {"type": "inline", "payload": [{"name": "REJECT", "type": "reject"}]}},
        "rules": ["PROCESS-NAME,sshd,DIRECT", "PROCESS-PATH,/opt/test,locked",
                  "DOMAIN-SUFFIX,ads.example,REJECT", "IP-CIDR,127.0.0.0/8,DIRECT",
                  "MATCH,primary", "MATCH,REJECT"],
    }


class AdapterTests(unittest.TestCase):
    def test_ordered_rules_and_explicit_fallback(self):
        config = COMPILE(fixture())
        self.assertEqual(config["outbounds"][0]["protocol"], "blackhole")
        self.assertEqual(config["inbounds"][0]["listen"], "127.0.0.1")
        self.assertEqual(config["inbounds"][0]["protocol"], "mixed")
        rules = config["routing"]["rules"]
        self.assertEqual(rules[1]["outboundTag"], "proxy-0-")
        self.assertEqual(rules[2]["domain"], ["domain:ads.example"])
        fallback, primary = config["routing"]["balancers"]
        self.assertEqual(primary["selector"], ["proxy-0-"])
        self.assertEqual(fallback["selector"], ["proxy-1-", "proxy-2-"])
        self.assertEqual(fallback["fallbackTag"], "REJECT")
        self.assertEqual(rules[-2]["balancerTag"], primary["tag"])
        self.assertEqual(rules[-3]["inboundTag"], [primary["fallbackTag"]])

    def test_unsupported_policies_fail_closed(self):
        for override in [{"allow-lan": True}, {"tun": {"enable": True}}, {"mistyberry-ladder-engine": "unknown"},
                         {"dns": {"nameserver-policy": {"test": ["1.1.1.1"]}}},
                         {"rules": ["GEOIP,CN,DIRECT", "MATCH,Auto"]},
                         {"rules": ["RULE-SET,ads,REJECT", "MATCH,Auto"]},
                         {"rules": ["GEOSITE,cn,DIRECT", "MATCH,Auto"]}, {"rules": ["UID,1000,REJECT", "MATCH,Auto"]},
                         {"rules": ["DOMAIN,example.test,DIRECT"]}, {"proxies": [{"type": "trojan", "name": "one"}]}]:
            with self.subTest(override=override), self.assertRaises(ValueError):
                COMPILE({**fixture(), **override})

    def test_cached_geo_release_without_active_geo_rules_is_inert(self):
        policy = fixture()
        policy["mistyberry-ladder-geo"] = {"version": "cached"}
        policy["rule-providers"] = {"ads": {"type": "file", "path": "site.dat"}}
        self.assertEqual(COMPILE(policy), COMPILE(fixture()))

    def test_explicit_direct_fallback_waits_for_unknown_members(self):
        policy = fixture()
        policy["proxy-providers"]["allow"] = {"type": "inline", "payload": [{"name": "DIRECT", "type": "direct"}]}
        policy["proxy-groups"][1]["use"] = ["allow"]
        routing = COMPILE(policy)["routing"]
        guard, auto, primary = routing["balancers"]
        self.assertEqual(guard["strategy"]["type"], "random")
        self.assertEqual(guard["selector"], primary["selector"] + auto["selector"])
        self.assertEqual(guard["fallbackTag"], "DIRECT")
        self.assertEqual(auto["fallbackTag"], "next-" + guard["tag"])
        self.assertEqual(routing["rules"][1]["outboundTag"], "proxy-0-")

    @unittest.skipUnless(BINARY, "Requires XRAY_TEST_BINARY")
    def test_real_core_configuration(self):
        result = subprocess.run([BINARY, "run", "-test", "-format", "json", "-config", "stdin:"],
                                input=json.dumps(COMPILE(fixture())), capture_output=True, text=True, timeout=8)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    @unittest.skipUnless(BINARY, "Requires XRAY_TEST_BINARY")
    def test_mixed_port_local_http_version_and_termination(self):
        policy = fixture()
        # No upstream proxies or observatory are needed for a loopback traffic test.
        policy.update(proxies=[], rules=["IP-CIDR,127.0.0.0/8,DIRECT", "MATCH,REJECT"])
        policy["proxy-groups"] = []
        with socket.socket() as reservation:
            reservation.bind(("127.0.0.1", 0))
            port = policy["mixed-port"] = reservation.getsockname()[1]
        with tempfile.TemporaryDirectory() as temp:
            path = str(Path(temp) / "control.sock")
            script = """import runpy, sys, json
run = runpy.run_path(sys.argv[1])['supervise']
run.__globals__['XRAY'] = sys.argv[2]
sys.exit(run(json.load(sys.stdin), sys.argv[3]))
"""
            process = subprocess.Popen([sys.executable, "-I", "-c", script, str(ADAPTER), BINARY, path],
                                       stdin=subprocess.PIPE, text=True)
            try:
                with process.stdin:
                    process.stdin.write(json.dumps(COMPILE(policy)))
                deadline = time.monotonic() + 5
                while not os.path.exists(path) and process.poll() is None and time.monotonic() < deadline:
                    time.sleep(0.03)
                with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as client:
                    client.settimeout(2)
                    client.connect(path)
                    client.sendall(b"GET /version HTTP/1.0\r\n\r\n")
                    response = client.makefile("rb").read()
                    self.assertIn(b"200 OK", response)
                    self.assertIn(b"Xray ", response)
                with socket.socket() as target:
                    target.bind(("127.0.0.1", 0))
                    target.settimeout(3)
                    target.listen()
                    with socket.create_connection(("127.0.0.1", port), 3) as mixed:
                        dest = f"127.0.0.1:{target.getsockname()[1]}".encode()
                        mixed.sendall(b"CONNECT " + dest + b" HTTP/1.1\r\nHost: " + dest + b"\r\n\r\n")
                        self.assertIn(b"200", mixed.recv(2048))
                        mixed.sendall(b"Ladder test")
                        with target.accept()[0] as endpoint:
                            endpoint.settimeout(3)
                            self.assertEqual(endpoint.recv(11, socket.MSG_WAITALL), b"Ladder test")
            finally:
                process.terminate()
                self.assertEqual(process.wait(timeout=5), 0)
            self.assertFalse(os.path.exists(path))


if __name__ == "__main__":
    unittest.main()
