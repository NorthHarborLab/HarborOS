#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
RUNTIME_DIR="${ROOT_DIR}/.runtime"
BIN_DIR="${RUNTIME_DIR}/bin"
DATA_DIR="${RUNTIME_DIR}/data"
LOG_DIR="${RUNTIME_DIR}/logs"
SOCK_DIR="${RUNTIME_DIR}/run"
AGENT_SOCK="/run/harbor-dev/host-agent.sock"

KERNEL_PUB="${ROOT_DIR}/kernel/MistyBerry.Kernel/bin/Release/net11.0/linux-x64/publish"
AGENT_PUB="${ROOT_DIR}/kernel/MistyBerry.HostAgent/bin/Release/net11.0/linux-x64/publish"

if [[ ! -x "${KERNEL_PUB}/harbor-kernel" || ! -x "${AGENT_PUB}/harbor-host-agent" ]]; then
  echo "Native AOT binaries not found; building now..."
  bash "${ROOT_DIR}/scripts/verify/verify-mistyberry.sh"
fi

mkdir -p "${BIN_DIR}" "${DATA_DIR}" "${LOG_DIR}" "${SOCK_DIR}"

# Stop only MistyBerry processes stored in .runtime/*.pid (never touch any other system or MistyBerry process!)
for pid_file in "${RUNTIME_DIR}/harbor-kernel.pid" "${RUNTIME_DIR}/harbor-host-agent.pid"; do
  if [[ -f "${pid_file}" ]]; then
    old_pid="$(cat "${pid_file}" 2>/dev/null || true)"
    if [[ -n "${old_pid}" ]] && kill -0 "${old_pid}" 2>/dev/null; then
      kill "${old_pid}" 2>/dev/null || sudo -n kill "${old_pid}" 2>/dev/null || true
      for _ in {1..20}; do
        kill -0 "${old_pid}" 2>/dev/null || break
        sleep 0.1
      done
    fi
    rm -f "${pid_file}"
  fi
done

sudo -n systemctl stop harbor-dev-kernel.service harbor-dev-agent.service 2>/dev/null || true
cp -rf "${KERNEL_PUB}/"* "${BIN_DIR}/"
cp -f "${AGENT_PUB}/harbor-host-agent" "${BIN_DIR}/harbor-host-agent"
chmod +x "${BIN_DIR}/harbor-host-agent" "${BIN_DIR}/harbor-kernel"

# 令牌只存在于 root 运行目录与 systemd 凭据副本, 不经命令行或开发数据目录传递
sudo -n systemd-run --unit=harbor-dev-agent --collect \
  -p RuntimeDirectory=harbor-dev -p RuntimeDirectoryMode=0755 \
  "$BIN_DIR/harbor-host-agent" --socket "$AGENT_SOCK" --allow-uid "$(id -u)" \
  --auth-token-file /run/harbor-dev/host-agent.token
for _ in {1..50}; do
  [[ -S "$AGENT_SOCK" ]] && break
  sleep 0.1
done
sudo -n chown "$(id -u):$(id -g)" "$AGENT_SOCK"
sudo -n chmod 600 "$AGENT_SOCK"
scope_cleanup="$(grep '^ExecStopPost=' "$ROOT_DIR/deploy/systemd/harbor-kernel.service")"
sudo -n systemd-run --unit=harbor-dev-kernel --collect --uid="$(id -u)" --gid="$(id -g)" \
  -p "$scope_cleanup" -p TimeoutStopSec=45s \
  -p AmbientCapabilities=CAP_NET_BIND_SERVICE -p BindsTo=harbor-dev-agent.service \
  -p LoadCredential=host-agent-token:/run/harbor-dev/host-agent.token \
  "$BIN_DIR/harbor-kernel" \
  --Harbor:BindAddress=127.0.0.1 \
  --Harbor:ShellPort=81 --Harbor:PackagePort=82 --Harbor:DevPreviewPort=83 \
  --Harbor:DataDirectory="$DATA_DIR" --Harbor:HostAgentSocketPath="$AGENT_SOCK" \
  --Harbor:WebRootDirectory="$BIN_DIR/wwwroot" --Harbor:SystemPackagesDirectory="$BIN_DIR/system-packages"

for _ in {1..30}; do
  if curl -fsS http://127.0.0.1:81/health/ready >/dev/null 2>&1; then
    break
  fi
  sleep 0.2
done

curl -fsS http://127.0.0.1:81/health/ready
echo ""

echo "MistyBerry running on 127.0.0.1:81 (Shell), :82 (Package Sandbox), :83 (DevPreview)"
