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
dotnet restore "$root/server/MistyBerry.ApiMan.Server.csproj" --locked-mode -r linux-x64
dotnet publish "$root/server/MistyBerry.ApiMan.Server.csproj" -c Release -r linux-x64 --no-restore
(
  cd "$root/web"
  pnpm install --frozen-lockfile --prefer-offline --ignore-scripts
  pnpm run build
)

# Stage only the server, its native SQLite runtime and the current web build.
if [[ "$stage" == "$root/stage" ]]; then
  rm -rf -- "$stage"
fi
mkdir -p "$stage/server/linux-x64"
install -m 755 "$root/server/bin/Release/net11.0/linux-x64/publish/mistyberry-apiman-server" "$stage/server/linux-x64/"
install -m 644 "$root/server/bin/Release/net11.0/linux-x64/publish/libe_sqlite3.so" "$stage/server/linux-x64/"
cp -R "$root/web/dist" "$stage/web"
cp "$root/manifest.json" "$stage/manifest.json"
