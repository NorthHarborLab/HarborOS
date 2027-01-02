#!/usr/bin/env python3
"""Verify a Mind micro app against local templates and Forge before releasing unsigned files."""
import argparse
import base64
import difflib
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]
TEMPLATES = ROOT / 'apps/mistyberry-mind/server/Micro'
NAMES = {'sum': {'en': 'Quick sum', 'zh-CN': '快速合计'},
         'checklist': {'en': 'Checklist', 'zh-CN': '核对清单'}}


def unique(pairs):
    obj = dict(pairs)
    if len(obj) != len(pairs):
        raise ValueError("duplicate field")
    return obj


def checked(path):
    if path.stat().st_size > 65536:
        raise ValueError("oversized candidate")
    data = json.loads(path.read_text(encoding='utf-8'), object_pairs_hook=unique)
    if set(data) != {'format', 'request', 'lang', 'kind', 'patch', 'files', 'sha256'} or data['format'] != 'mind-candidate-v1':
        raise ValueError("unexpected schema")
    kind, lang, patch = data['kind'], data['lang'], data['patch']
    name = NAMES[kind][lang]
    lines = data['request'].split('\n')
    if (type(patch) is not int or not 0 <= patch <= 9999 or not 2 <= len(lines) <= 21 or
            any(not s.strip() or len(s.encode('utf-16-le')) > 144 or
                any(ord(c) < 32 or 127 <= ord(c) <= 159 for c in s) for s in lines)):
        raise ValueError("invalid inputs")
    seed = base64.b64encode(data['request'].encode()).decode()
    files = {}
    for template in ('manifest.template', 'app.css', 'app.js', 'index.html'):
        text = (TEMPLATES / template).read_text(encoding='utf-8')
        for key, value in dict(kind=kind, name=name, patch=str(patch), lang=lang, seed=seed).items():
            text = text.replace('@' + key + '@', value)
        files['manifest.json' if template == 'manifest.template' else 'web/' + template] = text
    payload = ''.join(k + '\0' + v + '\0' for k, v in files.items())
    digest = hashlib.sha256(payload.encode()).hexdigest()
    if data['sha256'] != digest or files != data['files']:
        raise ValueError("candidate differs from allowlisted templates")
    return files, digest


def write(directory, files):
    directory.mkdir(mode=0o700)
    (directory / 'web').mkdir(mode=0o700)
    for name, text in files.items():
        (directory / name).write_bytes(text.encode())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('candidate', type=Path)
    parser.add_argument('--baseline', type=Path, help='previous approved candidate JSON')
    parser.add_argument('--approve', help='exact SHA-256 shown on the review pass')
    parser.add_argument('--out', type=Path, help='new directory, never an installed app')
    args = parser.parse_args()
    os.umask(0o077)
    files, digest = checked(args.candidate)
    baseline = checked(args.baseline)[0] if args.baseline else {}
    if baseline and json.loads(baseline['manifest.json'])['id'] != json.loads(files['manifest.json'])['id']:
        parser.error('different baseline app')
    if bool(args.out) != bool(args.approve) or args.approve and args.approve != digest:
        parser.error('release requires both --out and matching --approve digest')
    with tempfile.TemporaryDirectory(prefix='mind-verify-') as temp:
        stage = Path(temp) / 'unsigned'
        write(stage, files)
        command = ['bash', str(ROOT / 'scripts/verify/forge-sandbox-verify.sh'), str(stage),
                   '--mode', 'restricted-frontend', '--report', str(Path(temp) / 'forge.json')]
        if baseline:
            previous = Path(temp) / 'previous'
            write(previous, baseline)
            command += ['--baseline', str(previous / 'manifest.json')]
        subprocess.run(command, check=True, env={'PATH': os.defpath, 'HOME': temp, 'LANG': 'C.UTF-8'})
        report = json.loads((Path(temp) / 'forge.json').read_text())
        if not report['passed'] or not all(item['passed'] for item in report['checks']):
            raise ValueError('Forge verification failed')
    for key, value in files.items():
        print(''.join(difflib.unified_diff(baseline.get(key, '').splitlines(True), value.splitlines(True),
                                           'before/' + key, 'after/' + key)), end='')
    print(f'No new capabilities. SHA-256 {digest}')
    if args.out:
        write(args.out, files)


if __name__ == '__main__':
    main()
