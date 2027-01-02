#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
: "${MISTYBERRY_OFFLINE_STAGE:?请指定经审核的候选目录}"
stage="$(realpath "$MISTYBERRY_OFFLINE_STAGE")"
evidence="$(mktemp -d)"
echo "离线演练记录 $evidence"
dotnet build tests/MistyBerry.Kernel.Tests -c Release --no-restore
dotnet build apps/system/host-backup/tests -c Release --no-restore
runtime="$(dirname "$(readlink -f "$(command -v dotnet)")")"
kernel=kernel/MistyBerry.Kernel/bin/Release/net11.0/linux-x64/publish
packager=sdk/MistyBerry.Packager/bin/Release/net11.0/linux-x64/publish/mistyberry-packager
test -x "$kernel/mistyberry-kernel" && test -s "$kernel/wwwroot/index.html" && test -x "$packager" || exit 1
for manifest in apps/system/*/manifest.json; do
  id="$(basename "$(dirname "$manifest")")"
  cmp "$manifest" "$stage/$id/manifest.json"
  node -e 'let m=require("./"+process.argv[1]); console.log(m.id,m.version,JSON.stringify(m.aptDependencies||[]))' "$manifest"
done | tee "$evidence/dependencies.log"
MISTYBERRY_AI_RUNTIME_STAGE="$stage/ai-runtime" bash scripts/verify/ai-runtime-native.sh 2>&1 | tee "$evidence/ai-runtime.log"
probe=()
if [[ -n "${MISTYBERRY_OFFLINE_PROBE:-}" ]]; then
  bash scripts/verify/forge-sandbox-verify.sh "$MISTYBERRY_OFFLINE_PROBE" >"$evidence/daemon-check.json"
  probe=(--ro-bind "$(realpath "$MISTYBERRY_OFFLINE_PROBE")" /probe)
fi
# 沙箱只见本机运行库、系统工具、软件包清单、测试宿主与候选制品
bwrap --unshare-all --die-with-parent --clearenv --new-session \
  --ro-bind /usr /usr --symlink usr/bin /bin --symlink usr/sbin /sbin \
  --symlink usr/lib /lib --symlink usr/lib64 /lib64 \
  --ro-bind /var/lib/dpkg/status /var/lib/dpkg/status \
  --ro-bind /etc/os-release /etc/os-release --ro-bind /etc/ld.so.cache /etc/ld.so.cache \
  --dev /dev --proc /proc --tmpfs /tmp --tmpfs /home --dir /home/test --tmpfs /run \
  --ro-bind "$runtime" /dotnet --ro-bind "$stage" /factory \
  --ro-bind "$kernel/mistyberry-kernel" /kernel/mistyberry-kernel --ro-bind "$kernel/libe_sqlite3.so" /kernel/libe_sqlite3.so \
  --ro-bind "$kernel/wwwroot" /kernel/wwwroot --ro-bind "$packager" /packager "${probe[@]}" \
  --ro-bind scripts/verify/offline-native-boot.sh /native-boot.sh \
  --ro-bind tests/MistyBerry.Kernel.Tests/bin/Release/net11.0 /kernel-tests \
  --ro-bind apps/system/host-backup/tests/bin/Release/net11.0 /backup-tests \
  --bind "$evidence" /records --setenv HOME /home/test --setenv DOTNET_ROOT /dotnet \
  --setenv PATH /dotnet:/usr/bin:/usr/sbin --setenv DOTNET_CLI_TELEMETRY_OPTOUT 1 \
  --setenv DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE true --setenv MISTYBERRY_OFFLINE_STAGE /factory \
  --chdir /tmp bash -euc '
    ip -brief link
    test "$(ip -o link | wc -l)" = 1
    for command in psql pg_restore pg_dump; do
      if command -v "$command"; then exit 1; fi
    done
    strace -f -qq -o /records/native.trace -e trace=connect,execve bash /native-boot.sh
    for target in kernel backup; do
      strace -f -qq -o "/records/$target.trace" -e trace=connect,execve \
        dotnet vstest /"$target"-tests/MistyBerry.*.Tests.dll \
          --TestCaseFilter:"FullyQualifiedName~OfflineInstall|FullyQualifiedName~HostBackupDataFixTests" \
          --Logger:"console;verbosity=detailed" >"/records/$target.log" 2>&1 || { tail -35 "/records/$target.log"; exit 1; }
      cat "/records/$target.log"
    done
  '
grep -q 'boot=2 verified=24 skipped=24' "$evidence/kernel.log"
grep -q 'Passed .*StreamingArchive_RoundTripsAndPassesRestoreDrill' "$evidence/backup.log"
if grep -Ei 'htons\((5432|6379)\)|docker\.sock|containerd\.sock|podman\.sock|execve\("[^"]*/(psql|pg_dump|pg_restore)"' "$evidence"/*.trace; then
  exit 1
fi
echo '离线引导、重启及恢复演练通过'
