using System.Collections.Frozen;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace MistyBerry.HostBridge.Network;

/// <summary>
/// 表示外部网络管理命令执行完成后的退出码与标准输出及错误文本
/// </summary>
/// <param name="ExitCode">子进程退出码, 0 表示成功</param>
/// <param name="StdOut">UTF-8 标准输出全文</param>
/// <param name="StdErr">UTF-8 标准错误全文</param>
public sealed record HostNetworkCommandResult(
    int ExitCode,
    string StdOut,
    string StdErr);

/// <summary>
/// 抽象宿主机文件系统读写, 符号链接解析与外部网络管理命令执行以便离线沙箱单元测试与特权生产运行解耦
/// </summary>
public interface IHostNetworkEnvironment
{
    /// <summary>
    /// 判断当前运行环境是否具备修改宿主机内核网络栈与系统配置文件的 root 特权
    /// </summary>
    /// <returns>具备 root 特权时返回 true, 否则返回 false</returns>
    bool HasPrivilege();

    /// <summary>
    /// 检测标准系统命令路径下是否存在指定网络工具二进制可执行文件
    /// </summary>
    /// <param name="commandName">命令短名称如 ip, wg, nmcli, networkctl, netplan 或 ifup</param>
    /// <returns>命令存在时返回 true, 否则返回 false</returns>
    bool CommandExists(string commandName);

    /// <summary>
    /// 判断指定绝对路径的文件是否存在
    /// </summary>
    /// <param name="path">文件绝对路径</param>
    /// <returns>存在时返回 true, 否则返回 false</returns>
    bool FileExists(string path);

    /// <summary>
    /// 判断指定绝对路径的目录是否存在
    /// </summary>
    /// <param name="path">目录绝对路径</param>
    /// <returns>存在时返回 true, 否则返回 false</returns>
    bool DirectoryExists(string path);

    /// <summary>
    /// 列出指定目录下的全部直接子目录完整路径
    /// </summary>
    /// <param name="path">父目录绝对路径</param>
    /// <returns>按名称排序的子目录绝对路径数组, 目录不存在时返回空数组</returns>
    string[] GetDirectories(string path);

    /// <summary>
    /// 列出指定目录下匹配通配模式的全部直接子文件完整路径
    /// </summary>
    /// <param name="path">父目录绝对路径</param>
    /// <param name="searchPattern">文件名通配模式, 默认为 *</param>
    /// <returns>按名称排序的文件绝对路径数组, 目录不存在时返回空数组</returns>
    string[] GetFiles(string path, string searchPattern = "*");

    /// <summary>
    /// 读取指定文本文件的全部 UTF-8 内容
    /// </summary>
    /// <param name="path">文件绝对路径</param>
    /// <returns>文件完整文本内容</returns>
    string ReadAllText(string path);

    /// <summary>
    /// 读取指定路径的符号链接目标路径以识别 sysfs 物理设备归属
    /// </summary>
    /// <param name="path">符号链接路径</param>
    /// <returns>符号链接指向的目标路径, 非符号链接或不可读时返回 null</returns>
    string? ReadLinkTarget(string path);

    /// <summary>
    /// 读取指定文件的 POSIX 权限位以便备份并在回滚时原样恢复
    /// </summary>
    /// <param name="path">文件绝对路径</param>
    /// <returns>文件的 Unix 权限位, 不存在或平台不支持时返回 null</returns>
    UnixFileMode? GetFileMode(string path);

    /// <summary>
    /// 自动创建父目录并以指定 POSIX 权限原子写入 UTF-8 配置文件内容
    /// </summary>
    /// <param name="path">目标文件绝对路径</param>
    /// <param name="content">待写入的完整 UTF-8 文本</param>
    /// <param name="fileMode">可选 POSIX 权限位, 如 netplan 强制要求的 0600</param>
    void WriteAllText(string path, string content, UnixFileMode? fileMode = null);

    /// <summary>
    /// 删除指定绝对路径的配置文件, 文件不存在时幂等忽略
    /// </summary>
    /// <param name="path">待删除文件绝对路径</param>
    void DeleteFile(string path);

    /// <summary>
    /// 在净化环境变量下直接通过参数列表执行受控系统网络命令, 并可选通过标准输入管道喂入敏感配置文本
    /// </summary>
    /// <param name="command">系统命令短名称或绝对路径</param>
    /// <param name="args">严格分离的参数列表, 严禁经过 Shell 拼接</param>
    /// <param name="stdinText">可选经标准输入管道写入的文本, 如含私钥的 wg syncconf 配置</param>
    /// <param name="timeoutMs">命令超时毫秒数</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>包含退出码与标准输出错误的命令结果</returns>
    Task<HostNetworkCommandResult> RunCommandAsync(
        string command,
        IReadOnlyList<string> args,
        string? stdinText = null,
        int timeoutMs = 15000,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 面向真实 Linux 宿主机的文件系统与受控外部网络进程执行环境实现
/// </summary>
public sealed class LinuxHostNetworkEnvironment : IHostNetworkEnvironment
{
    /// <summary>
    /// 定义解析系统网络管理二进制命令的受信任标准目录列表
    /// </summary>
    private static readonly string[] TrustedBinaryDirectories =
    [
        "/usr/sbin",
        "/usr/bin",
        "/sbin",
        "/bin",
    ];

    /// <summary>
    /// 定义执行外部网络工具时注入的确定性 UTF-8 区域设置环境变量
    /// </summary>
    private static readonly FrozenDictionary<string, string> CommandEnvironment =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["LC_ALL"] = "C.UTF-8",
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// 判断当前运行环境是否为 Linux 且有效 UID 为 0
    /// </summary>
    /// <returns>有效 UID 为 root 0 时返回 true, 否则返回 false</returns>
    public bool HasPrivilege()
    {
        return OperatingSystem.IsLinux() && LinuxPeerCredentials.GetCurrentEffectiveUid() == 0;
    }

    /// <summary>
    /// 检测受信任系统二进制目录中是否存在指定命令可执行文件
    /// </summary>
    /// <param name="commandName">命令短名称或绝对路径</param>
    /// <returns>找到可执行文件时返回 true, 否则返回 false</returns>
    public bool CommandExists(string commandName)
    {
        if (string.IsNullOrWhiteSpace(commandName) || !OperatingSystem.IsLinux())
        {
            return false;
        }

        return ResolveCommandPath(commandName) is not null;
    }

    /// <summary>
    /// 判断指定绝对路径的文件是否存在
    /// </summary>
    /// <param name="path">文件绝对路径</param>
    /// <returns>存在时返回 true</returns>
    public bool FileExists(string path)
    {
        return !string.IsNullOrWhiteSpace(path) && File.Exists(path);
    }

    /// <summary>
    /// 判断指定绝对路径的目录是否存在
    /// </summary>
    /// <param name="path">目录绝对路径</param>
    /// <returns>存在时返回 true</returns>
    public bool DirectoryExists(string path)
    {
        return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);
    }

    /// <summary>
    /// 列出指定目录下的全部直接子目录完整路径并按字典序稳定排序
    /// </summary>
    /// <param name="path">父目录绝对路径</param>
    /// <returns>子目录路径数组</returns>
    public string[] GetDirectories(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return [];
        }

        try
        {
            var dirs = Directory.GetDirectories(path);
            Array.Sort(dirs, StringComparer.Ordinal);
            return dirs;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// 列出指定目录下匹配通配模式的全部直接子文件完整路径并按字典序稳定排序
    /// </summary>
    /// <param name="path">父目录绝对路径</param>
    /// <param name="searchPattern">文件名通配模式</param>
    /// <returns>文件路径数组</returns>
    public string[] GetFiles(string path, string searchPattern = "*")
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return [];
        }

        try
        {
            var files = Directory.GetFiles(path, searchPattern);
            Array.Sort(files, StringComparer.Ordinal);
            return files;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// 以无 BOM UTF-8 编码读取指定文件的完整文本
    /// </summary>
    /// <param name="path">文件绝对路径</param>
    /// <returns>文件全文</returns>
    public string ReadAllText(string path)
    {
        return File.ReadAllText(path, Encoding.UTF8);
    }

    /// <summary>
    /// 解析指定文件或目录符号链接的目标路径
    /// </summary>
    /// <param name="path">符号链接路径</param>
    /// <returns>链接目标路径或 null</returns>
    public string? ReadLinkTarget(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var fileTarget = File.ResolveLinkTarget(path, returnFinalTarget: false);
            if (fileTarget is not null)
            {
                return fileTarget.FullName;
            }

            var dirTarget = Directory.ResolveLinkTarget(path, returnFinalTarget: false);
            return dirTarget?.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 读取指定 Linux 文件的当前 POSIX 权限位
    /// </summary>
    /// <param name="path">文件绝对路径</param>
    /// <returns>POSIX 权限位或 null</returns>
    public UnixFileMode? GetFileMode(string path)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            return File.GetUnixFileMode(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 通过同目录受限权限临时文件写入并原子替换目标配置文件, 防止明文权限窗口暴露
    /// </summary>
    /// <param name="path">目标文件绝对路径</param>
    /// <param name="content">UTF-8 文本内容</param>
    /// <param name="fileMode">可选 POSIX 权限位</param>
    public void WriteAllText(string path, string content, UnixFileMode? fileMode = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(content);

        var fullPath = Path.GetFullPath(path);
        var parentDir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var tempPath = $"{fullPath}.mistyberry-tmp-{Guid.NewGuid():N}";
        try
        {
            if (OperatingSystem.IsLinux() && fileMode.HasValue)
            {
                var options = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    UnixCreateMode = fileMode.Value,
                };
                using (var fs = new FileStream(tempPath, options))
                {
                    using (var writer = new StreamWriter(fs, utf8NoBom))
                    {
                        writer.Write(content);
                    }
                }

                File.SetUnixFileMode(tempPath, fileMode.Value);
            }
            else
            {
                File.WriteAllText(tempPath, content, utf8NoBom);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            if (OperatingSystem.IsLinux() && fileMode.HasValue)
            {
                File.SetUnixFileMode(fullPath, fileMode.Value);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    /// <summary>
    /// 删除指定配置文件, 不存在时静默返回
    /// </summary>
    /// <param name="path">待删除文件绝对路径</param>
    public void DeleteFile(string path)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// 在净化环境变量下启动外部网络子进程并安全传递标准输入管道
    /// </summary>
    /// <param name="command">命令短名称或绝对路径</param>
    /// <param name="args">独立命令行参数数组</param>
    /// <param name="stdinText">可选经标准输入传输的敏感文本</param>
    /// <param name="timeoutMs">超时毫秒数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>命令退出码与输出详情</returns>
    public async Task<HostNetworkCommandResult> RunCommandAsync(
        string command,
        IReadOnlyList<string> args,
        string? stdinText = null,
        int timeoutMs = 15000,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentNullException.ThrowIfNull(args);

        var resolvedBinary = ResolveCommandPath(command) ?? command;
        var psi = new ProcessStartInfo
        {
            FileName = resolvedBinary,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = stdinText is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        HostEnvironmentSanitizer.Sanitize(psi, CommandEnvironment);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start())
            {
                return new HostNetworkCommandResult(-1, string.Empty, $"Failed to start {resolvedBinary}");
            }
        }
        catch (Win32Exception ex)
        {
            return new HostNetworkCommandResult(-1, string.Empty, ex.Message);
        }

        var clampedTimeout = Math.Clamp(timeoutMs, 1000, 120000);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(clampedTimeout);

        try
        {
            var outTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var errTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            if (stdinText is not null)
            {
                var utf8Bytes = Encoding.UTF8.GetBytes(stdinText);
                try
                {
                    await process.StandardInput.BaseStream.WriteAsync(utf8Bytes, timeoutCts.Token).ConfigureAwait(false);
                    await process.StandardInput.BaseStream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                finally
                {
                    CryptographicClear(utf8Bytes);
                    process.StandardInput.Close();
                }
            }

            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            return new HostNetworkCommandResult(
                process.ExitCode,
                await outTask.ConfigureAwait(false),
                await errTask.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }

            cancellationToken.ThrowIfCancellationRequested();
            return new HostNetworkCommandResult(-1, string.Empty, $"{resolvedBinary} timed out after {clampedTimeout} ms");
        }
    }

    /// <summary>
    /// 在受信任的系统二进制目录中解析外部工具的绝对路径
    /// </summary>
    /// <param name="commandName">命令短名称或绝对路径</param>
    /// <returns>匹配的可执行文件绝对路径, 未找到时返回 null</returns>
    private static string? ResolveCommandPath(string commandName)
    {
        if (Path.IsPathFullyQualified(commandName))
        {
            return File.Exists(commandName) ? commandName : null;
        }

        if (commandName.Contains('/') || commandName.Contains('\\') || commandName.Contains('\0'))
        {
            return null;
        }

        foreach (var dir in TrustedBinaryDirectories)
        {
            var candidate = Path.Combine(dir, commandName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 清零承载敏感配置的临时字节缓冲区以缩短私钥在托管堆中的驻留时间
    /// </summary>
    /// <param name="buffer">待擦除的字节数组</param>
    private static void CryptographicClear(byte[] buffer)
    {
        System.Security.Cryptography.CryptographicOperations.ZeroMemory(buffer);
    }
}
