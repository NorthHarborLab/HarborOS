#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export PATH="/home/hope/infrastructure/toolchains/node-v24.22.2-linux-x64/bin:$PATH"

NUGET_OUT="${ROOT_DIR}/.artifacts/sdk/nuget"
NPM_OUT="${ROOT_DIR}/.artifacts/sdk/npm"
mkdir -p "${NUGET_OUT}" "${NPM_OUT}"

dotnet pack "${ROOT_DIR}/sdk/Harbor.AppSdk/Harbor.AppSdk.csproj" \
  -c Release \
  -p:PackageVersion=0.1.0 \
  --no-restore \
  -o "${NUGET_OUT}" \
  -v q

rm -rf "${ROOT_DIR}"/apps/*/server/obj/packages/harbor.appsdk \
       "${ROOT_DIR}"/apps/system/*/server/obj/packages/harbor.appsdk \
       "${HOME}/.nuget/packages/harbor.appsdk"

SDK_VERSION="$(node -p "require('${ROOT_DIR}/web/packages/module-sdk/package.json').version")"
SDK_TGZ="${ROOT_DIR}/web/.artifacts/sdk/harbor-desktop-sdk-${SDK_VERSION}.tgz"
if [[ ! -f "${SDK_TGZ}" ]]; then
  (
    cd "${ROOT_DIR}/web"
    node scripts/build-sdk.mjs
  )
fi
rm -f "${NPM_OUT}"/harbor-desktop-sdk*.tgz
cp -f "${SDK_TGZ}" "${NPM_OUT}/harbor-desktop-sdk-${SDK_VERSION}.tgz"
cp -f "${SDK_TGZ}" "${NPM_OUT}/harbor-desktop-sdk.tgz"

echo "Exported HarborOS SDK artifacts to ${ROOT_DIR}/.artifacts/sdk/"
