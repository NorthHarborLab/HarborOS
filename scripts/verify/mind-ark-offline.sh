#!/usr/bin/env bash
# 仅处理 MindWorkshopTests 产出的合成清单，验证新环境不能访问原主机文件。
set -euo pipefail
: "${MISTYBERRY_MIND_FIXTURES:?Provide the fresh synthetic HTTP test fixture directory}"
ark="$(realpath "${1:-sdk/MistyBerry.Ark/bin/Release/net11.0/linux-x64/publish}")"
fixtures="$(realpath "$MISTYBERRY_MIND_FIXTURES")"
umask 077
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
isolate=(bwrap --unshare-all --die-with-parent --clearenv --ro-bind /usr /usr
  --symlink usr/lib /lib --symlink usr/lib64 /lib64 --symlink usr/bin /bin
  --proc /proc --dev /dev --tmpfs /tmp --chdir /tmp --setenv LC_ALL C.UTF-8
  --setenv PATH /usr/bin --setenv HOME /tmp --ro-bind "$ark/mistyberry-ark" /bin-ark
  --ro-bind "$ark/libe_sqlite3.so" /libe_sqlite3.so)
for mode in archive amber heirloom; do
  mkdir "$work/$mode"
  who=101
  if [[ $mode == heirloom ]]; then who=family-1; fi
  "${isolate[@]}" --ro-bind "$fixtures/$mode.json" /selection.json --bind "$work/$mode" /out -- \
    /bin-ark seal /selection.json /out/records.mistyberry-ark /out/first /out/second /out/third
  # 新命名空间只带走归档和两份分片，不挂载清单、第三份分片或应用目录。
  "${isolate[@]}" --ro-bind "$work/$mode/records.mistyberry-ark" /archive \
    --ro-bind "$work/$mode/first" /a --ro-bind "$work/$mode/third" /c -- bash -eu -o pipefail -c '
      test ! -e /selection.json
      /bin-ark verify /archive /a /c "$1"
      /bin-ark find /archive /c /a "$1" 合成 | grep -q 合成样本
      /bin-ark restore /archive /a /c "$1" recovered
      test "$(stat -c %a recovered/snapshot.db)" = 400
      test "$(stat -c %a recovered)" = 500
      grep -q 合成样本 recovered/notes.md
      test -s recovered/reader.html && test -s recovered/manifest.json
      /bin-ark rotate /archive /a /c "$1" new.mistyberry-ark d e f
      /bin-ark verify new.mistyberry-ark d e "$1"
      if /bin-ark verify new.mistyberry-ark /a /c "$1" 2>/dev/null; then exit 1; fi
      if /bin-ark verify /archive /a /c other 2>/dev/null; then exit 1; fi
    ' _ "$who"
done
