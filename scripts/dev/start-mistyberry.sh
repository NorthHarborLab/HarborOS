#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
RUNTIME_DIR="${ROOT_DIR}/.runtime"
BIN_DIR="${RUNTIME_DIR}/bin"
DATA_DIR="${RUNTIME_DIR}/data"
LOG_DIR="${RUNTIME_DIR}/logs"
SOCK_DIR="${RUNTIME_DIR}/run"
AGENT_SOCK="/run/mistyberry-dev/host-agent.sock"

KERNEL_PUB="${ROOT_DIR}/kernel/MistyBerry.Kernel/bin/Release/net11.0/linux-x64/publish"
AGENT_PUB="${ROOT_DIR}/kernel/MistyBerry.HostAgent/bin/Release/net11.0/linux-x64/publish"

if [[ ! -x "${KERNEL_PUB}/mistyberry-kernel" || ! -x "${AGENT_PUB}/mistyberry-host-agent" ]]; then
  echo "Native AOT binaries not found; building now..."
  bash "${ROOT_DIR}/scripts/verify/verify-mistyberry.sh"
fi

mkdir -p "${BIN_DIR}" "${DATA_DIR}" "${LOG_DIR}" "${SOCK_DIR}"

# Stop only MistyBerry processes stored in .runtime/*.pid (never touch any other system or MistyBerry process!)
for pid_file in "${RUNTIME_DIR}/mistyberry-kernel.pid" "${RUNTIME_DIR}/mistyberry-host-agent.pid"; do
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

sudo -n systemctl stop mistyberry-dev-kernel.service mistyberry-dev-agent.service 2>/dev/null || true
cp -rf "${KERNEL_PUB}/"* "${BIN_DIR}/"
cp -f "${AGENT_PUB}/mistyberry-host-agent" "${BIN_DIR}/mistyberry-host-agent"
chmod +x "${BIN_DIR}/mistyberry-host-agent" "${BIN_DIR}/mistyberry-kernel"

# 令牌只存在于 root 运行目录与 systemd 凭据副本, 不经命令行或开发数据目录传递
sudo -n systemd-run --unit=mistyberry-dev-agent --collect \
  -p RuntimeDirectory=mistyberry-dev -p RuntimeDirectoryMode=0755 \
  "$BIN_DIR/mistyberry-host-agent" --socket "$AGENT_SOCK" --allow-uid "$(id -u)" \
  --auth-token-file /run/mistyberry-dev/host-agent.token
for _ in {1..50}; do
  [[ -S "$AGENT_SOCK" ]] && break
  sleep 0.1
done
sudo -n chown "$(id -u):$(id -g)" "$AGENT_SOCK"
sudo -n chmod 600 "$AGENT_SOCK"
scope_cleanup="$(grep '^ExecStopPost=' "$ROOT_DIR/deploy/systemd/mistyberry-kernel.service")"
sudo -n systemd-run --unit=mistyberry-dev-kernel --collect --uid="$(id -u)" --gid="$(id -g)" \
  -p "$scope_cleanup" -p TimeoutStopSec=45s \
  -p AmbientCapabilities=CAP_NET_BIND_SERVICE -p BindsTo=mistyberry-dev-agent.service \
  -p LoadCredential=host-agent-token:/run/mistyberry-dev/host-agent.token \
  "$BIN_DIR/mistyberry-kernel" \
  --MistyBerry:BindAddress=127.0.0.1 \
  --MistyBerry:ShellPort=81 --MistyBerry:PackagePort=82 --MistyBerry:DevPreviewPort=83 \
  --MistyBerry:DataDirectory="$DATA_DIR" --MistyBerry:HostAgentSocketPath="$AGENT_SOCK" \
  --MistyBerry:WebRootDirectory="$BIN_DIR/wwwroot" --MistyBerry:SystemPackagesDirectory="$BIN_DIR/system-packages"

for _ in {1..30}; do
  if curl -fsS http://127.0.0.1:81/health/ready >/dev/null 2>&1; then
    break
  fi
  sleep 0.2
done

curl -fsS http://127.0.0.1:81/health/ready
echo ""

echo "MistyBerry running on 127.0.0.1:81 (Shell), :82 (Package Sandbox), :83 (DevPreview)"
