"""Build an offline Debian package dictionary from a single Release snapshot."""
import argparse
import bz2
import csv
import gzip
import hashlib
import json
import lzma
from collections import Counter
from pathlib import Path
import re
import urllib.request

import yaml

ROOT = Path(__file__).resolve().parent
SOURCES = ["main/binary-amd64/Packages.xz", "main/i18n/Translation-zh_CN.bz2",
           "main/dep11/Components-amd64.yml.gz"]


def snapshot(directory):
    directory.mkdir(exist_ok=True, parents=True)
    base = "https://deb.debian.org/debian/dists/trixie/"
    for path in ["Release", *SOURCES]:
        target = directory / Path(path).name
        if not target.exists():
            with urllib.request.urlopen(base + path, timeout=90) as response:
                data = response.read()
            target.write_bytes(data)
        if path == "Release":
            release = target.read_text(encoding="utf-8")
            if "Codename: trixie\n" not in release:
                raise ValueError("Unexpected Debian release")
            print(release.split("Version: ")[1].splitlines()[0])
        else:
            digest = hashlib.sha256(target.read_bytes()).hexdigest()
            if not re.search(rf"^ {digest}\s+{target.stat().st_size} {re.escape(path)}$", release, re.M):
                raise ValueError(f"Release checksum mismatch: {path}")


def stanzas(stream):
    fields = {}
    for line in stream:
        if line == "\n":
            if fields:
                yield fields
            fields = {}
        elif not line.startswith(" "):
            key, _, value = line.partition(": ")
            if key in {"Package", "Source", "Description-md5", "Description", "Description-zh_CN"}:
                fields[key] = value.strip()
    if fields:
        yield fields


def applications(directory):
    apps = {}
    with gzip.open(directory / "Components-amd64.yml.gz", "rt", encoding="utf-8") as stream:
        for doc in yaml.load_all(stream, Loader=yaml.CSafeLoader):
            if doc.get("Type") != "desktop-application" or not doc.get("Package"):
                continue
            key = doc["Package"]
            # Suites may expose several launchers from one package.
            apps[key] = None if key in apps else doc
    return apps


def zh(values):
    return values.get("zh-Hans-CN") or values.get("zh-Hans") or values.get("zh-CN") or ""


def package_names(key, source):
    # Keep technical names intact. Translate the role of binary subpackages.
    roles = {
        "dev": ("Development Files", "开发包"), "doc": ("Documentation", "文档"),
        "data": ("Data", "数据包"), "common": ("Common Files", "公共文件"),
        "tools": ("Tools", "工具集"), "utils": ("Utilities", "实用工具"),
        "bin": ("Binaries", "可执行文件"), "examples": ("Examples", "示例"),
        "dbg": ("Debug Symbols", "调试符号"), "server": ("Server", "服务端"),
        "client": ("Client", "客户端"), "plugins": ("Plugins", "插件"),
        "fonts": ("Fonts", "字体"), "prof": ("Profiling", "性能分析包"),
        "perl": ("Perl Module", "Perl 模块"), "java": ("Java Library", "Java 库"),
    }
    stem, _, suffix = key.rpartition("-")
    if suffix in roles and stem and key != source:
        english, chinese = roles[suffix]
        return f"{stem} {english}", f"{stem} {chinese}"
    return source, source


def packages(directory):
    with bz2.open(directory / "Translation-zh_CN.bz2", "rt", encoding="utf-8") as stream:
        translations = {(r["Package"], r["Description-md5"]): r["Description-zh_CN"]
                        for r in stanzas(stream)}
    apps = applications(directory)
    with (ROOT / "reviewed.tsv").open(encoding="utf-8") as source:
        reviewed = {key: values for key, *values in csv.reader(source, delimiter="\t")}
    rows = {}
    with lzma.open(directory / "Packages.xz", "rt", encoding="utf-8") as stream:
        for fields in stanzas(stream):
            key = fields["Package"]
            app = apps.get(key) or {}
            names, summaries = app.get("Name", {}), app.get("Summary", {})
            name, local = package_names(key, fields.get("Source", key).split()[0])
            if names.get("C"):
                name, local = names["C"], zh(names)
            english = fields["Description"]
            chinese = translations.get((key, fields.get("Description-md5")))
            origin = "debian" if chinese else ""
            if key in reviewed:
                name, local, chinese = reviewed[key]
                origin = "reviewed"
            elif not chinese and zh(summaries) and summaries.get("C"):
                english, chinese = summaries["C"], zh(summaries)
                origin = "appstream"
            rows[key] = [key, name, local or name, english, chinese or "", origin]
    return rows


def translate(model, missing, cache, beam_size=1):
    import ctranslate2
    import sentencepiece

    encoder = sentencepiece.SentencePieceProcessor(model_file=str(model / "source.spm"))
    decoder = sentencepiece.SentencePieceProcessor(model_file=str(model / "target.spm"))
    translator = ctranslate2.Translator(str(model), device="cpu", compute_type="int8",
                                       inter_threads=5, intra_threads=1)
    with cache.open("a", encoding="utf-8") as output:
        for start in range(0, len(missing), 640):
            batch = missing[start:start + 640]
            results = translator.translate_batch(
                [encoder.encode(x, out_type=str) + ["</s>"] for x in batch],
                beam_size=beam_size, max_batch_size=48, max_decoding_length=48, no_repeat_ngram_size=4)
            for text, result in zip(batch, results):
                pair = [text, decoder.decode(result.hypotheses[0])]
                output.write(json.dumps(pair, ensure_ascii=False) + "\n")
            output.flush()


def clean(text):
    terms = {
        "图书馆": "库", "库库": "库", "海湾合作委员会": "GCC", "运行时图书": "运行库",
        "共享图书": "共享库", "发展文件": "开发文件", "发展档案": "开发文件",
        "发展图书": "开发库", "调试标志": "调试符号", "铁路上的鲁比": "Ruby on Rails",
        "集装箱": "容器", "生锈源代码": "Rust 源代码", "锈蚀源代码": "Rust 源代码",
        "锈源代码": "Rust 源代码", "元包装": "元包", "软件包软件包": "软件包",
    }
    for original, replacement in terms.items():
        text = text.replace(original, replacement)
    text = text.strip().rstrip(" 。")
    text = re.sub(r"([Cg])\+{3,}", r"\1++", text)
    text = re.sub(r"L{3,}VM", "LLVM", text)
    text = re.sub(r"(文件|套|包|端|库)\1+", r"\1", text)
    text = text.replace("目标-C", "Objective-C").replace("包装纸", "封装").replace("Pythton", "Python")
    if not re.search("[一-鿿]", text) or re.search(r"(.{1,8})\1\1", text):
        return ""
    return text


def translated_summary(english, memory):
    # Preserve acronyms and identifiers when a package follows Debian's common templates.
    labels = {
        "development files": "开发文件", "documentation": "文档",
        "debugging symbols": "调试符号", "runtime library": "运行库",
        "development headers": "开发头文件", "python bindings": "Python 绑定",
        "python3 bindings": "Python 3 绑定", "shared library": "共享库",
        "data files": "数据文件", "development libraries": "开发库",
        "development package": "开发包", "development metapackage": "开发元包",
        "tools": "工具集", "utilities": "实用工具", "common files": "公共文件",
    }
    label, _, subject = english.partition(" for ")
    if label.lower() in labels and re.fullmatch(r"[A-Za-z0-9.+_/-]+", subject):
        return subject + " " + labels[label.lower()]
    return clean(memory.get(english, ""))


def build():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, help="Debian snapshot and translation cache")
    parser.add_argument("--model", type=Path, help="Local OPUS-MT en-zh CTranslate2 directory")
    args = parser.parse_args()
    snapshot(args.directory)
    rows = packages(args.directory)
    cache = args.directory / "cache.jsonl"
    output = ROOT.parent / "src/host-packages/debian.json.gz"
    memory = {}
    if output.exists():
        with gzip.open(output, "rt", encoding="utf-8") as data:
            memory = {row[3]: row[4] for row in json.load(data) if row[5] == "machine"}
    if cache.exists():
        with cache.open(encoding="utf-8") as source:
            memory.update(json.loads(line) for line in source)
    missing = sorted({row[3] for row in rows.values() if not row[4]} - memory.keys())
    if args.model and missing:
        translate(args.model, missing, cache)
        with cache.open(encoding="utf-8") as source:
            memory.update(json.loads(line) for line in source)
    if args.model:
        retry = sorted({row[3] for row in rows.values() if not row[4]
                        and not translated_summary(row[3], memory)})
        if retry:
            translate(args.model, retry, cache, beam_size=3)
            with cache.open(encoding="utf-8") as source:
                memory.update(json.loads(line) for line in source)
    for row in rows.values():
        if not row[4]:
            row[4] = translated_summary(row[3], memory)
            row[5] = "machine" if row[4] else "original"
    print(len(rows), Counter(row[5] for row in rows.values()))
    data = json.dumps(list(rows.values()), ensure_ascii=False, separators=(",", ":")).encode()
    output.with_suffix(".tmp").write_bytes(gzip.compress(data, mtime=0))
    output.with_suffix(".tmp").replace(output)


if __name__ == "__main__":
    build()
