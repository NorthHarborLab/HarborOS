"""Run after dotnet publish. Uses only an isolated app directory and loopback fixtures."""
import hashlib
import hmac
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
from urllib.parse import parse_qs, quote, unquote, urlsplit
from xml.etree import ElementTree as ET


class Fixture(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def reply(self, data):
        if not isinstance(data, bytes):
            data = json.dumps(data).encode()
        self.send_response(200)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)


class Secrets(Fixture):
    def do_GET(self):
        assert self.headers["Authorization"] == "Bearer fixture"
        if self.path == "/sdk/v1/secrets":
            self.reply({"items": [{"secretKey": "cloud/json"}, {"secretKey": "raw"}]})
        else:
            key = unquote(self.path.split("/")[-1])
            assert key in ("cloud/json", "raw")
            value = "test-key" if key == "raw" else json.dumps(
                {"accessKeyId": "json-id", "secretAccessKey": "test-key"})
            self.reply({"secretKey": key, "plaintext": value})


class S3(Fixture):
    objects = {}

    def verify(self, data):
        url = urlsplit(self.path)
        stamp = self.headers["x-amz-date"]
        digest = hashlib.sha256(data).hexdigest()
        assert self.headers["x-amz-content-sha256"] == digest
        names = "host;x-amz-content-sha256;x-amz-date"
        headers = "".join(f"{k}:{self.headers[k]}\n" for k in names.split(";"))
        canonical = "\n".join((self.command, url.path, "&".join(sorted(url.query.split("&"))) if url.query else "",
                               headers, names, digest))
        region = "auto" if url.path.startswith("/raw/") else "us-east-1"
        scope = [stamp[:8], region, "s3", "aws4_request"]
        key = b"AWS4test-key"
        for value in scope:
            key = hmac.digest(key, value.encode(), "sha256")
        signed = "\n".join(("AWS4-HMAC-SHA256", stamp, "/".join(scope), hashlib.sha256(canonical.encode()).hexdigest()))
        signature = hmac.digest(key, signed.encode(), "sha256").hex()
        access = "raw-id" if region == "auto" else "json-id"
        assert self.headers["Authorization"] == (
            f"AWS4-HMAC-SHA256 Credential={access}/{'/'.join(scope)}, SignedHeaders={names}, Signature={signature}")
        return unquote(url.path.split("/", 2)[2])

    def do_PUT(self):
        data = self.rfile.read(int(self.headers["Content-Length"]))
        self.objects[self.verify(data)] = data
        self.reply(b"")

    def do_DELETE(self):
        self.objects.pop(self.verify(b""), None)
        self.reply(b"")

    def do_GET(self):
        key = self.verify(b"")
        if key:
            self.reply(self.objects[key])
            return
        query = parse_qs(urlsplit(self.path).query)
        assert query["list-type"] == ["2"]
        prefix = query.get("prefix", [""])[0]
        root = ET.Element("ListBucketResult", xmlns="http://s3.amazonaws.com/doc/2006-03-01/")
        for path, data in self.objects.items():
            if not path.startswith(prefix) or path == prefix:
                continue
            rest = path[len(prefix):]
            if "/" in rest:
                node = ET.SubElement(root, "CommonPrefixes")
                ET.SubElement(node, "Prefix").text = prefix + rest.split("/")[0] + "/"
            else:
                node = ET.SubElement(root, "Contents")
                ET.SubElement(node, "Key").text = path
                ET.SubElement(node, "Size").text = str(len(data))
                ET.SubElement(node, "LastModified").text = "2026-01-01T00:00:00Z"
                ET.SubElement(node, "ETag").text = hashlib.sha256(data).hexdigest()
        self.reply(ET.tostring(root))


def request(method, path, data=None, status=200, user=1):
    headers = {"X-MistyBerry-Account-Id": str(user), "X-MistyBerry-Username": f"user{user}"}
    if data is not None:
        if isinstance(data, bytes):
            headers["Content-Type"] = "application/octet-stream"
        else:
            headers["Content-Type"] = "application/json"
            data = json.dumps(data)
    with socket.socket(socket.AF_UNIX) as sock:
        sock.settimeout(10)
        sock.connect("app.sock")
        conn = http.client.HTTPConnection("localhost")
        conn.sock = sock
        conn.request(method, path, data, headers)
        response = conn.getresponse()
        body = response.read()
        assert response.status == status, (method, path, response.status, body[:500])
        return json.loads(body) if "application/json" in response.getheader("Content-Type", "") else body


def objects(key):
    base = f"/buckets/{key}/"
    request("POST", base + "folders", {"name": "dir"})
    assert request("GET", base + "tree")[0]["id"] == "dir"
    path = "dir/你好 +%#.txt"
    encoded = quote(path)
    entry = request("POST", base + "upload", {"path": path, "contentBase64": "aGVsbG8="})
    assert entry["size"] == "5"
    listing = request("GET", base + "entries?parentId=dir&search=txt&page=1&pageSize=2&sortBy=size&sortOrder=desc")
    assert listing["total"] == 1 and listing["items"][0]["id"] == path
    assert request("GET", base + "text?path=" + encoded)["content"] == "hello"
    request("PUT", base + "text", {"path": path, "content": "new", "version": "bad"}, 409)
    request("PUT", base + "text", {"path": path, "content": "new", "version": entry["version"]})
    assert request("GET", base + "download?path=" + encoded) == b"new"
    request("POST", base + "copy", {"entryId": path, "name": "copy"})
    request("POST", base + "rename", {"path": "copy", "newName": "renamed"})
    assert request("GET", base + "download?path=renamed") == b"new"
    request("POST", base + "upload?path=binary", b"\x00\xff")
    assert request("GET", base + "download?path=binary") == b"\x00\xff"
    request("POST", base + "delete", {"paths": ["dir"]}, 409)
    request("POST", base + "delete", {"paths": ["dir", "binary", "renamed"], "recursive": True})
    assert request("GET", base + "entries")["total"] == 0
    print(key, "object lifecycle passed")


def check(port):
    request("GET", "/status", status=403, user=0)
    assert request("GET", "/status")["status"] == "ok"
    assert request("GET", "/secrets") == ["cloud/json", "raw"]
    assert request("GET", "/profiles")[0]["name"] == "local-oss"
    assert request("GET", "/buckets")["items"][0]["canDelete"]
    request("POST", "/providers/local-oss/test")
    objects("local-oss")
    request("GET", "/buckets/local-oss/download?path=../object-storage.db", status=400)
    Path("local-buckets/local-oss/link").symlink_to("../..")
    request("GET", "/buckets/local-oss/text?path=link/object-storage.db", status=403)
    request("GET", "/buckets/local-oss/entries", status=403, user=2)
    assert len(request("GET", "/accounts")) == 2
    policy = request("GET", "/maintenance-policy")
    request("PUT", "/maintenance-policy", dict(policy, intervalSeconds=3600))
    request("PUT", "/maintenance-policy", policy, 409)
    bucket = request("POST", "/buckets", dict(key="abc", name="Test", maxFileBytes="3", profileName="local-oss"))
    admin = "/buckets/" + bucket["id"]
    updated = request("PUT", admin, dict(bucket, name="Small"))
    assert updated["version"] == "2"
    request("PUT", admin, bucket, 409)
    acl = request("GET", admin + "/permissions")
    acl["rules"].append(dict(accountId="2", accessLevel="write", allowDelete=False))
    request("PUT", admin + "/permissions", acl)
    request("POST", "/buckets/abc/upload?path=x", b"long", 413, 2)
    request("POST", "/buckets/abc/upload?path=x", b"abc", user=2)
    request("GET", "/buckets/abc/text?path=x", status=403, user=2)
    request("PUT", "/buckets/abc/text", {"path": "x", "content": "y"}, 409, 2)
    request("POST", "/buckets/abc/delete", {"path": "x"}, 403, 2)
    request("POST", "/buckets/abc/delete", {"path": "x"})
    request("DELETE", admin + "?version=3")
    for raw in [True, False]:
        provider = request("POST", "/providers", dict(
            name="Remote", key="raw-id" if raw else "remote", kind="cloudflare-r2" if raw else "s3-compatible",
            bucket="raw" if raw else "physical", endpoint=f"http://127.0.0.1:{port}",
            secretReference="raw" if raw else "cloud/json", region="auto" if raw else "us-east-1"))
        api = "/providers/" + provider["id"]
        request("POST", api + "/test")
        provider = request("PUT", api, dict(provider, name="R2" if raw else "MinIO"))
        if not raw:
            bucket = request("POST", "/buckets", dict(name="Data", key="samples", profileName="MinIO"))
            request("DELETE", api + "?version=2", status=409)
            objects("samples")
            assert not S3.objects
            assert request("GET", "/cache-status")["hitCount"] > 0
            assert request("POST", "/cache/clear")["removedCount"] > 0
            request("DELETE", "/buckets/" + bucket["id"])
        request("DELETE", api + "?version=2")
    print("CRUD, permissions, isolation, cache, maintenance, SDK and SigV4 passed")


def main():
    root = Path(__file__).resolve().parents[1]
    binary = root / "bin/Release/net11.0/linux-x64/publish/mistyberry-storage-server"
    with tempfile.TemporaryDirectory(dir=root / "obj", prefix="qa-") as work:
        os.chdir(work)
        with socketserver.UnixStreamServer("sdk", Secrets) as sdk, http.server.HTTPServer(("127.0.0.1", 0), S3) as s3:
            for fixture in (sdk, s3):
                threading.Thread(target=fixture.serve_forever, daemon=True).start()
            env = dict(os.environ, MISTYBERRY_APP_SOCKET="app.sock", MISTYBERRY_APP_DATA_DIR=work,
                       MISTYBERRY_APP_INSTANCE_TOKEN="fixture", MISTYBERRY_KERNEL_SDK_SOCKET="sdk",
                       Logging__LogLevel__Default="Warning", TMPDIR=work, NO_PROXY="127.0.0.1")
            with subprocess.Popen([binary], env=env) as app:
                try:
                    for _ in range(100):
                        if Path("app.sock").exists() or app.poll() is not None:
                            break
                        time.sleep(.05)
                    check(s3.server_port)
                finally:
                    app.terminate()
                    sdk.shutdown()
                    s3.shutdown()
                    os.chdir(root)


if __name__ == "__main__":
    main()
