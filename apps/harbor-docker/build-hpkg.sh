#!/usr/bin/env bash
set -euo pipefail

if (( $# != 0 && $# != 3 )); then
  echo "Usage: $0 [private.pem public.pem output.hpkg]" >&2
  exit 2
fi

if ! command -v node >/dev/null 2>&1 && [[ -d "/home/hope/infrastructure/toolchains/node-v24.22.2-linux-x64/bin" ]]; then
  export PATH="/home/hope/infrastructure/toolchains/node-v24.22.2-linux-x64/bin:$PATH"
fi

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
stage="$root/stage"
export DOTNET_PROCESSOR_COUNT="${DOTNET_PROCESSOR_COUNT:-4}"
dotnet publish "$root/server/Harbor.Docker.Server.csproj" -c Release -r linux-x64 -p:RestoreLockedMode=true
(
  cd "$root/web"
  pnpm install --frozen-lockfile --prefer-offline --ignore-scripts
  pnpm run build
)

# Only stage the executable and its native SQLite dependency, never symbols, source files or old hashed assets.
rm -rf -- "$stage"
mkdir -p "$stage/server/linux-x64"
install -m 755 "$root/server/bin/Release/net11.0/linux-x64/publish/harbor-docker-server" "$stage/server/linux-x64/"
install -m 644 "$root/server/bin/Release/net11.0/linux-x64/publish/libe_sqlite3.so" "$stage/server/linux-x64/"
cp -R "$root/web/dist" "$stage/web"
cp "$root/manifest.json" "$stage/manifest.json"

if (( $# == 3 )); then
  packager="${HARBOR_PACKAGER:-$(command -v harbor-packager || echo "$root/../../sdk/Harbor.Packager/bin/Release/net11.0/linux-x64/publish/harbor-packager")}"
  "$packager" pack "$stage" "$3" "$1" "$2"
  "$packager" verify "$3" "$2"
fi
