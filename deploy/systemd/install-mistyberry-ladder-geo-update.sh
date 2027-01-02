#!/bin/bash
# The source directory is the verified, staged linux-x64 server from the signed package.
set -euo pipefail
src=$(realpath "$1")
cd "$(dirname "$0")"
account=$(systemctl show -p User --value mistyberry-kernel.service)
[[ "$account" =~ ^[a-zA-Z_][a-zA-Z0-9_-]*$ && $(id -u "$account") != 0 ]]
worker=/usr/local/libexec/mistyberry-ladder-worker
install -d -m755 "$worker"
install -m755 "$src/mistyberry-ladder-server" "$worker/"
install -m644 "$src/libe_sqlite3.so" "$worker/"
unit=mistyberry-ladder-geo-update
install -Dm755 "$unit" "/usr/local/libexec/$unit"
install -Dm644 "$unit.service" "$unit.timer" /etc/systemd/system/
install -d -m755 "/etc/systemd/system/$unit.service.d"
printf '[Service]\nEnvironment=LADDER_ACCOUNT=%s\n' "$account" >"/etc/systemd/system/$unit.service.d/10-account.conf"
systemctl daemon-reload
systemctl enable --now "$unit.timer"
systemctl is-active "$unit.timer"
