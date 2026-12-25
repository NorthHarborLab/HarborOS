#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

if ! command -v node >/dev/null 2>&1 && [[ -d "/home/hope/infrastructure/toolchains/node-v24.22.2-linux-x64/bin" ]]; then
  export PATH="/home/hope/infrastructure/toolchains/node-v24.22.2-linux-x64/bin:$PATH"
fi
export COREPACK_ENABLE_DOWNLOAD_PROMPT=0

echo "==> Running C# Roslyn AST guards (XML comments, style, Native AOT & SQLite boundary)"
bash scripts/verify/csharp-xml-comments.sh
bash scripts/verify/csharp-style.sh
bash scripts/verify/aot-boundary.sh

echo "==> Running Svelte 5 typecheck, unit tests, and desktop shell production build"
(
  cd "$repo_root/web"
  pnpm install --frozen-lockfile
  pnpm check
  pnpm test
  pnpm build
)

echo "==> Running .NET locked restore, build, and tests"
dotnet restore HarborOS.slnx --locked-mode
dotnet build HarborOS.slnx --no-restore
dotnet test HarborOS.slnx --no-build

echo "==> Verifying Native AOT single-file Linux x64 publish and syncing Desktop Shell assets"
dotnet publish kernel/Harbor.Kernel/Harbor.Kernel.csproj -c Release -r linux-x64 --no-restore
rm -rf kernel/Harbor.Kernel/bin/Release/net11.0/linux-x64/publish/wwwroot
cp -r web/shell/dist kernel/Harbor.Kernel/bin/Release/net11.0/linux-x64/publish/wwwroot
dotnet publish kernel/Harbor.HostAgent/Harbor.HostAgent.csproj -c Release -r linux-x64 --no-restore
dotnet publish sdk/Harbor.Packager/Harbor.Packager.csproj -c Release -r linux-x64 --no-restore

echo "==> Exporting SDK artifacts and verifying isolated full-stack .hpkg package (apps/harbor-devkit)"
bash scripts/sdk/export-sdk-artifacts.sh
bash apps/harbor-devkit/build-hpkg.sh

echo "All HarborOS backend, Svelte 5 frontend, and Native AOT verification gates passed."
