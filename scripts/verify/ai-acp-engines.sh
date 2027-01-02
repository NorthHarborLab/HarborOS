#!/usr/bin/env bash
# 新引擎真实协议验收。只挂载程序和测试脚本，模型服务仅在独立网络命名空间监听。
set -euo pipefail
cd "$(dirname "$0")/../.."
stage="${MISTYBERRY_AI_RUNTIME_STAGE:-apps/system/ai-runtime/stage}"
runtime="$stage/server/linux-x64/mistyberry-ai-runtime"
opencode="${MISTYBERRY_OPENCODE_CLI:-$(command -v opencode || true)}"
cursor="${MISTYBERRY_CURSOR_CLI:-$(command -v cursor-agent || true)}"
node="${MISTYBERRY_DSH_NODE:-$(command -v node || true)}"
modules="${MISTYBERRY_DSH_NODE_MODULES:?提供独立安装官方 dsh 的 node_modules 目录}"
for file in "$runtime" "$opencode" "$cursor" "$node" "$modules/@deepseek-ai/dsh/lib/bin.js"; do
  [[ -f "$file" && -x "$file" ]] || { echo "缺少可执行程序 $file" >&2; exit 1; }
done
cursor_dir="$(dirname "$(realpath "$cursor")")"
test -x "$cursor_dir/node"
test -x "$cursor_dir/cursor-agent"
bwrap --unshare-all --die-with-parent --clearenv --new-session \
  --ro-bind /usr /usr --symlink usr/bin /bin --symlink usr/sbin /sbin \
  --symlink usr/lib /lib --symlink usr/lib64 /lib64 \
  --dir /etc/ssl/certs --ro-bind /etc/os-release /etc/os-release --ro-bind /etc/ld.so.cache /etc/ld.so.cache \
  --ro-bind /etc/passwd /etc/passwd --dev /dev --proc /proc --tmpfs /tmp \
  --tmpfs /home --dir /home/demo/work --chdir /home/demo/work \
  --ro-bind "$(realpath "$modules")" /tools/node_modules \
  --symlink /tools/node_modules/@deepseek-ai/dsh/lib/bin.js /tools/dsh \
  --ro-bind "$(realpath "$node")" /tools/node \
  --ro-bind "$(realpath "$opencode")" /tools/opencode \
  --ro-bind "$cursor_dir" /cursor --ro-bind "$runtime" /tools/mistyberry-ai-runtime \
  --ro-bind "$PWD/scripts/verify/ai-acp-engines.mjs" /test.mjs \
  --setenv HOME /home/demo --setenv USER demo --setenv PATH /tools:/cursor:/usr/bin:/usr/sbin \
  --setenv OPENCODE_DISABLE_AUTOUPDATE true --setenv OPENCODE_DISABLE_MODELS_FETCH true \
  --setenv LANG C.UTF-8 --setenv DO_NOT_TRACK 1 --setenv TEST_PROVIDER_KEY fixture \
  timeout 160s node /test.mjs
