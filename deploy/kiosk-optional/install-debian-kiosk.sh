#!/usr/bin/env bash
set -euo pipefail

# MistyBerry 可选开机直进系统桌面安装脚本 (Minimal Debian 12/13)
# 注意: MistyBerry 默认以无头后台服务运行并支持 http://<IP>:81 远程访问;
# 仅当需要将本机配置为接显示器开机直进 MistyBerry 全屏桌面时，以 root 按需执行本脚本。

MODE="${1:-xorg}" # 可选: xorg (Xorg + Openbox + Chromium) 或 wayland (Cage + Chromium 零撕裂)
KIOSK_USER="${MISTYBERRY_KIOSK_USER:-mistyberry-desktop}"
TARGET_URL="${MISTYBERRY_KIOSK_URL:-http://127.0.0.1:81}"

if [[ "$(id -u)" -ne 0 ]]; then
  echo "请以 root 权限运行本可选安装脚本: sudo bash $0 [xorg|wayland]" >&2
  exit 1
fi

apt-get update
apt-get install -y --no-install-recommends \
  chromium \
  fonts-noto-cjk \
  fonts-inter \
  fonts-jetbrains-mono \
  fontconfig \
  fcitx5 \
  fcitx5-chinese-addons \
  dbus-x11

if [[ "$MODE" == "wayland" ]]; then
  apt-get install -y --no-install-recommends cage seatd
else
  apt-get install -y --no-install-recommends xserver-xorg-core xserver-xorg-input-all xinit openbox x11-xserver-utils
fi

# 写入高锐利度中英文字体抗锯齿配置
cat >/etc/fonts/local.conf <<'EOF'
<?xml version="1.0"?>
<!DOCTYPE fontconfig SYSTEM "urn:fontconfig:fonts.dtd">
<fontconfig>
  <match target="font">
    <edit name="antialias" mode="assign"><bool>true</bool></edit>
    <edit name="hinting" mode="assign"><bool>true</bool></edit>
    <edit name="hintstyle" mode="assign"><const>hintslight</const></edit>
    <edit name="rgba" mode="assign"><const>rgb</const></edit>
  </match>
</fontconfig>
EOF
fc-cache -f

if ! id "$KIOSK_USER" >/dev/null 2>&1; then
  useradd -m -s /bin/bash -G video,render,audio,input "$KIOSK_USER"
fi

cat >/usr/local/bin/mistyberry-kiosk-session <<EOF
#!/usr/bin/env bash
set -euo pipefail
CHROMIUM_FLAGS=(
  "--kiosk"
  "--app=${TARGET_URL}"
  "--noerrdialogs"
  "--disable-infobars"
  "--no-first-run"
  "--overscroll-history-navigation=0"
  "--enable-gpu-rasterization"
  "--enable-zero-copy"
  "--ignore-gpu-blocklist"
)

if [[ "${MODE}" == "wayland" ]]; then
  exec cage -s -- chromium --ozone-platform=wayland "\${CHROMIUM_FLAGS[@]}"
else
  xset s off -dpms
  openbox --sm-disable &
  exec chromium --ozone-platform=x11 "\${CHROMIUM_FLAGS[@]}"
fi
EOF
chmod 0755 /usr/local/bin/mistyberry-kiosk-session

echo "MistyBerry 可选开机桌面 (${MODE}) 已就绪；同时仍可通过局域网 http://<本机IP>:81 远程访问与调试。"
