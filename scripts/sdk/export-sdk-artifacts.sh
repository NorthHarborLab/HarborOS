#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
mkdir -p .artifacts/sdk/{nuget,npm}
work=$(mktemp -d .artifacts/sdk/export.XXXXXXXX)
trap 'rm -rf -- "$work"' EXIT

# 同版本只接受逐字节相同的文件, 不清除共享缓存或先前导出
publish_once() {
  local destination="$2/${1##*/}"
  if ! ln "$1" "$destination" 2>/dev/null && ! cmp -s "$1" "$destination"; then
    echo "拒绝替换已存在的 SDK, 请核实来源并升级版本 $destination" >&2
    return 1
  fi
}

management=apps/system/ai-runtime/management
dotnet restore "$management" --locked-mode
for project in sdk/MistyBerry.AppSdk kernel/MistyBerry.Sqlite sdk/MistyBerry.Vector sdk/MistyBerry.Inference "$management"; do
  dotnet pack "$project" -c Release --no-restore -o "$work" \
    -p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false \
    -p:PathMap="$PWD=/_/MistyBerry" -v quiet
done

# 仅处理刚构建的未签名包, 消除打包时钟及平台 ZIP 属性差异
for package in "$work"/*.nupkg; do
  python3 - "$package" <<'PY'
import pathlib, sys, zipfile
path = pathlib.Path(sys.argv[1])
with zipfile.ZipFile(path) as source, zipfile.ZipFile(path.with_suffix('.tmp'), 'w') as target:
    if '.signature.p7s' in source.namelist():
        raise ValueError("不允许重新封装签名包")
    for name in sorted(source.namelist()):
        target.writestr(zipfile.ZipInfo(name), source.read(name))
path.with_suffix('.tmp').replace(path)
PY
  publish_once "$package" .artifacts/sdk/nuget
done
if [[ "${1:-}" == --nuget-only ]]; then
  exit 0
fi
(cd web && node scripts/build-sdk.mjs)
version=$(node -p "require('./web/packages/module-sdk/package.json').version")
archive="mistyberry-desktop-sdk-$version.tgz"
cp "web/.artifacts/sdk/$archive" "$work/$archive"
publish_once "$work/$archive" .artifacts/sdk/npm
