#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repo_root"

echo "==> Running C# Roslyn AST guards (XML comments, style, Native AOT & SQLite boundary)"
bash scripts/verify/csharp-xml-comments.sh
bash scripts/verify/csharp-style.sh
bash scripts/verify/aot-boundary.sh

echo "==> Running .NET locked restore, build, and tests"
dotnet restore HarborOS.slnx --locked-mode
dotnet build HarborOS.slnx --no-restore
dotnet test HarborOS.slnx --no-build

echo "==> Verifying Native AOT single-file Linux x64 publish"
dotnet publish kernel/Harbor.Kernel/Harbor.Kernel.csproj -c Release -r linux-x64
dotnet publish kernel/Harbor.HostAgent/Harbor.HostAgent.csproj -c Release -r linux-x64
dotnet publish sdk/Harbor.Packager/Harbor.Packager.csproj -c Release -r linux-x64

echo "All HarborOS verification gates passed."
