#!/bin/bash
set -euo pipefail
umask 007
export DISPLAY=:99 HOME=/tmp/home XDG_RUNTIME_DIR=/tmp/runtime
case "${LANG:-}" in
  zh_CN.UTF-8) language=zh-CN ;;
  zh_TW.UTF-8) language=zh-TW ;;
  en_GB.UTF-8) language=en-GB ;;
  en_US.UTF-8) language=en-US ;;
  *) export LANG=C.UTF-8; language=en-US ;;
esac
mkdir -p -m 700 "$HOME" "$XDG_RUNTIME_DIR"
mode_kind="${3:-collaboration}"
case "$mode_kind" in
  personal) ;;
  collaboration) mkfifo -m 600 /tmp/cdp-in /tmp/cdp-out ;;
  *) exit 2 ;;
esac
cleanup() {
  trap - EXIT TERM INT
  if [[ -n "${bridge:-}" ]]; then
    kill -TERM "$bridge" 2>/dev/null || true
  fi
  if [[ -n "${chrome:-}" ]]; then
    kill -TERM "$chrome" 2>/dev/null || true
    wait "$chrome" || true
  fi
  if [[ -n "${portal:-}" ]]; then
    kill -TERM "$portal" 2>/dev/null || true
    wait "$portal" || true
  fi
  exit 0
}
trap cleanup TERM INT EXIT

# Only the session's virtual output is available. No host devices or Pulse socket.
export PULSE_RUNTIME_PATH="$XDG_RUNTIME_DIR/pulse" PULSE_SERVER="unix:$XDG_RUNTIME_DIR/sound"
mkdir -m 700 "$PULSE_RUNTIME_PATH"
pulseaudio -n --daemonize=no --exit-idle-time=-1 --disallow-exit --disable-shm=yes \
  --use-pid-file=no --log-target=stderr \
  -L "module-null-sink sink_name=output rate=48000 channels=2" \
  -L "module-native-protocol-unix socket=$XDG_RUNTIME_DIR/sound" &
audio=$!
for i in {1..100}; do
  if [[ -S "$XDG_RUNTIME_DIR/sound" ]] && pactl info >/dev/null; then break; fi
  kill -0 "$audio"
  sleep 0.05
done
pactl info >/dev/null

# Do not listen outside the session. Only MistyBerry's egress socket reaches the network.
Xvfb "$DISPLAY" -screen 0 2560x1440x24 -nolisten tcp -noreset &
display=$!
for i in {1..100}; do
  if [[ -S /tmp/.X11-unix/X99 ]]; then break; fi
  sleep 0.05
done
# Xvfb caps RandR at its initial screen size. Start at the ceiling, then select the session mode.
mode="${1}x${2}"
if [[ "$mode" != 2560x1440 ]]; then
  xrandr --newmode "$mode" 0 "$1" "$1" "$1" "$1" "$2" "$2" "$2" "$2"
  xrandr --addmode screen "$mode"
  xrandr --output screen --mode "$mode"
fi
# Disable edge resistance so Chrome can report even a short drag to the outer window.
mkdir -p /tmp/mistyberry-wm/openbox
printf '%s\n' '<openbox_config><resistance><screen_edge_strength>0</screen_edge_strength></resistance></openbox_config>' > /tmp/mistyberry-wm/openbox/rc.xml
XDG_CONFIG_DIRS=/tmp/mistyberry-wm:/etc/xdg selkies --unix-socket /sandbox/selkies.sock --enable-https false --enable-basic-auth false \
  --wayland false --wm true --wm-maximize true --wm-decorations false --desktop false \
  --wm-menus false --wm-keybinds false --enable-shared false --command-enabled false \
  --file-transfers none --file-dialogs false --printing-enabled false --enable-clipboard true --enable-binary-clipboard false --clipboard-seamless false \
  --microphone-enabled false --webcam-enabled false --audio-enabled true --audio-on-start false \
  --audio-device-name output.monitor --audio-frame-duration-ms 20 --gamepad-enabled false \
  --enable-resize true --manual-resolution false --force-aligned-resolution false --resize-min-short-side 0 &
desktop=$!
for i in {1..160}; do
  if [[ -S /sandbox/selkies.sock ]]; then break; fi
  sleep 0.05
done
chmod 660 /sandbox/selkies.sock
bridge_args=(--listen-port 18080 --uds /sandbox/egress-proxy.sock)
if [[ "$mode_kind" == personal ]]; then
  bridge_args+=(--window-sock /sandbox/window.sock)
else
  bridge_args+=(--cdp-sock /sandbox/cdp.sock --cdp-in /tmp/cdp-in --cdp-out /tmp/cdp-out)
fi
mistyberry-browser-netbridge "${bridge_args[@]}" &
bridge=$!
# Lose the whole session if the host reclaims its bridge after an abnormal exit.
(while [[ -S /sandbox/egress-proxy.sock ]]; do sleep 2; done) &
guard=$!
# Image-only self-tests run without the signed desktop portal mount.
if [[ -x /usr/local/bin/mistyberry-browser-portal ]]; then
  # An isolated session bus with no host socket or service activation.
  export DBUS_SESSION_BUS_ADDRESS="unix:path=$XDG_RUNTIME_DIR/browser-bus"
  cat >"$XDG_RUNTIME_DIR/session.conf" <<'BUS'
  <busconfig><type>session</type><listen>unix:tmpdir=/tmp</listen><auth>EXTERNAL</auth><policy context="default">
  <allow user="*"/><allow own="*"/><allow send_destination="*"/><allow receive_sender="*"/>
  </policy></busconfig>
BUS
  dbus-daemon --config-file="$XDG_RUNTIME_DIR/session.conf" --address="$DBUS_SESSION_BUS_ADDRESS" --nopidfile --fork
  /usr/local/bin/mistyberry-browser-portal &
  portal=$!
  for i in {1..200}; do
    if [[ -S /sandbox/portal.sock ]]; then break; fi
    kill -0 "$portal"
    sleep 0.05
  done
  [[ -S /sandbox/portal.sock ]]
fi
export MISTYBERRY_DESKTOP_MODE="$mode_kind"
args=(--lang="$language" --ozone-platform=x11 --user-data-dir=/sandbox/profile
  --proxy-bypass-list='<-loopback>' --proxy-server=http://127.0.0.1:18080
  --force-webrtc-ip-handling-policy=disable_non_proxied_udp --disable-sync
  --disable-background-mode --disable-component-update --password-store=basic
  --no-first-run --no-default-browser-check --start-maximized --window-size="$1,$2"
  --window-position=0,0)
if [[ "$mode_kind" == personal ]]; then
  initial=about:blank
  if [[ -f /sandbox/launch.url ]]; then
    IFS= read -r initial </sandbox/launch.url
    rm -- /sandbox/launch.url
    [[ "$initial" == https://* || "$initial" == http://* ]] || exit 2
  fi
  /opt/google/chrome/chrome "${args[@]}" "$initial" &
else
  /opt/google/chrome/chrome "${args[@]}" --remote-debugging-pipe about:blank 3</tmp/cdp-in 4>/tmp/cdp-out &
fi
chrome=$!
wait -n "$chrome" "$desktop" "$bridge" "$display" "$guard" "$audio"
