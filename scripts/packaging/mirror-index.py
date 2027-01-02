#!/usr/bin/env python3
"""验签后按软件中心 v1 索引制作只含已列出资源的静态离线镜像。"""

import argparse
from contextlib import closing, contextmanager
import ctypes
import hashlib
import http.client
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import tempfile
import time
from urllib.parse import quote, unquote, urlsplit


INDEX_LIMIT = 4 * 1024 * 1024
PACKAGE_LIMIT = 256 * 1024 * 1024
ICON_LIMIT = 256 * 1024
PRIVATE_KEY = re.compile(rb"-----BEGIN [A-Z0-9 -]{0,64}PRIVATE KEY-----")


def components(url):
    """逐段解码相对路径，同一组段名用于本地读取、HTTP 请求和镜像落盘。"""
    if not isinstance(url, str) or len(url) > 2048 or re.search(r"[?#]|%(?![a-fA-F0-9]{2})", url):
        raise ValueError("需要不带查询或片段的相对资源地址")
    parts = tuple(unquote(segment, errors="strict") for segment in url.split("/"))
    for part in parts:
        if (part in ("", ".", "..") or re.search(r"[/\\:\x00-\x1f\x7f-\x9f]|%[a-fA-F0-9]{2}", part)
                or len(part.encode()) > 255):
            raise ValueError("非法资源路径段")
    return parts


@contextmanager
def local_file(path):
    """用父目录句柄逐段打开，检查与打开之间不重新解析符号链接。"""
    absolute = path.absolute()
    directory = os.open("/", os.O_RDONLY | os.O_DIRECTORY)
    try:
        for part in absolute.parts[1:-1]:
            child = os.open(part, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=directory)
            os.close(directory)
            directory = child
        fd = os.open(absolute.name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=directory)
        with os.fdopen(fd, "rb") as stream:
            info = os.fstat(fd)
            if not stat.S_ISREG(info.st_mode):
                raise ValueError("仓库只允许普通文件")
            yield stream, info.st_size
    finally:
        os.close(directory)


class Repository:
    def __init__(self, source):
        origin = urlsplit(source)
        self.remote = bool(origin.scheme)
        if self.remote:
            if (origin.scheme not in ("http", "https") or not origin.hostname or origin.username is not None
                    or re.search(r"[\\?#\x00-\x20\x7f]", source) or origin.port == 0):
                raise ValueError("需要不带凭据、查询或片段的 HTTP(S) 索引地址")
            self.connection = http.client.HTTPSConnection if origin.scheme == "https" else http.client.HTTPConnection
            self.host, self.port = origin.hostname, origin.port
            directory, _, basename = origin.path.rpartition("/")
            self.prefix = directory + "/"
            self.index = components(basename or "index.json")[0]
        else:
            path = Path(source)
            if path.is_dir():
                path /= "index.json"
            self.directory, self.index = path.parent, path.name
        if not self.index.lower().endswith(".json"):
            raise ValueError("来源必须是索引 JSON 或仓库目录")

    @contextmanager
    def open(self, parts):
        if not self.remote:
            with local_file(self.directory.joinpath(*parts)) as result:
                yield result
            return

        # 不接受资源指定主机，不读取代理、Cookie 或认证配置，也不自动跳转。
        target = self.prefix + quote("/".join(parts))
        with closing(self.connection(self.host, self.port, timeout=30)) as connection:
            connection.request("GET", target, headers={"Accept-Encoding": "identity"})
            with connection.getresponse() as response:
                size = response.getheader("Content-Length")
                transfer = response.getheader("Transfer-Encoding", "").lower()
                if (response.status != 200 or response.getheader("Content-Range") is not None
                        or response.getheader("Content-Encoding", "identity").lower() != "identity"
                        or transfer not in ("", "chunked")
                        or size is not None and (transfer or not re.fullmatch(r"[0-9]+", size))):
                    raise ValueError(f"拒绝重定向或无效响应，HTTP {response.status}")
                yield response, int(size) if size is not None else None

    def copy(self, parts, output, limit, sha256=None):
        """限制声明长度和实际流量，对软件包核对精确字节数及整包摘要。"""
        output.parent.mkdir(parents=True, exist_ok=True)
        digest = hashlib.sha256()
        total = 0
        tail = b""
        with self.open(parts) as (stream, length), output.open("xb") as target:
            if length is not None and (not 0 < length <= limit or sha256 and length != limit):
                raise ValueError("资源声明长度无效")
            while chunk := stream.read(min(128 * 1024, limit + 1 - total)):
                total += len(chunk)
                if total > limit or PRIVATE_KEY.search(tail + chunk):
                    raise ValueError("资源超过大小限制或包含私钥")
                tail = (tail + chunk)[-128:]
                digest.update(chunk)
                target.write(chunk)
            if not total or length is not None and total != length:
                raise ValueError("资源为空或传输不完整")
            if sha256 and (total != limit or digest.hexdigest() != sha256.lower()):
                raise ValueError("软件包与索引的大小或 SHA-256 不符")
            target.flush()
            os.fsync(target.fileno())


def unique_object(pairs):
    obj = dict(pairs)
    if len(obj) != len(pairs):
        raise ValueError("索引包含重复字段")
    return obj


def reject_constant(value):
    raise ValueError(f"无效的 JSON 数值 {value}")


def valid_time(index):
    issued, expires = index["updatedAtMs"], index["expiresAtMs"]
    now = time.time_ns() // 1_000_000
    if (type(issued) is not int or type(expires) is not int or not 0 < issued <= now + 300_000
            or expires <= now or not 0 < expires - issued <= 90 * 86_400_000):
        raise ValueError("索引已过期、尚未生效或有效期超过 90 天")


def resources(index):
    if (not isinstance(index, dict) or type(index.get("schemaVersion")) is not int
            or index["schemaVersion"] != 1 or not isinstance(index.get("packages"), list)):
        raise ValueError("无效的软件源索引")
    valid_time(index)
    files = {}
    versions = set()
    for item in index["packages"]:
        app, version = item["appId"], item["version"]
        if (not re.fullmatch("[a-z][a-z0-9-]{1,47}", app) or (app, version) in versions
                or any(not isinstance(value, str) or not value.strip()
                       for value in (version, item["name"], item["publisherKeyId"]))):
            raise ValueError("软件包条目无效或版本重复")
        versions.add((app, version))
        size, digest = item["sizeBytes"], item["sha256"]
        if type(size) is not int or not 0 < size <= PACKAGE_LIMIT or not re.fullmatch("[0-9A-Fa-f]{64}", digest):
            raise ValueError("软件包大小或 SHA-256 无效")
        name = item.get("fileName")
        link = item.get("downloadUrl")
        parts = components(quote(name, safe="") if link is None else link)
        if (name is not None and parts[-1] != name or not parts[-1].lower().endswith(".mbpkg")
                or ".." in parts[-1] or parts in files):
            raise ValueError("软件包名称不匹配或路径重复")
        files[parts] = (size, digest)
        if item.get("iconUrl") is not None:
            icon = components(item["iconUrl"])
            if not icon[-1].lower().endswith((".png", ".webp", ".svg")):
                raise ValueError("图标类型无效")
            files[icon] = (ICON_LIMIT, None)
    return files


def publish(stage, destination):
    """Linux renameat2 的 RENAME_NOREPLACE 保证即使目标刚被创建也不覆盖空目录。"""
    rename = ctypes.CDLL(None, use_errno=True).renameat2
    at_fdcwd, no_replace = -100, 1
    if rename(at_fdcwd, os.fsencode(stage), at_fdcwd, os.fsencode(destination), no_replace):
        code = ctypes.get_errno()
        raise OSError(code, os.strerror(code), destination)


def mirror(source, destination, key, packager):
    repo = Repository(source)
    if os.path.lexists(destination):
        raise FileExistsError("镜像目录已存在")
    if destination.parent.resolve(strict=True) != Path(os.path.abspath(destination.parent)):
        raise ValueError("镜像所在目录不能经过符号链接")
    with local_file(key) as (stream, length):
        if not 0 < length <= 65536 or PRIVATE_KEY.search(stream.read(65536)):
            raise ValueError("请提供有效的仓库签名公钥文件")
    with tempfile.TemporaryDirectory(dir=destination.parent, prefix=".mirror-") as temporary:
        root = Path(temporary)
        path = root / "index.json"
        repo.copy((repo.index,), path, INDEX_LIMIT)
        repo.copy((repo.index + ".sig",), root / "index.json.sig", 1024)
        subprocess.run([packager, "verify-index", path, key], check=True, timeout=60, stdin=subprocess.DEVNULL)
        index = json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=unique_object,
                           parse_constant=reject_constant)
        for parts, (size, digest) in resources(index).items():
            repo.copy(parts, root.joinpath(*parts), size, digest)
        valid_time(index)
        root.chmod(0o755)
        publish(root, destination)
    return len(index["packages"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", help="本地索引、目录或 HTTP(S) 索引地址")
    parser.add_argument("destination", type=Path, help="尚不存在的镜像目录")
    parser.add_argument("--public-key", type=Path, required=True, help="独立取得的仓库签名公钥")
    parser.add_argument("--packager", required=True, help="mistyberry-packager 可执行文件")
    args = parser.parse_args()
    try:
        count = mirror(args.source, args.destination, args.public_key, args.packager)
    except (OSError, ValueError, KeyError, TypeError, RecursionError, http.client.HTTPException,
            subprocess.SubprocessError) as error:
        parser.error(str(error))
    print(f"{args.destination} ({count} 个软件包)")


if __name__ == "__main__":
    main()
