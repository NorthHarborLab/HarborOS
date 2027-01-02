using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace MistyBerry.Code.Server;

/// <summary>
/// 发现工作区运行目标并管理进程及输出流
/// </summary>
internal sealed class RunTargetService
{
    /// <summary>
    /// 将运行快照与活动进程绑定以隔离停止和退出操作
    /// </summary>
    private sealed class ManagedRunSession
    {
        /// <summary>
        /// 可原子替换的会话快照
        /// </summary>
        internal required volatile CodeRunSessionDto Snapshot;

        /// <summary>
        /// 仅在会话活动期间保留的进程
        /// </summary>
        internal Process? Process;
    }

    /// <summary>
    /// 按随机会话标识保存活动进程和近期退出记录
    /// </summary>
    private readonly ConcurrentDictionary<string, ManagedRunSession> sessions = new();

    /// <summary>
    /// 允许配置文件使用注释以及尾随逗号
    /// </summary>
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    /// <summary>
    /// 限制路径位于工作区内并拒绝经符号链接重定向的文件和目录
    /// </summary>
    /// <param name="root">工作区根目录</param>
    /// <param name="path">文件路径</param>
    /// <returns>规范化绝对路径</returns>
    internal static string WorkspacePath(string root, string path)
    {
        var full = Path.GetFullPath(path, root);
        var relative = Path.GetRelativePath(root, full);
        if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || Path.IsPathRooted(relative))
        {
            throw new ArgumentException("PATH_OUTSIDE_WORKSPACE");
        }
        var current = root;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if (new FileInfo(current).LinkTarget != null)
            {
                throw new ArgumentException("WORKSPACE_SYMLINK");
            }
        }
        return full;
    }

    /// <summary>
    /// 读取工程属性并兼容旧式 XML 命名空间
    /// </summary>
    /// <param name="project">工程文件路径</param>
    /// <param name="name">名称</param>
    /// <returns>去除首尾空白的属性值</returns>
    internal static string Property(XElement project, string name) =>
        project.Descendants().FirstOrDefault(item => item.Name.LocalName == name)?.Value.Trim() ?? "";

    /// <summary>
    /// 发现工程和入口文件并跳过生成目录和损坏的单个配置
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>稳定排序的运行目标集合</returns>
    internal Task<CodeRunTargetListDto> DiscoverTargetsAsync(string rootPath, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var root = Path.GetFullPath(rootPath);
            var folders = new Dictionary<string, string>(StringComparer.Ordinal);
            var targets = new List<CodeRunTargetDto>();
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            var pending = new Stack<(string Path, int Depth)>();
            pending.Push((root, 0));
            while (pending.TryPop(out var entry))
            {
                ct.ThrowIfCancellationRequested();
                var cwd = Path.GetRelativePath(root, entry.Path);
                foreach (var file in new DirectoryInfo(entry.Path).EnumerateFileSystemInfos("*", options))
                {
                    ct.ThrowIfCancellationRequested();
                    if (file is DirectoryInfo)
                    {
                        if (file.Name is not ("node_modules" or "dist" or "stage" or ".artifacts" or "bin" or "obj"
                            or ".git" or ".vs" or ".venv" or "target" or "__pycache__" or ".next"))
                        {
                            pending.Push((file.FullName, entry.Depth + 1));
                        }
                        continue;
                    }
                    var path = file.FullName;
                    var relative = Path.GetRelativePath(root, path);
                    try
                    {
                        if (file.Extension is ".slnx" or ".sln")
                        {
                            ReadSolution(path, folders);
                        }
                        else if (file.Extension == ".csproj")
                        {
                            AddProject(targets, path, relative, cwd);
                        }
                        else if (file.Name == "package.json" && entry.Depth <= 3)
                        {
                            AddScripts(targets, path, relative, cwd, root);
                        }
                        else
                        {
                            AddEntry(targets, file.Name, relative, cwd);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                        or System.Xml.XmlException or ArgumentException or InvalidOperationException)
                    {
                        // 独立配置解析失败时继续扫描其他目标
                    }
                }
            }
            var items = targets.Select(target => target.Kind.StartsWith("dotnet-", StringComparison.Ordinal)
                    && folders.TryGetValue(Path.Combine(root, target.RelativePath), out var folder)
                    ? target with { SubGroup = folder } : target)
                .OrderBy(target => target.Id, StringComparer.Ordinal).ToArray();
            return new CodeRunTargetListDto(root, items);
        }, ct);
    }

    /// <summary>
    /// 提取新版解决方案目录和传统解决方案嵌套工程关系
    /// </summary>
    /// <param name="file">目标文件</param>
    /// <param name="folders">按工程绝对路径索引的逻辑目录</param>
    private static void ReadSolution(string file, Dictionary<string, string> folders)
    {
        var directory = Path.GetDirectoryName(file)!;
        if (file.EndsWith(".slnx", StringComparison.Ordinal))
        {
            foreach (var project in XElement.Load(file).Descendants().Where(item => item.Name.LocalName == "Project"))
            {
                var path = (string?)project.Attribute("Path");
                var group = "";
                foreach (var folder in project.Ancestors().Where(item => item.Name.LocalName == "Folder").Reverse())
                {
                    var name = ((string?)folder.Attribute("Name") ?? "").Replace('\\', '/');
                    group = (name.StartsWith('/') ? name : group + "/" + name).Trim('/');
                }
                if (!string.IsNullOrEmpty(path) && group.Length > 0)
                {
                    folders[Path.GetFullPath(path.Replace('\\', '/'), directory)] = group;
                }
            }
            return;
        }

        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var projects = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var parents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var nested = false;
        foreach (var raw in File.ReadLines(file))
        {
            var line = raw.Trim();
            if (line.StartsWith("Project(", StringComparison.Ordinal))
            {
                var parts = line.Split('"');
                if (parts.Length >= 9)
                {
                    names[parts[7]] = parts[3];
                    if (parts[5].EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                    {
                        projects[parts[7]] = Path.GetFullPath(parts[5].Replace('\\', '/'), directory);
                    }
                }
            }
            else if (line.StartsWith("GlobalSection(NestedProjects)", StringComparison.Ordinal))
            {
                nested = true;
            }
            else if (line == "EndGlobalSection")
            {
                nested = false;
            }
            else if (nested && line.Split('=', StringSplitOptions.TrimEntries) is [var child, var parent])
            {
                parents[child] = parent;
            }
        }
        foreach (var (id, path) in projects)
        {
            var current = id;
            var chain = new Stack<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (parents.TryGetValue(current, out var parent) && seen.Add(parent) && names.TryGetValue(parent, out var name))
            {
                chain.Push(name);
                current = parent;
            }
            if (chain.Count > 0)
            {
                folders[path] = string.Join('/', chain);
            }
        }
    }

    /// <summary>
    /// 识别可执行工程或测试工程并加载首个工程启动配置
    /// </summary>
    /// <param name="items">目标集合</param>
    /// <param name="project">工程文件路径</param>
    /// <param name="relative">工程相对路径</param>
    /// <param name="cwd">工作目录</param>
    private static void AddProject(List<CodeRunTargetDto> items, string project, string relative, string cwd)
    {
        var xml = XElement.Load(project);
        var sdk = ((string?)xml.Attribute("Sdk") ?? (string?)xml.Element("Sdk")?.Attribute("Name"))?.Split('/')[0];
        var name = Path.GetFileNameWithoutExtension(project);
        var test = Property(xml, "IsTestProject").Equals("true", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
            || xml.Descendants().Any(element => element.Name.LocalName == "PackageReference"
                && ((string?)element.Attribute("Include"))?.ToLowerInvariant() is "microsoft.net.test.sdk"
                    or "xunit" or "xunit.v3" or "nunit" or "mstest" or "mstest.testframework");
        if (!test && Property(xml, "OutputType").ToLowerInvariant() is not ("exe" or "winexe")
            && sdk is not ("Microsoft.NET.Sdk.Web" or "Microsoft.NET.Sdk.Worker"))
        {
            return;
        }
        var kind = test ? "dotnet-test" : "dotnet-project";
        var preview = test ? $"dotnet test \"{relative}\"" : $"dotnet run --project \"{relative}\"";
        var target = new CodeRunTargetDto($"{kind}:{relative}", name, kind, ".NET", cwd == "." ? null : cwd,
            relative, cwd, test ? null : "netcoredbg", preview, null, null, [], new(), [], !test);
        items.Add(target);
        var settings = WorkspacePath(Path.GetDirectoryName(project)!, "Properties/launchSettings.json");
        if (test || !File.Exists(settings))
        {
            return;
        }
        using (var document = JsonDocument.Parse(File.ReadAllBytes(settings), JsonOptions))
        {
            if (!document.RootElement.TryGetProperty("profiles", out var profiles))
            {
                return;
            }
            foreach (var profile in profiles.EnumerateObject())
            {
                var data = profile.Value;
                if (data.TryGetProperty("commandName", out var command) && command.GetString() != "Project")
                {
                    continue;
                }
                var urls = data.TryGetProperty("applicationUrl", out var url)
                    ? url.GetString()?.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [] : [];
                var args = data.TryGetProperty("commandLineArgs", out var text) ? SplitArgs(text.GetString()) : [];
                var env = new Dictionary<string, string>();
                if (urls.Length > 0)
                {
                    env["ASPNETCORE_URLS"] = string.Join(';', urls);
                }
                if (data.TryGetProperty("environmentVariables", out var variables))
                {
                    foreach (var pair in variables.EnumerateObject())
                    {
                        env[pair.Name] = pair.Value.ToString();
                    }
                }
                items[^1] = target with { Urls = urls, DefaultArgs = args, Env = env };
                break;
            }
        }
    }

    /// <summary>
    /// 沿工作区目录向上查找最近的包管理器锁文件
    /// </summary>
    /// <param name="directory">当前目录</param>
    /// <param name="root">工作区根目录</param>
    /// <returns>包管理器名称</returns>
    internal static string PackageManager(string directory, string root)
    {
        for (var dir = new DirectoryInfo(directory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "pnpm-lock.yaml")))
            {
                return "pnpm";
            }
            if (File.Exists(Path.Combine(dir.FullName, "yarn.lock")))
            {
                return "yarn";
            }
            if (File.Exists(Path.Combine(dir.FullName, "bun.lockb")) || File.Exists(Path.Combine(dir.FullName, "bun.lock")))
            {
                return "bun";
            }
            if (Path.GetRelativePath(root, dir.FullName) == ".")
            {
                break;
            }
        }
        return "npm";
    }

    /// <summary>
    /// 仅将清单中声明的脚本名作为可选运行目标
    /// </summary>
    /// <param name="items">目标集合</param>
    /// <param name="file">目标文件</param>
    /// <param name="relative">清单相对路径</param>
    /// <param name="cwd">工作目录</param>
    /// <param name="root">工作区根目录</param>
    private static void AddScripts(List<CodeRunTargetDto> items, string file, string relative, string cwd, string root)
    {
        using (var document = JsonDocument.Parse(File.ReadAllBytes(file), JsonOptions))
        {
            if (!document.RootElement.TryGetProperty("scripts", out var scripts) || scripts.ValueKind != JsonValueKind.Object)
            {
                return;
            }
            var manager = PackageManager(Path.GetDirectoryName(file)!, root);
            var package = document.RootElement.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                ? name.GetString() : cwd;
            foreach (var script in scripts.EnumerateObject())
            {
                if (script.Value.ValueKind == JsonValueKind.String)
                {
                    items.Add(new($"npm-script:{relative}:{script.Name}", script.Name, "npm-script", "Node.js", package,
                        relative, cwd, "node-inspector", $"{manager} run {script.Name}", manager, script.Name, [], new(), [], true));
                }
            }
        }
    }

    /// <summary>
    /// 匹配常见脚本及原生语言包入口
    /// </summary>
    /// <param name="items">目标集合</param>
    /// <param name="name">名称</param>
    /// <param name="relative">入口相对路径</param>
    /// <param name="cwd">工作目录</param>
    private static void AddEntry(List<CodeRunTargetDto> items, string name, string relative, string cwd)
    {
        var entry = name switch
        {
            "main.py" or "app.py" => ("python-file", "Python", "debugpy", $"python3 {name}"),
            "go.mod" => ("go-package", "Go", "dlv", "go run ."),
            "Cargo.toml" => ("rust-crate", "Rust", "lldb-dap", "cargo run"),
            "main.js" or "index.js" or "app.js" or "server.js" or "main.mjs" or "index.mjs" or "main.cjs"
                or "index.cjs" or "main.ts" or "index.ts" or "app.ts" or "server.ts" or "main.mts" or "main.cts"
                => ("node-file", "Node.js", "node-inspector", $"node {name}"),
            _ => default
        };
        var (kind, group, adapter, command) = entry;
        if (kind != null)
        {
            items.Add(new($"{kind}:{relative}", name, kind, group, cwd, relative, cwd, adapter,
                command, null, null, [], new(), [], true));
        }
    }

    /// <summary>
    /// 解析带引号和转义的参数文本且不执行命令替换
    /// </summary>
    /// <param name="text">输入文本</param>
    /// <returns>独立的参数列表</returns>
    private static string[] SplitArgs(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }
        var args = new List<string>();
        var value = new StringBuilder();
        var quote = '\0';
        var started = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote == '\0' && char.IsWhiteSpace(c))
            {
                if (started)
                {
                    args.Add(value.ToString());
                    value.Clear();
                    started = false;
                }
                continue;
            }
            started = true;
            if (c == '\0')
            {
                throw new ArgumentException("INVALID_ARGUMENT");
            }
            if (c == quote)
            {
                quote = '\0';
            }
            else if (quote == '\0' && c is '\'' or '"')
            {
                quote = c;
            }
            else if (c == '\\' && quote != '\'' && i + 1 < text.Length && text[i + 1] is '"' or '\'' or '\\' or ' ')
            {
                value.Append(text[++i]);
            }
            else
            {
                value.Append(c);
            }
        }
        if (quote != '\0')
        {
            throw new ArgumentException("UNCLOSED_QUOTE");
        }
        if (started)
        {
            args.Add(value.ToString());
        }
        return [.. args];
    }

    /// <summary>
    /// 生成受限包管理器的脚本启动参数
    /// </summary>
    /// <param name="manager">包管理器</param>
    /// <param name="script">脚本名称</param>
    /// <param name="cwd">工作目录</param>
    /// <param name="args">请求参数</param>
    /// <returns>独立进程启动信息</returns>
    internal static ProcessStartInfo ScriptStart(string manager, string script, string cwd, string[] args)
    {
        if (manager is not ("npm" or "pnpm" or "yarn" or "bun") || string.IsNullOrWhiteSpace(script)
            || script.StartsWith('-') || script.Contains('\0'))
        {
            throw new ArgumentException("INVALID_PACKAGE_SCRIPT");
        }
        var binary = HostProcessRunner.ProbeBinary(manager) ?? throw new InvalidOperationException("PACKAGE_MANAGER_UNAVAILABLE");
        var start = new ProcessStartInfo(binary) { WorkingDirectory = cwd };
        if (manager is "pnpm" or "npm")
        {
            start.ArgumentList.Add(manager == "pnpm" ? "--dir" : "--prefix");
            start.ArgumentList.Add(cwd);
        }
        start.ArgumentList.Add("run");
        start.ArgumentList.Add(script);
        if (args.Length != 0)
        {
            // npm 需要分隔符, pnpm 会把分隔符原样传给 Vitest 导致 -t 失效
            if (manager != "pnpm")
            {
                start.ArgumentList.Add("--");
            }
            foreach (var arg in args)
            {
                start.ArgumentList.Add(arg);
            }
        }
        return start;
    }

    /// <summary>
    /// 仅根据已发现目标的固定类型构造启动命令
    /// </summary>
    /// <param name="root">工作区根目录</param>
    /// <param name="target">运行目标</param>
    /// <param name="extraArgs">用户附加参数</param>
    /// <returns>配置完成的进程启动信息</returns>
    private static ProcessStartInfo CreateStart(string root, CodeRunTargetDto target, string? extraArgs)
    {
        var path = WorkspacePath(root, target.RelativePath);
        var cwd = WorkspacePath(root, target.CwdRelativePath);
        string[] args = [.. target.DefaultArgs, .. SplitArgs(extraArgs)];
        if (target.Kind == "npm-script" && args is ["--", ..])
        {
            args = args[1..];
        }
        var start = target.Kind switch
        {
            "npm-script" => ScriptStart(target.PackageManager!, target.ScriptName!, cwd, args),
            "dotnet-project" => new ProcessStartInfo(HostProcessRunner.ResolveDotnetBinary() ?? "dotnet",
                ["run", "--project", path, "--no-launch-profile", "--", .. args]),
            "dotnet-test" => new ProcessStartInfo(HostProcessRunner.ResolveDotnetBinary() ?? "dotnet",
                args.Length == 0 ? ["test", path] : ["test", path, "--", .. args]),
            "node-file" => new ProcessStartInfo(HostProcessRunner.ResolveNodeBinary() ?? "node", [path, .. args]),
            "python-file" => new ProcessStartInfo(HostProcessRunner.ProbeBinary("python3") ?? "python3", [path, .. args]),
            "go-package" => new ProcessStartInfo(HostProcessRunner.ProbeBinary("go") ?? "go", ["run", ".", .. args]),
            "rust-crate" => new ProcessStartInfo(HostProcessRunner.ProbeBinary("cargo") ?? "cargo", ["run", "--", .. args]),
            _ => throw new ArgumentException("UNKNOWN_RUN_TARGET")
        };
        start.WorkingDirectory = cwd;
        start.UseShellExecute = false;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        HostProcessRunner.ApplyToolchainEnvironment(start, target.Env);
        if (target.Kind == "python-file")
        {
            start.Environment["PYTHONUNBUFFERED"] = "1";
        }
        return start;
    }

    /// <summary>
    /// 按启动时间倒序获取会话快照
    /// </summary>
    /// <returns>运行会话清单</returns>
    internal CodeRunSessionListDto ListSessions() =>
        new(sessions.Values.Select(item => item.Snapshot).OrderByDescending(item => item.StartedAtMs).ToArray());

    /// <summary>
    /// 停止仍在运行的指定会话
    /// </summary>
    /// <param name="sessionId">运行会话标识</param>
    /// <returns>是否已请求停止进程</returns>
    internal Task<bool> StopSessionAsync(string sessionId)
    {
        if (sessions.TryGetValue(sessionId, out var session))
        {
            lock (session)
            {
                if (session.Process is { HasExited: false } process)
                {
                    HostProcessRunner.TerminateProcessTree(process);
                    return Task.FromResult(true);
                }
            }
        }
        return Task.FromResult(false);
    }

    /// <summary>
    /// 以源生成元数据序列化并发送单个运行帧
    /// </summary>
    /// <param name="webSocket">已接受的客户端连接</param>
    /// <param name="frame">调用帧</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    private static Task SendAsync(WebSocket webSocket, CodeTerminalServerFrameDto frame, CancellationToken ct)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(frame, CodeJsonContext.Default.CodeTerminalServerFrameDto);
        return webSocket.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Text, true, ct);
    }

    /// <summary>
    /// 对标准输出和错误流的逐行推送进行互斥保护
    /// </summary>
    /// <param name="webSocket">已接受的客户端连接</param>
    /// <param name="input">输入流</param>
    /// <param name="gate">发送互斥量</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    private static async Task PumpAsync(WebSocket webSocket, StreamReader input, SemaphoreSlim gate, CancellationToken ct)
    {
        while (await input.ReadLineAsync(ct) is { } line)
        {
            await gate.WaitAsync(ct);
            try
            {
                await SendAsync(webSocket, new("output", Data: line + "\r\n"), ct);
            }
            finally
            {
                gate.Release();
            }
        }
    }

    /// <summary>
    /// 在进程无输出时仍能检测前端连接关闭
    /// </summary>
    /// <param name="webSocket">已接受的客户端连接</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    private static async Task WatchCloseAsync(WebSocket webSocket, CancellationToken ct)
    {
        var buffer = new byte[512];
        while ((await webSocket.ReceiveAsync(buffer.AsMemory(), ct)).MessageType != WebSocketMessageType.Close)
        {
            ct.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// 重新匹配目标并推送就绪, 输出以及退出帧
    /// </summary>
    /// <param name="webSocket">已接受的客户端连接</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="targetId">目标标识</param>
    /// <param name="extraArgs">用户附加参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    internal async Task RunAndStreamAsync(WebSocket webSocket, string rootPath, string targetId, string? extraArgs, CancellationToken ct)
    {
        var list = await DiscoverTargetsAsync(rootPath, ct);
        var target = list.Items.FirstOrDefault(item => item.Id == targetId) ?? throw new ArgumentException("UNKNOWN_RUN_TARGET");
        var start = CreateStart(list.RootPath, target, extraArgs);
        ct.ThrowIfCancellationRequested();
        using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            using (var gate = new SemaphoreSlim(1, 1))
            {
                using (var process = Process.Start(start) ?? throw new InvalidOperationException("RUN_START_FAILED"))
                {
                    var id = Guid.NewGuid().ToString("N");
                    var session = new ManagedRunSession
                    {
                        Snapshot = new(id, targetId, list.RootPath, target.Name, "running", process.Id, null, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
                        Process = process
                    };
                    sessions[id] = session;
                    var tasks = new List<Task>();
                    try
                    {
                        await SendAsync(webSocket, new("ready", SessionId: id, Pid: process.Id), ct);
                        var close = WatchCloseAsync(webSocket, lifetime.Token);
                        tasks.Add(close);
                        tasks.Add(PumpAsync(webSocket, process.StandardOutput, gate, lifetime.Token));
                        tasks.Add(PumpAsync(webSocket, process.StandardError, gate, lifetime.Token));
                        tasks.Add(process.WaitForExitAsync(lifetime.Token));
                        while (tasks.Count > 1)
                        {
                            var done = await Task.WhenAny(tasks);
                            await done;
                            if (done == close)
                            {
                                return;
                            }
                            tasks.Remove(done);
                        }
                        session.Snapshot = session.Snapshot with { Status = "exited", ExitCode = process.ExitCode };
                        await SendAsync(webSocket, new("exit", ExitCode: process.ExitCode, SessionId: id, Pid: process.Id), ct);
                    }
                    finally
                    {
                        HostProcessRunner.TerminateProcessTree(process);
                        lifetime.Cancel();
                        await Task.WhenAll(tasks).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                        await process.WaitForExitAsync(CancellationToken.None);
                        lock (session)
                        {
                            session.Process = null;
                            session.Snapshot = session.Snapshot with { Status = "exited", ExitCode = process.ExitCode };
                        }
                        foreach (var old in ListSessions().Items.Where(item => item.Status == "exited").Skip(100))
                        {
                            sessions.TryRemove(old.SessionId, out _);
                        }
                    }
                }
            }
        }
    }
}
