namespace MistyBerry.Ladder.Server;

/// <summary>
/// 以实际可执行文件为聚合键, 桌面条目仅提供候选和展示名
/// </summary>
internal static class LadderApplications
{
    /// <summary>
    /// 发现本机进程与系统应用, 不执行桌面启动命令或返回命令行参数
    /// </summary>
    /// <returns>按运行状态和名称排序的应用</returns>
    public static LadderApp[] Discover()
    {
        var apps = new Dictionary<string, LadderApp>(StringComparer.Ordinal);
        const string desktop = "/usr/share/applications";
        if (Directory.Exists(desktop))
        {
            foreach (var file in Directory.EnumerateFiles(desktop, "*.desktop").Take(2048))
            {
                try
                {
                    var lines = File.ReadLines(file).Take(120).ToArray();
                    if (lines.Contains("NoDisplay=true") || lines.Contains("Hidden=true"))
                    {
                        continue;
                    }

                    var command = lines.FirstOrDefault(x => x.StartsWith("Exec=", StringComparison.Ordinal));
                    if (command is null)
                    {
                        continue;
                    }

                    var exec = command[5..].Split(' ')[0].Trim('"');
                    if (string.IsNullOrEmpty(exec) || exec is "env" or "sh" or "bash")
                    {
                        continue;
                    }

                    var path = Path.IsPathFullyQualified(exec) ? exec : "/usr/bin/" + exec;
                    if (!File.Exists(path))
                    {
                        continue;
                    }

                    path = File.ResolveLinkTarget(path, true)?.FullName ?? path;
                    var name = lines.FirstOrDefault(x => x.StartsWith("Name=", StringComparison.Ordinal))?[5..];
                    var icon = lines.FirstOrDefault(x => x.StartsWith("Icon=", StringComparison.Ordinal))?[5..];
                    apps.TryAdd(path,
                        new LadderApp(name ?? Path.GetFileName(path), path, 0, Path.GetFileName(icon) ?? ""));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    // 已移除或不可读的桌面条目不影响其余进程
                }
            }
        }

        foreach (var directory in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(directory), out _))
            {
                continue;
            }

            string? path;
            try
            {
                path = new FileInfo(directory + "/exe").LinkTarget;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (path?.EndsWith(" (deleted)", StringComparison.Ordinal) == true)
            {
                path = path[..^10];
            }

            if (path is null || !path.StartsWith('/') || path.StartsWith("/memfd:", StringComparison.Ordinal))
            {
                continue;
            }

            var name = Path.GetFileName(path);
            var app = apps.GetValueOrDefault(path) ?? new LadderApp(name, path, 0, name);
            apps[path] = app with { Processes = app.Processes + 1 };
        }

        return apps.Values.OrderByDescending(x => x.Processes > 0).ThenBy(x => x.Name, StringComparer.Ordinal).ToArray();
    }
}
