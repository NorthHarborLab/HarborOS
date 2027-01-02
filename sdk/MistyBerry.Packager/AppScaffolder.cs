using System.Globalization;
using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Packager;

/// <summary>
/// 从内置模板和已导出的版本化 SDK 制品动态发现最新包并生成独立软件包项目
/// </summary>
public static class AppScaffolder
{
    /// <summary>
    /// 表示从 .artifacts/sdk 目录解析出的单个版本化 SDK 制品路径与语义化版本
    /// </summary>
    /// <param name="FullPath">制品归档绝对路径</param>
    /// <param name="FileName">制品文件名</param>
    /// <param name="Version">解析出的原始语义化版本号字符串</param>
    /// <param name="ParsedVersion">可按 SemVer 2.0 排序的版本结构</param>
    private sealed record ResolvedSdkArtifact(
        string FullPath,
        string FileName,
        string Version,
        SemVer ParsedVersion);

    /// <summary>
    /// 表示支持主次修订号与预发布标识符严格比较的 SemVer 2.0 版本结构
    /// </summary>
    /// <param name="Major">主版本号</param>
    /// <param name="Minor">次版本号</param>
    /// <param name="Patch">修订号</param>
    /// <param name="Prerelease">可选预发布标签段数组, 正式版为空数组</param>
    private sealed record SemVer(
        int Major,
        int Minor,
        int Patch,
        string[] Prerelease) : IComparable<SemVer>
    {
        /// <summary>
        /// 按 SemVer 2.0 第 11 节优先级规则比较两个版本号 (正式版高于同主次修订的预发布版)
        /// </summary>
        /// <param name="other">待比较的另一版本实例</param>
        /// <returns>小于零表示较旧, 零表示相同, 大于零表示较新</returns>
        public int CompareTo(SemVer? other)
        {
            if (other is null)
            {
                return 1;
            }

            var majorCmp = Major.CompareTo(other.Major);
            if (majorCmp != 0)
            {
                return majorCmp;
            }

            var minorCmp = Minor.CompareTo(other.Minor);
            if (minorCmp != 0)
            {
                return minorCmp;
            }

            var patchCmp = Patch.CompareTo(other.Patch);
            if (patchCmp != 0)
            {
                return patchCmp;
            }

            if (Prerelease.Length == 0 && other.Prerelease.Length == 0)
            {
                return 0;
            }

            if (Prerelease.Length == 0)
            {
                return 1;
            }

            if (other.Prerelease.Length == 0)
            {
                return -1;
            }

            var minLen = Math.Min(Prerelease.Length, other.Prerelease.Length);
            for (var i = 0; i < minLen; i++)
            {
                var left = Prerelease[i];
                var right = other.Prerelease[i];
                var leftIsNum = int.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out var leftNum);
                var rightIsNum = int.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out var rightNum);
                if (leftIsNum && rightIsNum)
                {
                    var numCmp = leftNum.CompareTo(rightNum);
                    if (numCmp != 0)
                    {
                        return numCmp;
                    }
                }
                else if (leftIsNum != rightIsNum)
                {
                    return leftIsNum ? -1 : 1;
                }
                else
                {
                    var strCmp = string.CompareOrdinal(left, right);
                    if (strCmp != 0)
                    {
                        return strCmp;
                    }
                }
            }

            return Prerelease.Length.CompareTo(other.Prerelease.Length);
        }
    }

    /// <summary>
    /// 创建清单与前后端或纯前端/无头工程, 动态绑定最新 SDK 制品版本并拒绝覆盖非空目录
    /// </summary>
    /// <param name="id">全局唯一应用标识</param>
    /// <param name="directory">输出项目目录</param>
    /// <param name="name">应用显示名称</param>
    /// <param name="daemon">后端是否常驻运行</param>
    /// <param name="headless">是否仅生成无窗口后台服务工程</param>
    /// <param name="frontendOnly">是否生成无后端的纯前端 .mbpkg 工程</param>
    /// <param name="withSqlite">是否为后端自动引入 MistyBerry.Sqlite 与嵌入式迁移示例</param>
    public static void Create(
        string id,
        string directory,
        string name,
        bool daemon = false,
        bool headless = false,
        bool frontendOnly = false,
        bool withSqlite = false)
    {
        if (frontendOnly && (headless || daemon || withSqlite))
        {
            throw new ArgumentException("Option --frontend-only cannot be combined with --headless, --daemon, or --with-sqlite");
        }

        var manifest = CreateManifest(id, name, daemon, headless, frontendOnly);
        MbpkgArchiveBuilder.ValidateManifest(manifest);

        var root = Path.GetFullPath(directory);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            throw new IOException($"Directory is not empty: {root}");
        }

        var sdkRoot = FindSdk();
        var nugetDir = Path.Combine(sdkRoot, "nuget");
        var npmDir = Path.Combine(sdkRoot, "npm");

        ResolvedSdkArtifact? appSdk = null;
        ResolvedSdkArtifact? sqliteSdk = null;
        ResolvedSdkArtifact? desktopSdk = null;

        if (!frontendOnly)
        {
            appSdk = ResolveLatestArtifact(nugetDir, "MistyBerry.AppSdk.", ".nupkg", sdkRoot);
            if (withSqlite)
            {
                sqliteSdk = ResolveLatestArtifact(nugetDir, "MistyBerry.Sqlite.", ".nupkg", sdkRoot);
            }
        }

        if (!headless)
        {
            desktopSdk = ResolveLatestArtifact(npmDir, "mistyberry-desktop-sdk-", ".tgz", sdkRoot);
        }

        Directory.CreateDirectory(root);

        if (!frontendOnly && appSdk is not null)
        {
            var serverVendor = Path.Combine(root, "server", "vendor");
            Directory.CreateDirectory(serverVendor);
            File.Copy(appSdk.FullPath, Path.Combine(serverVendor, appSdk.FileName));
            if (withSqlite && sqliteSdk is not null)
            {
                File.Copy(sqliteSdk.FullPath, Path.Combine(serverVendor, sqliteSdk.FileName));
                Directory.CreateDirectory(Path.Combine(root, "server", "Migrations"));
            }
        }

        if (!headless && desktopSdk is not null)
        {
            Directory.CreateDirectory(Path.Combine(root, "web", "vendor"));
            Directory.CreateDirectory(Path.Combine(root, "web", "src"));
            File.Copy(desktopSdk.FullPath, Path.Combine(root, "web", "vendor", desktopSdk.FileName));
        }

        File.WriteAllBytes(
            Path.Combine(root, MbpkgArchiveBuilder.ManifestEntryPath),
            JsonSerializer.SerializeToUtf8Bytes(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest));

        var sqliteProjectItems = withSqlite && sqliteSdk is not null
            ? $"\n    <PackageReference Include=\"MistyBerry.Sqlite\" Version=\"{sqliteSdk.Version}\" />\n    <EmbeddedResource Include=\"Migrations/*.sql\" />"
            : string.Empty;

        string ApplyPlaceholders(string templateText) =>
            templateText
                .Replace("__APP_ID__", id, StringComparison.Ordinal)
                .Replace("__APP_SDK_VERSION__", appSdk?.Version ?? string.Empty, StringComparison.Ordinal)
                .Replace("__SQLITE_SDK_VERSION__", sqliteSdk?.Version ?? string.Empty, StringComparison.Ordinal)
                .Replace("__SQLITE_PROJECT_ITEMS__", sqliteProjectItems, StringComparison.Ordinal)
                .Replace("__DESKTOP_SDK_ARCHIVE__", desktopSdk?.FileName ?? string.Empty, StringComparison.Ordinal);

        string[] candidateFiles =
        [
            "web/package.json",
            "web/vite.config.ts",
            "web/tsconfig.json",
            "web/index.html",
            "web/src/main.ts",
            "web/src/App.vue",
            "server/Server.csproj",
            "server/Program.cs",
            "build-mbpkg.sh",
            "README.md",
            ".gitignore",
        ];

        foreach (var file in candidateFiles)
        {
            if (headless && file.StartsWith("web/", StringComparison.Ordinal))
            {
                continue;
            }

            if (frontendOnly && file.StartsWith("server/", StringComparison.Ordinal))
            {
                continue;
            }

            var resource = ResolveTemplateResourceName(file, headless, frontendOnly, withSqlite);
            File.WriteAllText(Path.Combine(root, file), ApplyPlaceholders(ReadTemplateResource(resource)));
        }

        if (!frontendOnly && withSqlite)
        {
            var sqlContent = ApplyPlaceholders(ReadTemplateResource("0001_init.sql"));
            File.WriteAllText(Path.Combine(root, "server", "Migrations", "0001_init.sql"), sqlContent);
        }

        if (!OperatingSystem.IsWindows())
        {
            var script = Path.Combine(root, "build-mbpkg.sh");
            File.SetUnixFileMode(script, File.GetUnixFileMode(script) | UnixFileMode.UserExecute);
        }

        Console.WriteLine($"Created {id} in {root}");
    }

    /// <summary>
    /// 按脚手架模式选择目标输出文件对应的嵌入式模板资源名
    /// </summary>
    /// <param name="relativeFile">输出相对路径</param>
    /// <param name="headless">是否无头后台模式</param>
    /// <param name="frontendOnly">是否纯前端模式</param>
    /// <param name="withSqlite">是否启用 SQLite 模板</param>
    /// <returns>嵌入式资源逻辑名称</returns>
    private static string ResolveTemplateResourceName(
        string relativeFile,
        bool headless,
        bool frontendOnly,
        bool withSqlite)
    {
        if (relativeFile == ".gitignore")
        {
            return "gitignore";
        }

        var baseName = Path.GetFileName(relativeFile);
        if (headless && relativeFile is "build-mbpkg.sh" or "README.md")
        {
            return "headless-" + baseName;
        }

        if (frontendOnly && relativeFile is "web/src/App.vue" or "build-mbpkg.sh" or "README.md")
        {
            return "frontend-" + baseName;
        }

        if (withSqlite && relativeFile == "server/Program.cs")
        {
            return "sqlite-Program.cs";
        }

        return baseName;
    }

    /// <summary>
    /// 读取当前程序集内嵌的指定模板文本内容
    /// </summary>
    /// <param name="resourceName">模板逻辑名称</param>
    /// <returns>UTF-8 模板全文</returns>
    private static string ReadTemplateResource(string resourceName)
    {
        using (var stream = typeof(AppScaffolder).Assembly.GetManifestResourceStream(resourceName)
                            ?? throw new InvalidOperationException($"Missing template: {resourceName}"))
        {
            using (var reader = new StreamReader(stream))
            {
                return reader.ReadToEnd();
            }
        }
    }

    /// <summary>
    /// 从制品子目录扫描匹配前缀与扩展名的全部包并按 SemVer 2.0 选出最高版本制品
    /// </summary>
    /// <param name="folder">nuget 或 npm 制品子目录路径</param>
    /// <param name="prefix">包名前缀 (含连接点或连字符)</param>
    /// <param name="extension">文件扩展名 (如 .nupkg 或 .tgz)</param>
    /// <param name="sdkRoot">顶层 SDK 目录用于错误提示</param>
    /// <returns>版本号最高的 SDK 制品条目</returns>
    private static ResolvedSdkArtifact ResolveLatestArtifact(
        string folder,
        string prefix,
        string extension,
        string sdkRoot)
    {
        if (!Directory.Exists(folder))
        {
            throw new FileNotFoundException($"Incomplete SDK export in {sdkRoot} (missing {folder}). Run bash scripts/sdk/export-sdk-artifacts.sh");
        }

        ResolvedSdkArtifact? best = null;
        foreach (var path in Directory.EnumerateFiles(folder, "*" + extension, SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileName(path);
            if (!fileName.StartsWith(prefix, StringComparison.Ordinal) ||
                !fileName.EndsWith(extension, StringComparison.Ordinal))
            {
                continue;
            }

            var versionSpan = fileName.AsSpan(prefix.Length, fileName.Length - prefix.Length - extension.Length);
            if (versionSpan.Length == 0 || !char.IsAsciiDigit(versionSpan[0]))
            {
                continue;
            }

            var versionText = versionSpan.ToString();
            if (!TryParseSemVer(versionText, out var parsed))
            {
                continue;
            }

            var candidate = new ResolvedSdkArtifact(path, fileName, versionText, parsed);
            if (best is null || candidate.ParsedVersion.CompareTo(best.ParsedVersion) > 0)
            {
                best = candidate;
            }
        }

        if (best is null)
        {
            throw new FileNotFoundException($"Incomplete SDK export in {sdkRoot} (no matching {prefix}*{extension}). Run bash scripts/sdk/export-sdk-artifacts.sh");
        }

        return best;
    }

    /// <summary>
    /// 解析 SemVer 2.0 版本号字符串为主次修订号与预发布标识符序列
    /// </summary>
    /// <param name="rawVersion">原始版本号字符串</param>
    /// <param name="version">解析成功时输出的版本结构</param>
    /// <returns>符合 SemVer 格式时返回 true</returns>
    private static bool TryParseSemVer(string rawVersion, out SemVer version)
    {
        version = null!;
        var plusIdx = rawVersion.IndexOf('+');
        var withoutBuild = plusIdx >= 0 ? rawVersion[..plusIdx] : rawVersion;
        var dashIdx = withoutBuild.IndexOf('-');
        var corePart = dashIdx >= 0 ? withoutBuild[..dashIdx] : withoutBuild;
        var prePart = dashIdx >= 0 ? withoutBuild[(dashIdx + 1)..] : string.Empty;

        var numbers = corePart.Split('.');
        if (numbers.Length != 3 ||
            !int.TryParse(numbers[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(numbers[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor) ||
            !int.TryParse(numbers[2], NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }

        var prerelease = string.IsNullOrEmpty(prePart)
            ? []
            : prePart.Split('.', StringSplitOptions.RemoveEmptyEntries);
        version = new SemVer(major, minor, patch, prerelease);
        return true;
    }

    /// <summary>
    /// 从显式环境变量 MISTYBERRY_SDK_DIR 或工具与工作目录上级路径定位 .artifacts/sdk 目录
    /// </summary>
    /// <returns>已导出的 SDK 制品根目录绝对路径</returns>
    private static string FindSdk()
    {
        var configured = Environment.GetEnvironmentVariable("MISTYBERRY_SDK_DIR");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, ".artifacts", "sdk");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        throw new DirectoryNotFoundException("Set MISTYBERRY_SDK_DIR to the exported .artifacts/sdk directory");
    }

    /// <summary>
    /// 按所选打包形态构造带中英双语字典的初始 manifest.json 对象
    /// </summary>
    /// <param name="id">应用标识</param>
    /// <param name="name">应用显示名称</param>
    /// <param name="daemon">是否常驻运行</param>
    /// <param name="headless">是否无界面后台服务</param>
    /// <param name="frontendOnly">是否无后端纯前端应用</param>
    /// <returns>通过契约校验的软件包清单实例</returns>
    private static MistyBerryPackageManifest CreateManifest(
        string id,
        string name,
        bool daemon,
        bool headless,
        bool frontendOnly)
    {
        if (headless)
        {
            return new MistyBerryPackageManifest(
                1,
                id,
                name,
                "后台服务",
                "1.0.0",
                "lucide:cpu",
                null!,
                null!,
                null!,
                [],
                Backend: new MistyBerryAppBackendSpec($"{id}-server", Lifecycle: daemon ? "daemon" : "on-demand", Headless: true),
                Locales: new Dictionary<string, MistyBerryPackageLocalizedText>
                {
                    ["zh-CN"] = new(name, "后台服务"),
                    ["en-US"] = new(name, "Background service"),
                });
        }

        if (frontendOnly)
        {
            return new MistyBerryPackageManifest(
                1,
                id,
                name,
                "纯前端桌面工具与文件路径查看器",
                "1.0.0",
                "lucide:layout-grid",
                "index.html",
                new MistyBerryWindowSize(800, 520),
                new MistyBerryWindowSize(320, 240),
                [],
                Backend: null,
                Locales: new Dictionary<string, MistyBerryPackageLocalizedText>
                {
                    ["zh-CN"] = new(name, "纯前端桌面工具与文件路径查看器"),
                    ["en-US"] = new(name, "Pure frontend desktop utility and opened file viewer"),
                },
                Widgets:
                [
                    new MistyBerryWidgetDefinition(
                        "status",
                        "快捷视图",
                        "lucide:layout-grid",
                        new MistyBerryWidgetSize(2, 1),
                        Locales: new Dictionary<string, MistyBerryPackageLocalizedText>
                        {
                            ["zh-CN"] = new("快捷视图", "显示前端小组件摘要"),
                            ["en-US"] = new("Quick View", "Show frontend widget summary"),
                        }),
                ],
                FileHandlers:
                [
                    new MistyBerryFileHandlerDefinition(
                        "show-path",
                        "查看路径",
                        "lucide:file-text",
                        [".txt", ".md"],
                        Locales: new Dictionary<string, MistyBerryPackageLocalizedText>
                        {
                            ["zh-CN"] = new("查看路径", "在窗口中显示所选文件路径"),
                            ["en-US"] = new("Show path", "Display the opened file path in window"),
                        }),
                ]);
        }

        return new MistyBerryPackageManifest(
            1,
            id,
            name,
            "查看后端状态和打开的文件路径",
            "1.0.0",
            "lucide:blocks",
            "index.html",
            new MistyBerryWindowSize(800, 520),
            new MistyBerryWindowSize(320, 240),
            [],
            Backend: new MistyBerryAppBackendSpec($"{id}-server", Lifecycle: daemon ? "daemon" : "on-demand"),
            Locales: new Dictionary<string, MistyBerryPackageLocalizedText>
            {
                ["zh-CN"] = new(name, "查看后端状态和打开的文件路径"),
                ["en-US"] = new(name, "Check backend status and view the opened file path"),
            },
            Widgets:
            [
                new MistyBerryWidgetDefinition(
                    "status",
                    "运行状态",
                    "lucide:activity",
                    new MistyBerryWidgetSize(2, 1),
                    Locales: new Dictionary<string, MistyBerryPackageLocalizedText>
                    {
                        ["zh-CN"] = new("运行状态", "显示后端状态"),
                        ["en-US"] = new("Status", "Show backend status"),
                    }),
            ],
            FileHandlers:
            [
                new MistyBerryFileHandlerDefinition(
                    "show-path",
                    "查看路径",
                    "lucide:file-text",
                    [".txt", ".md"],
                    Locales: new Dictionary<string, MistyBerryPackageLocalizedText>
                    {
                        ["zh-CN"] = new("查看路径", "显示文件路径"),
                        ["en-US"] = new("Show path", "Display the file path"),
                    }),
            ]);
    }
}
