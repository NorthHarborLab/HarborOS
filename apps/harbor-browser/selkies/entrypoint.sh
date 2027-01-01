#!/bin/bash
set -euo pipefail
umask 007
export DISPLAY=:99 HOME=/tmp/home XDG_RUNTIME_DIR=/tmp/runtime LANG=C.UTF-8
mkdir -p -m 700 "$HOME" "$XDG_RUNTIME_DIR"
mkfifo -m 600 /tmp/cdp-in /tmp/cdp-out
cleanup() {
  trap - EXIT TERM INT
  if [[ -n "${chrome:-}" ]]; then
    kill -TERM "$chrome" 2>/dev/null || true
    wait "$chrome" || true
  fi
  exit 0
}
trap cleanup TERM INT EXIT

# Do not listen outside the session. Only Harbor's egress socket reaches the network.
Xvfb "$DISPLAY" -screen 0 "${1}x${2}x24" -nolisten tcp -noreset &
display=$!
for i in {1..100}; do
  if [[ -S /tmp/.X11-unix/X99 ]]; then break; fi
  sleep 0.05
done
selkies --unix-socket /sandbox/selkies.sock --enable-https false --enable-basic-auth false \
  --wayland false --wm true --wm-maximize true --wm-decorations false --desktop false \
  --wm-menus false --wm-keybinds false --enable-shared false --command-enabled false \
  --file-transfers none --file-dialogs false --printing-enabled false --enable-clipboard false \
  --microphone-enabled false --webcam-enabled false --audio-enabled false --gamepad-enabled false \
  --manual-resolution true --manual-width "$1" --manual-height "$2" &
desktop=$!
for i in {1..160}; do
  if [[ -S /sandbox/selkies.sock ]]; then break; fi
  sleep 0.05
done
chmod 660 /sandbox/selkies.sock
harbor-browser-netbridge --listen-port 18080 --uds /sandbox/egress-proxy.sock \
  --cdp-sock /sandbox/cdp.sock --cdp-in /tmp/cdp-in --cdp-out /tmp/cdp-out &
bridge=$!
# Lose the whole session if the host reclaims its bridge after an abnormal exit.
(while [[ -S /sandbox/egress-proxy.sock ]]; do sleep 2; done) &
guard=$!
/opt/google/chrome/chrome --ozone-platform=x11 --user-data-dir=/sandbox/profile --remote-debugging-pipe \
  --proxy-bypass-list='<-loopback>' --proxy-server=http://127.0.0.1:18080 --host-resolver-rules='MAP * ~NOTFOUND , EXCLUDE 127.0.0.1' \
  --force-webrtc-ip-handling-policy=disable_non_proxied_udp --disable-extensions --disable-sync \
  --disable-background-networking --disable-component-update --password-store=basic \
  --no-first-run --no-default-browser-check --start-maximized --window-size="$1,$2" \
  --window-position=0,0 about:blank 3</tmp/cdp-in 4>/tmp/cdp-out &
chrome=$!
wait -n "$chrome" "$desktop" "$bridge" "$display" "$guard"
