using System.Diagnostics;
using System.Text;
using MistyBerry.HostBridge;

namespace MistyBerry.HostAgent;

/// <summary>
/// 串行执行宿主机 APT 变更并核验软件包依赖
/// </summary>
internal static class HostAptDependencyInstaller
{
    /// <summary>
    /// 手动变更与依赖安装共用的进程内互斥锁
    /// </summary>
    private static readonly SemaphoreSlim AptGate = new(1, 1);

    /// <summary>
    /// 更新和安装日志合计允许的 UTF-8 字节数
    /// </summary>
    private const int OutputLimit = 64 * 1024;

    /// <summary>
    /// 独占执行一次完整的 APT 变更操作
    /// </summary>
    /// <typeparam name="T">操作结果类型</typeparam>
    /// <param name="operation">取得互斥锁后执行的操作</param>
    /// <param name="ct">等待互斥锁的取消信号</param>
    /// <returns>操作执行结果</returns>
    internal static async Task<T> RunExclusiveAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        await AptGate.WaitAsync(ct);
        try
        {
            return await operation();
        }
        finally
        {
            AptGate.Release();
        }
    }

    /// <summary>
    /// 检查依赖并按需安装或升级软件包, 随后复核全部版本约束
    /// </summary>
    /// <param name="specs">依赖包名称及最低版本要求</param>
    /// <param name="ct">等待和执行命令的取消信号</param>
    /// <returns>安装目标, 命令结果及复核状态</returns>
    internal static Task<HostAptSatisfyPayload> SatisfyAsync(HostAptDependencySpec[] specs, CancellationToken ct) =>
        RunExclusiveAsync(async () =>
        {
            var initial = HostAptDependencyProbe.CheckDependencies(specs);
            if (initial.All(s => s.Satisfied))
            {
                return new HostAptSatisfyPayload(true, [], initial, 0, string.Empty, 0);
            }

            var targets = initial.Where(s => !s.Satisfied).Select(s => s.Package).Distinct(StringComparer.Ordinal).ToArray();
            // apt-get install 会将包名末尾的减号解释为卸载指令
            if (targets.Any(name => name.EndsWith('-')))
            {
                throw new HostBridgeException(400, "apt_dependency_invalid", "APT 依赖安装目标不能以减号结尾");
            }

            var watch = Stopwatch.StartNew();
            var update = await HostCommandRunner.RunAsync("/usr/bin/apt-get", ["-q", "update"], ct, 120);
            var install = await HostCommandRunner.RunAsync("/usr/bin/apt-get",
                ["-y", "-q", "-o", "Dpkg::Options::=--force-confdef", "-o", "Dpkg::Options::=--force-confold",
                    "--no-install-recommends", "install", .. targets], ct, 300);
            var after = HostAptDependencyProbe.CheckDependencies(specs);
            return new HostAptSatisfyPayload(
                AllSatisfied: install.ExitCode == 0 && after.All(s => s.Satisfied),
                InstalledOrUpgradedPackages: targets,
                Statuses: after,
                ExitCode: install.ExitCode,
                Output: CombineOutput(update.Output, install.Output),
                DurationMs: watch.ElapsedMilliseconds);
        }, ct);

    /// <summary>
    /// 在合并日志超出预算时按完整字符截断更新日志, 优先保留安装诊断信息
    /// </summary>
    /// <param name="update">索引更新输出</param>
    /// <param name="install">已限制字节数的安装输出</param>
    /// <returns>符合总字节上限的合并日志</returns>
    private static string CombineOutput(string update, string install)
    {
        var remaining = OutputLimit - Encoding.UTF8.GetByteCount(install);
        if (Encoding.UTF8.GetByteCount(update) <= remaining)
        {
            return update + install;
        }

        var length = 0;
        foreach (var rune in update.EnumerateRunes())
        {
            if (rune.Utf8SequenceLength > remaining)
            {
                break;
            }
            remaining -= rune.Utf8SequenceLength;
            length += rune.Utf16SequenceLength;
        }
        return string.Concat(update.AsSpan(0, length), install);
    }
}
