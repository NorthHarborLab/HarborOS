using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Core;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证 Wave 2 新增的 Ulysses 应急旁路谓词, 异议查询与 Forge 沙箱外签名打包原语
/// </summary>
public sealed class Wave2GovernanceAndPulseTests
{
    /// <summary>
    /// 验证 Ulysses 时间锁应急旁路拒绝敷衍理由, 缺失 Sudo 与错误确认码, 仅放行合规请求
    /// </summary>
    [Fact]
    public void EvaluateUlyssesBreakGlassEnforcesStrictCriteria()
    {
        const string validReason = "Production DNS outage requires immediate emergency rollback plan with snapshot 2026-12-28";
        var valid = new GovernanceBreakGlassContext("12345", "service.restart", "sha256:abc", 1, "admin", true, true, validReason, "BREAK-GLASS:12345");
        Assert.True(GovernanceService.EvaluateUlyssesBreakGlass(valid));

        Assert.False(GovernanceService.EvaluateUlyssesBreakGlass(valid with { IsAdmin = false }));
        Assert.False(GovernanceService.EvaluateUlyssesBreakGlass(valid with { HasActiveSudo = false }));
        Assert.False(GovernanceService.EvaluateUlyssesBreakGlass(valid with { BreakGlassCode = "WRONG" }));
        Assert.False(GovernanceService.EvaluateUlyssesBreakGlass(valid with { BreakGlassReason = "too short reason" }));
        Assert.False(GovernanceService.EvaluateUlyssesBreakGlass(valid with { BreakGlassReason = new string('a', 60) }));
    }

    /// <summary>
    /// 验证异议意见写入后可通过 QueryByEntryKindAsync 按倒序只读检索
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task RollingAuditStoreQueriesDissentingOpinions()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mistyberry-dissent-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            using var audit = new RollingAuditStore(dir);
            var governance = new GovernanceService(await CreateTempCoreDbAsync(dir), audit);
            var id1 = await governance.RecordDissentingOpinionAsync(
                new MistyBerry.Kernel.Contracts.RecordDissentRequest("pkg:demo", "First dissent", "Detailed rationale one"),
                10,
                "alice",
                "127.0.0.1");
            var id2 = await governance.RecordDissentingOpinionAsync(
                new MistyBerry.Kernel.Contracts.RecordDissentRequest("pkg:demo", "Second dissent", "Detailed rationale two"),
                10,
                "alice",
                "127.0.0.1");

            var list = await audit.QueryByEntryKindAsync(RollingAuditStore.EntryKindDissentingOpinion, 10);
            Assert.Equal(2, list.Length);
            Assert.Equal(id2, list[0].Id);
            Assert.Equal(id1, list[1].Id);
            Assert.Contains("Second dissent", list[0].Detail);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    /// 验证沙箱外签名器可生成合法 .mbpkg 并拒绝预置 signature.json 或私钥文件
    /// </summary>
    [Fact]
    public void ForgePackageSignerPacksValidMbpkgAndRejectsForbiddenFiles()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"mistyberry-forge-sign-{Guid.NewGuid():N}");
        var stage = Path.Combine(temp, "stage");
        Directory.CreateDirectory(Path.Combine(stage, "web"));
        try
        {
            var manifest = new MistyBerryPackageManifest(
                SchemaVersion: 1,
                Id: "demo-forge-app",
                Name: "Demo Forge",
                Description: "Test forge package",
                Version: "0.1.0",
                Icon: "lucide:Box",
                WebEntry: "index.html",
                DefaultSize: new MistyBerryWindowSize(800, 600),
                MinSize: new MistyBerryWindowSize(400, 300),
                Backend: null,
                Capabilities: []);
            File.WriteAllBytes(
                Path.Combine(stage, "manifest.json"),
                JsonSerializer.SerializeToUtf8Bytes(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest));
            File.WriteAllText(Path.Combine(stage, "web", "index.html"), "<!doctype html><title>ok</title>", Encoding.UTF8);

            var (pubPem, privPem) = PackageSigner.GenerateKeyPair();
            var mbpkg = Path.Combine(temp, "demo-forge-app-0.1.0.mbpkg");
            var (sha, packed) = ForgePackageSigner.PackAndSign(stage, mbpkg, privPem, pubPem);
            Assert.Equal(64, sha.Length);
            Assert.Equal("demo-forge-app", packed.Id);
            Assert.True(File.Exists(mbpkg));

            using (var stream = File.OpenRead(mbpkg))
            {
                var (_, sig, verifiedManifest) = MbpkgPackageInstaller.ParseAndVerifyArchiveStructure(stream);
                Assert.Equal("demo-forge-app", verifiedManifest.Id);
                Assert.Equal(PackageSigner.ComputeKeyId(pubPem), sig.KeyId);
            }

            File.WriteAllText(Path.Combine(stage, "signature.json"), "{}", Encoding.UTF8);
            Assert.Throws<InvalidOperationException>(() =>
                ForgePackageSigner.PackAndSign(stage, Path.Combine(temp, "bad.mbpkg"), privPem, pubPem));
        }
        finally
        {
            if (Directory.Exists(temp))
            {
                Directory.Delete(temp, recursive: true);
            }
        }
    }

    /// <summary>
    /// 验证维护升级命令保留既有授权升级同权限新版本, 并严格拒绝请求新增能力的归档
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task MaintenanceUpgradePreservesGrantsAndRejectsExpandedCapabilities()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mistyberry-maint-upg-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(tempRoot, "data");
        var webRoot = Path.Combine(tempRoot, "www");
        var sysPkgs = Path.Combine(tempRoot, "sys");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(sysPkgs);
        try
        {
            await using var app = await MistyBerry.Kernel.KernelApplication.BuildInitializedAsync([], opts =>
            {
                opts.DataDirectory = dataDir;
                opts.WebRootDirectory = webRoot;
                opts.SystemPackagesDirectory = sysPkgs;
                opts.HostAgentSocketPath = Path.Combine(tempRoot, "absent.sock");
                opts.AutoSyncLinuxUsersOnStartup = false;
            }, bindKestrelPorts: false);

            var c = app.Services.GetRequiredService<SqliteDatabase>();
            var installer = app.Services.GetRequiredService<MbpkgPackageInstaller>();
            var log = app.Services.GetRequiredService<RollingAuditStore>();
            var keys = app.Services.GetRequiredService<LocalPublisherKeyStore>();
            var catalogDir = Path.Combine(dataDir, "package-repo");
            Directory.CreateDirectory(catalogDir);
            var privPem = await File.ReadAllTextAsync(keys.PrivateKeyPath);

            string PackSample(string version, string[] caps)
            {
                var stage = Path.Combine(tempRoot, $"stage-{version}");
                Directory.CreateDirectory(Path.Combine(stage, "web"));
                var manifest = new MistyBerryPackageManifest(
                    SchemaVersion: 1,
                    Id: "demo-maint-app",
                    Name: "Demo Maint",
                    Description: "Maintenance upgrade test",
                    Version: version,
                    Icon: "lucide:Box",
                    WebEntry: "index.html",
                    DefaultSize: new MistyBerryWindowSize(800, 600),
                    MinSize: new MistyBerryWindowSize(400, 300),
                    Backend: null,
                    Capabilities: caps);
                File.WriteAllBytes(
                    Path.Combine(stage, "manifest.json"),
                    JsonSerializer.SerializeToUtf8Bytes(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest));
                File.WriteAllText(Path.Combine(stage, "web", "index.html"), $"<!doctype html><title>{version}</title>", Encoding.UTF8);
                var archivePath = Path.Combine(catalogDir, $"demo-maint-app-{version}.mbpkg");
                ForgePackageSigner.PackAndSign(stage, archivePath, privPem, keys.PublicKeyPem);
                return archivePath;
            }

            var pkg10 = PackSample("1.0.0", ["notifications.send"]);
            var pkg11 = PackSample("1.1.0", ["notifications.send"]);
            var pkg12Expanded = PackSample("1.2.0", ["notifications.send", "host.exec"]);

            // Not yet installed -> exit code 2
            var (notInstalledCode, _) = await MistyBerry.Kernel.Program.ExecuteMaintenanceUpgradeAsync(c, installer, log, pkg10);
            Assert.Equal(2, notInstalledCode);

            // Install 1.0.0 formally first
            await using (var initStream = File.OpenRead(pkg10))
            {
                await installer.InstallAsync(initStream, ["notifications.send"], false, 1L, "admin");
            }

            // Same capabilities -> upgrades to 1.1.0 and preserves grant
            var (okCode, okMessage) = await MistyBerry.Kernel.Program.ExecuteMaintenanceUpgradeAsync(c, installer, log, pkg11);
            Assert.Equal(0, okCode);
            Assert.Contains("1.0.0 -> 1.1.0", okMessage);
            var activeVer = await c.QuerySingleOrDefaultAsync(
                "SELECT active_version FROM installed_apps WHERE app_id='demo-maint-app'",
                r => r.GetString(0));
            Assert.Equal("1.1.0", activeVer);

            var grants = await c.QueryListAsync(
                "SELECT capability FROM app_capability_grants WHERE app_id='demo-maint-app'",
                r => r.GetString(0));
            Assert.Equal(["notifications.send"], grants);

            // Expanded capabilities -> strictly refused with exit code 3
            var (refusedCode, refusedMessage) = await MistyBerry.Kernel.Program.ExecuteMaintenanceUpgradeAsync(c, installer, log, pkg12Expanded);
            Assert.Equal(3, refusedCode);
            Assert.Contains("host.exec", refusedMessage);
            var unchangedVer = await c.QuerySingleOrDefaultAsync(
                "SELECT active_version FROM installed_apps WHERE app_id='demo-maint-app'",
                r => r.GetString(0));
            Assert.Equal("1.1.0", unchangedVer);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 在临时目录初始化仅含最小表结构的核心数据库供治理单测复用
    /// </summary>
    /// <param name="dir">临时目录路径</param>
    /// <returns>已打开的核心数据库</returns>
    private static Task<MistyBerry.Sqlite.SqliteDatabase> CreateTempCoreDbAsync(string dir) =>
        Task.FromResult(new MistyBerry.Sqlite.SqliteDatabase(Path.Combine(dir, "core.db")));
}
