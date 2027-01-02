#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
: "${MISTYBERRY_STAGE_PARENT:?请通过 verify-mistyberry.sh 提供空的暂存父目录}"
root="$(dirname "$1")"
id="$(basename "$root")"
echo "==> $id"
for project in "$root"/tests/*.csproj; do
  [[ -f "$project" ]] || continue
  dotnet restore "$project" --locked-mode
  dotnet test "$project" -c Release --no-restore
done
bash "$root/build-mbpkg.sh"
has_web=$(node -e 'const m=JSON.parse(require("node:fs").readFileSync(process.argv[1],"utf8"));
  console.log((m.headless === true || m.backend?.headless === true) && !m.webEntry ? "no" : "yes")' "$1")
if [[ "$has_web" == yes ]]; then
  (
    cd "$root/web"
    pnpm run typecheck
    pnpm run lint
    pnpm run test
  )
fi
args=()
if [[ "$root" == apps/system/* ]]; then
  args+=(--system-id "$id")
fi
cmp "$root/manifest.json" "$MISTYBERRY_STAGE_PARENT/$id/manifest.json"
packager="${MISTYBERRY_PACKAGER:-sdk/MistyBerry.Packager/bin/Release/net11.0/linux-x64/publish/mistyberry-packager}"
"$packager" check "$root" "${args[@]}"
"$packager" check "$MISTYBERRY_STAGE_PARENT/$id" "${args[@]}"
bash scripts/verify/forge-sandbox-verify.sh "$MISTYBERRY_STAGE_PARENT/$id" "${args[@]}"
echo "验收通过 $id"
