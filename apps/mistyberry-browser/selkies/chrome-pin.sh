#!/bin/bash
# Check a local package or prepare a reviewed update using its independently verified SHA-256.
set -euo pipefail
if (( $# != 1 && $# != 2 )); then
  echo "Usage: $0 <chrome.deb> [verified-sha256-for-upgrade]" >&2
  exit 2
fi
lock=$(dirname "$0")/chrome.lock
read -r current digest <"$lock"
deb=$(realpath "$1")
actual=$(sha256sum "$deb" | cut -d' ' -f1)
[[ "$actual" == "${2:-$digest}" ]] || { echo 'Chrome SHA-256 mismatch' >&2; exit 1; }
[[ $(dpkg-deb -f "$deb" Package) == google-chrome-stable && $(dpkg-deb -f "$deb" Architecture) == amd64 ]]
version=$(dpkg-deb -f "$deb" Version)
[[ "$version" =~ ^[0-9]+(\.[0-9]+){3}-[0-9]+$ ]]
if (( $# == 2 )); then
  dpkg --compare-versions "$version" gt "$current"
  printf '%s %s\n' "$version" "$actual" >"$lock"
  echo 'Bump the Selkies image tag and run the isolated image checks before release.'
else
  [[ "$version" == "$current" ]]
fi
printf '%s\n' "$version"
