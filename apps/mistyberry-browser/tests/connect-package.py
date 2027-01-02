"""Check the actual signed candidates, including the online Dockerfile and embedded extension."""
from base64 import b64decode
from io import BytesIO
import json
from pathlib import Path
import sys
import tarfile
from zipfile import ZipFile

root = Path(__file__).resolve().parents[1]
stage = Path(sys.argv[1])


def require(ok, message):
    if not ok:
        raise SystemExit("Connect package: " + message)


with tarfile.open(stage / "server/linux-x64/selkies-build.tar") as archive:
    files = {name: archive.extractfile(name).read() for name in archive.getnames()}
recipe = files["Dockerfile"].decode()
local = (root / "selkies/Dockerfile").read_text()
require(recipe.endswith(local[local.index("RUN apt-get "):]), "runtime steps differ")
for fragment in ("COPY connect.xml ", "COPY native.json ", "COPY --chmod=755 native.pl ",
                 "source=connect.b64", "mistyberry-extras.json", "source=netbridge.b64",
                 "mistyberry-cdp.json", "USER 65534:65534", "ENTRYPOINT "):
    require(fragment in recipe, "incomplete Dockerfile: " + fragment)
require(files["native.pl"] == (root / "connect/native.pl").read_bytes(), "wrong native host")
require(b"--disable-extensions" not in files["entrypoint.sh"], "disabled controller")
policy = json.loads(files["chromium-managed-policy.json"])
ident, = policy["ExtensionSettings"]
host = json.loads(files["native.json"])
require(host["allowed_origins"] == ["chrome-extension://" + ident + "/"], "native messaging origin")
require(ident in files["connect.xml"].decode(), "offline update ID")
crx = b64decode(files["connect.b64"], validate=True)
require(crx[:8] == b"Cr24\x03\x00\x00\x00", "missing CRX3")
with ZipFile(BytesIO(crx)) as docker, ZipFile(stage / "web/mistyberry-connect.zip") as user:
    managed = json.loads(docker.read("manifest.json"))
    normal = json.loads(user.read("manifest.json"))
    require(managed["permissions"] == ["nativeMessaging"] and "externally_connectable" not in managed, "Docker permissions")
    require("local.js" not in docker.namelist(), "local bridge shipped in Docker")
    require(normal["permissions"] == ["activeTab", "scripting", "storage"] and "host_permissions" not in normal, "local permissions")
    require(user.read("local.js") == (root / "connect/local.js").read_bytes(), "stale local code")
    for name in ("popup.html", "popup.js", "popup.css", "worker.js"):
        require(docker.read(name) == user.read(name) == (root / "connect" / name).read_bytes(), "stale " + name)
print("Connect ZIP, CRX3, native host, policy and Dockerfile passed")
