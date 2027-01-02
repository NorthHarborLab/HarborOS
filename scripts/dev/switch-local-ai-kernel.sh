#!/usr/bin/env bash
# 只适用于现有 systemd 生产布局。必须由本机管理员在维护窗口显式执行。
set -euo pipefail
umask 077
export PATH=/usr/sbin:/usr/bin:/sbin:/bin
root=/opt/mistyberry/os
data=/var/lib/mistyberry-os
manual="$root/system-packages/manual"
service=mistyberry-kernel.service
bundle="$(cd "$(dirname "$0")" && pwd -P)"
cd "$bundle"
test -s release.sha256
sha256sum --check --strict release.sha256
test "$(systemctl show -p User --value "$service")" = hope
test -x "$root/mistyberry-kernel" && test -d "$data/system"
test ! -L "$root" && test ! -L "$root/system-packages"
systemctl is-active --quiet mistyberry-host-agent.service
systemctl is-active --quiet "$service"
test -S /run/mistyberry/host-agent.sock
test -z "$(find "$root/system-packages" -maxdepth 1 -name 'ai-runtime*.mbpkg' -print -quit)"
test ! -e "$manual" && test ! -L "$manual"
test "$(sqlite3 -readonly "$data/system/os_core.db" "SELECT count(*) FROM installed_apps WHERE app_id='ai-runtime'")" = 0
test "$(df -B1 --output=avail /var/backups | tail -1)" -gt 10737418240
if [[ ${1:-} == --check ]]; then
  echo '预检通过，未修改系统'
  exit 0
fi
if [[ $EUID != 0 || $# != 0 ]]; then
  echo '请由管理员在维护窗口运行，不接受额外参数' >&2
  exit 1
fi
exec 9>/run/lock/mistyberry-ai-kernel-deploy.lock
flock -n 9
backup="$(mktemp -d /var/backups/mistyberry-ai-kernel.XXXXXXXX)"
echo "恢复目录 $backup"
stage="$(mktemp -d "$root/.ai-kernel.XXXXXXXX")"
install -m 755 mistyberry-kernel "$stage/mistyberry-kernel"
install -m 644 ai-runtime.mbpkg "$stage/ai-runtime.mbpkg"
cmp mistyberry-kernel "$stage/mistyberry-kernel"
cmp ai-runtime.mbpkg "$stage/ai-runtime.mbpkg"
cp -p "$root/mistyberry-kernel" "$backup/mistyberry-kernel"
cmp "$backup/mistyberry-kernel" "$root/mistyberry-kernel"
health() {
  for attempt in {1..80}; do
    if systemctl is-active --quiet "$service" && curl -fsS --noproxy '*' --max-time 3 http://127.0.0.1:81/health/ready >/dev/null 2>&1; then
      curl --noproxy '*' -fsS --max-time 5 http://127.0.0.1:81/desktop-config.json | jq -e 'type=="object"' >/dev/null
      return $?
    fi
    sleep 0.5
  done
  return 1
}
rollback() {
  local rc=$?
  trap - EXIT
  echo "更新失败，恢复原服务。数据备份保留在 $backup" >&2
  systemctl stop "$service"
  install -m 755 "$backup/mistyberry-kernel" "$stage/restore"
  mv -fT "$stage/restore" "$root/mistyberry-kernel"
  if [[ -f "$manual/ai-runtime.mbpkg" ]] && cmp -s ai-runtime.mbpkg "$manual/ai-runtime.mbpkg"; then
    mv -T "$manual/ai-runtime.mbpkg" "$stage/returned.mbpkg"
    rmdir "$manual"
  fi
  systemctl start "$service"
  health
  exit "$rc"
}
trap rollback EXIT
systemctl stop "$service"
tar --acls --xattrs -cpf "$backup/state.tar" -C / var/lib/mistyberry-os/{system,app-data,private-apps,public-packages} opt/mistyberry/os/system-packages etc/systemd/system/mistyberry-kernel.service
tar --acls --xattrs -df "$backup/state.tar" -C /
mkdir -m 755 "$manual"
mv -T "$stage/ai-runtime.mbpkg" "$manual/ai-runtime.mbpkg"
mv -fT "$stage/mistyberry-kernel" "$root/mistyberry-kernel"
systemctl start "$service"
health
cmp "$root/mistyberry-kernel" mistyberry-kernel
cmp "$manual/ai-runtime.mbpkg" ai-runtime.mbpkg
systemctl is-active --quiet mistyberry-host-agent.service
test "$(sqlite3 -readonly "$data/system/os_core.db" "SELECT count(*) FROM installed_apps WHERE app_id='ai-runtime'")" = 0
trap - EXIT
rmdir "$stage"
echo "内核已切换，Runtime 尚未安装。请先在软件中心安装 MistyBerry AI Runtime，然后升级 MistyBerry Agent。恢复目录 $backup"
