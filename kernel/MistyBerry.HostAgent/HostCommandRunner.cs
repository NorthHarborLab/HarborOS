using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using MistyBerry.HostBridge;

namespace MistyBerry.HostAgent;

/// <summary>
/// 限制子进程生命周期和输出容量并解析宿主机查询结果
/// </summary>
internal static class HostCommandRunner
{
    /// <summary>
    /// 合并输出字节上限
    /// </summary>
    private const int Capacity = 64 * 1024;

    /// <summary>
    /// 直接启动程序并并发排空两条管道
    /// </summary>
    /// <param name="file">程序名或路径</param>
    /// <param name="args">独立参数列表</param>
    /// <param name="ct">取消信号</param>
    /// <param name="seconds">超时秒数</param>
    /// <param name="accept">标准输出行筛选器</param>
    /// <returns>退出码和合并输出</returns>
    internal static async Task<HostActionResultPayload> RunAsync(string file, string[] args,
        CancellationToken ct, int seconds = 15, Func<string, bool>? accept = null)
    {
        ct.ThrowIfCancellationRequested();
        var watch = Stopwatch.StartNew();
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };
        info.Environment["LC_ALL"] = "C";
        info.Environment["DEBIAN_FRONTEND"] = "noninteractive";
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var process = new Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            return new(false, file, args[0], 127, "", watch.ElapsedMilliseconds);
        }

        process.StandardInput.Close();
        var capture = new Capture(timeout.Token);
        try
        {
            await Task.WhenAll(
                capture.DrainAsync(process.StandardOutput.BaseStream, accept, false),
                capture.DrainAsync(process.StandardError.BaseStream, null, accept != null),
                process.WaitForExitAsync(timeout.Token));
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
            ct.ThrowIfCancellationRequested();
            return new(false, file, args[0], 124, capture.Output.ToString(), watch.ElapsedMilliseconds);
        }

        return new(process.ExitCode == 0, file, args[0], process.ExitCode, capture.Output.ToString(), watch.ElapsedMilliseconds);
    }

    /// <summary>
    /// 管理单次命令的共享输出预算
    /// </summary>
    /// <param name="token">限时取消信号</param>
    private sealed class Capture(CancellationToken token)
    {
        /// <summary>
        /// 剩余输出字节数
        /// </summary>
        private int budget = Capacity;

        /// <summary>
        /// 已保留的输出文本
        /// </summary>
        internal StringBuilder Output { get; } = new();

        /// <summary>
        /// 按固定缓冲区读取并在预算耗尽后继续丢弃剩余输出
        /// </summary>
        /// <param name="stream">命令输出管道</param>
        /// <param name="filter">可选逐行过滤器</param>
        /// <param name="discard">是否忽略该管道</param>
        /// <returns>排空任务</returns>
        internal async Task DrainAsync(Stream stream, Func<string, bool>? filter, bool discard)
        {
            var buffer = new byte[8192];
            var line = new byte[Capacity];
            var length = 0;
            int count;
            while ((count = await stream.ReadAsync(buffer, token)) > 0)
            {
                if (discard || Volatile.Read(ref budget) <= 0)
                {
                    continue;
                }
                for (var i = 0; i < count; i++)
                {
                    if (length < Capacity)
                    {
                        line[length++] = buffer[i];
                    }
                    if (buffer[i] == '\n')
                    {
                        AppendLine(line, length, filter);
                        length = 0;
                    }
                }
            }
            if (length > 0)
            {
                AppendLine(line, length, filter);
            }
        }

        /// <summary>
        /// 在共享字节预算内保留匹配行
        /// </summary>
        /// <param name="line">字节缓冲区</param>
        /// <param name="length">本行长度</param>
        /// <param name="filter">输出过滤器</param>
        private void AppendLine(byte[] line, int length, Func<string, bool>? filter)
        {
            lock (Output)
            {
                if (budget <= 0)
                {
                    return;
                }
                var value = Encoding.UTF8.GetString(line, 0, Math.Min(length, budget));
                if (filter == null || filter(value))
                {
                    var bytes = Encoding.UTF8.GetByteCount(value);
                    if (bytes > budget)
                    {
                        var buffer = new byte[budget];
                        Encoding.UTF8.GetEncoder().Convert(value, buffer, true, out var used, out _, out _);
                        Output.Append(value, 0, used);
                        budget = 0;
                    }
                    else
                    {
                        Output.Append(value);
                        budget -= bytes;
                    }
                }
            }
        }
    }

    /// <summary>
    /// 校验单元标识并防止参数被当作选项
    /// </summary>
    /// <param name="name">候选名称</param>
    /// <param name="suffix">是否要求单元后缀</param>
    /// <returns>名称是否安全</returns>
    internal static bool ValidUnit(string? name, bool suffix = true) =>
        name is { Length: > 0 and <= 255 } && name[0] != '-' &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '@' or '-') &&
        (!suffix || (name.LastIndexOf('.') > 0 && Path.GetExtension(name) is ".service" or ".timer" or ".socket" or ".target"));

    /// <summary>
    /// 校验软件包变更动作和包名
    /// </summary>
    /// <param name="input">变更载荷</param>
    /// <returns>是否允许执行</returns>
    internal static bool ValidApt(HostAptActionPayload input) =>
        input.Action is "update" or "upgrade" ||
        (input.Action is "install" or "remove" && input.PackageName is { Length: >= 2 and <= 64 } name &&
         (char.IsAsciiLetterLower(name[0]) || char.IsAsciiDigit(name[0])) &&
         name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '+' or '.' or '-'));

    /// <summary>
    /// 校验日志查询条件
    /// </summary>
    /// <param name="query">查询条件</param>
    /// <returns>条件是否合法</returns>
    internal static bool ValidJournal(HostJournalQueryPayload query) =>
        (string.IsNullOrEmpty(query.Unit) || ValidUnit(query.Unit, false)) &&
        query.Priority is null or "" or "emerg" or "alert" or "crit" or "err" or "warning" or "notice" or "info" or "debug";

    /// <summary>
    /// 获取有效输出行并忽略不可用程序的错误信息
    /// </summary>
    /// <param name="result">程序结果</param>
    /// <returns>非空行集合</returns>
    private static string[] Lines(HostActionResultPayload result) =>
        result.Ok ? result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries) : [];

    /// <summary>
    /// 查询服务状态, 自启设置与实时 PID, 内存, CPU 指标
    /// </summary>
    /// <param name="query">筛选条件</param>
    /// <param name="ct">取消信号</param>
    /// <returns>匹配的服务</returns>
    internal static Task<HostServiceEntry[]> ServicesAsync(HostServiceQueryPayload query, CancellationToken ct) =>
        HostSystemdInspector.Shared.ListServicesAsync(query, ct);

    /// <summary>
    /// 读取单元尾部日志
    /// </summary>
    /// <param name="query">单元与行数</param>
    /// <param name="ct">取消信号</param>
    /// <returns>日志行</returns>
    internal static async Task<string[]> LogsAsync(HostServiceLogsPayload query, CancellationToken ct) =>
        Lines(await RunAsync("journalctl", ["-u", query.Unit, "-n",
            Math.Clamp(query.Lines, 10, 500).ToString(CultureInfo.InvariantCulture), "--no-pager", "-o", "short-iso"],
            ct, accept: _ => true));

    /// <summary>
    /// 按包名或摘要筛选已安装包和可升级包
    /// </summary>
    /// <param name="query">软件包筛选条件</param>
    /// <param name="ct">取消信号</param>
    /// <returns>软件包列表</returns>
    internal static async Task<HostAptPackageEntry[]> PackagesAsync(HostAptQueryPayload query, CancellationToken ct)
    {
        var search = query.Search ?? "";
        var limit = Math.Clamp(query.Limit, 1, 500);
        var items = new List<HostAptPackageEntry>();
        if (query.Filter == "upgradable")
        {
            var upgrades = await RunAsync("apt", ["list", "--upgradable"], ct,
                accept: line => line.Contains(search, StringComparison.OrdinalIgnoreCase));
            foreach (var line in Lines(upgrades))
            {
                var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (f.Length == 0)
                {
                    continue;
                }
                var name = f[0].Split('/')[0];
                if (f.Length >= 6 && f[3] == "[upgradable" && name.Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    items.Add(new(name, f[5].TrimEnd(']'), f[1], f[2], "upgradable", "", true));
                }
            }
        }
        else
        {
            var installed = await RunAsync("dpkg-query",
                ["-W", "-f=${Package}\t${Version}\t${Architecture}\t${db:Status-Abbrev}\t${binary:Summary}\n"], ct,
                accept: line =>
                {
                    var fields = line.Split('\t', 5);
                    return fields.Length == 5 && fields[3].StartsWith("ii", StringComparison.Ordinal) &&
                        (fields[0].Contains(search, StringComparison.OrdinalIgnoreCase) ||
                         fields[4].Contains(search, StringComparison.OrdinalIgnoreCase));
                });
            foreach (var line in Lines(installed))
            {
                var f = line.Split('\t', 5);
                if (f.Length == 5)
                {
                    items.Add(new(f[0], f[1], "", f[2], "installed", f[4], false));
                }
            }
        }
        return items.Take(limit).ToArray();
    }

    /// <summary>
    /// 读取传统软件源与启用的多行源配置
    /// </summary>
    /// <returns>有效源配置</returns>
    internal static HostAptSourceEntry[] Sources()
    {
        const string directory = "/etc/apt/sources.list.d";
        var paths = new List<string> { "/etc/apt/sources.list" };
        if (Directory.Exists(directory))
        {
            paths.AddRange(Directory.EnumerateFiles(directory)
                .Where(path => Path.GetExtension(path) is ".list" or ".sources").Order());
        }
        var items = new List<HostAptSourceEntry>();
        foreach (var path in paths)
        {
            if (!File.Exists(path) || new FileInfo(path).LinkTarget != null)
            {
                continue;
            }
            var stanza = new List<string>();
            foreach (var raw in File.ReadLines(path).Append(""))
            {
                var line = raw.Split('#', 2)[0].Trim();
                if (path.EndsWith(".list", StringComparison.Ordinal))
                {
                    if (line.Length > 0)
                    {
                        items.Add(new(path, line));
                    }
                }
                else if (line.Length > 0)
                {
                    stanza.Add(line);
                }
                else if (string.IsNullOrWhiteSpace(raw) && stanza.Count > 0)
                {
                    if (!stanza.Any(s => s.StartsWith("Enabled:", StringComparison.OrdinalIgnoreCase) &&
                        s[8..].Trim().Equals("no", StringComparison.OrdinalIgnoreCase)))
                    {
                        items.Add(new(path, string.Join('\n', stanza)));
                    }
                    stanza.Clear();
                }
            }
        }
        return items.ToArray();
    }

    /// <summary>
    /// 解析短格式日志的毫秒时间戳和进程标识
    /// </summary>
    /// <param name="query">查询条件</param>
    /// <param name="ct">取消信号</param>
    /// <returns>匹配的日志</returns>
    internal static async Task<HostJournalEntry[]> JournalAsync(HostJournalQueryPayload query, CancellationToken ct)
    {
        var args = new List<string> { "--no-pager", "-o", "short-unix", "-n",
            Math.Clamp(query.Lines, 10, 500).ToString(CultureInfo.InvariantCulture) };
        if (!string.IsNullOrEmpty(query.Unit))
        {
            args.AddRange(["-u", query.Unit]);
        }
        if (!string.IsNullOrEmpty(query.Priority))
        {
            args.AddRange(["-p", query.Priority]);
        }
        var result = await RunAsync("journalctl", args.ToArray(), ct,
            accept: line => line.Contains(query.Search ?? "", StringComparison.OrdinalIgnoreCase));
        var items = new List<HostJournalEntry>();
        foreach (var line in Lines(result))
        {
            var fields = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3 || !decimal.TryParse(fields[0], NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var time) || time > long.MaxValue / 1000)
            {
                continue;
            }
            var split = fields[2].IndexOf(':');
            if (split <= 0)
            {
                continue;
            }
            var tag = fields[2][..split];
            var pid = 0;
            var bracket = tag.LastIndexOf('[');
            if (bracket > 0 && tag.EndsWith(']') && int.TryParse(tag.AsSpan(bracket + 1, tag.Length - bracket - 2), out pid))
            {
                tag = tag[..bracket];
            }
            items.Add(new((long)(time * 1000), tag, "", pid, fields[2][(split + 1)..].TrimStart()));
        }
        return items.ToArray();
    }

    /// <summary>
    /// 并发探测固定运维工具的路径与版本首行
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>按工具清单排列的结果</returns>
    internal static Task<HostToolchainEntry[]> InspectAsync(CancellationToken ct)
    {
        (string Name, string Category, string Flag)[] tools =
        [
            ("git", "vcs", "--version"), ("curl", "network", "--version"), ("openssl", "crypto", "version"),
            ("sqlite3", "database", "--version"), ("systemctl", "systemd", "--version"),
            ("journalctl", "systemd", "--version"), ("apt-get", "package", "--version"),
            ("dpkg-query", "package", "--version"), ("ip", "network", "-V"), ("ss", "network", "-V"),
            ("iptables", "security", "--version"), ("tar", "archive", "--version"),
            ("smartctl", "storage", "--version"), ("cryptsetup", "storage", "--version"),
            ("mdadm", "storage", "--version")
        ];
        var paths = ((Environment.GetEnvironmentVariable("PATH") ?? "") + ":/usr/sbin:/sbin:/usr/bin:/bin")
            .Split(':').Where(Path.IsPathFullyQualified).Distinct().ToArray();
        return Task.WhenAll(tools.Select(async tool =>
        {
            var path = paths.Select(dir => Path.Combine(dir, tool.Name)).FirstOrDefault(File.Exists);
            if (path == null)
            {
                return new HostToolchainEntry(tool.Name, tool.Category, false, "", "");
            }
            var version = await RunAsync(path, [tool.Flag], ct, 2);
            var first = version.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault() ?? "";
            return new HostToolchainEntry(tool.Name, tool.Category, version.ExitCode != 127, path, first);
        }));
    }

    /// <summary>
    /// 扫描所有可访问的描述符并保留共享套接字的所有进程
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>套接字与进程对应表</returns>
    internal static HostSocketInodeEntry[] SocketInodes(CancellationToken ct)
    {
        var entries = new List<HostSocketInodeEntry>();
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            ct.ThrowIfCancellationRequested();
            if (!int.TryParse(Path.GetFileName(dir), out var pid))
            {
                continue;
            }
            try
            {
                var inodes = new HashSet<ulong>();
                foreach (var fd in Directory.EnumerateFiles(Path.Combine(dir, "fd")))
                {
                    try
                    {
                        var link = new FileInfo(fd).LinkTarget;
                        if (link != null && link.StartsWith("socket:[", StringComparison.Ordinal)
                            && link.EndsWith(']') && ulong.TryParse(link.AsSpan(8, link.Length - 9), out var inode))
                        {
                            inodes.Add(inode);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }
                if (inodes.Count == 0)
                {
                    continue;
                }
                var name = File.ReadAllText(Path.Combine(dir, "comm")).TrimEnd();
                string? cwd = null;
                try
                {
                    cwd = new DirectoryInfo(Path.Combine(dir, "cwd")).LinkTarget;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
                entries.AddRange(inodes.Select(i => new HostSocketInodeEntry(i, pid, name, cwd)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return entries.ToArray();
    }

    /// <summary>
    /// 以独立参数启动程序, 按需切换身份并有界收集两条输出流
    /// </summary>
    /// <param name="request">程序与参数</param>
    /// <param name="ct">取消信号</param>
    /// <param name="input">仅通过输入管道传递的可选文本</param>
    /// <returns>程序执行结果</returns>
    internal static async Task<HostSdkExecResult> ExecuteProgramAsync(HostSdkExecPayload request,
        CancellationToken ct, string? input = null)
    {
        if (string.IsNullOrEmpty(request.Executable) || !Path.IsPathFullyQualified(request.Executable)
            || request.Executable.Contains('\0') || request.Arguments == null
            || request.Arguments.Any(a => a == null || a.Contains('\0'))
            || string.IsNullOrEmpty(request.WorkingDirectory) || !Path.IsPathFullyQualified(request.WorkingDirectory)
            || request.WorkingDirectory.Contains('\0') || request.TimeoutSeconds is < 1 or > 3600
            || request.Uid is < 0 || request.Gid is < 0 || request.Uid == null && request.Gid != null)
        {
            throw new HostBridgeException(400, "validation_failed", "程序路径或执行参数无效");
        }
        ct.ThrowIfCancellationRequested();
        var current = LinuxPeerCredentials.GetCurrentEffectiveUid();
        var effectiveExe = request.Executable;
        var effectiveArgs = new List<string>(request.Arguments);
        string? targetHome = null;
        string? targetUser = null;
        int? targetUid = null;
        int? targetGid = null;

        if (request.Uid is int uid)
        {
            var user = new LinuxPasswdReader(shadowPath: null).FindByUid(uid);
            var gid = request.Gid ?? user?.Gid ?? throw new HostBridgeException(400, "gid_required", "缺少目标主组");
            if (current != 0 && (uid != current || gid != user?.Gid))
            {
                throw new HostBridgeException(403, "host_agent_required", "无法切换执行身份");
            }

            targetUid = uid;
            targetGid = gid;
            targetHome = user?.HomeDirectory ?? "/";
            targetUser = user?.Username ?? uid.ToString(CultureInfo.InvariantCulture);
        }

        using var prepared = HostProcessStreamRunner.WrapCommandWithIsolation(
            effectiveExe,
            effectiveArgs,
            request.WorkingDirectory,
            HostEnvironmentSanitizer.DefaultUnixPath,
            request.Cleanroom,
            request.CgroupQuota,
            asRoot: current == 0);

        var info = prepared.StartInfo;
        if (current == 0 && targetUid is int dropUid && targetGid is int dropGid)
        {
            if (prepared.TempCleanroomRoot is not null && OperatingSystem.IsLinux())
            {
                var tempHome = Path.Combine(prepared.TempCleanroomRoot, "home");
                var emptyWork = Path.Combine(prepared.TempCleanroomRoot, "work");
                if (LinuxProcessControl.Chown(prepared.TempCleanroomRoot, dropUid, dropGid) != 0 ||
                    (Directory.Exists(tempHome) && LinuxProcessControl.Chown(tempHome, dropUid, dropGid) != 0) ||
                    (Directory.Exists(emptyWork) && LinuxProcessControl.Chown(emptyWork, dropUid, dropGid) != 0))
                {
                    throw new HostBridgeException(500, "cleanroom_chown_failed", "无法将洁净室临时目录属主切换为目标用户");
                }
            }

            var wrappedExe = info.FileName;
            var wrappedArgs = info.ArgumentList.ToArray();
            info.FileName = "/usr/bin/setpriv";
            info.ArgumentList.Clear();
            info.ArgumentList.Add("--no-new-privs");
            info.ArgumentList.Add("--clear-groups");
            info.ArgumentList.Add($"--regid={dropGid}");
            info.ArgumentList.Add($"--reuid={dropUid}");
            info.ArgumentList.Add("--");
            info.ArgumentList.Add(wrappedExe);
            foreach (var arg in wrappedArgs)
            {
                info.ArgumentList.Add(arg);
            }
        }
        HostEnvironmentSanitizer.Sanitize(info);
        info.Environment["PATH"] = HostEnvironmentSanitizer.DefaultUnixPath;
        info.Environment["LC_ALL"] = "C.UTF-8";
        if (targetUid is int resolvedUid && request.Cleanroom is not { Enabled: true })
        {
            info.Environment["HOME"] = targetHome ?? "/";
            info.Environment["USER"] = info.Environment["LOGNAME"] = targetUser ?? resolvedUid.ToString(CultureInfo.InvariantCulture);
            info.Environment["XDG_RUNTIME_DIR"] = $"/run/user/{resolvedUid}";
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(request.TimeoutSeconds));
        using var process = Process.Start(info) ?? throw new IOException("程序无法启动");
        using var stdout = new MemoryStream();
        using var stderr = new MemoryStream();
        var output = DrainProgramAsync(process.StandardOutput.BaseStream, stdout, timeout.Token);
        var error = DrainProgramAsync(process.StandardError.BaseStream, stderr, timeout.Token);
        try
        {
            if (input != null)
            {
                await process.StandardInput.WriteLineAsync(input.AsMemory(), timeout.Token);
            }
            process.StandardInput.Close();
            await Task.WhenAll(output, error, process.WaitForExitAsync(timeout.Token));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(124, Encoding.UTF8.GetString(stdout.ToArray()), Encoding.UTF8.GetString(stderr.ToArray()), true,
                output.IsCompletedSuccessfully && output.Result || error.IsCompletedSuccessfully && error.Result);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
        return new(process.ExitCode, Encoding.UTF8.GetString(stdout.ToArray()), Encoding.UTF8.GetString(stderr.ToArray()),
            false, await output || await error);
    }

    /// <summary>
    /// 每条输出流保留至多一兆字节并持续排空防止阻塞
    /// </summary>
    /// <param name="stream">子进程管道</param>
    /// <param name="saved">保存的输出</param>
    /// <param name="ct">超时和取消信号</param>
    /// <returns>是否有数据被截断</returns>
    private static async Task<bool> DrainProgramAsync(Stream stream, MemoryStream saved, CancellationToken ct)
    {
        var buffer = new byte[16384];
        var truncated = false;
        int count;
        while ((count = await stream.ReadAsync(buffer, ct)) > 0)
        {
            var keep = Math.Min(count, 1024 * 1024 - (int)saved.Length);
            saved.Write(buffer, 0, keep);
            truncated |= keep != count;
        }
        return truncated;
    }
}
