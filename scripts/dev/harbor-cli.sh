#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export HARBOR_SDK_DIR="${HARBOR_SDK_DIR:-$root/.artifacts/sdk}"
exec dotnet run --project "$root/sdk/MistyBerry.Packager" -- "$@"
