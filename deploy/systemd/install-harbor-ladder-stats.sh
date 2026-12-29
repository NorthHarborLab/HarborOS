#!/bin/bash
# Run after granting the Ladder backend access to the local core socket.
set -euo pipefail
cd "$(dirname "$0")"
zone=${1:-Asia/Shanghai}
account=$(systemctl show -p User --value harbor-kernel.service)
[[ "$account" =~ ^[a-zA-Z_][a-zA-Z0-9_-]*$ && $(id -u "$account") != 0 ]]
[[ "$zone" =~ ^[a-zA-Z0-9_+/-]+$ ]]
python3 -I -c 'import sys, zoneinfo; zoneinfo.ZoneInfo(sys.argv[1])' "$zone"
unit=harbor-ladder-stats.service
install -Dm755 harbor-ladder-stats /usr/local/libexec/harbor-ladder-stats
install -Dm644 "$unit" "/etc/systemd/system/$unit"
install -d -m755 "/etc/systemd/system/$unit.d"
printf '[Service]\nUser=%s\nEnvironment=LADDER_STATS_ZONE=%s\n' "$account" "$zone" >"/etc/systemd/system/$unit.d/10-account.conf"
systemctl daemon-reload
systemctl enable "$unit"
systemctl restart "$unit"
systemctl is-active "$unit"
