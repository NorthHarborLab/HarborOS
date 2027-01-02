#!/usr/bin/env bash
# 使用独立的临时用户服务模拟内核被强杀, 不操作已部署的服务或真实应用
set -euo pipefail
unit_file="$(dirname "$0")/../../deploy/systemd/mistyberry-kernel.service"
post="$(grep '^ExecStopPost=' "$unit_file")"
nonce="$(tr -d - </proc/sys/kernel/random/uuid)"
service="mistyberry-scope-test-$nonce.service"
control="mistyberry-app-$nonce-$nonce.scope"
scope=""
cleanup() {
  systemctl --user stop "$service" "$control" ${scope:+"$scope"} 2>/dev/null || true
  systemctl --user reset-failed "$service" 2>/dev/null || true
}
trap cleanup EXIT

systemd-run --user --quiet --unit="$service" -p "$post" \
  -p 'UnsetEnvironment=XDG_RUNTIME_DIR DBUS_SESSION_BUS_ADDRESS' /usr/bin/sleep 60
invocation="$(systemctl --user show "$service" -p InvocationID --value)"
[[ "$invocation" =~ ^[0-9a-f]{32}$ && "$invocation" != "$nonce" ]]
scope="mistyberry-app-$invocation-$nonce.scope"
systemd-run --user --quiet --collect --scope --unit="$control" /usr/bin/sleep 60 &
control_pid=$!
systemd-run --user --quiet --collect --scope --unit="$scope" --property=TimeoutStopSec=3s \
  /bin/bash -c 'trap "" TERM; exec /usr/bin/sleep 60' &
backend_pid=$!
for _ in {1..100}; do
  if grep -Fq "/$scope" "/proc/$backend_pid/cgroup" && grep -Fq "/$control" "/proc/$control_pid/cgroup" &&
      [[ "$(cat "/proc/$backend_pid/comm")" == sleep ]]; then
    break
  fi
  sleep 0.1
done
grep -Fq "/$scope" "/proc/$backend_pid/cgroup"
grep -Fq "/$control" "/proc/$control_pid/cgroup"
[[ "$(cat "/proc/$backend_pid/comm")" == sleep ]]
systemctl --user kill --kill-whom=main --signal=KILL "$service"
for _ in {1..100}; do
  [[ -e "/proc/$backend_pid" ]] || break
  sleep 0.1
done
[[ ! -e "/proc/$backend_pid" ]]
status=0
wait "$backend_pid" || status=$?
[[ "$status" == 137 ]]
systemctl --user is-active --quiet "$control"
grep -Fq "/$control" "/proc/$control_pid/cgroup"
echo '内核异常退出后的作用域回收通过, 其他启动实例保持运行'
