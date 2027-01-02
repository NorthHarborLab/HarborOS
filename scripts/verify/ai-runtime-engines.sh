#!/usr/bin/env bash
# 真实 CLI 与临时 HOME, 无网且不挂载登录目录。需要本机已验证的两个 CLI。
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
stage="${MISTYBERRY_AI_RUNTIME_STAGE:-apps/system/ai-runtime/stage}"
runtime="$stage/server/linux-x64/mistyberry-ai-runtime"
codex="${MISTYBERRY_CODEX_CLI:-$(command -v codex || true)}"
agy="${MISTYBERRY_AGY_CLI:-$(command -v agy || true)}"
for binary in "$runtime" "$codex" "$agy"; do
  [[ -n "$binary" && -x "$binary" && -f "$binary" ]] || { echo '缺少原生 CLI 或 Runtime 候选程序' >&2; exit 1; }
done
bwrap --unshare-all --die-with-parent --clearenv --new-session \
  --ro-bind /usr /usr --symlink usr/bin /bin --symlink usr/sbin /sbin \
  --symlink usr/lib /lib --symlink usr/lib64 /lib64 \
  --ro-bind /etc/os-release /etc/os-release --ro-bind /etc/ld.so.cache /etc/ld.so.cache \
  --ro-bind /etc/passwd /etc/passwd --dev /dev --proc /proc --tmpfs /tmp --tmpfs /home --dir /home/demo \
  --setenv HOME /home/demo --setenv USER demo --ro-bind "$(realpath "$agy")" /tools/agy \
  --ro-bind "$(realpath "$codex")" /tools/codex --ro-bind "$runtime" /tools/mistyberry-ai-runtime \
  --setenv PATH /tools:/usr/bin:/usr/sbin --chdir /home/demo bash -seu <<'TEST'
set -o pipefail
umask 077
test "$(ip -o link | wc -l)" = 1
agy --version
codex --version
printf -- '---\nname: demo\ndescription: Check this demo\n---\nReview the changes.\n' >demo.md
cat >profile.json <<'PROFILE'
{"schema":1,"skills":[{"name":"demo","source":"demo.md","targets":["codex","agy"]}],
 "mcp":[{"name":"docs","url":"https://example.invalid/mcp","targets":["codex","agy"]},
        {"name":"tools","command":"/usr/bin/false","args":[],"targets":["agy","codex"]}]}
PROFILE
sync_profile() {
  local revision
  revision=$(mistyberry-ai-runtime plan profile.json | jq -er '.revision')
  mistyberry-ai-runtime apply profile.json "$revision" | jq -e '.applied' >/dev/null
  mistyberry-ai-runtime plan profile.json | jq -e '.changes==[]' >/dev/null
}
sync_profile
cmp demo.md .gemini/config/skills/demo/SKILL.md
cmp demo.md .codex/skills/demo/SKILL.md
timeout 15s codex mcp list --json | jq -e '[.[] | [.name,.transport.type]] | sort == [["docs","streamable_http"],["tools","stdio"]]' >/dev/null
timeout 15s agy mcp list > agy-list
grep -E '^docs +http +enabled ' agy-list
grep -E '^tools +stdio +enabled ' agy-list
timeout 30s python3 - <<'PY'
import json, os, subprocess
for engine, cmd in (("codex", ["codex","app-server","--stdio"]), ("agy", ["agy","acp","--stdio","--disable-telemetry","--sandbox"])):
    process = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True)
    def call(method, params, number=None):
        frame = dict(method=method, params=params)
        if number:
            frame["id"] = number
        if engine == "agy":
            frame["jsonrpc"] = "2.0"
        print(json.dumps(frame), file=process.stdin, flush=True)
        if number:
            for line in process.stdout:
                reply = json.loads(line)
                if reply.get('id') == number:
                    return reply
            raise RuntimeError("CLI disconnected")
    try:
        init = dict(clientInfo=dict(name='mistyberry-test', version='1.0'))
        if engine == 'agy':
            init.update(protocolVersion=1, clientCapabilities={})
        result = call('initialize', init, 1)['result']
        if engine == 'codex':
            call('initialized', {})
            reply = call('skills/list', dict(cwds=[os.getcwd()], forceReload=True), 2)
            assert any(item['name'] == 'demo' for data in reply['result']['data'] for item in data['skills'])
            print('Codex App Server initialized, skill found')
        else:
            assert result['protocolVersion'] == 1 and result['agentCapabilities']
            print('agy ACP initialized, HTTP capability:', result['agentCapabilities'].get('mcpCapabilities',{}).get('http'))
    finally:
        process.terminate()
        process.wait(timeout=4)
PY
echo '{"schema":1,"skills":[],"mcp":[]}' >profile.json
sync_profile
test ! -e .gemini/config/skills/demo/SKILL.md
test ! -e .codex/skills/demo/SKILL.md
timeout 15s codex mcp list --json | jq -e 'length==0' >/dev/null
jq -e '.mcpServers=={}' .gemini/config/mcp_config.json >/dev/null
echo '两款原生引擎的无网配置同步、握手与托管项移除通过'
TEST
