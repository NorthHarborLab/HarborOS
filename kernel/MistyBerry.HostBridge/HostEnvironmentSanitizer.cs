using System.Collections.Frozen;
using System.Diagnostics;

namespace MistyBerry.HostBridge;

/// <summary>
/// 定义特权守护进程启动独立工作子进程的可执行路径与前置参数契约
/// </summary>
/// <param name="ExecutablePath">可执行文件绝对路径</param>
/// <param name="LeadingArguments">前置固定命令行参数列表</param>
public sealed record HostAgentWorkerCommand(
    string ExecutablePath,
    IReadOnlyList<string> LeadingArguments);

/// <summary>
/// 对宿主机外部子进程启动环境执行严格白名单净化以阻断父进程主密钥与凭据泄漏
/// </summary>
public static class HostEnvironmentSanitizer
{
    /// <summary>
    /// 默认注入的标准 POSIX 系统命令搜索路径
    /// </summary>
    public const string DefaultUnixPath = "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin";

    /// <summary>
    /// 允许从父进程继承的最小安全环境变量白名单集合
    /// </summary>
    public static FrozenSet<string> AllowedInheritedVariables { get; } = new[]
    {
        "PATH",
        "HOME",
        "USER",
        "LOGNAME",
        "SHELL",
        "LANG",
        "LC_ALL",
        "TERM",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// 清空子进程继承环境变量并仅回填安全白名单与调用方显式附加变量
    /// </summary>
    /// <param name="startInfo">待净化的进程启动对象</param>
    /// <param name="extraVariables">可选附加环境变量字典</param>
    public static void Sanitize(
        ProcessStartInfo startInfo,
        IReadOnlyDictionary<string, string>? extraVariables = null)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        startInfo.Environment.Clear();

        foreach (var name in AllowedInheritedVariables)
        {
            var val = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(val) && !val.Contains('\0', StringComparison.Ordinal))
            {
                startInfo.Environment[name] = val;
            }
        }

        if (!OperatingSystem.IsWindows() &&
            (!startInfo.Environment.TryGetValue("PATH", out var existingPath) || string.IsNullOrWhiteSpace(existingPath)))
        {
            startInfo.Environment["PATH"] = DefaultUnixPath;
        }

        if (extraVariables is not null)
        {
            foreach (var pair in extraVariables)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) ||
                    pair.Key.Contains('=', StringComparison.Ordinal) ||
                    pair.Key.Contains('\0', StringComparison.Ordinal) ||
                    pair.Value is null ||
                    pair.Value.Contains('\0', StringComparison.Ordinal))
                {
                    throw new ArgumentException($"Invalid environment variable '{pair.Key}'", nameof(extraVariables));
                }

                startInfo.Environment[pair.Key] = pair.Value;
            }
        }
    }
}
