#!/usr/bin/env bash
set -euo pipefail
if (( $# != 0 )); then
  echo "Usage: $0" >&2
  exit 2
fi

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
stage="${MISTYBERRY_STAGE_PARENT:-$root}/__APP_ID__"
if [[ -z "${MISTYBERRY_STAGE_PARENT:-}" ]]; then
  stage="$root/stage"
  rm -rf -- "$stage"
fi
mkdir "$stage"
dotnet restore "$root/server/Server.csproj" --locked-mode -r linux-x64
dotnet publish "$root/server/Server.csproj" --no-restore -c Release -r linux-x64
install -Dm755 "$root/server/bin/Release/net11.0/linux-x64/publish/__APP_ID__-server" "$stage/server/linux-x64/__APP_ID__-server"
cp "$root/manifest.json" "$stage/"
