#!/usr/bin/env bash
set -euo pipefail
if (( $# < 2 || $# > 3 )); then
  echo "Usage: $0 private.pem public.pem [output.hpkg]" >&2
  exit 2
fi

root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cli="${HARBOR_CLI:-harbor-cli}"
output="${3:-$root/__APP_ID__.hpkg}"
stage="$(mktemp -d "$root/.stage-XXXXXXXX")"
trap 'rm -rf -- "$stage"' EXIT

(
  cd "$root/web"
  pnpm install --prefer-offline
  pnpm run build
)
dotnet publish "$root/server/Server.csproj" -c Release -r linux-x64 -o "$stage/publish"
install -Dm755 "$stage/publish/__APP_ID__-server" "$stage/server/linux-x64/__APP_ID__-server"
rm -rf -- "$stage/publish"
cp -R "$root/web/dist" "$stage/web"
cp "$root/manifest.json" "$stage/"
"$cli" pack "$stage" "$output" "$1" "$2"
"$cli" verify "$output" "$2"
