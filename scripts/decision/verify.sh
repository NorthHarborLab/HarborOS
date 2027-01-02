#!/usr/bin/env bash
# Reuse local, pinned archives. No downloads or changes to an installed kernel.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
cache="${1:?absolute directory containing the two pinned npm archives}"
temp=$(mktemp -d)
trap 'rm -rf -- "$temp"' EXIT
bash scripts/decision/import.sh "$cache" "$temp/decision-models"
export MISTYBERRY_DECISION_STAGE="$temp/decision-models"
printf 'CPU %s\n' "$(awk -F: '/model name/ {print $2;exit}' /proc/cpuinfo)"
uname -smr
/usr/bin/node --version
dotnet --version
dotnet test tests/MistyBerry.Kernel.Tests -c Release --no-restore \
  --filter 'FullyQualifiedName~CpuDecision' --logger 'console;verbosity=detailed' > "$temp/results" 2>&1 || {
  grep -E 'error |\[FAIL\]|^  Failed |^CpuDecision |Expected:|Actual:|Exception :|\.cs:line' "$temp/results" || true
  tail -n 7 "$temp/results"
  exit 1
}
grep -E '^CpuDecision |^Total tests:|^ *Passed:' "$temp/results"
for marker in 'fixed baseline=' 'local.scope-zh/1' 'local.scope-zh/2' 'holdout=1' 'holdout=2' 'foreground baseline='; do
  grep -Fq "CpuDecision $marker" "$temp/results"
done
