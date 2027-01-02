#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
project="$repo_root/scripts/verify/csharp-guard/MistyBerry.CSharpGuard.csproj"
binary="$repo_root/.artifacts/csharp-guard/bin/MistyBerry.CSharpGuard.dll"

if [[ ! -f "$binary" || "$project" -nt "$binary" || "$repo_root/scripts/verify/csharp-guard/Program.cs" -nt "$binary" ]]; then
  dotnet build "$project" -c Release --nologo --verbosity quiet >/dev/null
fi

cd "$repo_root"
exec dotnet "$binary" xml-comments "$@"
