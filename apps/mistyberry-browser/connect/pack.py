"""Build the local ZIP or the text-only Docker context. Never include the other transport."""
from pathlib import Path
import json
import subprocess
import sys
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED

root = Path(__file__).resolve().parent
mode, output = sys.argv[1:3]
if sys.argv[3:] not in ([], ["--renew"]):
    raise ValueError("Unexpected options")
if mode not in ("local", "docker"):
    raise ValueError("Expected local or docker")
desktop = mode == "docker"
target = Path(output)
bundle = target / "connect.zip" if desktop else target
manifest = json.loads((root / "manifest.json").read_text())
files = ["popup.html", "popup.css", "popup.js", "worker.js", "_locales/en/messages.json", "_locales/zh_CN/messages.json"]
if desktop:
    manifest.pop("externally_connectable")
    manifest["permissions"] = ["nativeMessaging"]
else:
    files.append("local.js")
with ZipFile(bundle, "w") as archive:
    archive.writestr(ZipInfo("manifest.json"), json.dumps(manifest, separators=(",", ":")), ZIP_DEFLATED)
    for name in files:
        archive.writestr(ZipInfo(name), (root / name).read_bytes(), ZIP_DEFLATED)
if desktop:
    subprocess.run(["node", root / "package.mjs", target, *sys.argv[3:]], check=True)
    bundle.unlink()
