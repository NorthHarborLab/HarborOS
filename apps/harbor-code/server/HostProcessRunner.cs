using System.Diagnostics;
using System.Text;

namespace Harbor.Code.Server;

/// <summary>
/// 描述宿主机命令行执行后的标准输出, 标准错误与退出码结果
/// </summary>
/// <param name="ExitCode">进程退出码</param>
/// <param name="Stdout">标准输出文本</param>
/// <param name="Stderr">标准错误文本</param>
/// <param name="TimedOut">是否因超时被中止</param>
internal sealed record HostCommandResult(
    int ExitCode,
    string Stdout,
    string Stderr,
    bool TimedOut = false);

/// <summary>
/// 提供 100% Native AOT 安全的宿主机命令行探测, PATH 增强与受控进程执行辅助方法
/// </summary>
internal static class HostProcessRunner
{
    /// <summary>
    /// 宿主机默认 dotnet 工具链目录
    /// </summary>
    internal const string ToolchainDotnetDir = "/home/hope/infrastructure/toolchains/dotnet";

    /// <summary>
    /// 宿主机默认 Node.js 工具链目录
    /// </summary>
    internal const string ToolchainNodeDir = "/home/hope/infrastructure/toolchains/node-v24.22.2-linux-x64/bin";

    /// <summary>
    /// 宿主机默认用户本地可执行目录
    /// </summary>
    internal const string UserLocalBinDir = "/home/hope/.local/bin";

    /// <summary>
    /// 构建包含常见工具链路径的搜索目录集合
    /// </summary>
    /// <returns>按优先级去重后的目录数组</returns>
    internal static string[] BuildSearchDirectories()
    {
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return;
            }

            var trimmed = candidate.Trim();
            if (seen.Add(trimmed) && Directory.Exists(trimmed))
            {
                dirs.Add(trimmed);
            }
        }

        Add(Path.Combine(AppContext.BaseDirectory, "netcoredbg"));
        Add(ToolchainDotnetDir);
        Add(ToolchainNodeDir);
        Add(UserLocalBinDir);
        Add("/usr/local/bin");
        Add("/usr/bin");
        Add("/bin");

        var currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var entry in currentPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            Add(entry);
        }

        return dirs.ToArray();
    }

    /// <summary>
    /// 拼接用于子进程环境变量的增强 PATH 字符串
    /// </summary>
    /// <returns>冒号分隔的 PATH 文本</returns>
    internal static string BuildEnrichedPath() => string.Join(Path.PathSeparator, BuildSearchDirectories());

    /// <summary>
    /// 在系统与工具链目录中探测指定可执行文件绝对路径
    /// </summary>
    /// <param name="binaryName">可执行文件名</param>
    /// <param name="extraDirs">可选附加优先搜索目录</param>
    /// <returns>探测到的绝对路径或 null</returns>
    internal static string? ProbeBinary(string binaryName, params string[] extraDirs)
    {
        if (string.IsNullOrWhiteSpace(binaryName))
        {
            return null;
        }

        foreach (var dir in extraDirs)
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            var candidate = Path.Combine(dir, binaryName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        foreach (var dir in BuildSearchDirectories())
        {
            var candidate = Path.Combine(dir, binaryName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 解析 dotnet 可执行文件绝对路径
    /// </summary>
    /// <returns>dotnet 路径或 null</returns>
    internal static string? ResolveDotnetBinary() => ProbeBinary("dotnet");

    /// <summary>
    /// 解析 node 可执行文件绝对路径
    /// </summary>
    /// <returns>node 路径或 null</returns>
    internal static string? ResolveNodeBinary() => ProbeBinary("node");

    /// <summary>
    /// 解析 git 可执行文件绝对路径
    /// </summary>
    /// <returns>git 路径或 null</returns>
    internal static string? ResolveGitBinary() => ProbeBinary("git");

    /// <summary>
    /// 解析当前用户 HOME 目录路径
    /// </summary>
    /// <returns>规范化的 HOME 目录</returns>
    internal static string ResolveUserHome()
    {
        var envHome = Environment.GetEnvironmentVariable("HOME");
        if (!string.IsNullOrWhiteSpace(envHome) && Directory.Exists(envHome))
        {
            return Path.GetFullPath(envHome);
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile) && Directory.Exists(profile))
        {
            return Path.GetFullPath(profile);
        }

        return "/home/hope";
    }

    /// <summary>
    /// 为子进程注入工具链 PATH, DOTNET_ROOT 与可选附加环境变量
    /// </summary>
    /// <param name="startInfo">目标进程启动信息</param>
    /// <param name="extraEnv">可选额外环境变量键值</param>
    internal static void ApplyToolchainEnvironment(ProcessStartInfo startInfo, IReadOnlyDictionary<string, string>? extraEnv = null)
    {
        var keysToRemove = startInfo.Environment.Keys
            .Where(static key =>
                key.StartsWith("HARBOR_APP_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("HARBOR_KERNEL_", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        foreach (var key in keysToRemove)
        {
            startInfo.Environment.Remove(key);
        }

        startInfo.Environment["PATH"] = BuildEnrichedPath();
        if (Directory.Exists(ToolchainDotnetDir))
        {
            startInfo.Environment["DOTNET_ROOT"] = ToolchainDotnetDir;
        }
        else
        {
            var dotnet = ResolveDotnetBinary();
            if (dotnet is not null)
            {
                var dotnetDir = Path.GetDirectoryName(dotnet);
                if (!string.IsNullOrWhiteSpace(dotnetDir))
                {
                    startInfo.Environment["DOTNET_ROOT"] = dotnetDir;
                }
            }
        }

        if (extraEnv is not null)
        {
            foreach (var pair in extraEnv)
            {
                startInfo.Environment[pair.Key] = pair.Value;
            }
        }
    }

    /// <summary>
    /// 使用参数数组安全执行宿主机命令并捕获输出与超时状态
    /// </summary>
    /// <param name="fileName">可执行文件名称或绝对路径</param>
    /// <param name="arguments">严格隔离的参数序列</param>
    /// <param name="workingDirectory">工作目录绝对路径</param>
    /// <param name="timeout">最长执行时间</param>
    /// <param name="extraEnv">可选额外环境变量</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>命令输出与退出码结果</returns>
    internal static async Task<HostCommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        TimeSpan timeout,
        IReadOnlyDictionary<string, string>? extraEnv = null,
        CancellationToken ct = default)
    {
        var resolved = Path.IsPathFullyQualified(fileName) ? fileName : (ProbeBinary(fileName) ?? fileName);
        var startInfo = new ProcessStartInfo
        {
            FileName = resolved,
            WorkingDirectory = Directory.Exists(workingDirectory) ? workingDirectory : ResolveUserHome(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };

        foreach (var arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        ApplyToolchainEnvironment(startInfo, extraEnv);

        using (var process = new Process { StartInfo = startInfo })
        {
            if (!process.Start())
            {
                return new HostCommandResult(-1, string.Empty, $"无法启动进程: {resolved}");
            }

            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeoutCts.CancelAfter(timeout);
                var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
                var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
                try
                {
                    await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                    var stdout = await stdoutTask.ConfigureAwait(false);
                    var stderr = await stderrTask.ConfigureAwait(false);
                    return new HostCommandResult(process.ExitCode, stdout, stderr, TimedOut: false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    TerminateProcessTree(process);
                    return new HostCommandResult(-1, string.Empty, $"命令执行超时 ({timeout.TotalSeconds:0}s)", TimedOut: true);
                }
                catch (OperationCanceledException)
                {
                    TerminateProcessTree(process);
                    throw;
                }
            }
        }
    }

    /// <summary>
    /// 强制终止目标进程及其全部子进程树
    /// </summary>
    /// <param name="process">待清理的进程对象</param>
    internal static void TerminateProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
        }
    }
}
