using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MistyBerry.Code.Server;

/// <summary>
/// 扫描解决方案元数据并执行宿主机上的 .NET 工程操作
/// </summary>
internal static class SolutionService
{
    /// <summary>
    /// 扫描时排除的元数据及构建产物目录
    /// </summary>
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".idea", ".artifacts", "bin", "obj", "node_modules", "dist", "stage", "publish", "TestResults", ".tools"
    };

    /// <summary>
    /// 传统解决方案的工程声明格式
    /// </summary>
    private static readonly Regex ProjectLine = new(
        """^Project\("\{([^}]+)\}"\)\s*=\s*"([^"]*)"\s*,\s*"([^"]+)"\s*,\s*"([^"]+)"\s*""",
        RegexOptions.NonBacktracking);

    /// <summary>
    /// 匹配带有可选行列号的编译诊断信息
    /// </summary>
    private static readonly Regex Diagnostic = new(
        @"^(.+?)(?:\((\d+),(\d+)(?:,\d+,\d+)?\))?\s*:\s*(error|warning)\s+([\w.-]+)\s*:\s*(.*)$",
        RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// 记录从父目录继承的工程默认值和集中包版本
    /// </summary>
    /// <param name="Framework">默认目标框架</param>
    /// <param name="Output">默认输出类型</param>
    /// <param name="Packages">集中管理的版本</param>
    private sealed record Defaults(string? Framework, string? Output, Dictionary<string, string> Packages);

    /// <summary>
    /// 扫描全部解决方案和工程并探测本地工具链
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>解决方案及工程快照</returns>
    internal static async Task<CodeSolutionInspectResultDto> InspectAsync(string rootPath, CancellationToken ct)
    {
        rootPath = Path.GetFullPath(rootPath);
        var files = Scan(rootPath, ct).Order(StringComparer.Ordinal).ToArray();
        var solutions = new List<CodeSolutionFileDto>();
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files.Where(file => !file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
        {
            ct.ThrowIfCancellationRequested();
            var format = Path.GetExtension(file)[1..].ToLowerInvariant();
            var entries = format == "slnx" ? ReadSlnx(ReadXml(file)) : ReadSln(File.ReadLines(file));
            var paths = new List<string>();
            foreach (var (project, directory) in entries)
            {
                if (!project.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var path = Relative(rootPath, file, project);
                paths.Add(path);
                if (directory.Length > 0)
                {
                    folders.TryAdd(path, directory);
                }
            }

            solutions.Add(new(Path.GetFileName(file), Path.GetRelativePath(rootPath, file), format, paths.ToArray()));
        }

        var cache = new Dictionary<string, Defaults>();
        var projects = new List<CodeSolutionProjectDto>();
        foreach (var file in files.Where(file => file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.GetRelativePath(rootPath, file);
            var defaults = ReadDefaults(Path.GetDirectoryName(file)!, cache);
            var doc = ReadXml(file);
            var sdk = (string?)doc.Attribute("Sdk") ?? (string?)doc.Elements().FirstOrDefault(e => e.Name.LocalName == "Sdk")?.Attribute("Name")
                ?? "Microsoft.NET.Sdk";
            var output = Property(doc, "OutputType") ?? defaults.Output ??
                (sdk.Split('/')[0] is "Microsoft.NET.Sdk.Web" or "Microsoft.NET.Sdk.Worker" ? "Exe" : "Library");
            var references = doc.Descendants().Where(e => e.Name.LocalName == "ProjectReference")
                .Select(e => (string?)e.Attribute("Include")).OfType<string>()
                .Where(value => value.Length > 0).Select(value => Relative(rootPath, file, value)).ToArray();
            var packages = new List<CodeSolutionPackageDto>();
            foreach (var package in doc.Descendants().Where(e => e.Name.LocalName == "PackageReference"))
            {
                var id = (string?)package.Attribute("Include") ?? (string?)package.Attribute("Update");
                if (!string.IsNullOrWhiteSpace(id))
                {
                    packages.Add(new(id, VersionOf(package) ?? defaults.Packages.GetValueOrDefault(id) ?? ""));
                }
            }

            var isTest = bool.TryParse(Property(doc, "IsTestProject"), out var flag) && flag ||
                packages.Any(p => p.Id.ToLowerInvariant() is "microsoft.net.test.sdk" or "xunit" or "nunit" or "mstest"
                    or "mstest.testframework" or "mstest.testadapter" or "xunit.v3");
            projects.Add(new(Path.GetFileNameWithoutExtension(file), path, folders.GetValueOrDefault(path), sdk,
                Framework(doc) ?? defaults.Framework ?? "", output, isTest, references, packages.ToArray()));
        }

        string? version = null;
        if (HostProcessRunner.ResolveDotnetBinary() is { } dotnet)
        {
            var result = await HostProcessRunner.RunAsync(dotnet, ["--version"], rootPath, TimeSpan.FromSeconds(15), ct: ct);
            version = result.ExitCode == 0 ? result.Stdout.Trim() : null;
        }

        return new(rootPath, version, solutions.ToArray(), projects.ToArray());
    }

    /// <summary>
    /// 迭代遍历目录并跳过符号链接
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>解决方案和工程绝对路径序列</returns>
    private static IEnumerable<string> Scan(string rootPath, CancellationToken ct)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(rootPath));
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        while (pending.TryPop(out var directory))
        {
            foreach (var item in directory.EnumerateFileSystemInfos("*", options))
            {
                ct.ThrowIfCancellationRequested();
                if (item is DirectoryInfo child)
                {
                    if (!Ignored.Contains(child.Name))
                    {
                        pending.Push(child);
                    }
                }
                else if (item.Extension.ToLowerInvariant() is ".csproj" or ".sln" or ".slnx")
                {
                    yield return item.FullName;
                }
            }
        }
    }

    /// <summary>
    /// 解析新版解决方案的绝对和相对文件夹名称
    /// </summary>
    /// <param name="root">解决方案根元素</param>
    /// <returns>工程路径与逻辑目录</returns>
    private static IEnumerable<(string, string)> ReadSlnx(XElement root)
    {
        foreach (var project in root.Descendants().Where(e => e.Name.LocalName == "Project"))
        {
            var folder = "";
            foreach (var parent in project.Ancestors().Where(e => e.Name.LocalName == "Folder").Reverse())
            {
                var name = ((string?)parent.Attribute("Name") ?? "").Replace('\\', '/');
                folder = (name.StartsWith('/') ? name : folder + "/" + name).Trim('/');
            }

            yield return ((string?)project.Attribute("Path") ?? "", folder);
        }
    }

    /// <summary>
    /// 解析旧版解决方案文件并沿嵌套关系还原目录层次
    /// </summary>
    /// <param name="lines">解决方案文本行</param>
    /// <returns>工程路径与逻辑目录</returns>
    private static IEnumerable<(string, string)> ReadSln(IEnumerable<string> lines)
    {
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var parents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var projects = new List<(string Id, string Path)>();
        var nested = false;
        foreach (var line in lines.Select(line => line.Trim()))
        {
            if (line.StartsWith("GlobalSection(NestedProjects)", StringComparison.OrdinalIgnoreCase))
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
            else if (ProjectLine.Match(line) is { Success: true } match)
            {
                var id = match.Groups[4].Value;
                if (match.Groups[1].Value.Equals("2150E333-8FDC-42A3-9474-1A3956D46DE8", StringComparison.OrdinalIgnoreCase))
                {
                    folders[id] = match.Groups[2].Value;
                }
                else
                {
                    projects.Add((id, match.Groups[3].Value));
                }
            }
        }

        foreach (var project in projects)
        {
            var names = new Stack<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var id = project.Id;
            while (parents.TryGetValue(id, out var parent) && folders.TryGetValue(parent, out var name) && seen.Add(parent))
            {
                names.Push(name);
                id = parent;
            }

            yield return (project.Path, string.Join('/', names));
        }
    }

    /// <summary>
    /// 将工程或解决方案中的引用转换为工作区相对路径
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="file">文件路径</param>
    /// <param name="value">待验证的值</param>
    /// <returns>规范化的路径</returns>
    private static string Relative(string rootPath, string file, string value) =>
        Path.GetRelativePath(rootPath, Path.GetFullPath(value.Replace('\\', '/'), Path.GetDirectoryName(file)!)).Replace('\\', '/');

    /// <summary>
    /// 禁用文档类型定义并读取本地工程元数据
    /// </summary>
    /// <param name="file">文件路径</param>
    /// <returns>根元素或缺失时的空元素</returns>
    private static XElement ReadXml(string file)
    {
        var info = new FileInfo(file);
        if (info.Exists && info.LinkTarget is null)
        {
            try
            {
                using (var stream = info.OpenRead())
                {
                    using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                    {
                        return XElement.Load(reader);
                    }
                }
            }
            catch (XmlException)
            {
                // 编辑中的单个工程可能暂时不是完整的 XML
            }
        }

        return new XElement("Project");
    }

    /// <summary>
    /// 取得属性组中最后声明的非空属性
    /// </summary>
    /// <param name="doc">工程文档</param>
    /// <param name="name">名称</param>
    /// <returns>属性值</returns>
    private static string? Property(XElement doc, string name) =>
        doc.Elements().Where(e => e.Name.LocalName == "PropertyGroup").Elements()
            .LastOrDefault(e => e.Name.LocalName == name && !string.IsNullOrWhiteSpace(e.Value))?.Value.Trim();

    /// <summary>
    /// 读取工程的单框架或多框架属性
    /// </summary>
    /// <param name="doc">工程文档</param>
    /// <returns>框架声明</returns>
    private static string? Framework(XElement doc) => Property(doc, "TargetFramework") ?? Property(doc, "TargetFrameworks");

    /// <summary>
    /// 兼容包版本的属性和子元素写法
    /// </summary>
    /// <param name="element">当前元素</param>
    /// <returns>显式声明的版本</returns>
    private static string? VersionOf(XElement element) =>
        ((string?)element.Attribute("VersionOverride") ?? (string?)element.Attribute("Version") ??
            element.Elements().FirstOrDefault(e => e.Name.LocalName == "Version")?.Value)?.Trim() is { Length: > 0 } version
            ? version : null;

    /// <summary>
    /// 逐层合并目录默认属性并复用已解析的父级结果
    /// </summary>
    /// <param name="directory">目录路径</param>
    /// <param name="cache">目录属性缓存</param>
    /// <returns>当前目录继承的工程配置</returns>
    private static Defaults ReadDefaults(string directory, Dictionary<string, Defaults> cache)
    {
        if (cache.TryGetValue(directory, out var result))
        {
            return result;
        }

        var inherited = Path.GetDirectoryName(directory) is { } parent
            ? ReadDefaults(parent, cache)
            : new Defaults(null, null, new(StringComparer.OrdinalIgnoreCase));
        var props = ReadXml(Path.Combine(directory, "Directory.Build.props"));
        var versions = inherited.Packages;
        foreach (var package in ReadXml(Path.Combine(directory, "Directory.Packages.props")).Descendants()
                     .Where(e => e.Name.LocalName == "PackageVersion"))
        {
            var id = (string?)package.Attribute("Include") ?? (string?)package.Attribute("Update");
            if (id is not null && VersionOf(package) is { } version)
            {
                if (ReferenceEquals(versions, inherited.Packages))
                {
                    versions = new(versions, StringComparer.OrdinalIgnoreCase);
                }

                versions[id] = version;
            }
        }

        return cache[directory] = new(Framework(props) ?? inherited.Framework, Property(props, "OutputType") ?? inherited.Output, versions);
    }

    /// <summary>
    /// 解析调试或运行所需的第一个目标框架
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="csprojPath">工程文件路径</param>
    /// <returns>目标框架名称</returns>
    internal static string ResolveTargetFramework(string rootPath, string csprojPath)
    {
        var relative = Path.IsPathRooted(csprojPath) ? Path.GetRelativePath(rootPath, csprojPath) : csprojPath;
        var path = ProjectFile(rootPath, relative);
        var frameworks = Framework(ReadXml(path)) ?? ReadDefaults(Path.GetDirectoryName(path)!, new()).Framework;
        return frameworks?.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
    }

    /// <summary>
    /// 构建指定目标并去重汇总编译诊断
    /// </summary>
    /// <param name="request">操作请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>构建结果和诊断明细</returns>
    internal static async Task<CodeSolutionBuildResultDto> BuildAsync(CodeSolutionBuildRequest request, CancellationToken ct)
    {
        var args = TargetArgs("build", request.RootPath, request.TargetRelativePath);
        if (!string.IsNullOrWhiteSpace(request.Configuration))
        {
            if (!Regex.IsMatch(request.Configuration, @"\A[\w][\w .-]*\z", RegexOptions.NonBacktracking))
            {
                throw new ArgumentException("编译配置无效");
            }

            args.AddRange(["-c", request.Configuration]);
        }

        if (request.NoRestore)
        {
            args.Add("--no-restore");
        }

        var timer = Stopwatch.StartNew();
        var result = await RunAsync(request.RootPath, args, ct);
        timer.Stop();
        var output = Output(result);
        var diagnostics = new HashSet<CodeSolutionDiagnosticDto>();
        foreach (var line in output.Split('\n'))
        {
            var match = Diagnostic.Match(line.Trim());
            if (match.Success)
            {
                var groups = match.Groups;
                int.TryParse(groups[2].Value, out var row);
                int.TryParse(groups[3].Value, out var column);
                var path = groups[1].Value.Trim();
                diagnostics.Add(new(groups[4].Value.ToLowerInvariant(), groups[5].Value, groups[6].Value,
                    Path.IsPathFullyQualified(path) ? Path.GetRelativePath(request.RootPath, path) : path, row, column));
            }
        }

        var errors = diagnostics.Count(item => item.Severity == "error");
        return new(request.TargetRelativePath ?? ".", result.ExitCode == 0, result.ExitCode, timer.ElapsedMilliseconds,
            errors, diagnostics.Count - errors, diagnostics.ToArray(), Truncate(output));
    }

    /// <summary>
    /// 使用隔离的结果目录运行测试并在退出时回收目录
    /// </summary>
    /// <param name="request">操作请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>测试运行摘要及用例明细</returns>
    internal static async Task<CodeSolutionTestResultDto> TestAsync(CodeSolutionTestRequest request, CancellationToken ct)
    {
        var args = TargetArgs("test", request.RootPath, request.TargetRelativePath);
        var directory = Directory.CreateTempSubdirectory("mistyberry-code-trx-");
        try
        {
            args.AddRange(["--results-directory", directory.FullName, "--logger", "trx;LogFileName=results.trx"]);
            if (!string.IsNullOrWhiteSpace(request.Filter))
            {
                args.AddRange(["--filter", request.Filter]);
            }

            if (request.NoBuild)
            {
                args.Add("--no-build");
            }

            var timer = Stopwatch.StartNew();
            var result = await RunAsync(request.RootPath, args, ct);
            timer.Stop();
            var cases = new List<CodeSolutionTestCaseDto>();
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in Directory.EnumerateFiles(directory.FullName, "*.trx", options))
            {
                ct.ThrowIfCancellationRequested();
                cases.AddRange(ReadCases(ReadXml(file)));
            }

            var passed = cases.Count(item => item.Outcome == "passed");
            var failed = cases.Count(item => item.Outcome == "failed");
            return new(request.TargetRelativePath ?? ".", result.ExitCode == 0 && failed == 0, result.ExitCode, timer.ElapsedMilliseconds,
                cases.Count, passed, failed, cases.Count - passed - failed, cases.ToArray(), Truncate(Output(result)));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>
    /// 按元素本地名称解析不同命名空间下的测试用例
    /// </summary>
    /// <param name="root">测试结果根元素</param>
    /// <returns>用例名称状态耗时和失败详情</returns>
    private static IEnumerable<CodeSolutionTestCaseDto> ReadCases(XElement root)
    {
        foreach (var item in root.Descendants().Where(e => e.Name.LocalName == "UnitTestResult"))
        {
            var outcome = ((string?)item.Attribute("outcome"))?.ToLowerInvariant() switch
            {
                "passed" => "passed",
                "failed" or "error" or "timeout" or "aborted" => "failed",
                _ => "skipped"
            };
            TimeSpan.TryParse((string?)item.Attribute("duration"), CultureInfo.InvariantCulture, out var duration);
            var error = item.Descendants().FirstOrDefault(e => e.Name.LocalName == "ErrorInfo");
            yield return new((string?)item.Attribute("testName") ?? "", outcome, (long)duration.TotalMilliseconds,
                error?.Elements().FirstOrDefault(e => e.Name.LocalName == "Message")?.Value,
                error?.Elements().FirstOrDefault(e => e.Name.LocalName == "StackTrace")?.Value);
        }
    }

    /// <summary>
    /// 校验包名及版本并增删工程包依赖
    /// </summary>
    /// <param name="request">操作请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>包操作摘要</returns>
    internal static Task<CodeSolutionMutationResultDto> ManagePackageAsync(CodeSolutionPackageRequest request, CancellationToken ct)
    {
        if (!Regex.IsMatch(request.PackageId, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\z", RegexOptions.NonBacktracking) ||
            request.Version is { Length: > 0 } version &&
            !Regex.IsMatch(version, @"\A[0-9][A-Za-z0-9.+-]*\z", RegexOptions.NonBacktracking))
        {
            throw new ArgumentException("包标识或版本无效");
        }

        var project = ProjectFile(request.RootPath, request.ProjectRelativePath);
        var args = new List<string> { request.Action, project, "package", request.PackageId };
        if (request.Action == "add" && !string.IsNullOrEmpty(request.Version))
        {
            args.AddRange(["--version", request.Version]);
        }

        return MutateAsync(request.RootPath, args, ct);
    }

    /// <summary>
    /// 校验工程路径并增删工程引用
    /// </summary>
    /// <param name="request">操作请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>引用操作摘要</returns>
    internal static Task<CodeSolutionMutationResultDto> ManageReferenceAsync(CodeSolutionReferenceRequest request, CancellationToken ct)
    {
        var project = ProjectFile(request.RootPath, request.ProjectRelativePath);
        var target = ProjectFile(request.RootPath, request.TargetProjectRelativePath);
        if (project == target)
        {
            throw new ArgumentException("工程不能引用自身");
        }

        return MutateAsync(request.RootPath, [request.Action, project, "reference", target], ct);
    }

    /// <summary>
    /// 限定可变更的工程文件
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="relativePath">相对路径</param>
    /// <returns>工程绝对路径</returns>
    private static string ProjectFile(string rootPath, string relativePath)
    {
        var path = WorkspaceFileService.ResolveChild(rootPath, relativePath);
        if (!path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
        {
            throw new ArgumentException("工程文件无效");
        }

        return path;
    }

    /// <summary>
    /// 限制依赖变更动作并检查退出状态
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="args">命令参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>变更结果</returns>
    private static async Task<CodeSolutionMutationResultDto> MutateAsync(string rootPath, List<string> args, CancellationToken ct)
    {
        if (args[0] is not ("add" or "remove"))
        {
            throw new ArgumentException("不支持的依赖操作");
        }

        var result = await RunAsync(rootPath, args, ct);
        var output = Truncate(Output(result)).Trim();
        if (result.ExitCode != 0)
        {
            throw new ArgumentException(output);
        }

        return new(args[0], output.Split('\n').Last().Trim(), output);
    }

    /// <summary>
    /// 生成限定在工作区中的构建或测试参数
    /// </summary>
    /// <param name="command">命令名</param>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="relativePath">相对路径</param>
    /// <returns>命令参数列表</returns>
    private static List<string> TargetArgs(string command, string rootPath, string? relativePath)
    {
        var args = new List<string> { command };
        if (!string.IsNullOrWhiteSpace(relativePath) && relativePath != ".")
        {
            args.Add(WorkspaceFileService.ResolveChild(rootPath, relativePath));
        }

        args.Add("--nologo");
        return args;
    }

    /// <summary>
    /// 在指定工作区执行工具链并固定诊断语言
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="args">命令参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>进程退出状态和输出</returns>
    private static Task<HostCommandResult> RunAsync(string rootPath, List<string> args, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Directory.Exists(rootPath))
        {
            throw new ArgumentException("工作区目录不存在");
        }

        var dotnet = HostProcessRunner.ResolveDotnetBinary() ?? throw new ArgumentException("未找到 dotnet");
        return HostProcessRunner.RunAsync(dotnet, args, rootPath, TimeSpan.FromMinutes(15),
            new Dictionary<string, string> { ["DOTNET_CLI_UI_LANGUAGE"] = "en-US", ["VSLANG"] = "1033" }, ct);
    }

    /// <summary>
    /// 合并进程标准输出和错误流
    /// </summary>
    /// <param name="result">命令结果</param>
    /// <returns>命令输出</returns>
    private static string Output(HostCommandResult result) =>
        result.Stderr.Length == 0 ? result.Stdout : result.Stdout + "\n" + result.Stderr;

    /// <summary>
    /// 限制返回给客户端的工具输出长度
    /// </summary>
    /// <param name="output">命令输出</param>
    /// <returns>截断后的文本</returns>
    private static string Truncate(string output) => output.Length > 65536 ? output[..65536] : output;
}
