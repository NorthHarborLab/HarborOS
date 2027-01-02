"""Run API integration checks against the published Linux executable in a temporary home."""
import base64
import http.client
import io
import json
import os
from pathlib import Path
import socket
import sqlite3
import subprocess
import tempfile
import time
import urllib.parse
import zipfile

server = Path(__file__).resolve().parents[1] / "server"
binary = server / "bin/Release/net11.0/linux-x64/publish/mistyberry-files-server"


def call(method, route, body=None, *, status=200, account=1, elevated=False, byte_range=None, **query):
    headers = {"X-MistyBerry-Account-Id": str(account), "X-MistyBerry-Username": "test-not-in-passwd",
               "X-MistyBerry-Sudo-Active": "1" if elevated else "0"}
    if byte_range:
        headers["Range"] = byte_range
    if isinstance(body, bytes):
        headers["Content-Type"] = "application/octet-stream"
    elif body is not None:
        headers["Content-Type"] = "application/json"
        body = json.dumps(body)
    with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as sock:
        sock.settimeout(10)
        sock.connect(str(uds))
        conn = http.client.HTTPConnection("localhost")
        conn.sock = sock
        conn.request(method, "/" + route + "?" + urllib.parse.urlencode(query), body, headers)
        response = conn.getresponse()
        data = response.read()
        assert response.status == status, (method, route, response.status, data[:300])
        if "application/json" in response.getheader("Content-Type", ""):
            return json.loads(data)
        return data


def get(route, **query):
    return call("GET", route, **query)


def post(route, **body):
    return call("POST", route, body)


def wait_job(kind, job, expected="completed"):
    for _ in range(100):
        job = get(kind + "/jobs/" + job["id"])
        if job["status"] != "running":
            assert job["status"] == expected, job
            return job
        time.sleep(.03)
    raise AssertionError(job)


def exercise():
    get("places", account=0, status=403)
    assert get("places")["homePath"] == str(home)
    get("entries", path=tmp, status=403)
    get("entries", path=tmp, sudo="true", status=403)
    assert get("entries", path=tmp, sudo="true", elevated=True)["currentPath"] == str(tmp)
    (home / "link").symlink_to(tmp)
    get("entries", path=home / "link", status=403)
    call("PUT", "content", {"path": str(home / "link" / "bad"), "content": "x"}, status=403)
    assert not (tmp / "bad").exists()
    a = post("directories", parentPath=str(home), name="alpha")["path"]
    b = post("directories", parentPath=str(home), name="beta")["path"]
    assert len(get("tree", path=home)) == 2
    path = a + "/test.txt"
    text = call("PUT", "content", {"path": path, "content": "hello"})
    assert get("content", path=path)["content"] == "hello"
    call("PUT", "content", {"path": path, "content": "bad", "expectedSha256": "wrong"}, status=409)
    assert get("properties", path=path)["entry"]["sizeBytes"] == 5
    assert post("permissions", path=path, unixMode=384)["entry"]["modeOctal"] == "0600"
    assert post("permissions", path=path, readOnly=True)["entry"]["isReadOnly"]
    assert not post("permissions", path=path, readOnly=False)["entry"]["isReadOnly"]
    assert post("calculate-size", path=a)["totalBytes"] == 5
    assert post("copy", sourcePaths=[path], destinationDirectory=b)["affectedCount"] == 1
    copy = post("rename", path=b + "/test.txt", newName="moved.txt")["path"]
    moved = post("move", sourcePaths=[copy], destinationDirectory=str(home))["targetPaths"][0]
    job = post("delete", paths=[moved], permanent=False)
    assert get("delete-jobs/" + job["id"])["status"] == "succeeded"
    assert get("delete-jobs")["total"] == 1
    assert post("trash/restore", snapshot=get("trash")["snapshot"])["restoredCount"] == 1
    post("delete", paths=[moved])
    assert post("trash/purge", ids=[get("trash")["items"][0]["id"]])["deletedCount"] == 1
    assert get("trash")["total"] == 0
    new = post("copy", sourcePaths=[path], destinationDirectory=a, conflictPolicy="rename")["targetPaths"][0]
    assert new.endswith(" (副本).txt")
    assert post("delete", paths=[new], permanent=True)["deletedCount"] == 1
    assert get("trash")["total"] == 0
    policy = get("trash/policy")
    policy.update(retentionDays=7, scheduleKind="interval")
    call("PUT", "trash/policy", policy)
    assert get("trash/policy")["retentionDays"] == 7
    call("PUT", "trash/policy", policy, status=409)

    (Path(a) / ".gitignore").write_text("*.log\n")
    (Path(a) / "ignored.log").write_text("secret")
    root = post("index/scan", rootPath=str(home))
    assert root["ignoredEntries"] >= 1
    assert get("search", query="ignored")["total"] == 0
    assert get("index/search", query="test", extension=".txt")["total"] == 1
    assert post("index/sizes", paths=[a])["items"][0]["sizeBytes"] == 11
    assert get("entries", sortBy="size", sortOrder="desc", pageSize=1)["items"][0]["path"] == a
    assert get("entries", sortBy="size", sortOrder="asc", pageSize=1)["items"][0]["path"] == b
    assert get("index/status", account=2)["totalEntries"] == 0
    db = get("index/status")["databasePath"]
    old = home / ".mistyberry/local-file-index.db"
    with sqlite3.connect(db) as source, sqlite3.connect(old) as dest:
        source.backup(dest)
    before = old.read_bytes(), old.stat().st_mtime_ns
    assert get("index/status", account=2)["totalEntries"] > 0
    assert get("index/search", account=2, query="test")["total"] == 1
    call("DELETE", "index/roots", rootPath=home, account=2)
    assert get("index/status", account=2)["totalEntries"] == 0
    call("PUT", "index/ignore-rules", {"ignoreRules": "*.txt", "respectGitignore": False})
    post("index/scan", rootPath=a)
    assert get("search", query="test")["total"] == 0
    call("POST", "delete", {"paths": [str(old)]}, status=403)
    call("PUT", "content", {"path": str(old), "content": "x"}, status=403)
    assert (old.read_bytes(), old.stat().st_mtime_ns) == before
    post("index/scan", rootPath=b, watchEnabled=True)
    (Path(b) / "changed.md").write_text("watch")
    for _ in range(20):
        if get("search", query="changed.md")["total"]:
            break
        time.sleep(.03)
    else:
        raise AssertionError("watch did not refresh")
    call("DELETE", "index/roots", rootPath=b)
    print("Identity, filesystem, trash, index and read-only fallback passed")

    unused = post("uploads", directoryPath=a, relativePath="unused", totalBytes=0)
    assert call("DELETE", "uploads/" + unused["sessionId"])["aborted"]
    get("uploads/" + unused["sessionId"], status=404)
    call("POST", "uploads", {"directoryPath": a, "relativePath": "../outside", "totalBytes": 4}, status=400)
    session = post("uploads", directoryPath=a, relativePath="sub/movie.mp4", totalBytes=5, chunkSizeBytes=3)
    url = "uploads/" + session["sessionId"]
    get(url, account=2, status=404)
    call("PUT", url + "/parts/2", b"de")
    call("POST", url + "/complete", status=409)
    call("PUT", url + "/parts/1", {"dataBase64": base64.b64encode(b"abc").decode()})
    assert sorted(get(url)["uploadedParts"]) == [1, 2]
    movie = post(url + "/complete")["targetPath"]
    for kind in ("media", "download"):
        ticket = post(kind + "-tickets", path=movie)
        stream = kind + "/" + ticket["ticket"]
        get(stream, account=2, status=404)
        assert get(stream, byte_range="bytes=1-3", status=206) == b"bcd"
    archive = post("download-tickets", paths=[a, b])
    with zipfile.ZipFile(io.BytesIO(get("download/" + archive["ticket"]))) as z:
        assert z.read("alpha/test.txt") == b"hello"
    for fmt in ("zip", "tar", "tar.gz"):
        target = str(home / ("data." + fmt))
        wait_job("archives", post("archives/compress", sourcePaths=[a], targetPath=target, format=fmt))
        assert get("archives/entries", path=target)["totalEntries"] >= 4
        out = home / ("extract-" + fmt)
        wait_job("archives", post("archives/extract", archivePath=target, targetDirectory=str(out)))
        assert (out / "alpha/sub/movie.mp4").read_bytes() == b"abcde"
    with zipfile.ZipFile(home / "bad.zip", "w") as z:
        z.writestr("../escaped", "bad")
    wait_job("archives", post("archives/extract", archivePath=str(home / "bad.zip"), targetDirectory=b), "failed")
    assert not (home / "escaped").exists()
    cancel = post("archives/compress", sourcePaths=[a], targetPath=str(home / "cancel.zip"))
    assert post("archives/jobs/" + cancel["id"] + "/cancel")["id"] == cancel["id"]
    print("Both upload formats, range responses, streamed ZIP, archives and traversal checks passed")

    assert get("buckets") == []
    bucket = data / "buckets/demo"
    bucket.mkdir(parents=True)
    assert get("buckets")[0]["key"] == "demo"
    wait_job("buckets", post("buckets/from-local", targetBucketKey="demo", localPaths=[path]))
    entry = get("buckets/entries", bucketKey="demo")["items"][0]
    assert get("buckets/text", bucketKey="demo", entryId=entry["id"])["content"] == "hello"
    call("PUT", "buckets/text", {"bucketKey": "demo", "entryId": entry["id"], "version": entry["version"], "content": "changed"})
    wait_job("buckets", post("buckets/to-local", sourceBucketKey="demo", entryIds=[entry["id"]], targetLocalDirectory=b))
    assert (Path(b) / "test.txt").read_text() == "changed"
    folder = post("buckets/directories", bucketKey="demo", name="dir")
    assert get("buckets/tree", bucketKey="demo")[0]["id"] == folder["id"]
    up = post("buckets/uploads", bucketKey="demo", parentId=folder["id"], relativePath="data.txt", totalBytes=3)
    assert up["totalParts"] == 1
    url = "uploads/" + up["sessionId"]
    call("PUT", url + "/parts/1", b"xyz")
    obj = post(url + "/complete")
    assert get("buckets/stat", bucketKey="demo", entryId=obj["id"])["name"] == "data.txt"
    obj = post("buckets/rename", bucketKey="demo", entryId=obj["id"], name="renamed.txt", version=obj["version"])
    copied = post("buckets/copy", bucketKey="demo", entryId=obj["id"], name="copy.txt", version=obj["version"])
    moved = post("buckets/move", bucketKey="demo", entryIds=[copied["id"]], targetParentId=folder["id"])
    ticket = post("buckets/download-tickets", bucketKey="demo", entryIds=[moved[0]["id"]])
    assert get("download/" + ticket["ticket"]) == b"xyz"
    assert post("buckets/delete", bucketKey="demo", entryIds=[folder["id"]], recursive=True)["deletedCount"] == 1
    assert not (bucket / "dir").exists()
    print("Bucket browsing, writing and transfers passed")


with tempfile.TemporaryDirectory(dir=server / "obj") as work:
    tmp = Path(work)
    home, data, uds = tmp / "home", tmp / "data", tmp / "app.sock"
    home.mkdir()
    env = dict(os.environ, HOME=str(home), MISTYBERRY_APP_SOCKET=str(uds), MISTYBERRY_APP_DATA_DIR=str(data),
               MISTYBERRY_KERNEL_SDK_SOCKET=str(tmp / "sdk.sock"), MISTYBERRY_APP_INSTANCE_TOKEN="test",
               Logging__LogLevel__Default="Warning")
    with subprocess.Popen([binary], env=env, cwd=work) as proc:
        try:
            for _ in range(150):
                if uds.exists() or proc.poll() is not None:
                    break
                time.sleep(.02)
            exercise()
        finally:
            proc.terminate()
