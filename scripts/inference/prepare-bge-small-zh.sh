#!/usr/bin/env bash
set -euo pipefail

target_dir="${1:-/var/lib/mistyberry-os/models/bge-small-zh-v1.5}"
cache_dir="${MISTYBERRY_EMBEDDING_CACHE:-${XDG_CACHE_HOME:-$HOME/.cache}/mistyberry-os/bge-small-zh-v1.5}"
ort_cache="${MISTYBERRY_PHOTO_MODELS:-${XDG_CACHE_HOME:-$HOME/.cache}/mistyberry-photos/0.6}"
script_dir="$(cd "$(dirname "$0")" && pwd)"

mkdir -p "$cache_dir" "$ort_cache" "$target_dir/ort/node_modules/onnxruntime-common"

fetch_verified() {
  local dest="$1"
  local sha="$2"
  local url="$3"
  if [[ -n "$sha" ]] && echo "$sha  $dest" | sha256sum -c --status 2>/dev/null; then
    return 0
  fi
  local temp
  temp="$(mktemp "${dest}.XXXXXX")"
  curl --retry 3 --proto '=https' --proto-redir '=https' -fsSL "$url" -o "$temp"
  if [[ -n "$sha" ]]; then
    echo "$sha  $temp" | sha256sum -c --status
  fi
  mv "$temp" "$dest"
}

# Reuse the same SHA-256 verified onnxruntime-node 1.22.0 artifacts as mistyberry-photos.
ort_node_tgz="$ort_cache/onnxruntime-node"
ort_common_tgz="$ort_cache/onnxruntime-common"
fetch_verified "$ort_node_tgz" "8007ce525b5b185b77d2b4103d3ec147ecef6d861eb14726d0bdda5e2947dbd7" \
  "https://registry.npmjs.org/onnxruntime-node/-/onnxruntime-node-1.22.0.tgz"
fetch_verified "$ort_common_tgz" "8a779197b02f22411b8e2355e5cf4b477be8a116edebaf5b74eb227c779278de" \
  "https://registry.npmjs.org/onnxruntime-common/-/onnxruntime-common-1.22.0.tgz"

# Pinned MIT-licensed Xenova/bge-small-zh-v1.5 (BAAI/bge-small-zh-v1.5 ONNX export, dimension 512).
hf_base="https://huggingface.co/Xenova/bge-small-zh-v1.5/resolve/75c43b069aac4d136ba6bc1122f995fedcfd2781"
model_file="$cache_dir/model.onnx"
vocab_file="$cache_dir/vocab.txt"
fetch_verified "$vocab_file" "45bbac6b341c319adc98a532532882e91a9cefc0329aa57bac9ae761c27b291c" "$hf_base/vocab.txt"
fetch_verified "$model_file" "15b717c382bcb518ba457b93ea6850ede7f4f1cd8937454aa06972366cd19bcc" "$hf_base/onnx/model_quantized.onnx"

tar -xzf "$ort_node_tgz" -C "$target_dir/ort" --strip-components=1 package/dist package/bin/napi-v6/linux/x64
tar -xzf "$ort_common_tgz" -C "$target_dir/ort/node_modules/onnxruntime-common" --strip-components=1 package/package.json package/dist/cjs
install -m644 "$model_file" "$target_dir/model.onnx"
install -m644 "$vocab_file" "$target_dir/vocab.txt"
install -m755 "$script_dir/text-embedding-worker.mjs" "$target_dir/text-embedding-worker.mjs"

if [[ -f "$script_dir/../../apps/mistyberry-photos/worker/ONNXRuntime-LICENSE.txt" ]]; then
  install -m644 "$script_dir/../../apps/mistyberry-photos/worker/ONNXRuntime-LICENSE.txt" "$target_dir/ONNXRuntime-LICENSE.txt"
fi

weights_sha="$(sha256sum "$target_dir/model.onnx" | awk '{print $1}')"
vocab_sha="$(sha256sum "$target_dir/vocab.txt" | awk '{print $1}')"

cat > "$target_dir/manifest.json" <<EOF
{
  "modelId": "bge-small-zh-v1.5",
  "version": "1.5.0",
  "entrypoint": "text-embedding-worker.mjs",
  "weightsFile": "model.onnx",
  "weightsSha256": "$weights_sha",
  "dimension": 512,
  "memoryMiB": 512,
  "probeInput": "MistyBerry 本地中文语义向量冷启动探针"
}
EOF

printf 'Prepared bge-small-zh-v1.5 at %s\n  model.onnx sha256: %s\n  vocab.txt  sha256: %s\n' \
  "$target_dir" "$weights_sha" "$vocab_sha"
