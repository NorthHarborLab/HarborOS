#!/usr/bin/env bash
# 在断网沙箱演练 Agent 升级, 模型记账及回退
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
kernel="${MISTYBERRY_KERNEL_DIR:-kernel/MistyBerry.Kernel/bin/Release/net11.0/linux-x64/publish}"
packager=sdk/MistyBerry.Packager/bin/Release/net11.0/linux-x64/publish/mistyberry-packager
current="${MISTYBERRY_AGENT_STAGE:?请指定 Agent 候选包目录}"
baseline="${MISTYBERRY_AGENT_BASELINE_STAGE:?请指定正在使用的旧版 Agent 候选目录}"
runtime="${MISTYBERRY_AI_RUNTIME_STAGE:?请指定 Runtime 候选目录}"
cmp "$runtime/manifest.json" apps/system/ai-runtime/manifest.json
cmp "$current/manifest.json" apps/mistyberry-agent/manifest.json
test "$(jq -r .id "$baseline/manifest.json")" = mistyberry-agent
dpkg --compare-versions "$(jq -r .version "$baseline/manifest.json")" lt "$(jq -r .version "$current/manifest.json")"
test "$(id -u)" -ne 0
bwrap --unshare-all --die-with-parent --clearenv --new-session \
  --ro-bind /usr /usr --symlink usr/bin /bin --symlink usr/sbin /sbin \
  --symlink usr/lib /lib --symlink usr/lib64 /lib64 \
  --ro-bind /etc/os-release /etc/os-release --ro-bind /etc/ld.so.cache /etc/ld.so.cache \
  --ro-bind /var/lib/dpkg/status /var/lib/dpkg/status \
  --dev /dev --proc /proc --tmpfs /tmp --tmpfs /home --dir /home/test --tmpfs /run \
  --ro-bind "$kernel/mistyberry-kernel" /kernel/mistyberry-kernel --ro-bind "$kernel/libe_sqlite3.so" /kernel/libe_sqlite3.so \
  --ro-bind "$runtime" /runtime --ro-bind "$packager" /packager --ro-bind "$baseline" /factory --ro-bind "$current" /candidate \
  --setenv PATH /usr/bin:/usr/sbin --setenv HOME /home/test --chdir /tmp bash -seu <<'SANDBOX'
set -o pipefail
trap 'echo "fixture failed at line $LINENO" >&2' ERR
umask 077
test "$(ip -o link | wc -l)" = 1
printf 'demo:x:%s:%s:test:/home/test:/bin/bash\n' "$(id -u)" "$(id -g)" > /etc/passwd
mkdir -p native/system packages web
echo '<!doctype html>' > web/index.html
publisher=/tmp/native/system/local-publisher
/packager keygen "$publisher-private.pem" "$publisher-public.pem"
/packager pack /runtime packages/ai-runtime.mbpkg "$publisher-private.pem" "$publisher-public.pem"
for version in factory candidate; do
  /packager pack "/$version" "$version.mbpkg" "$publisher-private.pem" "$publisher-public.pem"
  /packager verify "$version.mbpkg" "$publisher-public.pem"
done
install_agent() {
  local version=$1 downgrade=$2
  {
    printf '{"fileName":"mistyberry-agent.mbpkg","contentBase64":"'
    base64 -w0 "$version.mbpkg"
    printf '","grantedCapabilities":%s,"autoInstallAptDependencies":false,"allowDowngrade":%s}' \
      "$(jq -c .capabilities "/$version/manifest.json")" "$downgrade"
  } > install.json
  call system/apps/install '2*' --data-binary @install.json
  call apps/mistyberry-agent/status 200
  jq -e --arg expected "$(jq -r .version "/$version/manifest.json")" \
    '.id=="mistyberry-agent" and .version==$expected' response >/dev/null
  jq -r '"installed \(.id) \(.version)"' response
}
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
        messages = body["messages"]
        assert body["stream"] and messages[0]["role"] == "system"
        assert "MistyBerry Agent" in messages[0]["content"] and body["max_tokens"] == 4096
        last = messages[-1]
        change = {"content": "checked\n[MISTYBERRY_NEXT]"}
        if body.get("tools"):
            assert {tool["function"]["name"] for tool in body["tools"]} == {"read_file","list_files","apply_patch"}
            if last["role"] == "user":
                assert len(messages) == 2 and last["content"] == "edit"
                name, args = "read_file", {"path":"demo.txt"}
            elif last["tool_call_id"] == "read_file":
                assert last["content"] == "before"
                name, args = "apply_patch", {"path":"demo.txt","before":"before","after":"after"}
            else:
                assert last["tool_call_id"] == "apply_patch" and last["content"] == "Saved demo.txt"
                name, change = None, {"content":"patch confirmed"}
            if name:
                change = {"tool_calls":[{"index":0,"id":name,"type":"function",
                                        "function":{"name":name,"arguments":json.dumps(args)}}]}
        else:
            assert last["role"] == "user" and "Objective: verify" in last["content"]
        self.send_response(200)
        self.send_header("Content-Type","text/event-stream")
        self.end_headers()
        finish = "tool_calls" if "tool_calls" in change else "stop"
        frame = {"choices":[{"delta":change,"finish_reason":finish}]}
        self.wfile.write(("data: " + json.dumps(frame) + "\n\n").encode())
        self.wfile.write(b'data: {"choices":[],"usage":{"prompt_tokens":15,"completion_tokens":7}}\n\ndata: [DONE]\n\n')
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
call() {
  local route=$1 expected=$2 status
  shift 2
  status=$(curl -sS --max-time 90 -o response -w '%{http_code}' -c session -b session -H "Origin: $origin" \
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
call system/ai/providers 201 -d '{"name":"test","protocol":"openai-compatible","baseUrl":"http://127.0.0.1:18089/v1","enabled":true}'
provider=$(jq -er .id response)
call system/ai/models 201 -d "{\"providerId\":\"$provider\",\"logicalName\":\"runtime\",\"upstreamModel\":\"fixture\",\"inputPricePer1M\":\"1\",\"outputPricePer1M\":\"1\",\"isDefault\":true,\"enabled\":true}" >/dev/null
install_agent factory false
route=apps/mistyberry-agent
mkdir -p /home/test/project
call "$route/projects" 200 -d '{"name":"test","rootPath":"/home/test/project","defaultEngine":"custom","defaultApiMode":"assistant"}'
workspace=$(jq -er .id response)
call "$route/sessions" 200 -d "{\"workspaceId\":\"$workspace\",\"engine\":\"custom\",\"model\":\"runtime\",\"apiMode\":\"assistant\",\"title\":\"before\"}"
id=$(jq -er .id response)
call system/apps/mistyberry-agent/runtime '2*' -d '{"action":"stop"}'
database=$(find /tmp/native -name agent.db -type f)
test -f "$database"
sqlite3 "$database" ".backup /tmp/baseline.db"
install_agent candidate false
call system/ai/budgets 204 -X PUT -d '{"scopeKey":"app:mistyberry-agent","dailyLimitUsd":"1","maxOutputTokens":4096,"maxConcurrency":1,"updatedAtMs":0}'
call "$route/workspaces?projectId=$workspace" 200
jq -e '.[0].existsOnDisk' response >/dev/null
call "$route/sessions/$id" 200
jq -e '.session.title=="before"' response >/dev/null
call "$route/workbench/sessionGoal" 200 -d "{\"args\":[\"$id\",{\"action\":\"save\",\"revision\":0,\"objective\":\"verify\",\"criterion\":\"fixture accepted\",\"maxTurns\":1,\"minutes\":5}]}"
call "$route/workbench/advanceGoal" 200 -d "{\"args\":[\"$id\",\"once\",1,0,false]}"
key=$(jq -er .turnKey response)
call "$route/sessions/$id/run" 200 -d "{\"turnKey\":\"$key\"}"
if ! jq -e '.status=="completed"' response >/dev/null; then
  call "$route/sessions/$id" 200
  jq '.session | {status,lastError}' response
  exit 1
fi
call "$route/workbench/sessionGoal" 200 -d "{\"args\":[\"$id\",{\"action\":\"snapshot\"}]}"
jq -e '.status=="limit" and .usedTurns==1' response >/dev/null
seq=$(jq -er .latestSequence response)
call "$route/workbench/advanceGoal" 409 -d "{\"args\":[\"$id\",\"extra\",2,$seq,false]}"
call "$route/sessions/$id" 200
jq -e '.events | any(.kind=="assistant" and (.content|contains("checked")))' response >/dev/null
jq -e '.events | any(.metadata.type=="usage" and .payload.total.outputTokens==7)' response >/dev/null
printf before > /home/test/project/demo.txt
call "$route/sessions/$id/turns" 200 -d '{"apiMode":"assistant","skipHistory":true,"mode":"accept-edits","workspaceTools":true,"prompt":"edit"}'
key=$(jq -er .turnKey response)
curl -fsS --max-time 30 -b session -H "Origin: $origin" -H "X-MistyBerry-Shell: 1" -H "Content-Type: application/json" \
  "$origin/api/$route/sessions/$id/run" -d "{\"turnKey\":\"$key\"}" >turn.json &
turn=$!
for attempt in {1..80}; do
  call "$route/sessions/$id" 200
  if jq -e '.session.pendingApproval.kind=="workspace-edit"' response >/dev/null; then break; fi
  if jq -e '.session.status!="running"' response >/dev/null; then
    jq '.session|{status,lastError}' response
    exit 1
  fi
  sleep 0.1
done
approval=$(jq -er .session.pendingApproval.approvalId response)
call "$route/workbench/previewEdit" 200 -d "{\"args\":[\"$id\",\"$approval\"]}"
revision=$(jq -er 'select(.before=="before" and .after=="after") | .revision' response)
test "$(cat /home/test/project/demo.txt)" = before
call "$route/workbench/approveAction" 200 -d "{\"args\":[\"$id\",\"$approval\",true,null,\"$revision\"]}"
wait "$turn"
test "$(cat /home/test/project/demo.txt)" = after
jq -e '.status=="completed"' turn.json >/dev/null
call "$route/sessions/$id" 200
jq -e '.events | any(.content=="patch confirmed")' response >/dev/null
call system/apps/mistyberry-agent/runtime '2*' -d '{"action":"stop"}'
sqlite3 "$database" ".restore /tmp/baseline.db"
test "$(sqlite3 "$database" 'PRAGMA integrity_check')" = ok
install_agent factory true
call "$route/sessions/$id" 200
jq -e '.session.title=="before" and .session.latestSequence==0' response >/dev/null
kill -TERM "$pid" "$model"
wait "$pid"
echo "Agent upgrade, authenticated proxy, loopback usage, reviewed patch, goal budget and rollback passed"
SANDBOX
