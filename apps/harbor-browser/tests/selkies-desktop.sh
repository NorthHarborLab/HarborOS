#!/bin/bash
# Local compatibility check for Selkies, Chrome, X11 and CDP, without a Docker daemon.
set -euo pipefail
if [[ $# != 1 ]]; then echo "Usage: $0 <selkies-2.3.2-executable>" >&2; exit 2; fi
selkies="$(realpath "$1")"
cd "$(dirname "$0")/.."
bridge="$PWD/netbridge/bin/Release/net11.0/linux-x64/publish/harbor-browser-netbridge"
test -x "$bridge"
test -x "$selkies"
dotnet restore tests/Harbor.Browser.Tests.csproj --locked-mode
dotnet build tests/Harbor.Browser.Tests.csproj -c Release --no-restore
export HARBOR_TEST_SELKIES_DIR
HARBOR_TEST_SELKIES_DIR="$(mktemp -d /tmp/hb-desktop.XXXXXXXX)"
trap 'rm -rf -- "$HARBOR_TEST_SELKIES_DIR"' EXIT
xvfb-run -a -s '-screen 0 960x600x24 -nolisten tcp' bash -eu -s -- "$selkies" "$bridge" <<'RUN'
dir="$HARBOR_TEST_SELKIES_DIR"
cleanup() {
  for pid in "${chrome:-}" "${desktop:-}" "${relay:-}"; do
    if [[ -n "$pid" ]]; then kill "$pid" 2>/dev/null || true; fi
  done
  wait || true
}
trap cleanup EXIT
mkfifo "$dir/in" "$dir/out"
HOME="$dir" XDG_RUNTIME_DIR="$dir" "$1" --unix-socket "$dir/selkies.sock" \
  --enable-https false --enable-basic-auth false --wayland false --desktop false \
  --wm true --wm-maximize true --wm-menus false --wm-keybinds false \
  --file-transfers none --enable-clipboard false --printing-enabled false \
  --audio-enabled false --gamepad-enabled false --manual-resolution true \
  --manual-width 960 --manual-height 600 >"$dir/desktop.log" 2>&1 &
desktop=$!
# No egress server is attached. Only the two local session sockets are exercised.
"$2" --listen-port 0 --port-file "$dir/port" --uds "$dir/blocked.sock" \
  --cdp-sock "$dir/cdp.sock" --cdp-in "$dir/in" --cdp-out "$dir/out" &
relay=$!
for i in {1..160}; do
  if [[ -S "$dir/selkies.sock" && -s "$dir/port" ]]; then break; fi
  sleep 0.05
done
HOME="$dir" XDG_RUNTIME_DIR="$dir" /opt/google/chrome/chrome --ozone-platform=x11 \
  --user-data-dir="$dir/profile" --remote-debugging-pipe --no-first-run --no-default-browser-check \
  --proxy-server="http://127.0.0.1:$(cat "$dir/port")" --proxy-bypass-list='<-loopback>' \
  --host-resolver-rules='MAP * ~NOTFOUND , EXCLUDE 127.0.0.1' --disable-background-networking \
  --disable-component-update --disable-sync --disable-extensions --password-store=basic \
  --start-maximized about:blank 3<"$dir/in" 4>"$dir/out" >"$dir/chrome.log" 2>&1 &
chrome=$!
dotnet test tests/Harbor.Browser.Tests.csproj -c Release --no-build
RUN
