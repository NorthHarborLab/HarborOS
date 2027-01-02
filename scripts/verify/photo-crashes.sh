#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
work="$(mktemp -d)"
trap 'rm -r -- "$work"' EXIT
MISTYBERRY_CRASH_PROBE=1 dotnet build apps/mistyberry-photos/tests -c Release --no-restore -o "$work"
runtime="$(dirname "$(readlink -f "$(command -v dotnet)")")"
for phase in upgrading before queued running committed rebuilding switched full; do
  bwrap --unshare-all --die-with-parent --new-session --clearenv \
    --ro-bind /usr /usr --symlink usr/bin /bin --symlink usr/lib /lib --symlink usr/lib64 /lib64 \
    --ro-bind "$work" /probe --ro-bind "$runtime" /dotnet --dev /dev --proc /proc --tmpfs /tmp \
    --size 4194304 --tmpfs /fault --setenv MISTYBERRY_CRASH_DIR /fault --setenv HOME /tmp \
    --setenv PATH /dotnet:/usr/bin --chdir /tmp bash -euc '
      result=0
      dll=/probe/MistyBerry.Photos.Server.Tests.dll
      dotnet "$dll" "$1" > /tmp/log || result=$?
      if [[ $1 == full ]]; then
        test "$result" = 0
        grep -Fx full=13 /tmp/log
      else
        test "$result" = 137
        grep -Fx "interrupt=$1" /tmp/log
      fi
      dotnet "$dll" recover
    ' _ "$phase"
  echo "恢复通过 $phase"
done
