#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

if ! command -v node >/dev/null 2>&1 && [[ -d "/home/hope/infrastructure/toolchains/node-v24.22.2-linux-x64/bin" ]]; then
  export PATH="/home/hope/infrastructure/toolchains/node-v24.22.2-linux-x64/bin:$PATH"
fi
export COREPACK_ENABLE_DOWNLOAD_PROMPT=0

echo "==> Running C# Roslyn AST guards (XML comments, style, Native AOT & SQLite boundary)"
bash scripts/verify/csharp-xml-comments.sh --roots kernel sdk tests apps
bash scripts/verify/csharp-style.sh --roots kernel sdk tests apps
bash scripts/verify/aot-boundary.sh

echo "==> Running Vue 3 desktop checks, SDK build, shell build, and 23 T0 system apps"
(
  cd "$repo_root/web"
  pnpm install --frozen-lockfile
  pnpm typecheck
  pnpm test
  pnpm modules:check
  SDK_VER="$(node -p "require('./packages/module-sdk/package.json').version")"
  if [[ ! -f ".artifacts/sdk/harbor-desktop-sdk-${SDK_VER}.tgz" ]]; then
    node scripts/build-sdk.mjs
  fi
  pnpm build:shell
  node scripts/build-system-apps.mjs
)

echo "==> Running .NET locked restore, build, and tests"
dotnet restore HarborOS.slnx --locked-mode
dotnet build HarborOS.slnx --no-restore
dotnet test HarborOS.slnx --no-build

echo "==> Verifying Native AOT single-file Linux x64 publish and syncing Vue Desktop Shell + 23 system apps"
dotnet publish kernel/Harbor.Kernel/Harbor.Kernel.csproj -c Release -r linux-x64 --no-restore
rm -rf kernel/Harbor.Kernel/bin/Release/net11.0/linux-x64/publish/wwwroot
cp -r web/apps/shell/dist kernel/Harbor.Kernel/bin/Release/net11.0/linux-x64/publish/wwwroot
rm -rf kernel/Harbor.Kernel/bin/Release/net11.0/linux-x64/publish/system-packages
cp -r web/.artifacts/system-packages kernel/Harbor.Kernel/bin/Release/net11.0/linux-x64/publish/system-packages
dotnet publish kernel/Harbor.HostAgent/Harbor.HostAgent.csproj -c Release -r linux-x64 --no-restore
dotnet publish sdk/Harbor.Packager/Harbor.Packager.csproj -c Release -r linux-x64 --no-restore

echo "==> Exporting SDK artifacts and verifying all 7 isolated full-stack .hpkg packages"
bash scripts/sdk/export-sdk-artifacts.sh
for app in harbor-devkit harbor-apiman harbor-db harbor-docker harbor-ladder harbor-code harbor-agent; do
  echo "--> Building apps/${app}"
  bash "apps/${app}/build-hpkg.sh"
done

echo "All HarborOS backend, Vue 3 frontend, and Native AOT verification gates passed."
