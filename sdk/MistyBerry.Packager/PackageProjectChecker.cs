using System.Text.Json;
using System.Text.RegularExpressions;
using MistyBerry.AppSdk;

namespace MistyBerry.Packager;

/// <summary>
/// 描述 mistyberry-packager check 对软件包工程或构建暂存目录的静态合规检查报告
/// </summary>
/// <param name="Passed">是否零错误通过全部检查</param>
/// <param name="Errors">阻断交付的错误诊断列表</param>
/// <param name="Warnings">非阻断但建议修复的提示列表</param>
public sealed record PackageCheckReport(
    bool Passed,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <summary>
/// 提供零反射的 .mbpkg 应用工程与暂存目录静态合规性检查器, 覆盖清单契约, 入口文件, 锁文件与架构红线违规项
/// </summary>
public static partial class PackageProjectChecker
{
    /// <summary>
    /// 纯前端受限沙箱模式严禁申请的宿主机特权能力集合
    /// </summary>
    private static readonly HashSet<string> PrivilegedCapabilities = new(StringComparer.Ordinal)
    {
        "host.exec",
        "host.docker",
        "host.firewall",
        "host.apt",
        "host.disk",
        "host.network",
        "host.systemd",
        "secrets.write",
        "sudo.exec",
        "sudo.elevate",
    };

    /// <summary>
    /// 禁止包含在项目或打包候选目录中的私钥及证书文件后缀
    /// </summary>
    private static readonly string[] ForbiddenKeyExtensions = [".pem", ".key", ".pfx", ".p12"];

    /// <summary>
    /// 对指定应用源码工程或暂存目录执行静态清单, 入口, 依赖锁与架构边界检查
    /// </summary>
    /// <param name="projectDirectory">待检查的应用工程根目录或 stage 目录</param>
    /// <returns>包含通过状态与全部违规详情的检查报告</returns>
    public static PackageCheckReport Check(string projectDirectory) => Check(projectDirectory, null);

    /// <summary>
    /// 校验候选工程与可选系统包基线, 预期身份必须由受信调用方提供
    /// </summary>
    /// <param name="projectDirectory">待检查的工程或暂存目录</param>
    /// <param name="expectedSystemId">发布流程指定的系统包标识, 为空时仅识别工具所在仓库的系统包目录</param>
    /// <returns>包含全部检查错误和警告的报告, 不授予运行时权限</returns>
    public static PackageCheckReport Check(string projectDirectory, string? expectedSystemId)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            errors.Add("Project directory path cannot be empty");
            return new PackageCheckReport(false, errors, warnings);
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectDirectory));
        if (!Directory.Exists(root))
        {
            errors.Add($"Project directory does not exist: {root}");
            return new PackageCheckReport(false, errors, warnings);
        }

        var manifestPath = Path.Combine(root, MbpkgArchiveBuilder.ManifestEntryPath);
        if (!File.Exists(manifestPath))
        {
            errors.Add($"Missing {MbpkgArchiveBuilder.ManifestEntryPath} in {root}");
            return new PackageCheckReport(false, errors, warnings);
        }

        if (new DirectoryInfo(root).LinkTarget is not null || new FileInfo(manifestPath).LinkTarget is not null)
        {
            errors.Add("Project root and manifest cannot be symbolic links");
            return new PackageCheckReport(false, errors, warnings);
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(manifestPath),
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            var manifest = document.RootElement.Deserialize(MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest)
                ?? throw new InvalidOperationException("manifest.json deserialized to null");
            MbpkgArchiveBuilder.ValidateManifest(manifest);
            if (manifest.Capabilities is null || manifest.Capabilities.Any(string.IsNullOrWhiteSpace))
            {
                throw new InvalidOperationException("Invalid capability list");
            }

            var repositoryId = RepositorySystemId(root);
            var systemId = expectedSystemId ?? repositoryId;
            var approved = systemId is not null && (repositoryId is null || repositoryId == systemId) &&
                           MatchesSystemPolicy(document.RootElement, systemId);
            if (systemId is not null && !approved)
            {
                errors.Add($"System package identity or policy mismatch: {systemId}");
            }

            CheckManifestBoundaries(manifest, approved, errors, warnings);
            CheckEntrypoints(root, manifest, errors);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            errors.Add($"Invalid manifest.json: {ex.Message}");
        }

        CheckProjectFilesAndLocks(root, errors);
        return new PackageCheckReport(errors.Count == 0, errors, warnings);
    }

    /// <summary>
    /// 检查清单中的纯前端权限隔离边界与本地化字典完整性
    /// </summary>
    /// <param name="manifest">已通过基础语法校验的清单</param>
    /// <param name="approvedSystemPackage">是否已按预期系统标识核对全部权限基线</param>
    /// <param name="errors">错误收集列表</param>
    /// <param name="warnings">警告收集列表</param>
    private static void CheckManifestBoundaries(
        MistyBerryPackageManifest manifest,
        bool approvedSystemPackage,
        List<string> errors,
        List<string> warnings)
    {
        if (manifest.Backend is null)
        {
            foreach (var cap in manifest.Capabilities)
            {
                if (PrivilegedCapabilities.Contains(cap) ||
                    (cap.StartsWith("host.", StringComparison.Ordinal) &&
                     !(approvedSystemPackage && cap.Contains('/'))) ||
                    cap.StartsWith("sudo.", StringComparison.Ordinal))
                {
                    errors.Add($"Frontend-only package cannot request privileged capability '{cap}'");
                }
            }

            if (manifest.AptDependencies is { Count: > 0 })
            {
                errors.Add("Frontend-only package cannot declare aptDependencies");
            }
        }

        if (manifest.Locales is null ||
            !manifest.Locales.ContainsKey("zh-CN") ||
            !manifest.Locales.ContainsKey("en-US"))
        {
            warnings.Add("manifest.json should provide both zh-CN and en-US locales entries");
        }
    }

    /// <summary>
    /// 校验前端 HTML 入口与后端工程或已编译 Native AOT 可执行入口是否存在且非空
    /// </summary>
    /// <param name="root">项目或暂存根目录</param>
    /// <param name="manifest">软件清单对象</param>
    /// <param name="errors">错误收集列表</param>
    private static void CheckEntrypoints(string root, MistyBerryPackageManifest manifest, List<string> errors)
    {
        var isHeadless = manifest.Headless || manifest.Backend?.Headless == true;
        if (!isHeadless || !string.IsNullOrWhiteSpace(manifest.WebEntry))
        {
            var webEntry = manifest.WebEntry ?? string.Empty;
            var directWebFile = Path.Combine(root, "web", webEntry);
            var distWebFile = Path.Combine(root, "web", "dist", webEntry);
            if (!IsRegularNonEmptyFile(directWebFile) && !IsRegularNonEmptyFile(distWebFile))
            {
                errors.Add($"Missing declared webEntry file 'web/{webEntry}'");
            }
        }

        if (manifest.Backend is { } backend)
        {
            var stagedBinary = Path.Combine(root, "server", "linux-x64", backend.Entrypoint);
            var serverDir = Path.Combine(root, "server");
            var hasCsproj = Directory.Exists(serverDir) &&
                            Directory.EnumerateFiles(serverDir, "*.csproj", SearchOption.TopDirectoryOnly).Any();
            if (File.Exists(stagedBinary))
            {
                var info = new FileInfo(stagedBinary);
                if (info.LinkTarget is not null)
                {
                    errors.Add($"Backend entrypoint cannot be a symbolic link: server/linux-x64/{backend.Entrypoint}");
                }
                else if (info.Length == 0)
                {
                    errors.Add($"Backend entrypoint binary is empty: server/linux-x64/{backend.Entrypoint}");
                }
            }
            else if (!hasCsproj)
            {
                errors.Add($"Missing backend project (server/*.csproj) or compiled binary (server/linux-x64/{backend.Entrypoint})");
            }
        }
    }

    /// <summary>
    /// 递归扫描工程目录校验 NuGet 与 pnpm 锁文件完整性, 符号链接, 私钥泄露与架构违规引用
    /// </summary>
    /// <param name="root">项目根目录</param>
    /// <param name="errors">错误收集列表</param>
    private static void CheckProjectFilesAndLocks(string root, List<string> errors)
    {
        var csprojDirs = new List<string>();
        var webPackageJsonPath = Path.Combine(root, "web", "package.json");
        if (File.Exists(webPackageJsonPath))
        {
            var pnpmLock = Path.Combine(root, "web", "pnpm-lock.yaml");
            var npmLock = Path.Combine(root, "web", "package-lock.json");
            if (!File.Exists(pnpmLock) && !File.Exists(npmLock))
            {
                errors.Add("Missing frontend lockfile: web/pnpm-lock.yaml");
            }
        }

        ScanDirectoryRecursive(root, root, csprojDirs, errors);

        foreach (var projDir in csprojDirs)
        {
            var lockPath = Path.Combine(projDir, "packages.lock.json");
            if (!File.Exists(lockPath))
            {
                var relLock = Path.GetRelativePath(root, lockPath).Replace('\\', '/');
                errors.Add($"Missing NuGet lockfile: {relLock}");
            }
        }
    }

    /// <summary>
    /// 递归遍历目录树检查符号链接, 签名私钥与源码红线违规模式, 自动跳过构建缓存和依赖目录
    /// </summary>
    /// <param name="root">扫描根目录</param>
    /// <param name="currentDir">当前遍历子目录</param>
    /// <param name="csprojDirs">发现的 C# 工程目录收集列表</param>
    /// <param name="errors">错误收集列表</param>
    private static void ScanDirectoryRecursive(
        string root,
        string currentDir,
        List<string> csprojDirs,
        List<string> errors)
    {
        foreach (var subDir in Directory.EnumerateDirectories(currentDir))
        {
            var dirInfo = new DirectoryInfo(subDir);
            var dirName = dirInfo.Name;
            var relDir = Path.GetRelativePath(root, subDir).Replace('\\', '/');
            if (dirName is "node_modules" or "bin" or "obj" or ".git" or "stage" ||
                dirName.StartsWith(".stage-", StringComparison.Ordinal))
            {
                continue;
            }

            if (dirInfo.LinkTarget is not null)
            {
                errors.Add($"Forbidden symbolic link directory: {relDir}");
                continue;
            }

            ScanDirectoryRecursive(root, subDir, csprojDirs, errors);
        }

        foreach (var file in Directory.EnumerateFiles(currentDir))
        {
            var fileInfo = new FileInfo(file);
            var relFile = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (fileInfo.LinkTarget is not null)
            {
                errors.Add($"Forbidden symbolic link file: {relFile}");
                continue;
            }

            var ext = fileInfo.Extension.ToLowerInvariant();
            if (ForbiddenKeyExtensions.Contains(ext, StringComparer.Ordinal))
            {
                errors.Add($"Forbidden private key or certificate material in package tree: {relFile}");
                continue;
            }

            if (ext == ".csproj")
            {
                csprojDirs.Add(currentDir);
                InspectBackendSourceFile(file, relFile, errors);
            }
            else if (ext == ".cs")
            {
                InspectBackendSourceFile(file, relFile, errors);
            }
            else if (relFile == "web/package.json")
            {
                InspectWebPackageJson(file, relFile, errors);
            }
            else if (relFile.StartsWith("web/src/", StringComparison.Ordinal) &&
                     ext is ".ts" or ".vue" or ".js" or ".mjs")
            {
                InspectFrontendSourceFile(file, relFile, errors);
            }
        }
    }

    /// <summary>
    /// 扫描后端 C# 源码与工程文件中的非 AOT 框架, 动态反射激活及跨层源码引用违规项
    /// </summary>
    /// <param name="filePath">文件绝对路径</param>
    /// <param name="relPath">相对提示路径</param>
    /// <param name="errors">错误收集列表</param>
    private static void InspectBackendSourceFile(string filePath, string relPath, List<string> errors)
    {
        var text = File.ReadAllText(filePath);
        if (EfCorePattern().IsMatch(text))
        {
            errors.Add($"Forbidden EntityFrameworkCore reference in {relPath}");
        }

        if (MvcControllerPattern().IsMatch(text))
        {
            errors.Add($"Forbidden MVC ControllerBase/AddControllers reference in {relPath}");
        }

        if (QuartzPattern().IsMatch(text))
        {
            errors.Add($"Forbidden Quartz.NET reference in {relPath}");
        }

        if (ReflectionCallPattern().IsMatch(text))
        {
            errors.Add($"Forbidden dynamic reflection call (Activator.CreateInstance/Assembly.Load) in {relPath}");
        }

        if (InternalProjectRefPattern().IsMatch(text))
        {
            errors.Add($"Forbidden cross-layer ProjectReference to kernel/sdk/shell source in {relPath}");
        }
    }

    /// <summary>
    /// 检查前端 package.json 是否违规泄漏工作区协议或内部 @desktop/* 私有包依赖
    /// </summary>
    /// <param name="filePath">package.json 绝对路径</param>
    /// <param name="relPath">相对提示路径</param>
    /// <param name="errors">错误收集列表</param>
    private static void InspectWebPackageJson(string filePath, string relPath, List<string> errors)
    {
        var text = File.ReadAllText(filePath);
        if (text.Contains("workspace:", StringComparison.Ordinal))
        {
            errors.Add($"Forbidden pnpm workspace:* dependency protocol in {relPath}");
        }

        if (text.Contains("\"@desktop/", StringComparison.Ordinal))
        {
            errors.Add($"Forbidden internal @desktop/* dependency in {relPath}; consume @mistyberry/desktop-sdk tarball instead");
        }
    }

    /// <summary>
    /// 检查前端业务源码是否违规引用 @desktop/* 内部包或裸调非安全上下文禁止的浏览器 API
    /// </summary>
    /// <param name="filePath">前端源码绝对路径</param>
    /// <param name="relPath">相对提示路径</param>
    /// <param name="errors">错误收集列表</param>
    private static void InspectFrontendSourceFile(string filePath, string relPath, List<string> errors)
    {
        var text = File.ReadAllText(filePath);
        if (text.Contains("@desktop/", StringComparison.Ordinal))
        {
            errors.Add($"Forbidden internal @desktop/* import in {relPath}");
        }

        if (BareInsecureWebApiPattern().IsMatch(text))
        {
            errors.Add($"Forbidden bare crypto.randomUUID or navigator.clipboard.writeText call in {relPath}; use @mistyberry/desktop-sdk helpers");
        }
    }

    /// <summary>
    /// 判断指定路径是否为真实存在的非符号链接且非空普通文件
    /// </summary>
    /// <param name="path">待检查文件路径</param>
    /// <returns>文件合法且非空时返回 true</returns>
    private static bool IsRegularNonEmptyFile(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        var info = new FileInfo(path);
        return info.LinkTarget is null && info.Length > 0;
    }

    /// <summary>
    /// 生成匹配 EntityFrameworkCore 命名空间与包引用的编译期正则
    /// </summary>
    /// <returns>编译期正则表达式</returns>
    [GeneratedRegex(@"\bMicrosoft\.EntityFrameworkCore\b", RegexOptions.CultureInvariant)]
    private static partial Regex EfCorePattern();

    /// <summary>
    /// 生成匹配 MVC ControllerBase 或 AddControllers 的编译期正则
    /// </summary>
    /// <returns>编译期正则表达式</returns>
    [GeneratedRegex(@"\b(ControllerBase|Microsoft\.AspNetCore\.Mvc|AddControllers(?:WithViews)?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex MvcControllerPattern();

    /// <summary>
    /// 生成匹配 Quartz.NET 调度器引用的编译期正则
    /// </summary>
    /// <returns>编译期正则表达式</returns>
    [GeneratedRegex(@"\busing\s+Quartz\b|Include\s*=\s*""Quartz(?:\.[^""]+)?""", RegexOptions.CultureInvariant)]
    private static partial Regex QuartzPattern();

    /// <summary>
    /// 生成匹配禁止的动态反射激活与程序集加载调用的编译期正则
    /// </summary>
    /// <returns>编译期正则表达式</returns>
    [GeneratedRegex(@"\b(Activator\.CreateInstance|Assembly\.Load(?:From|File|Bytes)?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ReflectionCallPattern();

    /// <summary>
    /// 生成匹配跨层偷引 kernel, sdk 或 shell 源码 ProjectReference 的编译期正则
    /// </summary>
    /// <returns>编译期正则表达式</returns>
    [GeneratedRegex(@"<ProjectReference[^>]+(?:kernel|sdk|web[\\/]apps[\\/]shell)[\\/]", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex InternalProjectRefPattern();

    /// <summary>
    /// 生成匹配纯 HTTP 非安全上下文禁止裸调的浏览器 API 编译期正则
    /// </summary>
    /// <returns>编译期正则表达式</returns>
    [GeneratedRegex(@"\b(?:crypto\.randomUUID|navigator\.clipboard\.writeText)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex BareInsecureWebApiPattern();
}
