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

dotnet restore "$root/netbridge/MistyBerry.Browser.NetBridge.csproj" --locked-mode -r linux-x64
dotnet publish "$root/netbridge/MistyBerry.Browser.NetBridge.csproj" -c Release -r linux-x64 --no-restore

dotnet restore "$root/server/MistyBerry.Browser.Server.csproj" --locked-mode -r linux-x64
dotnet publish "$root/server/MistyBerry.Browser.Server.csproj" -c Release -r linux-x64 --no-restore

# 独立构建前端快照, 避免覆盖开发中的依赖目录与预览产物
web_build="$(mktemp -d "$root/server/obj/web-build.XXXXXXXX")"
trap 'rm -rf -- "$web_build"' EXIT
tar -C "$root/web" --exclude=./node_modules --exclude=./dist -cf - . | tar -C "$web_build" -xf -
(
  cd "$web_build"
  pnpm install --frozen-lockfile --prefer-offline --ignore-scripts
  APP_OUT_DIR="$web_build/dist" pnpm run build
)

if [[ "$stage" == "$root/stage" ]]; then
  rm -rf -- "$stage"
fi

mkdir -p "$stage/server/linux-x64/sandbox-ro"
(
  cd "$root/media"
  if ! command -v go >/dev/null; then
    export PATH="$root/../../.artifacts/toolchains/go/bin:$PATH"
  fi
  export GOTOOLCHAIN=local
  go mod verify
  CGO_ENABLED=0 GOOS=linux GOARCH=amd64 go build -mod=readonly -trimpath -buildvcs=false -ldflags="-s -w" -o "$stage/server/linux-x64/mistyberry-browser-media" .
  CGO_ENABLED=0 GOOS=linux GOARCH=amd64 go build -mod=readonly -trimpath -buildvcs=false -ldflags="-s -w" -o "$stage/server/linux-x64/sandbox-ro/mistyberry-browser-portal" ./cmd/portal
  chmod 755 "$stage/server/linux-x64/mistyberry-browser-media" "$stage/server/linux-x64/sandbox-ro/mistyberry-browser-portal"
  {
    cat "$(go env GOROOT)/LICENSE"
    CGO_ENABLED=0 GOOS=linux GOARCH=amd64 go list -mod=readonly -buildvcs=false -deps -f '{{with .Module}}{{if not .Main}}{{.Path}} {{.Version}} {{.Dir}}{{end}}{{end}}' . ./cmd/portal |
      LC_ALL=C sort -u | while read -r module version dir; do
        printf '\n%s %s\n' "$module" "$version"
        cat "$dir/LICENSE"
      done
  } > "$stage/server/linux-x64/media-licenses.txt"
)
install -m 755 "$root/server/bin/Release/net11.0/linux-x64/publish/mistyberry-browser-server" "$stage/server/linux-x64/mistyberry-browser-server"
install -m 644 "$root/server/bin/Release/net11.0/linux-x64/publish/libe_sqlite3.so" "$stage/server/linux-x64/libe_sqlite3.so"
install -m 755 "$root/netbridge/bin/Release/net11.0/linux-x64/publish/mistyberry-browser-netbridge" "$stage/server/linux-x64/mistyberry-browser-netbridge"
install -m 755 "$root/netbridge/bin/Release/net11.0/linux-x64/publish/mistyberry-browser-netbridge" "$stage/server/linux-x64/sandbox-ro/mistyberry-browser-netbridge"
install -m 644 "$root/server/SandboxAssets/chromium-managed-policy.json" "$stage/server/linux-x64/sandbox-ro/chromium-managed-policy.json"
install -m 755 "$root/server/SandboxAssets/mistyberry-browser-sandbox-init.sh" "$stage/server/linux-x64/sandbox-ro/mistyberry-browser-sandbox-init.sh"
install -m 644 "$root/server/SandboxAssets/"{selkies-seccomp.json,moby-LICENSE.txt,chrome-web-store.json} "$stage/server/linux-x64/sandbox-ro/"
bash "$root/selkies/build-context.sh" "$stage/server/linux-x64/selkies-build.tar"
install -m 644 "$root/selkies/check-image.sh" "$stage/server/linux-x64/selkies-check.sh"
cp -R "$web_build/dist" "$stage/web"
cp "$root/manifest.json" "$stage/manifest.json"
python3 "$root/connect/pack.py" local "$stage/web/mistyberry-connect.zip"
python3 "$root/tests/connect-package.py" "$stage"
