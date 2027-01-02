#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
if [[ ! -f .artifacts/sdk/nuget/MistyBerry.AppSdk.0.6.0.nupkg ]]; then
  bash scripts/sdk/export-sdk-artifacts.sh --nuget-only
fi
dotnet restore apps/system/ai-runtime/server --locked-mode -r linux-x64
dotnet publish apps/system/ai-runtime/server -c Release -r linux-x64 --no-restore
