#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
RUNTIME_DIR="${ROOT_DIR}/.runtime"
BIN_DIR="${RUNTIME_DIR}/bin"
DATA_DIR="${RUNTIME_DIR}/data"
LOG_DIR="${RUNTIME_DIR}/logs"
SOCK_DIR="${RUNTIME_DIR}/run"
AGENT_SOCK="${SOCK_DIR}/host-agent.sock"

KERNEL_PUB="${ROOT_DIR}/kernel/Harbor.Kernel/bin/Release/net11.0/linux-x64/publish"
AGENT_PUB="${ROOT_DIR}/kernel/Harbor.HostAgent/bin/Release/net11.0/linux-x64/publish"

if [[ ! -x "${KERNEL_PUB}/harbor-kernel" || ! -x "${AGENT_PUB}/harbor-host-agent" ]]; then
  echo "Native AOT binaries not found; building now..."
  bash "${ROOT_DIR}/scripts/verify/verify-harbor-os.sh"
fi

mkdir -p "${BIN_DIR}" "${DATA_DIR}" "${LOG_DIR}" "${SOCK_DIR}"

# Stop only HarborOS processes stored in .runtime/*.pid (never touch any other system or HarborWorkbench process!)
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

cp -rf "${KERNEL_PUB}/"* "${BIN_DIR}/"
cp -f "${AGENT_PUB}/harbor-host-agent" "${BIN_DIR}/harbor-host-agent"
chmod +x "${BIN_DIR}/harbor-host-agent" "${BIN_DIR}/harbor-kernel"

# Grant CAP_NET_BIND_SERVICE so non-root harbor-kernel can bind 0.0.0.0:81 / :82 / :83
sudo -n setcap 'cap_net_bind_service=+ep' "${BIN_DIR}/harbor-kernel"

CURRENT_UID="$(id -u)"
sudo -n rm -f "${AGENT_SOCK}"
sudo -n bash -c "nohup '${BIN_DIR}/harbor-host-agent' --socket '${AGENT_SOCK}' --allow-uid '${CURRENT_UID}' > '${LOG_DIR}/host-agent.log' 2>&1 & echo \$! > '${RUNTIME_DIR}/harbor-host-agent.pid'"
sleep 0.3
sudo -n chown "${CURRENT_UID}:$(id -g)" "${AGENT_SOCK}" "${RUNTIME_DIR}/harbor-host-agent.pid" 2>/dev/null || true

nohup "${BIN_DIR}/harbor-kernel" \
  --Harbor:BindAddress=0.0.0.0 \
  --Harbor:ShellPort=81 \
  --Harbor:PackagePort=82 \
  --Harbor:DevPreviewPort=83 \
  --Harbor:DataDirectory="${DATA_DIR}" \
  --Harbor:HostAgentSocketPath="${AGENT_SOCK}" \
  --Harbor:WebRootDirectory="${BIN_DIR}/wwwroot" \
  --Harbor:SystemPackagesDirectory="${BIN_DIR}/system-packages" \
  > "${LOG_DIR}/kernel.log" 2>&1 &
echo $! > "${RUNTIME_DIR}/harbor-kernel.pid"

for _ in {1..30}; do
  if curl -fsS http://127.0.0.1:81/health/ready >/dev/null 2>&1; then
    break
  fi
  sleep 0.2
done

curl -fsS http://127.0.0.1:81/health/ready
echo ""

PACKAGER_PUB="${ROOT_DIR}/sdk/Harbor.Packager/bin/Release/net11.0/linux-x64/publish/harbor-packager"
PRIV_PEM="${DATA_DIR}/system/local-publisher-private.pem"
PUB_PEM="${DATA_DIR}/system/local-publisher-public.pem"
if [[ -x "${PACKAGER_PUB}" && -f "${PRIV_PEM}" && -f "${PUB_PEM}" ]]; then
  mkdir -p "${DATA_DIR}/package-repo"
  for app in harbor-devkit harbor-apiman harbor-db harbor-docker harbor-ladder harbor-code harbor-agent; do
    stage_dir="${ROOT_DIR}/apps/${app}/stage"
    if [[ -d "${stage_dir}" ]]; then
      out_hpkg="${DATA_DIR}/package-repo/${app}-1.0.0.hpkg"
      "${PACKAGER_PUB}" pack "${stage_dir}" "${out_hpkg}" "${PRIV_PEM}" "${PUB_PEM}" >/dev/null
      "${PACKAGER_PUB}" verify "${out_hpkg}" "${PUB_PEM}" >/dev/null
    fi
  done
fi

echo "HarborOS running on 0.0.0.0:81 (Shell), 0.0.0.0:82 (Package Sandbox), 0.0.0.0:83 (DevPreview)"
