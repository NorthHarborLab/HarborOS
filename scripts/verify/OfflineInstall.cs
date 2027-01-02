using System.Security.Cryptography;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Packages;
using MistyBerry.Packager;
using MistyBerry.Sqlite;
using MistyBerry.Kernel.Core;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 使用全新私有目录验证出厂包离线引导及重启
/// </summary>
/// <param name="log">验收记录</param>
public sealed class OfflineInstall(ITestOutputHelper log)
{
    /// <summary>
    /// 仅在显式传入已审核候选目录时运行
    /// </summary>
    /// <returns>离线安装及重启任务</returns>
    [Fact]
    public async Task InstallAndRestartFactorySet()
    {
        var stage = Environment.GetEnvironmentVariable("MISTYBERRY_OFFLINE_STAGE")!;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var data = Path.Combine(root.FullName, "data");
            var packages = Directory.CreateDirectory(Path.Combine(root.FullName, "factory"));
            var publisher = new LocalPublisherKeyStore(new KernelOptions { DataDirectory = data });
            var key = await File.ReadAllTextAsync(publisher.PrivateKeyPath);
            foreach (var id in SystemPackageWhitelist.AllowedIds.Order(StringComparer.Ordinal))
            {
                var source = Path.Combine(stage, id);
                var path = Path.Combine(packages.FullName, id + ".mbpkg");
                await using var file = File.Create(path);
                MbpkgArchiveBuilder.PackDirectory(source, file, key, publisher.PublicKeyPem);
                file.Position = 0;
                log.WriteLine($"{id} {Convert.ToHexStringLower(await SHA256.HashDataAsync(file))}");
            }
            for (var boot = 1; boot <= 2; boot++)
            {
                await using var app = await KernelApplication.BuildInitializedAsync([], opts =>
                {
                    opts.DataDirectory = data;
                    opts.SystemPackagesDirectory = packages.FullName;
                    opts.HostAgentSocketPath = Path.Combine(root.FullName, "absent");
                    opts.AutoSyncLinuxUsersOnStartup = false;
                }, bindKestrelPorts: false, configureBuilder: builder => builder.WebHost.UseTestServer());
                await app.StartAsync();
                try
                {
                    var db = app.Services.GetRequiredService<SqliteDatabase>();
                    var ids = await db.QueryListAsync("""
                        SELECT app_id FROM installed_apps WHERE is_system=1 AND enabled=1
                          AND factory_version=active_version ORDER BY app_id
                        """, row => row.GetString(0));
                    Assert.Equal(SystemPackageWhitelist.AllowedIds.Order(StringComparer.Ordinal), ids);
                    var verify = await app.Services.GetRequiredService<SystemPackageSeeder>().SeedAsync();
                    Assert.Empty(verify.RejectedFiles);
                    Assert.Equal(SystemPackageWhitelist.AllowedIds.Count, verify.SkippedCount);
                    Assert.False(File.Exists(Path.Combine(data, "app-data", "mistyberry-photos", "photos.db")));
                    log.WriteLine($"boot={boot} verified={ids.Count} skipped={verify.SkippedCount}");
                }
                finally
                {
                    await app.StopAsync();
                }
            }
        }
        finally
        {
            root.Delete(true);
        }
    }
}
