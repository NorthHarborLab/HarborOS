#!/usr/bin/env bash
# 无法从相册主机联网时, 可在能访问固定模型源的设备上生成相同的离线文件。
set -euo pipefail
out="${1:-chinese-clip.hmodel}"
if [[ $# -gt 1 || -e "$out" || -L "$out" ]]; then
  echo "请指定一个不存在的输出文件" >&2
  exit 1
fi
base="https://huggingface.co/Xenova/chinese-clip-vit-base-patch16/resolve/f26904860903e70e050b8f48255e5f48401816e9"
work="$(mktemp -d "$(dirname "$out")/.clip.XXXXXXXX")"
trap 'rm -rf -- "$work"' EXIT
for part in vocab.txt onnx/model_quantized.onnx; do
  curl --proto '=https' --proto-redir '=https' -fsSL --retry 3 "$base/$part" -o "$work/${part##*/}"
done
(
 cd "$work"
 sha256sum --check <<'HASHES'
45bbac6b341c319adc98a532532882e91a9cefc0329aa57bac9ae761c27b291c  vocab.txt
a2c2849329eafb24100acec5a9421a39f8cb445296444c5c98855b69e5e7a751  model_quantized.onnx
HASHES
 cat vocab.txt model_quantized.onnx > package
)
ln "$work/package" "$out"
