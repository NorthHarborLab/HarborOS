#!/usr/bin/env bash
# 在目标机器上只读核对静态单元文件, 不启动服务或读取令牌内容
set -euo pipefail
units="${1:-$(dirname "$0")/../../deploy/systemd}"
kernel="$units/harbor-kernel.service"
agent="$units/harbor-host-agent.service"
user="$(sed -n 's/^User=//p' "$kernel")"
group="$(sed -n 's/^Group=//p' "$kernel")"
uid="$(id -u "$user")"
[[ "$uid" != 0 && "$group" == "$(id -gn "$user")" ]] || {
  echo "内核须使用非 root 账号与匹配的主组" >&2
  exit 1
}
grep -Fxq 'User=root' "$agent"
grep -Fxq 'Group=root' "$agent"
grep -Fxq 'LoadCredential=host-agent-token:/run/harbor/host-agent.token' "$kernel"
grep -Fxq 'Environment=Harbor__HostAgentAuthTokenFile=%d/host-agent-token' "$kernel"
grep -F 'ExecStart=' "$agent" | grep -Fq -- " --allow-uid $uid --auth-token-file /run/harbor/host-agent.token"
grep -F 'ExecStartPre=' "$agent" | grep -Fq 'test -S /run/harbor/host-agent.sock; rm -- /run/harbor/host-agent.sock;'
grep -F 'ExecStartPost=' "$agent" | grep -Fq "chown $user:$group /run/harbor/host-agent.sock"
echo "静态配置的内核账号、套接字归属、授权 UID 和凭据路径匹配"
