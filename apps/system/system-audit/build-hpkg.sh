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

(
  cd "$root/web"
  if [[ -f "pnpm-lock.yaml" ]]; then
    pnpm install --frozen-lockfile --prefer-offline --ignore-scripts
  else
    pnpm install --no-frozen-lockfile --prefer-offline --ignore-scripts
  fi
  pnpm run build
)

rm -rf -- "$stage"
mkdir -p "$stage"
cp -R "$root/web/dist" "$stage/web"
cp "$root/manifest.json" "$stage/manifest.json"

if (( $# == 3 )); then
  packager="${HARBOR_PACKAGER:-$(command -v harbor-packager || echo "$root/../../../sdk/Harbor.Packager/bin/Release/net11.0/linux-x64/publish/harbor-packager")}"
  "$packager" pack "$stage" "$3" "$1" "$2"
  "$packager" verify "$3" "$2"
fi
