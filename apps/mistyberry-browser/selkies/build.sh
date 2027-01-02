#!/bin/bash
set -euo pipefail
if [[ $# != 2 ]]; then echo "Usage: $0 <verified-google-chrome.deb> <selkies-2.3.2-x86_64.whl>" >&2; exit 2; fi
context="$(mktemp -d)"
trap 'rm -rf -- "$context"' EXIT
cp "$1" "$context/google-chrome.deb"
cp "$2" "$context/selkies.whl"
cd "$(dirname "$0")"
bash chrome-pin.sh "$context/google-chrome.deb"
cp entrypoint.sh Dockerfile ../server/SandboxAssets/chromium-managed-policy.json "$context/"
cp ../connect/native.pl "$context/"
python3 ../connect/pack.py docker "$context"
base64 ../netbridge/bin/Release/net11.0/linux-x64/publish/mistyberry-browser-netbridge >"$context/netbridge.b64"
docker build --platform linux/amd64 --tag mistyberry-browser-selkies:0.2.5 "$context"
