#!/usr/bin/env bash
set -euo pipefail

if (( $# != 0 )); then
  echo "Usage: $0" >&2
  exit 2
fi

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
stage="$root/stage"
if [[ -n "${MISTYBERRY_STAGE_PARENT:-}" ]]; then
  stage="$MISTYBERRY_STAGE_PARENT/__APP_ID__"
  mkdir "$stage"
fi

dotnet restore "$root/server/Server.csproj" --locked-mode -r linux-x64
dotnet publish "$root/server/Server.csproj" --no-restore -c Release -r linux-x64

(
  cd "$root/web"
  pnpm install --frozen-lockfile --prefer-offline --ignore-scripts
  pnpm run build
)

if [[ "$stage" == "$root/stage" ]]; then
  rm -rf -- "$stage"
fi
mkdir -p "$stage/server/linux-x64"
install -Dm755 "$root/server/bin/Release/net11.0/linux-x64/publish/__APP_ID__-server" "$stage/server/linux-x64/__APP_ID__-server"
cp -R "$root/web/dist" "$stage/web"
cp "$root/manifest.json" "$stage/manifest.json"
