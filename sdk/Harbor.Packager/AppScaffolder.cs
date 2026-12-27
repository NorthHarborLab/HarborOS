using System.Text.Json;
using Harbor.AppSdk;

namespace Harbor.Packager;

/// <summary>
/// 从内置模板和已导出的 SDK 制品生成独立的全栈软件包项目
/// </summary>
internal static class AppScaffolder
{
    /// <summary>
    /// 创建清单与前后端工程, 拒绝覆盖已有内容
    /// </summary>
    /// <param name="id">应用标识</param>
    /// <param name="directory">目标目录</param>
    /// <param name="name">应用显示名称</param>
    /// <param name="daemon">是否常驻运行</param>
    /// <param name="headless">是否只生成后台服务工程</param>
    internal static void Create(string id, string directory, string name, bool daemon, bool headless)
    {
        var manifest = CreateManifest(id, name, daemon, headless);
        HpkgArchiveBuilder.ValidateManifest(manifest);
        var root = Path.GetFullPath(directory);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            throw new IOException($"Directory is not empty: {root}");
        }

        var sdk = FindSdk();
        var nuget = Path.Combine(sdk, "nuget", "Harbor.AppSdk.0.2.0-dev.2.nupkg");
        var npm = Path.Combine(sdk, "npm", "harbor-desktop-sdk-1.1.0-dev.3.tgz");
        if (!File.Exists(nuget) || (!headless && !File.Exists(npm)))
        {
            throw new FileNotFoundException($"Incomplete SDK export in {sdk}. Run bash scripts/sdk/export-sdk-artifacts.sh");
        }

        Directory.CreateDirectory(Path.Combine(root, "server/vendor"));

        File.Copy(nuget, Path.Combine(root, "server/vendor", Path.GetFileName(nuget)));
        if (!headless)
        {
            Directory.CreateDirectory(Path.Combine(root, "web/vendor"));
            Directory.CreateDirectory(Path.Combine(root, "web/src"));
            File.Copy(npm, Path.Combine(root, "web/vendor", Path.GetFileName(npm)));
        }
        File.WriteAllBytes(Path.Combine(root, HpkgArchiveBuilder.ManifestEntryPath),
            JsonSerializer.SerializeToUtf8Bytes(manifest, HarborAppSdkJsonContext.Default.HarborPackageManifest));

        string[] files =
        [
            "web/package.json", "web/vite.config.ts", "web/tsconfig.json", "web/index.html",
            "web/src/main.ts", "web/src/App.vue", "server/Server.csproj", "server/Program.cs",
            "build-hpkg.sh", "README.md", ".gitignore",
        ];
        foreach (var file in files)
        {
            if (headless && file.StartsWith("web/", StringComparison.Ordinal))
            {
                continue;
            }
            var resource = file == ".gitignore" ? "gitignore" : Path.GetFileName(file);
            if (headless && file is "build-hpkg.sh" or "README.md")
            {
                resource = "headless-" + resource;
            }
            using (var stream = typeof(AppScaffolder).Assembly.GetManifestResourceStream(resource)
                                ?? throw new InvalidOperationException($"Missing template: {resource}"))
            {
                using (var reader = new StreamReader(stream))
                {
                    File.WriteAllText(Path.Combine(root, file), reader.ReadToEnd().Replace("__APP_ID__", id, StringComparison.Ordinal));
                }
            }
        }

        if (!OperatingSystem.IsWindows())
        {
            var script = Path.Combine(root, "build-hpkg.sh");
            File.SetUnixFileMode(script, File.GetUnixFileMode(script) | UnixFileMode.UserExecute);
        }

        Console.WriteLine($"Created {id} in {root}");
    }

    /// <summary>
    /// 从显式制品目录或工具与工作目录的上级目录定位 SDK 导出
    /// </summary>
    /// <returns>SDK 制品目录</returns>
    private static string FindSdk()
    {
        var configured = Environment.GetEnvironmentVariable("HARBOR_SDK_DIR");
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

        throw new DirectoryNotFoundException("Set HARBOR_SDK_DIR to the exported .artifacts/sdk directory");
    }

    /// <summary>
    /// 构造双语应用清单及示例小组件与文件关联
    /// </summary>
    /// <param name="id">应用标识</param>
    /// <param name="name">显示名称</param>
    /// <param name="daemon">是否常驻运行</param>
    /// <param name="headless">是否只生成后台服务工程</param>
    /// <returns>软件包清单</returns>
    private static HarborPackageManifest CreateManifest(string id, string name, bool daemon, bool headless) =>
        headless
            ? new(1, id, name, "后台服务", "1.0.0", "lucide:cpu", null!, null!, null!, [],
                Backend: new HarborAppBackendSpec($"{id}-server", Lifecycle: daemon ? "daemon" : "on-demand", Headless: true),
                Locales: new Dictionary<string, HarborPackageLocalizedText>
                {
                    ["zh-CN"] = new(name, "后台服务"),
                    ["en-US"] = new(name, "Background service"),
                })
            : new(1, id, name, "查看后端状态和打开的文件路径", "1.0.0", "lucide:blocks", "index.html",
            new HarborWindowSize(800, 520), new HarborWindowSize(320, 240), [],
            Backend: new HarborAppBackendSpec($"{id}-server", Lifecycle: daemon ? "daemon" : "on-demand"),
            Locales: new Dictionary<string, HarborPackageLocalizedText>
            {
                ["zh-CN"] = new(name, "查看后端状态和打开的文件路径"),
                ["en-US"] = new(name, "Check backend status and view the opened file path"),
            },
            Widgets:
            [
                new HarborWidgetDefinition("status", "运行状态", "lucide:activity", new HarborWidgetSize(2, 1),
                    Locales: new Dictionary<string, HarborPackageLocalizedText>
                    {
                        ["zh-CN"] = new("运行状态", "显示后端状态"),
                        ["en-US"] = new("Status", "Show backend status"),
                    }),
            ],
            FileHandlers:
            [
                new HarborFileHandlerDefinition("show-path", "查看路径", "lucide:file-text", [".txt", ".md"],
                    Locales: new Dictionary<string, HarborPackageLocalizedText>
                    {
                        ["zh-CN"] = new("查看路径", "显示文件路径"),
                        ["en-US"] = new("Show path", "Display the file path"),
                    }),
            ]);
}
