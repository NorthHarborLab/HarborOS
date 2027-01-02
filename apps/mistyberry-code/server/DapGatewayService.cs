using System.Net.WebSockets;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MistyBerry.Code.Server;

/// <summary>
/// 提供调试适配器探测, 调试预构建与协议转发
/// </summary>
internal static partial class DapGatewayService
{
    /// <summary>
    /// 探测当前工作区可用的调试适配器
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <returns>适配器清单</returns>
    internal static CodeDapAdapterListDto ListAdapters(string rootPath)
    {
        return new(new[] { "netcoredbg", "node-inspector", "gdb", "debugpy", "lldb-dap", "dlv" }
            .Select(id => Resolve(rootPath, id).Item).ToArray());
    }

    /// <summary>
    /// 按安装顺序定位调试器并提供固定启动参数
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="adapterId">调试适配器标识</param>
    /// <returns>适配器描述, 参数及环境变量</returns>
    private static (CodeDapAdapterItemDto Item, string[] Args, Dictionary<string, string>? Env) Resolve(
        string rootPath, string adapterId)
    {
        var home = HostProcessRunner.ResolveUserHome();
        Dictionary<string, string>? env = null;
        string? binary;
        string name;
        string[] languages;
        string[] args;
        string hint;
        switch (adapterId)
        {
            case "netcoredbg":
                binary = HostProcessRunner.ProbeTrustedBinary(
                    rootPath,
                    "netcoredbg",
                    Path.Combine(AppContext.BaseDirectory, "netcoredbg"),
                    Path.Combine(home, ".local", "share", "mistyberry-code", "netcoredbg"),
                    Path.Combine(home, ".local", "bin"),
                    "/usr/local/bin");
                if (binary is not null && OperatingSystem.IsLinux())
                {
                    EnsureExecutableBit(binary);
                }
                name = ".NET Core Debugger";
                languages = ["csharp"];
                args = ["--interpreter=vscode"];
                hint = "https://github.com/Samsung/netcoredbg/releases";
                break;
            case "node-inspector":
                binary = HostProcessRunner.SanitizeTrustedBinaryPath(HostProcessRunner.ResolveNodeBinary(), rootPath);
                name = "Node.js Inspector";
                languages = ["javascript", "typescript", "node"];
                args = [];
                hint = "apt install nodejs";
                break;
            case "gdb":
                binary = HostProcessRunner.ProbeTrustedBinary(rootPath, "gdb");
                name = "GDB";
                languages = ["c", "cpp", "rust"];
                args = ["-i=dap"];
                hint = "apt install gdb";
                break;
            case "debugpy":
                binary = HostProcessRunner.ProbeTrustedBinary(rootPath, "python3");
                if (binary != null && !HasDebugpy(binary))
                {
                    var extensions = Path.Combine(home, ".vscode-server", "extensions");
                    var libs = Directory.Exists(extensions)
                        ? Directory.EnumerateDirectories(extensions, "ms-python.debugpy-*")
                            .OrderDescending(StringComparer.Ordinal)
                            .Select(dir => Path.Combine(dir, "bundled", "libs")).FirstOrDefault(Directory.Exists)
                        : null;
                    if (libs == null)
                    {
                        binary = null;
                    }
                    else
                    {
                        var existing = Environment.GetEnvironmentVariable("PYTHONPATH");
                        env = new() { ["PYTHONPATH"] = string.IsNullOrEmpty(existing) ? libs : libs + Path.PathSeparator + existing };
                    }
                }
                name = "Python Debugger";
                languages = ["python"];
                args = ["-m", "debugpy.adapter"];
                hint = "python3 -m pip install debugpy";
                break;
            case "lldb-dap":
                binary = HostProcessRunner.ProbeTrustedBinary(rootPath, "lldb-dap");
                name = "LLDB";
                languages = ["c", "cpp", "rust"];
                args = [];
                hint = "apt install lldb";
                break;
            case "dlv":
                binary = HostProcessRunner.ProbeTrustedBinary(rootPath, "dlv", Path.Combine(home, "go", "bin"));
                name = "Delve";
                languages = ["go"];
                args = ["dap"];
                hint = "go install github.com/go-delve/delve/cmd/dlv@latest";
                break;
            default:
                throw new ArgumentException("UNKNOWN_DEBUG_ADAPTER", nameof(adapterId));
        }
        return (new(adapterId, name, languages, binary != null, binary, hint), args, env);
    }

    /// <summary>
    /// 确保随包解出的调试器可执行文件具备运行权限
    /// </summary>
    /// <param name="binaryPath">调试器可执行文件绝对路径</param>
    private static void EnsureExecutableBit(string binaryPath)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            var mode = File.GetUnixFileMode(binaryPath);
            const UnixFileMode execMask = UnixFileMode.UserExecute | UnixFileMode.GroupExecute;
            if ((mode & execMask) != execMask)
            {
                File.SetUnixFileMode(binaryPath, mode | execMask);
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// 在工作区之外限时检查 Python 调试包
    /// </summary>
    /// <param name="binaryPath">可执行文件路径</param>
    /// <returns>是否可以导入调试包</returns>
    private static bool HasDebugpy(string binaryPath)
    {
        try
        {
            return HostProcessRunner.RunAsync(binaryPath, ["-B", "-c", "import debugpy"],
                HostProcessRunner.ResolveUserHome(), TimeSpan.FromSeconds(3)).GetAwaiter().GetResult().ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 为指定适配器建立调试会话
    /// </summary>
    /// <param name="webSocket">已接受的客户端连接</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="adapterId">调试适配器标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    internal static Task RelayAsync(WebSocket webSocket, string rootPath, string adapterId, CancellationToken ct)
    {
        if (adapterId == "node-inspector")
        {
            return NodeInspectorDapSession.RunAsync(webSocket, rootPath, ct);
        }
        var adapter = Resolve(rootPath, adapterId);
        var path = adapter.Item.BinaryPath ?? throw new InvalidOperationException("DEBUG_ADAPTER_UNAVAILABLE");
        return StdioJsonRpcRelay.RunAsync(webSocket, path, adapter.Args, rootPath, adapter.Env, ct);
    }

    /// <summary>
    /// 匹配带文件位置的编译警告和错误
    /// </summary>
    /// <returns>诊断行匹配器</returns>
    [GeneratedRegex(@"^(.+?)\((\d+),(\d+)(?:,\d+,\d+)?\)\s*:\s*(error|warning)\s+([\w-]+)\s*:\s*(.*?)(?:\s+\[.*\.csproj\])?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 500)]
    private static partial Regex DiagnosticPattern();

    /// <summary>
    /// 收集构建诊断并合并汇总段中的重复记录
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="output">输出流</param>
    /// <returns>诊断集合</returns>
    private static CodeSolutionDiagnosticDto[] ParseDiagnostics(string rootPath, string output)
    {
        var diagnostics = new HashSet<CodeSolutionDiagnosticDto>();
        foreach (var line in output.Split('\n', StringSplitOptions.TrimEntries))
        {
            var match = DiagnosticPattern().Match(line);
            var fields = match.Groups;
            if (match.Success && int.TryParse(fields[2].Value, out var row) && int.TryParse(fields[3].Value, out var column))
            {
                var file = Path.GetFullPath(fields[1].Value, rootPath);
                diagnostics.Add(new(fields[4].Value.ToLowerInvariant(), fields[5].Value, fields[6].Value,
                    Path.GetRelativePath(rootPath, file), row, column));
            }
        }
        return [.. diagnostics];
    }

    /// <summary>
    /// 构建工作区工程并查询当前配置实际生成的程序集
    /// </summary>
    /// <param name="request">请求内容</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>包含程序集路径和编译诊断的构建结果</returns>
    internal static async Task<CodePrepareDotNetDebugResultDto> PrepareDotNetDebugTargetAsync(
        CodePrepareDotNetDebugRequest request, CancellationToken ct)
    {
        var root = Path.GetFullPath(request.RootPath);
        var relative = request.ProjectRelativePath;
        if (Path.IsPathRooted(relative) || !string.Equals(Path.GetExtension(relative), ".csproj", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("INVALID_PROJECT_PATH");
        }
        var project = RunTargetService.WorkspacePath(root, relative);
        if (!File.Exists(project))
        {
            throw new FileNotFoundException("PROJECT_NOT_FOUND", project);
        }
        var cwd = Path.GetDirectoryName(project)!;
        var config = string.IsNullOrWhiteSpace(request.Configuration) ? "Debug" : request.Configuration.Trim();
        if (config is "." or ".." || config.Any(c => !char.IsLetterOrDigit(c) && c is not ('_' or '-' or '.' or ' ')))
        {
            throw new ArgumentException("INVALID_CONFIGURATION");
        }
        var dotnet = HostProcessRunner.ResolveDotnetBinary() ?? throw new InvalidOperationException("DOTNET_UNAVAILABLE");
        var env = new Dictionary<string, string> { ["DOTNET_CLI_UI_LANGUAGE"] = "en-US" };
        var build = await HostProcessRunner.RunAsync(dotnet, ["build", project, "-c", config, "--nologo"],
            root, TimeSpan.FromMinutes(10), env, ct);
        var output = build.Stdout + (build.Stderr.Length > 0 ? "\n" + build.Stderr : "");
        var diagnostics = ParseDiagnostics(root, output);
        if (build.ExitCode != 0)
        {
            return new(false, null, cwd, diagnostics, output);
        }
        var query = await HostProcessRunner.RunAsync(dotnet,
            ["msbuild", project, "-nologo", $"-p:Configuration={config}", "-getProperty:TargetPath"],
            root, TimeSpan.FromSeconds(30), env, ct);
        var path = query.ExitCode == 0 ? query.Stdout.Split('\n', StringSplitOptions.TrimEntries)
            .LastOrDefault(item => item.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) : null;
        if (path != null)
        {
            path = Path.GetFullPath(path, cwd);
        }
        if (!File.Exists(path))
        {
            path = InferAssembly(project, config);
        }
        return new(path != null, path, cwd, diagnostics, output);
    }

    /// <summary>
    /// 按常规构建目录和工程元数据查找候选程序集
    /// </summary>
    /// <param name="project">工程文件路径</param>
    /// <param name="config">构建配置</param>
    /// <returns>存在的程序集路径</returns>
    private static string? InferAssembly(string project, string config)
    {
        var xml = XElement.Load(project);
        var output = RunTargetService.Property(xml, "OutputType");
        if (output.Length != 0 && output.ToLowerInvariant() is not ("exe" or "winexe" or "library"))
        {
            return null;
        }
        var framework = RunTargetService.Property(xml, "TargetFramework");
        var assembly = RunTargetService.Property(xml, "AssemblyName");
        var file = (assembly.Length == 0 ? Path.GetFileNameWithoutExtension(project) : assembly) + ".dll";
        var frameworks = framework.Length == 0 ? RunTargetService.Property(xml, "TargetFrameworks") : framework;
        return frameworks.Split(';', StringSplitOptions.TrimEntries)
            .Select(tfm => Path.Combine(Path.GetDirectoryName(project)!, "bin", config, tfm, file))
            .FirstOrDefault(File.Exists);
    }
}
