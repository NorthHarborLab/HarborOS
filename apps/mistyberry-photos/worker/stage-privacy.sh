#!/usr/bin/env bash
set -euo pipefail
worker="${1:?stage directory}"
cache="${MISTYBERRY_PHOTO_MODELS:-${XDG_CACHE_HOME:-$HOME/.cache}/mistyberry-photos/0.6}"
mkdir -p "$cache" "$worker/ort/node_modules/onnxruntime-common"
fetch() {
  local file="$cache/$1"
  if ! echo "$2  $file" | sha256sum -c --status 2>/dev/null; then
    local temp
    temp="$(mktemp "$cache/download.XXXXXX")"
    curl --retry 3 --proto '=https' -fsSL "$3" -o "$temp"
    echo "$2  $temp" | sha256sum -c --status
    mv "$temp" "$file"
  fi
}
fetch nudenet 5937dbd84e5d8e5de038f08ffea5a1bb50a08475776bf2b4795914ce0eaf0331 https://files.pythonhosted.org/packages/1c/ee/1aa02d44ba958cc77e16ff1e41a0aac5e721037db7bf62b9c9d124917f87/nudenet-3.4.2-py3-none-any.whl
fetch onnxruntime-node 8007ce525b5b185b77d2b4103d3ec147ecef6d861eb14726d0bdda5e2947dbd7 https://registry.npmjs.org/onnxruntime-node/-/onnxruntime-node-1.22.0.tgz
fetch onnxruntime-common 8a779197b02f22411b8e2355e5cf4b477be8a116edebaf5b74eb227c779278de https://registry.npmjs.org/onnxruntime-common/-/onnxruntime-common-1.22.0.tgz
unzip -p "$cache/nudenet" nudenet/320n.onnx >"$worker/320n.onnx"
unzip -p "$cache/nudenet" '*LICENSE*' >"$worker/NudeNet-LICENSE.txt"
tar -xzf "$cache/onnxruntime-node" -C "$worker/ort" --strip-components=1 package/dist package/bin/napi-v6/linux/x64
tar -xzf "$cache/onnxruntime-common" -C "$worker/ort/node_modules/onnxruntime-common" --strip-components=1 package/package.json package/dist/cjs
install -m644 "$(dirname "$0")/privacy.mjs" "$(dirname "$0")/ONNXRuntime-LICENSE.txt" "$worker/"
