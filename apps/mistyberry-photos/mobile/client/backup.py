"""One-way photo courier. Credentials never enter process arguments or logs."""
import fcntl
import getpass
import hashlib
import http.client
import json
import os
from pathlib import Path
import re
import secrets
import shlex
import sqlite3
import ssl
import stat
import struct
import subprocess
import sys
import tempfile
import time
import warnings

STEP = 1 << 20
LIMIT = STEP * 64
DESTINATION = "/public-transfer"
LINK = re.compile(
    r"https://([a-zA-Z0-9.-]{1,253})/public-transfer#backup/([A-F0-9]{64})/code/([A-F0-9]{32})"
)
EXTENSIONS = {".jpg", ".jpeg", ".webp", ".png", ".heic", ".heif", ".avif", ".mov", ".mp4"}
HOME = Path.home().resolve()
PRIVATE = HOME / ".mistyberry-photo-backup"
CONFIG = PRIVATE / "device.json"
PAUSE = PRIVATE / "paused"
REPORT = PRIVATE / "last.json"


class Stop(Exception):
    """Only fixed, non-sensitive messages are permitted in the local report."""


def write_private(path, payload, mode=0o400):
    with tempfile.NamedTemporaryFile(dir=PRIVATE, delete=False) as data:
        try:
            data.write(payload.encode())
            data.flush()
            os.fsync(data.fileno())
            os.chmod(data.name, mode)
            os.replace(data.name, path)
        finally:
            Path(data.name).unlink(missing_ok=True)


def parse(link, code):
    match = LINK.fullmatch(link)
    if not match or not re.fullmatch(r"[A-Fa-f0-9]{12}", code):
        raise Stop("请输入完整的手机备份链接和 12 位访问码。")
    host, token, scope = match.groups()
    host = host.lower()
    labels = host.split(".")
    if (len(labels) < 2 or labels[-1].isdigit() or labels[-1] == "localhost"
            or any(not re.fullmatch(r"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?", name)
                   for name in labels)):
        raise Stop("仅接受独立 HTTPS 域名。")
    return host, token + code.upper(), scope


def post(host, key, payload):
    # No session, cookies, redirects, proxy credentials or custom trust bypass.
    connection = http.client.HTTPSConnection(host, timeout=25, context=ssl.create_default_context())
    try:
        connection.request("POST", DESTINATION, payload, {
            "Origin": "https://" + host, "X-Transfer-Key": key,
            "Content-Type": "application/octet-stream", "Cache-Control": "no-store",
        })
        with connection.getresponse() as response:
            return response.status
    finally:
        connection.close()


def send(host, key, payload):
    for delay in (0, 2, 8):
        if delay:
            time.sleep(delay)
        if PAUSE.exists():
            raise Stop("备份已暂停。")
        try:
            status = post(host, key, payload)
        except ssl.SSLCertVerificationError:
            raise Stop("HTTPS 证书或域名校验失败，未发送照片。") from None
        except (OSError, http.client.HTTPException):
            continue
        if status in (204, 409, 422):
            return status
        if status in (401, 403, 404):
            raise Stop("凭证不可用，请核对授权、有效期、域名和访问码。")
        if status == 429:
            raise Stop("达到收件或请求限额，请处理待审核照片，稍后自动重试。")
        if status < 500:
            raise Stop("目标响应不符合协议，已拒绝继续。")
    raise Stop("网络或服务暂不可用，下一轮将从已确认处继续。")


def check_target(host, key, scope):
    if send(host, key, b"HBK0" + bytes.fromhex(scope)) != 204:
        raise Stop("目录授权不匹配，请由接收账号重新签发凭证。")


def root_path(value):
    candidate = Path(value).expanduser()
    if not candidate.is_absolute():
        raise Stop("请使用绝对路径或以 ~/ 开头的路径。")
    root = candidate.resolve(strict=True)
    if (not root.is_dir() or root == PRIVATE or PRIVATE in root.parents
            or root in PRIVATE.parents or not os.access(root, os.R_OK | os.X_OK)):
        raise Stop("请选择单独可读的照片目录，避免选中程序和配置目录。")
    return str(root)


def setup():
    if not sys.stdin.isatty():
        raise Stop("请直接在手机终端执行 setup，凭证不能来自管道或参数。")
    with warnings.catch_warnings():
        warnings.simplefilter("error", getpass.GetPassWarning)
        link = getpass.getpass("粘贴备份链接（不回显） ").strip()
        code = getpass.getpass("单独输入访问码（不回显） ").strip()
    host, key, scope = parse(link, code)
    print("接收主机", host, " 目录校验码", scope[:8])
    print("向本人收件箱上传原始照片和短视频，可能包含位置、设备信息和声音。请与接收端核对主机和校验码。")
    roots = []
    while True:
        value = input("照片目录绝对路径（可连续添加，留空结束） ").strip()
        if not value:
            break
        resolved = root_path(value)
        if resolved not in roots:
            roots.append(resolved)
            print("加入目录", resolved)
    if not roots or input("重新输入接收域名以确认目录和接收者 ") != host:
        raise Stop("已取消配置。")
    check_target(host, key, scope)
    settings = {"link": link, "code": code, "roots": roots}
    write_private(CONFIG, json.dumps(settings))
    print("已验证接收端并保存只读配置。可运行 run，已有周期任务会使用新配置。")


def load_config():
    if not CONFIG.exists():
        raise Stop("请先运行 setup。")
    attrs = CONFIG.lstat()
    if (attrs.st_uid != os.getuid() or not stat.S_ISREG(attrs.st_mode)
            or stat.S_IMODE(attrs.st_mode) != 0o400):
        raise Stop("私有配置必须是本人拥有的 0400 普通文件。")
    cfg = json.loads(CONFIG.read_text())
    host, key, scope = parse(cfg["link"], cfg["code"])
    return host, key, scope, cfg["roots"]


def scan(roots, stats):
    def failed(_):
        stats["unreadable"] += 1

    for root in roots:
        try:
            if root_path(root) != root:
                raise Stop("照片目录位置已变化，请重新配置。")
        except OSError as error:
            failed(error)
            continue
        for folder, dirs, files, fd in os.fwalk(root, onerror=failed, follow_symlinks=False):
            if ".nomedia" in files or ".mistyberryignore" in files:
                dirs.clear()
                continue
            dirs[:] = sorted(name for name in dirs if not name.startswith("."))
            for name in sorted(files):
                if name.startswith(".") or Path(name).suffix.lower() not in EXTENSIONS:
                    continue
                try:
                    info = os.stat(name, dir_fd=fd, follow_symlinks=False)
                    if not stat.S_ISREG(info.st_mode):
                        continue
                    if not 0 < info.st_size <= LIMIT:
                        stats["oversize"] += 1
                        continue
                    if time.time() - info.st_mtime < 10:
                        stats["changing"] += 1
                        continue
                    path_hash = hashlib.sha256(os.fsencode(os.path.join(folder, name))).digest()
                    yield path_hash, fd, name, stamp(info)
                except OSError as error:
                    failed(error)


def stamp(info):
    return str((info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns, info.st_ctime_ns))


def snapshot(fd, name, expected):
    handle = os.open(name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=fd)
    with os.fdopen(handle, "rb") as source:
        before = os.fstat(handle)
        if not stat.S_ISREG(before.st_mode) or stamp(before) != expected:
            return None
        data = source.read(LIMIT + 1)
        if len(data) != before.st_size or stamp(os.fstat(handle)) != expected:
            return None
        return data


def state(db):
    db.executescript("""
        CREATE TABLE IF NOT EXISTS uploads (
          scope TEXT NOT NULL,digest BLOB NOT NULL,upload BLOB NOT NULL,
          offset INTEGER NOT NULL,state TEXT NOT NULL,PRIMARY KEY(scope,digest)
        ) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS seen (
          scope TEXT NOT NULL,path BLOB NOT NULL,stamp TEXT NOT NULL,
          PRIMARY KEY(scope,path)
        ) WITHOUT ROWID;
    """)


def transfer(db, target, scope, data, stats, deadline):
    digest = hashlib.sha256(data).digest()
    ident = (scope, digest)
    sql = "SELECT upload,offset,state FROM uploads WHERE scope=? AND digest=?"
    row = db.execute(sql, ident).fetchone()
    if row is None:
        upload, offset = secrets.token_bytes(16), 0
        db.execute("INSERT INTO uploads VALUES(?,?,?,0,'sending')", (*ident, upload))
        db.commit()
    else:
        upload, offset, outcome = row
        if outcome != "sending":
            return "duplicate" if outcome == "delivered" else "invalid"
    restarted = False
    while offset < len(data):
        if stats["requests"] >= 40 or time.monotonic() >= deadline:
            raise Stop("本轮达到时间或流量上限，下一轮继续。")
        piece = data[offset:offset + STEP]
        head = b"HBK1" + upload + digest + struct.pack(">II", len(data), offset)
        stats["requests"] += 1
        status = send(*target, head + piece)
        if status == 409:
            if restarted or offset == 0:
                raise Stop("分片状态已变化，稍后自动重试。")
            restarted, offset = True, 0
        elif status == 422:
            db.execute("UPDATE uploads SET state='invalid' WHERE scope=? AND digest=?", ident)
            db.commit()
            return "invalid"
        else:
            offset += len(piece)
        outcome = "delivered" if offset == len(data) else "sending"
        db.execute("UPDATE uploads SET offset=?,state=? WHERE scope=? AND digest=?",
                   (offset, outcome, *ident))
        db.commit()
    return "delivered"


def run(db, target, scope, roots, stats):
    host, key, tag = target
    check_target(host, key, tag)
    deadline = time.monotonic() + 240
    for path, fd, name, expected in scan(roots, stats):
        if PAUSE.exists():
            raise Stop("备份已暂停。")
        if time.monotonic() >= deadline:
            raise Stop("本轮达到时间上限，下一轮继续。")
        if db.execute("SELECT 1 FROM seen WHERE scope=? AND path=? AND stamp=?",
                      (scope, path, expected)).fetchone():
            stats["cached"] += 1
            continue
        try:
            data = snapshot(fd, name, expected)
        except OSError:
            stats["unreadable"] += 1
            continue
        if data is None:
            stats["changing"] += 1
            continue
        outcome = transfer(db, (host, key), scope, data, stats, deadline)
        del data
        stats[outcome] += 1
        db.execute("INSERT OR REPLACE INTO seen VALUES(?,?,?)", (scope, path, expected))
        db.commit()


def schedule(cancel):
    job = PRIVATE / "job"
    if not job.exists():
        if cancel:
            raise Stop("本机没有登记任务编号。")
        write_private(job, str(secrets.randbelow(2**30 - 1) + 1))
    job_id = job.read_text().strip()
    command = ["termux-job-scheduler", "--job-id", job_id]
    if cancel:
        command += ["--cancel"]
    else:
        program = Path(sys.argv[0]).resolve(strict=True)
        if HOME not in program.parents or not program.is_file() or program.suffix != ".pyz":
            raise Stop("请先将 pyz 安装到 Termux 私有主目录。")
        script = PRIVATE / "run.sh"
        shell = Path(sys.executable).parent / "sh"
        if not shell.is_file():
            raise Stop("缺少本机 sh。")
        line = shlex.join([sys.executable, "-I", str(program), "run"])
        write_private(script, f"#!{shell}\nexec {line}\n", 0o500)
        command += ["--script", str(script), "--period-ms", "900000",
                    "--network", "unmetered", "--persisted", "true", "--battery-not-low", "true"]
    subprocess.run(command, check=True, timeout=30)
    print("任务编号", job_id, "请运行 termux-job-scheduler --pending 核对。")


def dispatch(action):
    if action == "setup":
        setup()
        return
    if action == "resume":
        PAUSE.unlink(missing_ok=True)
        print("已解除暂停。")
        return
    if action == "cancel":
        schedule(True)
        return
    host, key, tag, roots = load_config()
    scope = host + "/" + tag
    if action == "schedule":
        check_target(host, key, tag)
        schedule(False)
        return
    db = sqlite3.connect(PRIVATE / "progress.db")
    try:
        state(db)
        if action == "status":
            print("接收主机", host, "目录校验码", tag[:8], "已暂停" if PAUSE.exists() else "可运行")
            print("目录数", len(roots), "投递状态", dict(db.execute(
                "SELECT state,count(*) FROM uploads WHERE scope=? GROUP BY state", (scope,))))
            if REPORT.exists():
                print("最近一次运行", REPORT.read_text())
            return
        if action == "retry":
            db.execute("DELETE FROM uploads WHERE scope=? AND state='invalid'", (scope,))
            db.execute("DELETE FROM seen WHERE scope=?", (scope,))
            db.commit()
            print("已允许下次重新检查无效照片。")
            return
        stats = dict.fromkeys(("delivered", "duplicate", "cached", "invalid", "oversize",
                               "changing", "unreadable", "requests"), 0)
        stats["started"] = time.strftime("%Y-%m-%d %H:%M:%S")
        try:
            run(db, (host, key, tag), scope, roots, stats)
            stats["result"] = "扫描结束，投递完成仍需收件人审核另存。"
        except Stop as error:
            stats["result"] = str(error)
            raise
        finally:
            write_private(REPORT, json.dumps(stats, ensure_ascii=False))
        print(REPORT.read_text())
    finally:
        db.close()


def main():
    os.umask(0o077)
    commands = ("setup", "run", "status", "retry", "pause", "resume", "schedule", "cancel")
    if len(sys.argv) != 2 or sys.argv[1] not in commands:
        print("MistyBerry Photos ·", " | ".join(commands))
        return 0 if sys.argv[1:] == ["--help"] else 2
    try:
        PRIVATE.mkdir(mode=0o700, exist_ok=True)
        attrs = PRIVATE.lstat()
        if not stat.S_ISDIR(attrs.st_mode) or attrs.st_uid != os.getuid() or attrs.st_mode & 0o077:
            raise Stop("需要 0700 私有目录。")
        if sys.argv[1] == "pause":
            PAUSE.touch(mode=0o600)
            print("已暂停，当前在途分片可能完成。")
            return 0
        with (PRIVATE / "lock").open("a") as handle:
            try:
                fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
            except BlockingIOError:
                raise Stop("已有任务运行中。") from None
            dispatch(sys.argv[1])
        return 0
    except Stop as error:
        print(str(error), file=sys.stderr)
    except (OSError, ValueError, EOFError, KeyError, TypeError, sqlite3.Error,
            getpass.GetPassWarning, subprocess.SubprocessError):
        print("操作未完成，请检查目录、配置和 Termux:API。", file=sys.stderr)
    return 1
