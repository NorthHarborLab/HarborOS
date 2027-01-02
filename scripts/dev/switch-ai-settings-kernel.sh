#!/usr/bin/env bash
# 仅供本机维护窗口切换目录兼容内核, 健康检查通过后向软件中心开放 AI 配置
set -euo pipefail
umask 077
export PATH=/usr/sbin:/usr/bin:/sbin:/bin
root=/opt/mistyberry/os
data=/var/lib/mistyberry-os
repo="$data/package-repo"
name=ai-settings-1.2.0.mbpkg
pending="$repo/pending-ai-settings-1.2.0"
service=mistyberry-kernel.service
bundle="$(cd "$(dirname "$0")" && pwd -P)"
cd "$bundle"
test -s release.sha256
sha256sum --check --strict release.sha256
test "$(systemctl show -p User --value "$service")" = hope
[[ $(systemctl show -p ExecStart --value "$service") == "{ path=$root/mistyberry-kernel ;"* ]]
for path in "$root" "$repo" "$pending" "$pending/$name" "$root/mistyberry-kernel" "$repo/$name"; do
  test ! -L "$path"
done
test -f "$pending/$name"
test -x "$root/mistyberry-kernel"
systemctl is-active --quiet "$service"
systemctl is-active --quiet mistyberry-host-agent.service
test -S /run/mistyberry/host-agent.sock
health() {
  for attempt in {1..80}; do
    if systemctl is-active --quiet "$service" && curl --noproxy '*' -fsS --max-time 3 http://127.0.0.1:81/health/ready >/dev/null 2>&1; then
      curl --noproxy '*' -fsS --max-time 5 http://127.0.0.1:81/desktop-config.json | jq -e 'type=="object"' >/dev/null
      return $?
    fi
    sleep 0.5
  done
  return 1
}
health
if [[ -f "$repo/$name" ]] && cmp -s "$pending/$name" "$repo/$name" && cmp -s mistyberry-kernel "$root/mistyberry-kernel"; then
  echo '兼容内核和软件中心候选已就绪'
  exit 0
fi
test ! -e "$repo/$name"
check_app() {
  local as_user=()
  if [[ $EUID == 0 ]]; then
    as_user=(runuser -u hope --)
  fi
  test "$("${as_user[@]}" sqlite3 -readonly "$data/system/os_core.db" "SELECT has_backend FROM installed_apps WHERE app_id='ai-settings'")" = 0
}
check_app
test "$(df -B1 --output=avail /var/backups | tail -1)" -gt 10737418240
if ! cmp -s mistyberry-kernel "$root/mistyberry-kernel"; then
  sha256sum --check --strict baseline.sha256 || { echo '本机内核基线已改变, 请重新核对版本'; exit 1; }
fi
if [[ ${1:-} == --check ]]; then
  echo '预检通过, 未修改运行环境'
  exit 0
fi
if [[ $EUID != 0 || $# != 0 ]]; then
  echo '请由管理员在维护窗口运行, 不接受额外参数' >&2
  exit 1
fi
exec 9>/run/lock/mistyberry-ai-kernel-deploy.lock
flock -n 9
check_running() {
  local pid
  pid="$(systemctl show -p MainPID --value "$service")"
  [[ $pid =~ ^[1-9][0-9]*$ ]]
  cmp "/proc/$pid/exe" "$root/mistyberry-kernel"
}
check_running
if ! cmp -s mistyberry-kernel "$root/mistyberry-kernel"; then
  sha256sum --check --strict baseline.sha256
  backup="$(mktemp -d /var/backups/mistyberry-ai-settings.XXXXXXXX)"
  echo "备份目录 $backup"
  stage="$(mktemp -d "$root/.ai-settings.XXXXXXXX")"
  install -m 755 mistyberry-kernel "$stage/mistyberry-kernel"
  cmp mistyberry-kernel "$stage/mistyberry-kernel"
  cp -p "$root/mistyberry-kernel" "$backup/mistyberry-kernel"
  cmp "$backup/mistyberry-kernel" "$root/mistyberry-kernel"
  rollback() {
    local rc=$?
    trap - EXIT
    echo "更新失败, 正在恢复旧内核。备份保留在 $backup" >&2
    systemctl stop "$service"
    install -m 755 "$backup/mistyberry-kernel" "$stage/restore"
    mv -fT "$stage/restore" "$root/mistyberry-kernel"
    systemctl start "$service"
    health
    exit "$rc"
  }
  trap rollback EXIT
  systemctl stop "$service"
  files=(var/lib/mistyberry-os/{system,app-data,private-apps,public-packages} opt/mistyberry/os/system-packages etc/systemd/system/mistyberry-kernel.service)
  tar --acls --xattrs -cpf "$backup/state.tar" -C / "${files[@]}"
  tar --acls --xattrs -df "$backup/state.tar" -C /
  mv -fT "$stage/mistyberry-kernel" "$root/mistyberry-kernel"
  systemctl start "$service"
  health
  check_running
  cmp "$root/mistyberry-kernel" mistyberry-kernel
  systemctl is-active --quiet mistyberry-host-agent.service
  trap - EXIT
  rmdir "$stage"
fi
check_app
sha256sum --check --strict release.sha256
runuser -u hope -- ln -T "$pending/$name" "$repo/$name"
echo "AI 配置候选已开放。请刷新软件中心自行升级, 并核准新增的 audit.write 权限。"
