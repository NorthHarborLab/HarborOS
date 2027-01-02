#!/usr/bin/env python3
"""为已独立验签的 .mbpkg 生成软件中心 v1 静态索引。只读取发布元数据，不授予发布者信任。"""

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import tempfile
import time
from urllib.parse import quote
import zipfile


INDEX_LIMIT = 4 * 1024 * 1024
PACKAGE_LIMIT = 256 * 1024 * 1024
ICON_LIMIT = 256 * 1024
ICON_SUFFIXES = (".png", ".webp", ".svg")


def atomic_write(path, content):
    """在目标文件系统内生成完整文件后替换，确保读者不会看到部分写入。"""
    if path.is_symlink():
        raise ValueError(f"{path.name} 不能是符号链接")
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as output:
        temporary = Path(output.name)
        try:
            output.write(content)
            output.flush()
            os.fchmod(output.fileno(), 0o644)
            os.fsync(output.fileno())
            os.replace(temporary, path)
        finally:
            temporary.unlink(missing_ok=True)


def member(archive, name, limit, digests=None):
    entry = archive.getinfo(name)
    if entry.file_size > limit:
        raise ValueError(f"{name} 超出 {limit} 字节")
    data = archive.read(entry)
    if digests is not None:
        expected = digests[name]
        if expected["sizeBytes"] != len(data) or expected["sha256"] != hashlib.sha256(data).hexdigest():
            raise ValueError(f"{name} 与签名清单中的大小或摘要不符")
    return data


def has_icon(path):
    if path.is_symlink():
        raise ValueError(f"{path.name} 不能是符号链接")
    if not path.is_file():
        return False
    if not 0 < path.stat().st_size <= ICON_LIMIT:
        raise ValueError(f"{path.name} 图标为空或超过 256 KiB")
    return True


def archive_icon(icon, archive, digests):
    # 只提取位图，避免将包内可执行的 SVG 文档直接发布到静态站点。
    suffix = Path(icon).suffix.lower()
    if suffix not in (".png", ".webp"):
        return None
    if any(part in ("", ".", "..") for part in icon.split("/")) or re.search(r"[\\:%?#]", icon):
        raise ValueError("包内图标路径无效")
    data = member(archive, "web/" + icon, ICON_LIMIT, digests)
    if suffix == ".png" and not data.startswith(b"\x89PNG\r\n\x1a\n"):
        raise ValueError("无效的 PNG 图标")
    if suffix == ".webp" and not (data.startswith(b"RIFF") and data[8:12] == b"WEBP"):
        raise ValueError("无效的 WebP 图标")
    return data, suffix


def icon_url(root, app_id, icon, archive, digests, icons_dir):
    folder = root / "icons"
    if folder.is_symlink():
        raise ValueError("图标目录不能是符号链接")
    for suffix in ICON_SUFFIXES:
        path = folder / (app_id + suffix)
        if has_icon(path):
            return "icons/" + path.name

    if icons_dir and has_icon(icons_dir / (app_id + ".svg")):
        data, suffix = (icons_dir / (app_id + ".svg")).read_bytes(), ".svg"
    elif image := archive_icon(icon, archive, digests):
        data, suffix = image
    elif icons_dir and has_icon(icons_dir / "fallback.svg"):
        data, suffix = (icons_dir / "fallback.svg").read_bytes(), ".svg"
    else:
        return None
    folder.mkdir(exist_ok=True)
    path = folder / f"{app_id}-{hashlib.sha256(data).hexdigest()[:16]}{suffix}"
    if not has_icon(path):
        atomic_write(path, data)
    elif path.read_bytes() != data:
        raise ValueError(f"{path.name} 已存在且内容不同")
    return "icons/" + path.name


def package(path, icons_dir):
    if (path.is_symlink() or not path.is_file() or ".." in path.name
            or re.search(r"[\\:\x00-\x1f\x7f-\x9f]", path.name)):
        raise ValueError("无效的软件包文件名或类型")
    size = path.stat().st_size
    if size > PACKAGE_LIMIT:
        raise ValueError("软件包超过 256 MiB")
    with path.open("rb") as source, zipfile.ZipFile(source) as archive:
        names = archive.namelist()
        if len(names) != len(set(names)) or len(names) > 5000:
            raise ValueError("归档条目重复或过多")
        signature = json.loads(member(archive, "signature.json", INDEX_LIMIT))
        if (signature["algorithm"] != "ecdsa-p256-sha256" or not signature["signature"]
                or not re.fullmatch(r"[0-9a-f]{16}", signature["keyId"])):
            raise ValueError("无效的签名清单")
        digests = {item["path"]: item for item in signature["files"]}
        manifest = json.loads(member(archive, "manifest.json", INDEX_LIMIT, digests))
        app_id = manifest["id"]
        if manifest["schemaVersion"] != 1 or not re.fullmatch(r"[a-z][a-z0-9-]{1,47}", app_id):
            raise ValueError("无效的应用 ID 或清单版本")
        if not manifest["name"].strip() or not manifest["version"].strip():
            raise ValueError("应用名称和版本不能为空")
        icon = manifest.get("icon") or "lucide:package"
        url = icon_url(path.parent, app_id, icon, archive, digests, icons_dir)
        source.seek(0)
        digest = hashlib.sha256()
        for block in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(block)

    return {
        "appId": app_id,
        "name": manifest["name"],
        "description": manifest.get("description") or "",
        "version": manifest["version"],
        "icon": icon,
        "iconUrl": url,
        "fileName": path.name,
        "downloadUrl": quote(path.name),
        "sizeBytes": size,
        "sha256": digest.hexdigest(),
        "publisherKeyId": signature["keyId"],
        "hasBackend": manifest.get("backend") is not None,
        "capabilities": manifest.get("capabilities") or [],
        "aptDependencies": manifest.get("aptDependencies") or [],
        "widgets": manifest.get("widgets") or [],
        "fileHandlers": manifest.get("fileHandlers") or [],
        "locales": manifest.get("locales"),
        "category": "apps",
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, help="仅存放发布文件的仓库目录")
    parser.add_argument("--name", default="MistyBerry", help="仓库名称")
    parser.add_argument("--description", default="", help="仓库说明")
    parser.add_argument("--icons-dir", type=Path, help="受信任的 Shell 构建产物 store-icons 目录")
    parser.add_argument("--valid-days", type=int, default=30, help="索引有效天数，1 到 90 天")
    args = parser.parse_args()
    if not 1 <= args.valid_days <= 90:
        parser.error("有效期必须是 1 到 90 天")
    root = args.directory
    if root.is_symlink() or not root.is_dir():
        parser.error("仓库必须是现有的非符号链接目录")
    if args.icons_dir and (args.icons_dir.is_symlink() or not args.icons_dir.is_dir()):
        parser.error("图标来源必须是现有的非符号链接目录")
    index = root / "index.json"
    current = index
    try:
        entries = []
        seen = set()
        for current in sorted(p for p in root.iterdir() if p.name.endswith(".mbpkg")):
            item = package(current, args.icons_dir)
            key = item["appId"], item["version"]
            if key in seen:
                raise ValueError(f"重复的应用和版本 {key}")
            seen.add(key)
            entries.append(item)
        current = index
        issued = time.time_ns() // 1_000_000
        repository = {
            "schemaVersion": 1,
            "name": args.name,
            "description": args.description,
            "updatedAtMs": issued,
            "expiresAtMs": issued + args.valid_days * 86_400_000,
            "packages": entries,
        }
        content = (json.dumps(repository, ensure_ascii=False, indent=2, allow_nan=False) + "\n").encode()
        if len(content) > INDEX_LIMIT:
            raise ValueError("索引超过 4 MiB，请拆分仓库")
        atomic_write(index, content)
    except (OSError, ValueError, KeyError, TypeError, AttributeError, RuntimeError, zipfile.BadZipFile) as error:
        parser.error(f"{current.name}: {error}")
    print(f"{index} ({len(entries)} 个软件包)")


if __name__ == "__main__":
    main()
