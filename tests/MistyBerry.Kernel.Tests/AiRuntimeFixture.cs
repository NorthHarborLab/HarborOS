using System.Diagnostics;
using System.Text.Json.Nodes;
using MistyBerry.Kernel.Packages;
using MistyBerry.Packager;
using Microsoft.Extensions.DependencyInjection;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 测试只安装独立构建的真实原生二进制, 使用每个测试临时数据库的签名者
/// </summary>
internal static class AiRuntimeFixture
{
    /// <summary>
    /// 在整个测试进程内复用一次发布结果
    /// </summary>
    private static readonly Lazy<Task<(string Manifest, string Binary)>> Package = new(BuildAsync);

    /// <summary>
    /// 优先复用指定的验收目录, 单独运行测试时构建应用发布产物
    /// </summary>
    /// <returns>原始清单及原生程序路径</returns>
    private static async Task<(string Manifest, string Binary)> BuildAsync()
    {
        var stage = Environment.GetEnvironmentVariable("MISTYBERRY_AI_RUNTIME_STAGE");
        if (string.IsNullOrWhiteSpace(stage))
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "MistyBerry.slnx")))
            {
                root = root.Parent;
            }
            var start = new ProcessStartInfo("bash")
            {
                WorkingDirectory = root?.FullName ?? throw new DirectoryNotFoundException(),
                ArgumentList = { "scripts/verify/build-ai-runtime-fixture.sh" },
                UseShellExecute = false
            };
            using var build = Process.Start(start) ?? throw new InvalidOperationException();
            await build.WaitForExitAsync();
            if (build.ExitCode != 0)
            {
                throw new InvalidOperationException("ai-runtime build failed");
            }
            var project = Path.Combine(root.FullName, "apps/system/ai-runtime");
            return (await File.ReadAllTextAsync(Path.Combine(project, "manifest.json")),
                Path.Combine(project, "server/bin/Release/net11.0/linux-x64/publish/mistyberry-ai-runtime"));
        }
        return (await File.ReadAllTextAsync(Path.Combine(stage, "manifest.json")),
            Path.Combine(stage, "server", "linux-x64", "mistyberry-ai-runtime"));
    }

    /// <summary>
    /// 根据实际安装版本生成下一补丁版本, 避免升级测试依赖指定出厂版本
    /// </summary>
    /// <param name="current">运行中的工厂版本</param>
    /// <returns>模拟升级版本</returns>
    internal static string NextVersion(string current)
    {
        var version = Version.Parse(current);
        return $"{version.Major}.{version.Minor}.{version.Build + 1}";
    }

    /// <summary>
    /// 生成签名的工厂包或独立升级包
    /// </summary>
    /// <param name="services">隔离测试内核服务</param>
    /// <param name="version">覆盖版本以模拟更新</param>
    /// <returns>可直接安装的包流</returns>
    internal static async Task<FileStream> PackAsync(IServiceProvider services, string? version = null)
    {
        var publisher = services.GetRequiredService<LocalPublisherKeyStore>();
        var (raw, binary) = await Package.Value;
        var stage = Directory.CreateTempSubdirectory("mistyberry-ai-stage-");
        try
        {
            var manifest = JsonNode.Parse(raw)!.AsObject();
            if (version is not null)
            {
                manifest["version"] = version;
            }
            await File.WriteAllTextAsync(Path.Combine(stage.FullName, "manifest.json"), manifest.ToJsonString());
            var server = stage.CreateSubdirectory("server/linux-x64");
            File.Copy(binary, Path.Combine(server.FullName, "mistyberry-ai-runtime"));
            var archive = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
                FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
            try
            {
                MbpkgArchiveBuilder.PackDirectory(stage.FullName, archive, await File.ReadAllTextAsync(publisher.PrivateKeyPath), publisher.PublicKeyPem);
                archive.Position = 0;
                return archive;
            }
            catch
            {
                await archive.DisposeAsync();
                throw;
            }
        }
        finally
        {
            stage.Delete(true);
        }
    }

    /// <summary>
    /// 向测试内核安装受保护的真实系统包
    /// </summary>
    /// <param name="services">测试内核服务</param>
    /// <returns>安装任务</returns>
    internal static async Task InstallAsync(IServiceProvider services)
    {
        using var archive = await PackAsync(services);
        await services.GetRequiredService<MbpkgPackageInstaller>().InstallSystemSeedAsync(archive, CancellationToken.None);
    }
}
