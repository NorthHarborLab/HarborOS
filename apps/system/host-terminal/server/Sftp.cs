using System.Globalization;
using System.Text;

namespace MistyBerry.Terminal.Server;

/// <summary>
/// 受控的 OpenSSH 批处理客户端
/// </summary>
/// <param name="ssh">认证服务</param>
/// <param name="owner">账号标识</param>
/// <param name="host">主机快照</param>
internal sealed class Sftp(Ssh ssh, long owner, Profile host)
{
    /// <summary>
    /// 规范化用户输入的远程路径
    /// </summary>
    /// <param name="value">远端路径</param>
    /// <param name="allowRoot">允许列举根目录</param>
    /// <returns>远程绝对路径</returns>
    internal static string Absolute(string value, bool allowRoot = false)
    {
        if (string.IsNullOrEmpty(value) || !value.StartsWith('/') || value.Any(char.IsControl) || value.Length > 4096)
        {
            throw new ArgumentException();
        }
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        if (full == "/" && !allowRoot)
        {
            throw new UnauthorizedAccessException();
        }
        return full;
    }

    /// <summary>
    /// 引用单个批处理参数, 禁止换行或附加命令
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <returns>字面路径</returns>
    internal static string Quote(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Any(char.IsControl) || path.StartsWith('-'))
        {
            throw new ArgumentException();
        }
        return "\"" + path.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    /// <summary>
    /// 在独立控制终端完成认证, 批处理命令经标准输入传递
    /// </summary>
    /// <param name="commands">受控命令列表</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>客户端标准输出</returns>
    internal async Task<string> Run(string commands, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(30));
        var token = deadline.Token;
        using var credentials = await ssh.Prepare(owner, host, null, token);
        using var tty = new LinuxPty(100, 28);
        using var child = tty.Start(true, credentials.Arguments(host, true));
        try
        {
            var output = child.StandardOutput.ReadToEndAsync(token);
            await child.StandardInput.WriteLineAsync(commands.AsMemory(), token);
            child.StandardInput.Close();
            var buffer = new byte[4096];
            while (!child.HasExited)
            {
                token.ThrowIfCancellationRequested();
                var n = tty.Read(buffer);
                if (n > 0)
                {
                    await credentials.Respond(tty, Encoding.UTF8.GetString(buffer, 0, n), token);
                }
                else
                {
                    await Task.Delay(20, token);
                }
            }
            var text = await output;
            if (child.ExitCode != 0)
            {
                throw new Fault(502, "sftp_failed");
            }
            return text;
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(true);
                await child.WaitForExitAsync();
            }
        }
    }

    /// <summary>
    /// 解析长列表文件时间
    /// </summary>
    /// <param name="date">日期列</param>
    /// <returns>修改时间</returns>
    private static DateTimeOffset? Modified(string date)
    {
        if (!DateTimeOffset.TryParseExact(date, ["MMM d HH:mm", "MMM d yyyy"], CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var value))
        {
            return null;
        }
        return value > DateTimeOffset.UtcNow.AddDays(1) ? value.AddYears(-1) : value;
    }

    /// <summary>
    /// 将字符权限转换为数字
    /// </summary>
    /// <param name="mode">权限文本</param>
    /// <returns>八进制权限</returns>
    private static string Mode(string mode)
    {
        var bits = 0;
        for (var i = 1; i <= 9; i++)
        {
            if (mode[i] is 'r' or 'w' or 'x' or 's' or 't')
            {
                bits |= 1 << (9 - i);
            }
        }
        return Local.Octal(bits | (mode[3] is 's' or 'S' ? 2048 : 0) |
            (mode[6] is 's' or 'S' ? 1024 : 0) | (mode[9] is 't' or 'T' ? 512 : 0));
    }

    /// <summary>
    /// 在目标目录执行非递归长列表并保留空格文件名
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>目录数据</returns>
    internal async Task<Entries> List(string? path, CancellationToken ct)
    {
        var requested = string.IsNullOrEmpty(path) ? host.DefaultCwd : path;
        var dir = requested is null or "" or "~" or "/~" ? "." :
            requested.StartsWith("~/", StringComparison.Ordinal) ? "./" + requested[2..] :
            requested.StartsWith("/~/", StringComparison.Ordinal) ? "./" + requested[3..] : Absolute(requested, true);
        var lines = (await Run($"@cd {Quote(dir)}\n@pwd\n@ls -lan", ct)).Split('\n');
        const string prefix = "Remote working directory: ";
        if (!lines[0].StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new Fault(502, "sftp_failed");
        }
        var current = Absolute(lines[0][prefix.Length..], true);
        var items = new List<Entry>();
        foreach (var line in lines.Skip(1))
        {
            var fields = line.Split(' ', 9, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 9 || fields[0].Length < 10 || !long.TryParse(fields[4], out var size))
            {
                continue;
            }
            var mode = fields[0];
            var link = mode[0] == 'l';
            var name = link ? fields[8].Split(" -> ", 2)[0] : fields[8];
            if (name is "." or ".." || name.Contains('/') || name.Any(char.IsControl))
            {
                continue;
            }
            items.Add(new(name, Path.Join(current, name), link ? "symlink" : mode[0] == 'd' ? "directory" : "file",
                size, Mode(mode), mode, int.TryParse(fields[2], out var user) ? user : null,
                int.TryParse(fields[3], out var group) ? group : null,
                Modified($"{fields[5]} {fields[6]} {fields[7]}"), link));
        }
        return new(host.Id, current, Path.GetDirectoryName(current), items.ToArray());
    }

    /// <summary>
    /// 按文件名精确查询, 避免对符号链接递归
    /// </summary>
    /// <param name="path">绝对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>匹配的目录项</returns>
    internal async Task<Entry?> Find(string path, CancellationToken ct) =>
        (await List(Path.GetDirectoryName(Absolute(path)), ct)).Items.FirstOrDefault(e => e.FullPath == path);

    /// <summary>
    /// 逐层生成显式删除操作
    /// </summary>
    /// <param name="item">目标项</param>
    /// <param name="recursive">允许递归</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>删除任务</returns>
    internal async Task Remove(Entry item, bool recursive, CancellationToken ct)
    {
        if (item.Kind == "directory" && recursive)
        {
            var children = await List(item.FullPath, ct);
            if (children.CurrentPath != item.FullPath)
            {
                throw new UnauthorizedAccessException();
            }
            foreach (var child in children.Items)
            {
                await Remove(child, true, ct);
            }
        }
        await Run((item.Kind == "directory" ? "rmdir " : "rm ") + Quote(item.FullPath), ct);
    }
}
