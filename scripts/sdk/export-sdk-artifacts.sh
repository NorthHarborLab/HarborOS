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

(
  cd "${ROOT_DIR}/web/packages/app-sdk"
  pnpm pack --pack-destination "${NPM_OUT}" >/dev/null
)

(
  cd "${ROOT_DIR}/web/packages/ui"
  pnpm pack --pack-destination "${NPM_OUT}" >/dev/null
)

echo "Exported HarborOS SDK artifacts to ${ROOT_DIR}/.artifacts/sdk/"
