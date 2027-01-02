#!/usr/bin/env bash
# Offline only. Import into a new administrator-controlled directory.
set -euo pipefail
umask 022
cd "$(dirname "${BASH_SOURCE[0]}")"
cache="${1:?absolute path containing onnxruntime-node and onnxruntime-common}"
target="${2:?absolute path to new directory}"
[[ "$cache" == /* && "$target" == /* && ! -e "$target" && ! -L "$target" ]]
[[ $(uname -sm) == 'Linux x86_64' ]]
echo "8007ce525b5b185b77d2b4103d3ec147ecef6d861eb14726d0bdda5e2947dbd7  $cache/onnxruntime-node
8a779197b02f22411b8e2355e5cf4b477be8a116edebaf5b74eb227c779278de  $cache/onnxruntime-common" | sha256sum -c -
stage=$(mktemp -d "$target.tmp.XXXXXXXX")
trap 'rm -rf -- "$stage"' EXIT
mkdir -p "$stage/ort/node_modules/onnxruntime-common"
tar -xzf "$cache/onnxruntime-node" -C "$stage/ort" --strip-components=1 package/dist package/bin/napi-v6/linux/x64
tar -xzf "$cache/onnxruntime-common" -C "$stage/ort/node_modules/onnxruntime-common" --strip-components=1 package/package.json package/dist/cjs
install -m644 worker.mjs ../../LICENSE ../../apps/mistyberry-photos/worker/ONNXRuntime-LICENSE.txt "$stage"
for version in 1 2; do
  file="scope-$version.json"
  digest=$(awk -v file="$file" '$2 == file {print $1}' models.sha256)
  echo "$digest  $file" | sha256sum -c -
  install -m644 "$file" "$stage"
  result=$(env -i PATH=/usr/bin:/bin /usr/bin/bwrap --unshare-all --new-session --die-with-parent --cap-drop ALL \
    --ro-bind /usr/lib /usr/lib --ro-bind /usr/lib64 /usr/lib64 --ro-bind /usr/bin/node /usr/bin/node \
    --ro-bind-try /usr/share/nodejs /usr/share/nodejs --symlink nodejs /usr/share/node_modules \
    --symlink usr/lib /lib --symlink usr/lib64 /lib64 --proc /proc --dev /dev \
    --ro-bind "$stage/ort" /model/ort --ro-bind "$stage/worker.mjs" /model/worker.mjs \
    --ro-bind "$stage/$file" /weights --chdir /model \
    -- /usr/bin/node --max-old-space-size=48 /model/worker.mjs "$version" "$digest" check)
  [[ "$result" == ready ]]
done
chmod -R go-w "$stage"
chmod 755 "$stage"
mv -T -- "$stage" "$target"
