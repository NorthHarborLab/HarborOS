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
  pnpm_cmd=(corepack pnpm)
fi

dotnet restore "$root/server/MistyBerry.Mind.Server.csproj" --locked-mode -r linux-x64
dotnet publish "$root/server/MistyBerry.Mind.Server.csproj" -c Release -r linux-x64 --no-restore

# 独立构建前端快照, 避免覆盖开发中的依赖目录与预览产物
web_build="$(mktemp -d "$root/server/obj/web-build.XXXXXXXX")"
trap 'rm -rf -- "$web_build"' EXIT
tar -C "$root/web" --exclude=./node_modules --exclude=./dist -cf - . | tar -C "$web_build" -xf -
(
  cd "$web_build"
  "${pnpm_cmd[@]}" install --frozen-lockfile --prefer-offline --ignore-scripts
  APP_OUT_DIR="$web_build/dist" "${pnpm_cmd[@]}" run build
)

if [[ "$stage" == "$root/stage" ]]; then
  rm -rf -- "$stage"
fi

mkdir -p "$stage/server/linux-x64"
install -m 755 "$root/server/bin/Release/net11.0/linux-x64/publish/mistyberry-mind-server" "$stage/server/linux-x64/mistyberry-mind-server"
install -m 644 "$root/server/bin/Release/net11.0/linux-x64/publish/libe_sqlite3.so" "$stage/server/linux-x64/libe_sqlite3.so"
cp -R "$web_build/dist" "$stage/web"
cp "$root/manifest.json" "$stage/manifest.json"
