#!/bin/bash
# Local compatibility check for Selkies, Chrome, X11, personal windows and collaboration CDP, without a Docker daemon.
set -euo pipefail
if [[ $# != 1 ]]; then echo "Usage: $0 <selkies-2.3.2-executable>" >&2; exit 2; fi
selkies="$(realpath "$1")"
cd "$(dirname "$0")/.."
bridge="$PWD/netbridge/bin/Release/net11.0/linux-x64/publish/mistyberry-browser-netbridge"
test -x "$bridge"
test -x "$selkies"
dotnet restore tests/MistyBerry.Browser.Tests.csproj --locked-mode
dotnet build tests/MistyBerry.Browser.Tests.csproj -c Release --no-restore
export MISTYBERRY_TEST_SELKIES_DIR MISTYBERRY_TEST_PERSONAL
for MISTYBERRY_TEST_PERSONAL in 0 1; do
MISTYBERRY_TEST_SELKIES_DIR="$(mktemp -d /tmp/hb-desktop.XXXXXXXX)"
trap 'rm -rf -- "$MISTYBERRY_TEST_SELKIES_DIR"' EXIT
xvfb-run -a -s '-screen 0 2560x1440x24 -nolisten tcp -noreset' bash -eu -s -- "$selkies" "$bridge" <<'RUN'
dir="$MISTYBERRY_TEST_SELKIES_DIR"
cleanup() {
  for pid in "${chrome:-}" "${desktop:-}" "${relay:-}"; do
    if [[ -n "$pid" ]]; then kill "$pid" 2>/dev/null || true; fi
  done
  wait || true
}
trap cleanup EXIT
xrandr --newmode 960x600 0 960 960 960 960 600 600 600 600
xrandr --addmode screen 960x600
xrandr --output screen --mode 960x600
if [[ "$MISTYBERRY_TEST_PERSONAL" == 0 ]]; then
  mkfifo "$dir/in" "$dir/out"
  transport=(--cdp-sock "$dir/cdp.sock" --cdp-in "$dir/in" --cdp-out "$dir/out")
else
  transport=(--window-sock "$dir/window.sock")
fi
mkdir -p "$dir"/{home,wm/openbox}
printf '%s\n' '<openbox_config><resistance><screen_edge_strength>0</screen_edge_strength></resistance></openbox_config>' > "$dir/wm/openbox/rc.xml"
HOME="$dir/home" XDG_CONFIG_DIRS="$dir/wm:/etc/xdg" XDG_RUNTIME_DIR="$dir" "$1" --unix-socket "$dir/selkies.sock" \
  --enable-https false --enable-basic-auth false --wayland false --desktop false \
  --wm true --wm-maximize true --wm-menus false --wm-keybinds false \
  --file-transfers none --enable-clipboard true --enable-binary-clipboard false --clipboard-seamless false --printing-enabled false \
  --audio-enabled false --gamepad-enabled false --enable-resize true --manual-resolution false \
  --force-aligned-resolution false --resize-min-short-side 0 --wm-decorations false >"$dir/desktop.log" 2>&1 &
desktop=$!
# No egress server is attached. Only the two local session sockets are exercised.
"$2" --listen-port 0 --port-file "$dir/port" --uds "$dir/blocked.sock" \
  "${transport[@]}" &
relay=$!
for i in {1..160}; do
  if [[ -S "$dir/selkies.sock" && -s "$dir/port" ]]; then break; fi
  sleep 0.05
done
original="$HOME"
export HOME="$dir" XDG_RUNTIME_DIR="$dir"
args=(--ozone-platform=x11 \
  --user-data-dir="$dir/profile" --no-first-run --no-default-browser-check \
  --proxy-server="http://127.0.0.1:$(cat "$dir/port")" --proxy-bypass-list='<-loopback>' \
  --force-webrtc-ip-handling-policy=disable_non_proxied_udp --disable-background-mode --disable-background-networking \
  --disable-component-update --disable-sync --disable-extensions --password-store=basic \
  --start-maximized --window-size=960,600 --window-position=0,0 )
if [[ "$MISTYBERRY_TEST_PERSONAL" == 0 ]]; then
  /opt/google/chrome/chrome "${args[@]}" --remote-debugging-pipe about:blank 3<"$dir/in" 4>"$dir/out" >"$dir/chrome.log" 2>&1 &
  chrome=$!
  HOME="$original" dotnet test tests/MistyBerry.Browser.Tests.csproj -c Release --no-build
else
  /opt/google/chrome/chrome "${args[@]}" about:blank >"$dir/chrome.log" 2>&1 &
  chrome=$!
  [[ ! -e "$dir/cdp.sock" && ! -e "$dir/in" ]]
  if grep -azq -- '--remote-debugging' "/proc/$chrome/cmdline"; then exit 1; fi
  HOME="$original" dotnet test tests/MistyBerry.Browser.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~SelkiesTests.DesktopFrame' &
  testpid=$!
  # Mirror the entry point lifetime. Closing Chrome ends the window connection.
  wait -n -p finished "$chrome" "$testpid" "$relay"
  [[ "$finished" == "$chrome" ]]
  kill -TERM "$relay"
  wait "$testpid"
fi
RUN
rm -rf -- "$MISTYBERRY_TEST_SELKIES_DIR"
trap - EXIT
done
