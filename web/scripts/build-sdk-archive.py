"""Write a deterministic npm-compatible SDK archive, without timestamps or workspace links."""

import gzip
import io
import json
from pathlib import Path
import sys
import tarfile


def main() -> None:
    package, output = map(Path, sys.argv[1:])
    manifest = json.loads((package / "package.json").read_text())
    manifest.pop("scripts", None)
    entries = {"package.json": (json.dumps(manifest, indent=2, ensure_ascii=False) + "\n").encode()}
    entries["README.md"] = (package / "README.md").read_bytes()
    for path in sorted((package / "dist").rglob("*")):
        if path.is_symlink():
            raise SystemExit(f"SDK archive cannot contain symbolic links: {path}")
        if path.is_file():
            entries[path.relative_to(package).as_posix()] = path.read_bytes()
    with output.open("wb") as target, gzip.GzipFile(fileobj=target, mode="wb", mtime=0, filename="") as zipped:
        with tarfile.open(fileobj=zipped, mode="w", format=tarfile.PAX_FORMAT) as archive:
            for name, data in sorted(entries.items()):
                info = tarfile.TarInfo(f"package/{name}")
                info.size = len(data)
                info.mode = 0o755 if name in manifest.get("bin", {}).values() or f"./{name}" in manifest.get("bin", {}).values() else 0o644
                info.mtime = 0
                info.uid = info.gid = 0
                info.uname = info.gname = ""
                archive.addfile(info, io.BytesIO(data))


if __name__ == "__main__":
    main()
