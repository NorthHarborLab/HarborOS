#!/usr/bin/env bash
set -euo pipefail

usage() {
  echo "Usage: $0 <private.pem> <public.pem> <output-dir> [--only app1,app2]" >&2
  exit 2
}

if (( $# < 3 )); then
  usage
fi

priv_key="$1"
pub_key="$2"
out_dir="$3"
shift 3

only_filter=""
while (( $# > 0 )); do
  case "$1" in
    --only)
      (( $# >= 2 )) || usage
      only_filter="$2"
      shift 2
      ;;
    *)
      usage
      ;;
  esac
done



script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
mkdir -p "$out_dir"
packager="${HARBOR_PACKAGER:-$script_dir/../../sdk/MistyBerry.Packager/bin/Release/net11.0/linux-x64/publish/harbor-packager}"
forge="$script_dir/../../scripts/verify/forge-sandbox-verify.sh"
temp_dir="$(mktemp -d "$out_dir/.sign.XXXXXX")"
trap 'rm -rf -- "$temp_dir"' EXIT

should_build() {
  local app_id="$1"
  if [[ -z "$only_filter" ]]; then
    return 0
  fi
  IFS=',' read -r -a selected <<< "$only_filter"
  for item in "${selected[@]}"; do
    if [[ "$item" == "$app_id" ]]; then
      return 0
    fi
  done
  return 1
}

built=0
for pkg_dir in "$script_dir"/*/; do
  [[ -d "$pkg_dir" ]] || continue
  manifest="$pkg_dir/manifest.json"
  [[ -f "$manifest" ]] || continue
  stage="$pkg_dir/stage"
  if [[ -n "${HARBOR_CANDIDATE_DIR:-}" ]]; then
    stage="$HARBOR_CANDIDATE_DIR/$(basename "$pkg_dir")"
  fi

  read -r app_id app_version < <(
    node -e 'const fs=require("node:fs"); const m=JSON.parse(fs.readFileSync(process.argv[1],"utf8")); console.log(`${m.id} ${m.version}`);' "$manifest"
  )

  if ! should_build "$app_id"; then
    continue
  fi

  archive_id="${app_id/#harbor-/mistyberry-}"
  out_file="$out_dir/${archive_id}-${app_version}.mbpkg"
  echo "==> Signing ${app_id}@${app_version} -> ${out_file}"
  [[ "$app_id" == "$(basename "$pkg_dir")" && "$app_version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
  [[ ! -e "$out_file" ]] || { echo "拒绝覆盖已有版本 $out_file" >&2; exit 1; }
  cmp "$manifest" "$stage/manifest.json"
  "$packager" check "$stage" --system-id "$(basename "$pkg_dir")"
  bash "$forge" "$stage" --system-id "$app_id"
  archive="$temp_dir/$app_id.mbpkg"
  "$packager" pack "$stage" "$archive" "$priv_key" "$pub_key"
  "$packager" verify "$archive" "$pub_key"
  bash "$forge" "$archive" --system-id "$app_id"
  ln -T "$archive" "$out_file"
  built=$((built + 1))
done

(( built > 0 ))
echo "Signed and verified ${built} system .mbpkg package(s) into ${out_dir}"
