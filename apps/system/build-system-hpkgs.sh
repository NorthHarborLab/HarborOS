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

if ! command -v node >/dev/null 2>&1 && [[ -d "/home/hope/infrastructure/toolchains/node-v24.22.2-linux-x64/bin" ]]; then
  export PATH="/home/hope/infrastructure/toolchains/node-v24.22.2-linux-x64/bin:$PATH"
fi

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
mkdir -p "$out_dir"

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
  builder="$pkg_dir/build-hpkg.sh"
  [[ -f "$manifest" && -x "$builder" ]] || continue

  read -r app_id app_version < <(
    node -e 'const fs=require("node:fs"); const m=JSON.parse(fs.readFileSync(process.argv[1],"utf8")); console.log(`${m.id} ${m.version}`);' "$manifest"
  )

  if ! should_build "$app_id"; then
    continue
  fi

  out_file="$out_dir/${app_id}-${app_version}.hpkg"
  echo "==> Building ${app_id}@${app_version} -> ${out_file}"
  "$builder" "$priv_key" "$pub_key" "$out_file"
  built=$((built + 1))
done

echo "Built and verified ${built} system .hpkg package(s) into ${out_dir}"
