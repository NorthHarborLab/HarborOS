#!/usr/bin/env bash
# 在独立网络和临时文件系统内, 通过真实管理 API 升级及回退 AI 服务
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
kernel=kernel/MistyBerry.Kernel/bin/Release/net11.0/linux-x64/publish
packager=sdk/MistyBerry.Packager/bin/Release/net11.0/linux-x64/publish/mistyberry-packager
stage="${MISTYBERRY_AI_RUNTIME_STAGE:-apps/system/ai-runtime/stage}"
mode="${1:-seed}"
[[ "$mode" = seed || "$mode" = manual ]]
cmp "$stage/manifest.json" apps/system/ai-runtime/manifest.json
test -x "$stage/server/linux-x64/mistyberry-ai-runtime"
upgrade=()
if [[ -n "${MISTYBERRY_AI_RUNTIME_BASELINE_STAGE:-}" ]]; then
  test "$(jq -r .id "$MISTYBERRY_AI_RUNTIME_BASELINE_STAGE/manifest.json")" = ai-runtime
  test -x "$MISTYBERRY_AI_RUNTIME_BASELINE_STAGE/server/linux-x64/mistyberry-ai-runtime"
  upgrade=(--ro-bind "$stage" /upgrade)
  stage="$MISTYBERRY_AI_RUNTIME_BASELINE_STAGE"
fi
bwrap --unshare-all --die-with-parent --clearenv --new-session \
  --ro-bind /usr /usr --symlink usr/bin /bin --symlink usr/sbin /sbin \
  --symlink usr/lib /lib --symlink usr/lib64 /lib64 \
  --ro-bind /etc/os-release /etc/os-release --ro-bind /etc/ld.so.cache /etc/ld.so.cache \
  --ro-bind /var/lib/dpkg/status /var/lib/dpkg/status \
  --dev /dev --proc /proc --tmpfs /tmp --tmpfs /home --dir /home/test --tmpfs /run \
  --ro-bind "$kernel/mistyberry-kernel" /kernel/mistyberry-kernel --ro-bind "$kernel/libe_sqlite3.so" /kernel/libe_sqlite3.so \
  --ro-bind "$packager" /packager --ro-bind "$stage" /factory "${upgrade[@]}" \
  --setenv PATH /usr/bin:/usr/sbin --setenv HOME /home/test --setenv MODE "$mode" --chdir /tmp bash -seu <<'SANDBOX'
set -o pipefail
umask 077
test "$(ip -o link | wc -l)" = 1
mkdir -p native/system packages web
echo '<!doctype html>' > web/index.html
publisher=/tmp/native/system/local-publisher
/packager keygen "$publisher-private.pem" "$publisher-public.pem"
pack() {
  /packager pack "$1" "$2" "$publisher-private.pem" "$publisher-public.pem"
}
pack /factory packages/ai-runtime.mbpkg
if [[ "$MODE" = manual ]]; then
  mkdir packages/manual
  mv packages/ai-runtime.mbpkg packages/manual/
fi
base=$(jq -r .version /factory/manifest.json)
if [[ -d /upgrade ]]; then
  next=$(jq -r .version /upgrade/manifest.json)
  dpkg --compare-versions "$base" lt "$next"
  if cmp -s /factory/server/linux-x64/mistyberry-ai-runtime /upgrade/server/linux-x64/mistyberry-ai-runtime; then
    echo '跨版本验证需要不同的原生程序' >&2
    exit 1
  fi
  pack /upgrade next.mbpkg
else
  cp -R /factory update
  next="${base%.*}.$((${base##*.}+1))"
  jq --arg next "$next" '.version=$next' /factory/manifest.json > update/manifest.json
  pack update next.mbpkg
fi
{
  printf '{"fileName":"ai-runtime-%s.mbpkg","contentBase64":"' "$next"
  base64 -w0 next.mbpkg
  printf '","grantedCapabilities":[]}'
} > install.json

python3 - <<'PY' &
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
class LocalModel(BaseHTTPRequestHandler):
    def do_POST(self):
        if self.headers.get('Transfer-Encoding') == 'chunked':
            data = bytearray()
            while size := int(self.rfile.readline(), 16):
                data.extend(self.rfile.read(size))
                assert self.rfile.read(2) == b'\r\n'
            self.rfile.readline()
        else:
            data = self.rfile.read(int(self.headers['Content-Length']))
        body = json.loads(data)
        assert self.path == '/v1/chat/completions' and body['model'] == 'fixture'
        assert body['messages'][0]['content'] == 'hello'
        self.send_response(200)
        self.send_header('Content-Type','application/json')
        self.end_headers()
        self.wfile.write(b'{"choices":[{"message":{"content":"ok"}}],"usage":{"prompt_tokens":2,"completion_tokens":1}}')
HTTPServer(('127.0.0.1',18089),LocalModel).serve_forever()
PY
model=$!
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
request() {
  local route=$1
  shift
  curl --fail-with-body --max-time 30 -sS -c session -b session -H "Origin: $origin" \
    -H "X-MistyBerry-Shell: 1" -H "Content-Type: application/json" "$origin/api/$route" "$@"
}
check() {
  request system/ai/chat -d '{"modelLogicalName":"runtime","messages":[{"role":"user","content":"hello"}]}' > reply
  jq -e '.reply=="ok" and .promptTokens==2 and .completionTokens==1' reply >/dev/null
  local runtime
  runtime=$(pgrep -f "^/tmp/native/private-apps/ai-runtime/$1/linux-x64/mistyberry-ai-runtime$")
  test "$(ps -o ppid= -p "$runtime" | tr -d ' ')" = "$pid"
  echo "kernel=$pid runtime=$runtime version=$1"
  test "$runtime" != "${last:-}"
  last=$runtime
}
password="$(head -c24 /dev/urandom | base64)"
request auth/bootstrap -d "{\"username\":\"testadmin\",\"displayName\":\"Test\",\"password\":\"$password\"}" >/dev/null
request auth/sudo -d "{\"password\":\"$password\"}" >/dev/null
if [[ "$MODE" = manual ]]; then
  test "$(sqlite3 -readonly native/system/os_core.db "select count(*) from installed_apps where app_id='ai-runtime';")" = 0
  {
    printf '{"fileName":"ai-runtime.mbpkg","contentBase64":"'
    base64 -w0 packages/manual/ai-runtime.mbpkg
    printf '","grantedCapabilities":[]}'
  } > activate.json
  request system/apps/install --data-binary @activate.json >/dev/null
  test "$(sqlite3 -readonly native/system/os_core.db "select factory_version from installed_apps where app_id='ai-runtime' and is_system=1;")" = "$base"
  echo "manual activation verified"
fi
id=$(request system/ai/providers -d '{"name":"test","protocol":"openai-compatible","baseUrl":"http://127.0.0.1:18089/v1","enabled":true}' | jq -r .id)
request system/ai/models -d "{\"providerId\":\"$id\",\"logicalName\":\"runtime\",\"upstreamModel\":\"fixture\",\"inputPricePer1M\":\"1\",\"outputPricePer1M\":\"1\",\"isDefault\":true,\"enabled\":true}" >/dev/null
check "$base"
request system/apps/install --data-binary @install.json >/dev/null
check "$next"
request system/apps/ai-runtime/rollback-factory -d '{}' >/dev/null
check "$base"
kill -TERM "$pid" "$model"
wait "$pid"
SANDBOX
