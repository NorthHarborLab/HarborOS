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

pnpm_cmd=(pnpm)
if ! command -v pnpm >/dev/null 2>&1; then
  if [[ -x "${HOME:-/nonexistent}/.local/share/pnpm/pnpm" ]]; then
    pnpm_cmd=("${HOME}/.local/share/pnpm/pnpm")
  elif command -v corepack >/dev/null 2>&1; then
    pnpm_cmd=(corepack pnpm)
  fi
fi

dotnet restore "$root/server/MistyBerry.Network.Server.csproj" --locked-mode -r linux-x64
dotnet publish "$root/server/MistyBerry.Network.Server.csproj" -c Release -r linux-x64 --no-restore
(
  cd "$root/web"
  CI=true "${pnpm_cmd[@]}" install --frozen-lockfile --prefer-offline --ignore-scripts
  "${pnpm_cmd[@]}" run build
)

if [[ "$stage" == "$root/stage" ]]; then
  rm -rf -- "$stage"
fi
mkdir -p "$stage/server/linux-x64"
install -m 755 "$root/server/bin/Release/net11.0/linux-x64/publish/mistyberry-network-server" "$stage/server/linux-x64/"
if [[ -f "$root/server/bin/Release/net11.0/linux-x64/publish/libe_sqlite3.so" ]]; then
  install -m 755 "$root/server/bin/Release/net11.0/linux-x64/publish/libe_sqlite3.so" "$stage/server/linux-x64/"
fi
cp -R "$root/web/dist" "$stage/web"
cp "$root/manifest.json" "$stage/manifest.json"
