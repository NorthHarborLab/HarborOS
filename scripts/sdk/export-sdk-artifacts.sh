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

# 兼容仍由独立应用锁定的历史包, 只接受与发布时逐字节一致的归档
declare -A legacy_hashes=(
  [Harbor.AppSdk.0.3.0.nupkg]=e2262d07448de627bf1df956cd23a7f4b2ff71240144fe17d64abd5251d7f7fde892b5d9f03a4ac85b56b5d9b0e620187e48fa6b1d3e987a5cbd8abc79bed267
  [Harbor.AppSdk.0.4.0.nupkg]=41854c6d99b6a64b4d1e1cb5b3c06fab1b098b8b7530b02b2135700077dea74db93666743b03fde9e58bf1b7cd9d4fcd1620cb23a9190c48c6ca9eb6bc4829d1
  [Harbor.AppSdk.0.5.0.nupkg]=d49cc610130889dcdeeed99c613a99329e70511664968145f8e29c3e74bdd99006cafcd9110293d5d29f04cad620493480ab3ead66c420b6857d1d21075be65f
)
verify_legacy() {
  printf '%s  %s\n' "${legacy_hashes[${1##*/}]}" "$1" | sha512sum --check --status || {
    echo "历史 SDK 与应用锁文件不一致, 拒绝使用 $1" >&2
    return 1
  }
}

restore_legacy_sdk() {
  local version="$1" legacy_source="$2" legacy="Harbor.AppSdk.$1.nupkg" root="$PWD"
  local cached="${NUGET_PACKAGES:-$HOME/.nuget/packages}/harbor.appsdk/$version/harbor.appsdk.$version.nupkg"
  if [[ -f ".artifacts/sdk/nuget/$legacy" ]]; then
    verify_legacy ".artifacts/sdk/nuget/$legacy"
  elif [[ -f "$cached" ]]; then
    mkdir -p "$work/cached"
    cp "$cached" "$work/cached/$legacy"
    verify_legacy "$work/cached/$legacy"
    publish_once "$work/cached/$legacy" .artifacts/sdk/nuget
  elif git cat-file -e "$legacy_source^{commit}" 2>/dev/null; then
    # 全新克隆可从固定版本的源码重建, 不修改当前工作树或消费方锁文件
    mkdir "$work/legacy-$version"
    git archive "$legacy_source" sdk/Harbor.AppSdk Directory.Build.props Directory.Build.targets \
      Directory.Packages.props NuGet.config global.json | tar -C "$work/legacy-$version" -xf -
    (
      cd "$work/legacy-$version"
      dotnet restore sdk/Harbor.AppSdk --locked-mode --packages "$root/.artifacts/nuget/packages"
      dotnet pack sdk/Harbor.AppSdk -c Release --no-restore -o "$root/$work" \
        -p:EnableSourceControlManagerQueries=false -p:IncludeSourceRevisionInInformationalVersion=false \
        -p:PathMap="$PWD=/_/HarborOS" -v quiet
    )
  else
    echo "缺少 $legacy, 请提供包含 $legacy_source 的 Git 历史或将原版归档放入 .artifacts/sdk/nuget/" >&2
    exit 1
  fi
}
restore_legacy_sdk 0.3.0 9ea2eccd08b72cb657a071fbbe19118b136b7fd0
restore_legacy_sdk 0.4.0 2f37814e4ec7f0d3b89b250f85dd5bc2d38db82f
restore_legacy_sdk 0.5.0 942dae88c8af291657e5d067fecc0e34772eba11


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
  if [[ -n "${legacy_hashes[${package##*/}]:-}" ]]; then
    verify_legacy "$package"
  fi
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
