#!/usr/bin/env bash
set -euo pipefail

if (( $# != 0 && $# != 3 )); then
  echo "Usage: $0 [private.pem public.pem output.hpkg]" >&2
  exit 2
fi

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
stage="$root/stage"
dotnet publish "$root/server/Harbor.DevKit.Server.csproj" -c Release -r linux-x64 -p:RestoreLockedMode=true
(
  cd "$root/web"
  npm ci --no-fund --no-audit --prefer-offline
  npm run build
)

# Only stage the executable, never symbols, source files or old hashed assets.
rm -rf -- "$stage"
mkdir -p "$stage/server/linux-x64"
install -m 755 "$root/server/bin/Release/net11.0/linux-x64/publish/harbor-devkit-server" "$stage/server/linux-x64/"
cp -R "$root/web/dist" "$stage/web"
cp "$root/manifest.json" "$stage/manifest.json"

if (( $# == 3 )); then
  packager="${HARBOR_PACKAGER:-$(command -v harbor-packager || echo "$root/../../sdk/Harbor.Packager/bin/Release/net11.0/linux-x64/publish/harbor-packager")}"
  "$packager" pack "$stage" "$3" "$1" "$2"
  "$packager" verify "$3" "$2"
fi
