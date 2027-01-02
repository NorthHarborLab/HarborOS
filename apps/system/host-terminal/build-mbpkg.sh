#!/usr/bin/env bash
set -euo pipefail

if (( $# != 0 )); then
  echo "Usage: $0" >&2
  exit 2
fi


root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
stage="$root/stage"
if [[ -n "${MISTYBERRY_STAGE_PARENT:-}" ]]; then
  stage="$MISTYBERRY_STAGE_PARENT/$(basename "$root")"
  mkdir "$stage"
fi
dotnet restore "$root/server/MistyBerry.Terminal.Server.csproj" --locked-mode -r linux-x64
dotnet publish "$root/server/MistyBerry.Terminal.Server.csproj" -c Release -r linux-x64 --no-restore
(
  cd "$root/web"
  CI=true pnpm install --frozen-lockfile --prefer-offline --ignore-scripts
  pnpm run build
)

if [[ "$stage" == "$root/stage" ]]; then
  rm -rf -- "$stage"
fi
mkdir -p "$stage/server/linux-x64"
install -m 755 "$root/server/bin/Release/net11.0/linux-x64/publish/mistyberry-terminal-server" "$stage/server/linux-x64/"
if [[ -f "$root/server/bin/Release/net11.0/linux-x64/publish/libe_sqlite3.so" ]]; then
  install -m 755 "$root/server/bin/Release/net11.0/linux-x64/publish/libe_sqlite3.so" "$stage/server/linux-x64/"
fi
cp -R "$root/web/dist" "$stage/web"
cp "$root/manifest.json" "$stage/manifest.json"
