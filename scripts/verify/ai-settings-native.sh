#!/usr/bin/env bash
# 在临时账号目录中升级 AI 配置, 通过真实应用代理验收预览和提交
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
kernel="${MISTYBERRY_KERNEL_DIR:-kernel/MistyBerry.Kernel/bin/Release/net11.0/linux-x64/publish}"
packager=sdk/MistyBerry.Packager/bin/Release/net11.0/linux-x64/publish/mistyberry-packager
current="${MISTYBERRY_AI_SETTINGS_STAGE:?请指定 AI 配置候选包目录}"
baseline="${MISTYBERRY_AI_SETTINGS_BASELINE_STAGE:?请指定正在使用的旧版 AI 配置候选目录}"
cmp "$current/manifest.json" apps/system/ai-settings/manifest.json
test "$(jq -r .id "$baseline/manifest.json")" = ai-settings
test "$(id -u)" -ne 0
bwrap --unshare-all --die-with-parent --clearenv --new-session \
  --ro-bind /usr /usr --symlink usr/bin /bin --symlink usr/sbin /sbin \
  --symlink usr/lib /lib --symlink usr/lib64 /lib64 \
  --ro-bind /etc/os-release /etc/os-release --ro-bind /etc/ld.so.cache /etc/ld.so.cache \
  --ro-bind /var/lib/dpkg/status /var/lib/dpkg/status \
  --dev /dev --proc /proc --tmpfs /tmp --tmpfs /home --dir /home/test --tmpfs /run \
  --ro-bind "$kernel/mistyberry-kernel" /kernel/mistyberry-kernel --ro-bind "$kernel/libe_sqlite3.so" /kernel/libe_sqlite3.so \
  --ro-bind "$packager" /packager --ro-bind "$baseline" /factory --ro-bind "$current" /candidate \
  --setenv PATH /usr/bin:/usr/sbin --setenv HOME /home/test --chdir /tmp bash -seu <<'SANDBOX'
set -o pipefail
umask 077
test "$(ip -o link | wc -l)" = 1
printf 'demo:x:%s:%s:test:/home/test:/bin/bash\n' "$(id -u)" "$(id -g)" > /etc/passwd
mkdir -p native/system packages web
echo '<!doctype html>' > web/index.html
publisher=/tmp/native/system/local-publisher
/packager keygen "$publisher-private.pem" "$publisher-public.pem"
/packager pack /factory packages/ai-settings.mbpkg "$publisher-private.pem" "$publisher-public.pem"
/packager pack /candidate update.mbpkg "$publisher-private.pem" "$publisher-public.pem"
{
  printf '{"fileName":"ai-settings.mbpkg","contentBase64":"'
  base64 -w0 update.mbpkg
  printf '","grantedCapabilities":%s}' "$(jq -c .capabilities /candidate/manifest.json)"
} > install.json
export MistyBerry__DataDirectory=/tmp/native MistyBerry__SystemPackagesDirectory=/tmp/packages
export MistyBerry__WebRootDirectory=/tmp/web MistyBerry__BindAddress=127.0.0.1
export MistyBerry__ShellPort=18081 MistyBerry__PackagePort=18082 MistyBerry__DevPreviewPort=18083
export MistyBerry__AutoSyncLinuxUsersOnStartup=false
/kernel/mistyberry-kernel >kernel.log 2>&1 &
pid=$!
origin=http://127.0.0.1:18081
for attempt in {1..120}; do
  if curl -fs "$origin/health/ready" >/dev/null; then break; fi
  if ! kill -0 "$pid" 2>/dev/null; then tail -20 kernel.log; exit 1; fi
  sleep 0.25
done
call() {
  local route=$1 expected=$2 status
  shift 2
  status=$(curl -sS --max-time 30 -o response -w '%{http_code}' -c session -b session -H "Origin: $origin" \
    -H "X-MistyBerry-Shell: 1" -H "Content-Type: application/json" "$origin/api/$route" "$@")
  if [[ $status != $expected ]]; then
    echo "unexpected $route $status" >&2
    jq -c '{code,message}' response >&2 || true
    tail -12 kernel.log >&2
    exit 1
  fi
}
password="$(head -c24 /dev/urandom | base64)"
call auth/bootstrap '2*' -d "{\"username\":\"testadmin\",\"displayName\":\"Test\",\"password\":\"$password\"}"
call auth/sudo '2*' -d "{\"password\":\"$password\"}"
# 仅修改无网沙箱新建的测试账号, 绑定临时 passwd 中的非特权用户
sqlite3 native/system/os_core.db "update accounts set linux_uid=$(id -u) where username='testadmin'"
call system/apps/install '2*' --data-binary @install.json
call desktop/catalog 200
jq -c '.items[] | select(.id=="ai-settings") | {id,mbpkgBackend,aiManagement,permissions,optionalPermissions}' response
jq -e '.items[] | select(.id=="ai-settings") | .mbpkgBackend and .aiManagement=="settings" and
  .permissions==["ai.settings/read"] and .optionalPermissions==["ai.settings/edit","ai.model/read"]' response >/dev/null
route=apps/ai-settings/management
call "$route" 200
jq -e '.canWrite and (.engines|length==3)' response >/dev/null
jq '{version,profile:{schema:1,skills:[{name:"demo",description:"Demo",targets:["codex","agy"],body:"Shared",variants:{agy:"Override"}}],mcp:[{name:"docs",url:"https://example.invalid/mcp",targets:["codex","agy"]}]}}' response > save.json
call "$route/save" 200 -d @save.json
jq '{version}' response > version.json
call "$route/save" 409 -d @save.json
call "$route/plan" 200 -d @version.json
jq -e '.changes|length==5' response >/dev/null
test ! -e /home/test/.codex/config.toml
jq -s '.[0]+(.[1]|{reviewId})' version.json response > grant.json
call "$route/apply" 200 -d @grant.json
call "$route/apply" 409 -d @grant.json
grep -q 'Shared' /home/test/.codex/skills/demo/SKILL.md
grep -q 'Override' /home/test/.gemini/config/skills/demo/SKILL.md
grep -q 'example.invalid' /home/test/.codex/config.toml
jq -e '.mcpServers.docs.serverUrl=="https://example.invalid/mcp"' /home/test/.gemini/config/mcp_config.json >/dev/null
call "$route/plan" 200 -d @version.json
jq -e '.changes==[]' response >/dev/null
sqlite3 native/system/os_core.db "delete from app_capability_grants where app_id='ai-settings' and capability='ai.settings/edit'"
call "$route/save" 403 -d @save.json
call system/apps/ai-settings/rollback-factory '2*' -d '{}'
test "$(sqlite3 -readonly native/system/os_core.db "select active_version from installed_apps where app_id='ai-settings'")" = "$(jq -r .version /factory/manifest.json)"
grep -q 'Shared' /home/test/.codex/skills/demo/SKILL.md
kill -TERM "$pid"
wait "$pid"
echo "AI 配置升级、同步、撤权及回退通过"
SANDBOX
