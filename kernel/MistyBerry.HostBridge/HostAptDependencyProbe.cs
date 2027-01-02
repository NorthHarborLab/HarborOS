using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace MistyBerry.HostBridge;

/// <summary>
/// 提供宿主机 Debian/Ubuntu APT 依赖包规格校验, dpkg-query 状态探测与 Debian Policy 版本号比较能力
/// </summary>
public static partial class HostAptDependencyProbe
{
    /// <summary>
    /// 合法 Debian 软件包名正则
    /// </summary>
    private static readonly Regex PackageNameRegex = CreatePackageNameRegex();

    /// <summary>
    /// 合法 Debian 版本号字符串正则
    /// </summary>
    private static readonly Regex VersionStringRegex = CreateVersionRegex();

    /// <summary>
    /// 校验单个 APT 依赖包名称与可选最低版本格式是否符合 Debian 安全白名单
    /// </summary>
    /// <param name="packageName">软件包名称</param>
    /// <param name="minVersion">可选最低版本约束</param>
    /// <returns>格式合法且不含命令选项注入字符时返回真</returns>
    public static bool IsValidSpec(string? packageName, string? minVersion)
    {
        if (string.IsNullOrWhiteSpace(packageName) || !PackageNameRegex.IsMatch(packageName))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(minVersion))
        {
            return true;
        }

        return VersionStringRegex.IsMatch(minVersion);
    }

    /// <summary>
    /// 逐项检查宿主机当前已安装的 Debian 软件包状态及是否满足最低版本要求
    /// </summary>
    /// <param name="specs">待检查的依赖包规格集合</param>
    /// <param name="queryInstalledVersionOverride">可选测试注入的包版本查询委托</param>
    /// <returns>按输入顺序去重后的依赖满足状态数组</returns>
    public static HostAptDependencyStatus[] CheckDependencies(
        IReadOnlyList<HostAptDependencySpec>? specs,
        Func<string, (bool Installed, string? Version)>? queryInstalledVersionOverride = null)
    {
        if (specs is null || specs.Count == 0)
        {
            return [];
        }

        var queryFn = queryInstalledVersionOverride ?? QueryDpkgInstalledVersion;
        var results = new List<HostAptDependencyStatus>(specs.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var raw in specs)
        {
            var pkg = (raw.Package ?? string.Empty).Trim();
            var minVer = string.IsNullOrWhiteSpace(raw.MinVersion) ? null : raw.MinVersion.Trim();
            if (!IsValidSpec(pkg, minVer))
            {
                throw new HostBridgeException(400, "apt_dependency_invalid", $"非法的 APT 依赖包或版本声明: '{pkg}' ('{minVer}')");
            }

            var dedupKey = $"{pkg}|{minVer ?? string.Empty}";
            if (!seen.Add(dedupKey))
            {
                continue;
            }

            var (installed, installedVer) = queryFn(pkg);
            var satisfied = installed &&
                            (minVer is null ||
                             (!string.IsNullOrWhiteSpace(installedVer) && IsDebianVersionAtLeast(installedVer, minVer)));

            results.Add(new HostAptDependencyStatus(
                pkg,
                minVer,
                installed,
                installed ? installedVer : null,
                satisfied));
        }

        return results.ToArray();
    }

    /// <summary>
    /// 判断宿主机实际已安装版本是否大于或等于要求的最低 Debian 版本 (优先调用 dpkg --compare-versions, 回退纯 C# Debian 算法)
    /// </summary>
    /// <param name="installedVersion">已安装版本字符串</param>
    /// <param name="requiredMinVersion">要求的最低版本字符串</param>
    /// <returns>满足 ge 语义时返回真</returns>
    public static bool IsDebianVersionAtLeast(string installedVersion, string requiredMinVersion)
    {
        if (string.IsNullOrWhiteSpace(requiredMinVersion))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(installedVersion) ||
            !VersionStringRegex.IsMatch(installedVersion) ||
            !VersionStringRegex.IsMatch(requiredMinVersion))
        {
            return false;
        }

        var dpkgBin = ResolveBinary("dpkg");
        if (dpkgBin is not null)
        {
            try
            {
                var psi = new ProcessStartInfo(dpkgBin)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                psi.ArgumentList.Add("--compare-versions");
                psi.ArgumentList.Add(installedVersion);
                psi.ArgumentList.Add("ge");
                psi.ArgumentList.Add(requiredMinVersion);
                HostEnvironmentSanitizer.Sanitize(psi, new Dictionary<string, string> { ["LC_ALL"] = "C" });

                using var proc = Process.Start(psi);
                if (proc is not null && proc.WaitForExit(3000))
                {
                    return proc.ExitCode == 0;
                }
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
            {
            }
        }

        return CompareDebianVersionPure(installedVersion, requiredMinVersion) >= 0;
    }

    /// <summary>
    /// 按 Debian Policy 5.6.12 规范纯托管比较两个版本号 (支持 epoch, upstream, ~ 预发布排序与 debian_revision)
    /// </summary>
    /// <param name="left">左版本号</param>
    /// <param name="right">右版本号</param>
    /// <returns>大于返回正数, 等于返回零, 小于返回负数</returns>
    public static int CompareDebianVersionPure(string left, string right)
    {
        SplitDebianComponents(left, out var lEpoch, out var lUpstream, out var lRevision);
        SplitDebianComponents(right, out var rEpoch, out var rUpstream, out var rRevision);

        var epochCmp = lEpoch.CompareTo(rEpoch);
        if (epochCmp != 0)
        {
            return epochCmp;
        }

        var upCmp = CompareDebianPart(lUpstream, rUpstream);
        if (upCmp != 0)
        {
            return upCmp;
        }

        return CompareDebianPart(lRevision, rRevision);
    }

    /// <summary>
    /// 通过 dpkg-query 只读查询单个软件包在宿主机的安装状态与版本
    /// </summary>
    /// <param name="packageName">已通过白名单校验的包名</param>
    /// <returns>是否完全安装及版本号</returns>
    private static (bool Installed, string? Version) QueryDpkgInstalledVersion(string packageName)
    {
        var dpkgQuery = ResolveBinary("dpkg-query");
        if (dpkgQuery is null)
        {
            return (false, null);
        }

        try
        {
            var psi = new ProcessStartInfo(dpkgQuery)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            psi.ArgumentList.Add("-W");
            psi.ArgumentList.Add("-f=${db:Status-Abbrev}\t${Version}\n");
            psi.ArgumentList.Add(packageName);
            HostEnvironmentSanitizer.Sanitize(psi, new Dictionary<string, string> { ["LC_ALL"] = "C" });

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return (false, null);
            }

            var stdout = proc.StandardOutput.ReadToEnd();
            _ = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(4000) || proc.ExitCode != 0)
            {
                return (false, null);
            }

            var firstLine = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(firstLine))
            {
                return (false, null);
            }

            var parts = firstLine.Split('\t', 2);
            if (parts.Length < 2 || !parts[0].StartsWith("ii", StringComparison.Ordinal))
            {
                return (false, null);
            }

            return (true, parts[1].Trim());
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            return (false, null);
        }
    }

    /// <summary>
    /// 在标准系统目录中解析指定二进制命令绝对路径
    /// </summary>
    /// <param name="name">命令名</param>
    /// <returns>存在的可执行路径或 null</returns>
    private static string? ResolveBinary(string name)
    {
        foreach (var dir in new[] { "/usr/bin", "/bin", "/usr/sbin", "/sbin" })
        {
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 将 Debian 版本串拆分为 epoch, upstream_version 与 debian_revision
    /// </summary>
    /// <param name="raw">原始版本字符串</param>
    /// <param name="epoch">解析出的纪元号</param>
    /// <param name="upstream">上游版本部分</param>
    /// <param name="revision">Debian 修订部分</param>
    private static void SplitDebianComponents(string raw, out long epoch, out string upstream, out string revision)
    {
        epoch = 0;
        var rest = raw.Trim();
        var colonIdx = rest.IndexOf(':');
        if (colonIdx > 0 && long.TryParse(rest.AsSpan(0, colonIdx), out var parsedEpoch) && parsedEpoch >= 0)
        {
            epoch = parsedEpoch;
            rest = rest[(colonIdx + 1)..];
        }

        var dashIdx = rest.LastIndexOf('-');
        if (dashIdx >= 0)
        {
            upstream = rest[..dashIdx];
            revision = rest[(dashIdx + 1)..];
        }
        else
        {
            upstream = rest;
            revision = "0";
        }
    }

    /// <summary>
    /// 按 Debian 非数字段与十进制数字段交替规则比较单段版本文本
    /// </summary>
    /// <param name="a">左版本段</param>
    /// <param name="b">右版本段</param>
    /// <returns>比较结果</returns>
    private static int CompareDebianPart(string a, string b)
    {
        var i = 0;
        var j = 0;
        while (i < a.Length || j < b.Length)
        {
            while ((i < a.Length && !char.IsAsciiDigit(a[i])) || (j < b.Length && !char.IsAsciiDigit(b[j])))
            {
                var ca = i < a.Length && !char.IsAsciiDigit(a[i]) ? DebianCharOrder(a[i++]) : 0;
                var cb = j < b.Length && !char.IsAsciiDigit(b[j]) ? DebianCharOrder(b[j++]) : 0;
                if (ca != cb)
                {
                    return ca.CompareTo(cb);
                }
            }

            while (i < a.Length && a[i] == '0')
            {
                i++;
            }

            while (j < b.Length && b[j] == '0')
            {
                j++;
            }

            var startA = i;
            while (i < a.Length && char.IsAsciiDigit(a[i]))
            {
                i++;
            }

            var startB = j;
            while (j < b.Length && char.IsAsciiDigit(b[j]))
            {
                j++;
            }

            var lenCmp = (i - startA).CompareTo(j - startB);
            if (lenCmp != 0)
            {
                return lenCmp;
            }

            var digitCmp = string.CompareOrdinal(a, startA, b, startB, i - startA);
            if (digitCmp != 0)
            {
                return digitCmp;
            }
        }

        return 0;
    }

    /// <summary>
    /// 计算 Debian 非数字字符权重 (波浪号 ~ 排在空字符之前, 字母排在标点之前)
    /// </summary>
    /// <param name="ch">输入字符</param>
    /// <returns>排序权重值</returns>
    private static int DebianCharOrder(char ch)
    {
        if (ch == '~')
        {
            return -1;
        }

        if (char.IsAsciiLetter(ch))
        {
            return ch;
        }

        return ch + 256;
    }

    /// <summary>
    /// 编译期生成合法 Debian 包名正则
    /// </summary>
    /// <returns>正则表达式</returns>
    [GeneratedRegex("^[a-z0-9][a-z0-9+.-]{1,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreatePackageNameRegex();

    /// <summary>
    /// 编译期生成合法 Debian 版本串正则
    /// </summary>
    /// <returns>正则表达式</returns>
    [GeneratedRegex("^[0-9][0-9A-Za-z.+:~-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateVersionRegex();
}
