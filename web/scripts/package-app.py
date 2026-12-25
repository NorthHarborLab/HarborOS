#!/usr/bin/env python3
"""Create a deterministic desktop application ZIP from an already validated build."""

from __future__ import annotations

import json
import os
from pathlib import Path
import stat
import sys
import zipfile


def fail(message: str) -> None:
    raise SystemExit(message)


def collect(build_dir: Path) -> list[tuple[Path, str]]:
    files: list[tuple[Path, str]] = []
    folded_paths: set[str] = set()
    for root, directories, names in os.walk(build_dir, followlinks=False):
        root_path = Path(root)
        for name in [*directories, *names]:
            candidate = root_path / name
            if candidate.is_symlink():
                fail(f"Package input must not contain symbolic links: {candidate}")
        for name in names:
            candidate = root_path / name
            relative = candidate.relative_to(build_dir).as_posix()
            parts = relative.split("/")
            if (
                len(relative) > 500
                or relative.startswith(("/", "\\"))
                or "\\" in relative
                or any(character in relative for character in "?#%:")
                or any(ord(character) < 32 or ord(character) == 127 for character in relative)
                or any(part in ("", ".", "..") for part in parts)
            ):
                fail(f"Unsafe package path: {relative}")
            folded = relative.casefold()
            if folded in folded_paths:
                fail(f"Package contains a case-insensitive duplicate path: {relative}")
            folded_paths.add(folded)
            files.append((candidate, relative))
    return sorted(files, key=lambda item: item[1])


def main() -> None:
    if len(sys.argv) != 5:
        fail("Usage: package-app.py <manifest> <build-dir> <output.zip> <limits-json>")
    manifest_path, build_dir, output_path = map(Path, sys.argv[1:4])
    limits = json.loads(sys.argv[4])
    manifest = manifest_path.read_bytes()
    if len(manifest) > limits["manifestBytes"]:
        fail("desktop-package.json exceeds the manifest size limit")
    files = collect(build_dir)
    if len(files) + 1 > limits["files"]:
        fail("Package contains too many files")
    expanded = len(manifest)
    for path, relative in files:
        size = path.stat().st_size
        if size > limits["assetBytes"]:
            fail(f"Package asset exceeds the per-file limit: {relative}")
        expanded += size
    if expanded > limits["expandedBytes"]:
        fail("Package exceeds the expanded size limit")

    output_path.parent.mkdir(parents=True, exist_ok=True)
    temporary = output_path.with_suffix(output_path.suffix + ".tmp")
    timestamp = (2020, 1, 1, 0, 0, 0)
    with zipfile.ZipFile(temporary, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        info = zipfile.ZipInfo("desktop-package.json", timestamp)
        info.compress_type = zipfile.ZIP_DEFLATED
        info.external_attr = (stat.S_IFREG | 0o644) << 16
        archive.writestr(info, manifest)
        for path, relative in files:
            info = zipfile.ZipInfo(relative, timestamp)
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = (stat.S_IFREG | 0o644) << 16
            archive.writestr(info, path.read_bytes())
    if temporary.stat().st_size > limits["compressedBytes"]:
        temporary.unlink()
        fail("Package exceeds the compressed size limit")
    temporary.replace(output_path)


if __name__ == "__main__":
    main()
