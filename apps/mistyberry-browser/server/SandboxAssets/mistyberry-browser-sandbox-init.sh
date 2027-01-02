#!/usr/bin/env bash
set -euo pipefail

if (( $# < 4 )); then
  echo "Usage: $0 <browser_binary> <width> <height> <initial_url>" >&2
  exit 2
fi

BROWSER_BIN="$1"
VIEWPORT_W="$2"
VIEWPORT_H="$3"
INITIAL_URL="$4"

export HOME="/tmp/browser-home"
export XDG_RUNTIME_DIR="/tmp/xdg-runtime"
export XDG_CONFIG_HOME="/tmp/browser-home/.config"
export XDG_CACHE_HOME="/tmp/browser-home/.cache"
export DISPLAY=":99"

mkdir -p -m 700 "$HOME" "$XDG_RUNTIME_DIR" "$XDG_CONFIG_HOME" "$XDG_CACHE_HOME"
mkdir -p "/sandbox/downloads" "/sandbox/uploads" "/sandbox/profile/Default"

rm -f /tmp/cdp-in.fifo /tmp/cdp-out.fifo
mkfifo -m 600 /tmp/cdp-in.fifo /tmp/cdp-out.fifo

NETBRIDGE_BIN="/tmp/mistyberry-browser-netbridge"
cp "/sandbox-ro/mistyberry-browser-netbridge" "$NETBRIDGE_BIN"
chmod 0755 "$NETBRIDGE_BIN"

cleanup() {
  local jobs_list
  jobs_list="$(jobs -p || true)"
  if [[ -n "$jobs_list" ]]; then
    kill -TERM $jobs_list 2>/dev/null || true
    wait $jobs_list 2>/dev/null || true
  fi
}
trap cleanup TERM INT EXIT

"$NETBRIDGE_BIN" \
  --listen-port 18080 \
  --uds "/sandbox/egress-proxy.sock" \
  --cdp-sock "/sandbox/cdp.sock" \
  --cdp-in "/tmp/cdp-in.fifo" \
  --cdp-out "/tmp/cdp-out.fifo" &
NETBRIDGE_PID=$!

Xvfb :99 -screen 0 "${VIEWPORT_W}x${VIEWPORT_H}x24" -nolisten tcp -ac &
XVFB_PID=$!

for _ in $(seq 1 50); do
  if [[ -S "/tmp/.X11-unix/X99" && -S "/sandbox/cdp.sock" ]]; then
    break
  fi
  sleep 0.05
done

if [[ ! -S "/sandbox/cdp.sock" ]]; then
  echo "Failed to initialize /sandbox/cdp.sock" >&2
  exit 1
fi

if [[ "${5:-}" == desktop ]]; then
  cp /sandbox-ro/mistyberry-browser-portal /tmp/mistyberry-browser-portal
  chmod 0755 /tmp/mistyberry-browser-portal
  # An isolated session bus with no host socket or service activation.
  export DBUS_SESSION_BUS_ADDRESS="unix:path=$XDG_RUNTIME_DIR/browser-bus"
  cat >"$XDG_RUNTIME_DIR/session.conf" <<'BUS'
  <busconfig><type>session</type><listen>unix:tmpdir=/tmp</listen><auth>EXTERNAL</auth><policy context="default">
  <allow user="*"/><allow own="*"/><allow send_destination="*"/><allow receive_sender="*"/>
  </policy></busconfig>
BUS
  dbus-daemon --config-file="$XDG_RUNTIME_DIR/session.conf" --address="$DBUS_SESSION_BUS_ADDRESS" --nopidfile --fork
  /tmp/mistyberry-browser-portal &
  portal=$!
  for i in {1..200}; do
    if [[ -S /sandbox/portal.sock ]]; then break; fi
    kill -0 "$portal"
    sleep 0.05
  done
  [[ -S /sandbox/portal.sock ]]
fi

"$BROWSER_BIN" \
  --remote-debugging-pipe \
  --proxy-server=http://127.0.0.1:18080 \
  --host-resolver-rules="MAP * ~NOTFOUND , EXCLUDE 127.0.0.1" \
  --force-webrtc-ip-handling-policy=disable_non_proxied_udp \
  --no-first-run \
  --no-default-browser-check \
  --disable-background-networking \
  --disable-sync \
  --disable-component-update \
  --disable-extensions \
  --password-store=basic \
  --user-data-dir=/sandbox/profile \
  --window-size="${VIEWPORT_W},${VIEWPORT_H}" \
  --window-position=0,0 \
  "$INITIAL_URL" \
  3</tmp/cdp-in.fifo \
  4>/tmp/cdp-out.fifo &
BROWSER_PID=$!

wait -n "$BROWSER_PID" "$XVFB_PID" "$NETBRIDGE_PID"
