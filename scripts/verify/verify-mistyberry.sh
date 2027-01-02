#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
export CI=true COREPACK_ENABLE_DOWNLOAD_PROMPT=0 DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true

echo "==> 检查 Roslyn 规则和回归样例"
guard=scripts/verify/csharp-guard/MistyBerry.CSharpGuard.csproj
dotnet restore "$guard" --locked-mode
dotnet build "$guard" -c Release --no-restore
bash scripts/verify/csharp-xml-comments.sh --roots kernel sdk tests apps
bash scripts/verify/csharp-style.sh --roots kernel sdk tests apps
bash scripts/verify/aot-boundary.sh
for rule in csharp-xml-comments csharp-style aot-boundary; do
  bash "scripts/verify/$rule.sh" --roots kernel sdk tests apps scripts
done
bash scripts/verify/test-guards.sh

echo "==> 锁定还原并验证内核和 SDK"
dotnet restore MistyBerry.slnx --locked-mode
dotnet build MistyBerry.slnx -c Release --no-restore
dotnet test MistyBerry.slnx -c Release --no-build
for project in kernel/MistyBerry.Kernel kernel/MistyBerry.HostAgent sdk/MistyBerry.Packager sdk/MistyBerry.Ark; do
  dotnet publish "$project" -c Release -r linux-x64 --no-restore
done

(cd web && pnpm install --frozen-lockfile --prefer-offline --ignore-scripts)
bash scripts/sdk/export-sdk-artifacts.sh
(
  cd web
  for task in typecheck lint test test:engineering test:sdk test:package-app modules:check build:shell; do
    pnpm run "$task"
  done
  pnpm test:browser --list
  if [[ "${MISTYBERRY_VERIFY_BROWSER:-0}" == 1 ]]; then
    (cd ../apps/system/user-management/web && pnpm install --frozen-lockfile --ignore-scripts --prefer-offline)
    export MISTYBERRY_TEST_WEB_SERVER_COMMAND="pnpm --filter @desktop/shell dev"
    export MISTYBERRY_DESKTOP_PORT="${MISTYBERRY_DESKTOP_PORT:-45681}"
    export MISTYBERRY_TEST_BASE_URL="http://127.0.0.1:$MISTYBERRY_DESKTOP_PORT"
    export MISTYBERRY_API_URL="http://127.0.0.1:1"
    pnpm test:browser tests/enum-dictionary-seed.spec.ts tests/motion.spec.ts \
      tests/primary-buttons.spec.ts tests/temporary-password.spec.ts --workers=3 --timeout=45000
  fi
)
shell_dir=kernel/MistyBerry.Kernel/bin/Release/net11.0/linux-x64/publish/wwwroot
rm -rf -- "$shell_dir"
cp -R web/apps/shell/dist "$shell_dir"

echo "==> 校验内核系统包白名单及独立应用目录"
node web/scripts/check-packages.mjs
if [[ -n "${MISTYBERRY_CANDIDATE_DIR:-}" ]]; then
  mkdir -m 700 -- "$MISTYBERRY_CANDIDATE_DIR"
  work="$(realpath "$MISTYBERRY_CANDIDATE_DIR")"
else
  work="$(mktemp -d)"
  trap 'rm -rf -- "$work"' EXIT
fi
export MISTYBERRY_STAGE_PARENT="$work"
# 默认串行执行以控制 Native AOT 内存占用, 可在 CI 上显式配置并发度
jobs="${MISTYBERRY_VERIFY_JOBS:-1}"
[[ "$jobs" =~ ^[1-9][0-9]*$ ]]
printf '%s\0' apps/system/*/manifest.json apps/*/manifest.json |
  xargs -0 -n 1 -P "$jobs" bash scripts/verify/verify-app.sh
echo "候选包检查完成, 发布签名和完整浏览器矩阵须另行验收"
