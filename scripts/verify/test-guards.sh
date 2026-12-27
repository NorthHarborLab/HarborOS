#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
reject() {
  if "$@" > /dev/null 2>&1; then
    echo "门禁未拦截 $*" >&2
    exit 1
  fi
}
cat > "$work/Probe.cs" <<'CS'
namespace Probe;

/// <summary>
/// 验证三行中文注释可以通过检查
/// </summary>
internal sealed class Example
{
}
CS
bash scripts/verify/csharp-xml-comments.sh --roots "$work"
bash scripts/verify/csharp-style.sh --roots "$work"
bash scripts/verify/aot-boundary.sh --roots "$work"
sed -i 's/中文注释/中文、注释/' "$work/Probe.cs"
reject bash scripts/verify/csharp-style.sh --roots "$work"
sed -i 's/中文、注释/中文注释/;s/通过检查/通过检查./' "$work/Probe.cs"
reject bash scripts/verify/csharp-style.sh --roots "$work"
cat > "$work/Probe.cs" <<'CS'
namespace Probe;

/// <summary>
/// 验证含参数的私有声明
/// </summary>
internal sealed class Example
{
    /// <summary>
    /// 返回指定参数的值
    /// </summary>
    /// <param name="value">Value</param>
    /// <returns>输入的整数</returns>
    private static int Read(int value) => value;
}
CS
reject bash scripts/verify/csharp-style.sh --roots "$work"
sed -i '/<param name=/d' "$work/Probe.cs"
reject bash scripts/verify/csharp-xml-comments.sh --roots "$work"
echo 'namespace Probe; class Example { void Run() { if (true) return; } }' > "$work/Probe.cs"
reject bash scripts/verify/csharp-style.sh --roots "$work"
echo 'namespace Probe; class Example { object Open() => new SqliteConnection(); }' > "$work/Probe.cs"
reject bash scripts/verify/aot-boundary.sh --roots "$work"
rm "$work/Probe.cs"

forge=scripts/verify/forge-sandbox-verify.sh
cp apps/system/host-disks/manifest.json "$work/"
reject bash "$forge" "$work" --system-id host-disks
mkdir "$work/web"
echo "<!doctype html>" > "$work/web/index.html"
echo 'const label = "Quartz Cron"' > "$work/info.js"
bash "$forge" "$work" --system-id host-disks >/dev/null
reject bash "$forge" "$work"
reject bash "$forge" "$work" --system-id host-services
truncate -s 1100000 "$work/info.js"
echo 'Microsoft.EntityFrameworkCore' >> "$work/info.js"
reject bash "$forge" "$work" --system-id host-disks
echo 'using Quartz;' > "$work/Probe.cs"
rm "$work/info.js"
reject bash "$forge" "$work" --system-id host-disks
rm "$work/Probe.cs"
sed -i 's@host.disk/read@host.exec@g' "$work/manifest.json"
reject bash "$forge" "$work" --system-id host-disks
