using System.Text;
using System.Text.Json;
using Harbor.AppSdk;
using Harbor.Crypto;
using Harbor.Kernel.Core;
using Harbor.Kernel.Packages;
using Harbor.Kernel.SystemTools;
using Xunit;

namespace Harbor.Kernel.Tests;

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
        var dir = Path.Combine(Path.GetTempPath(), $"harbor-dissent-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            using var audit = new RollingAuditStore(dir);
            var governance = new GovernanceService(await CreateTempCoreDbAsync(dir), audit);
            var id1 = await governance.RecordDissentingOpinionAsync(
                new Harbor.Kernel.Contracts.RecordDissentRequest("pkg:demo", "First dissent", "Detailed rationale one"),
                10,
                "alice",
                "127.0.0.1");
            var id2 = await governance.RecordDissentingOpinionAsync(
                new Harbor.Kernel.Contracts.RecordDissentRequest("pkg:demo", "Second dissent", "Detailed rationale two"),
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
    /// 验证沙箱外签名器可生成合法 .hpkg 并拒绝预置 signature.json 或私钥文件
    /// </summary>
    [Fact]
    public void ForgePackageSignerPacksValidHpkgAndRejectsForbiddenFiles()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"harbor-forge-sign-{Guid.NewGuid():N}");
        var stage = Path.Combine(temp, "stage");
        Directory.CreateDirectory(Path.Combine(stage, "web"));
        try
        {
            var manifest = new HarborPackageManifest(
                SchemaVersion: 1,
                Id: "demo-forge-app",
                Name: "Demo Forge",
                Description: "Test forge package",
                Version: "0.1.0",
                Icon: "lucide:Box",
                WebEntry: "index.html",
                DefaultSize: new HarborWindowSize(800, 600),
                MinSize: new HarborWindowSize(400, 300),
                Backend: null,
                Capabilities: []);
            File.WriteAllBytes(
                Path.Combine(stage, "manifest.json"),
                JsonSerializer.SerializeToUtf8Bytes(manifest, HarborAppSdkJsonContext.Default.HarborPackageManifest));
            File.WriteAllText(Path.Combine(stage, "web", "index.html"), "<!doctype html><title>ok</title>", Encoding.UTF8);

            var (pubPem, privPem) = PackageSigner.GenerateKeyPair();
            var hpkg = Path.Combine(temp, "demo-forge-app-0.1.0.hpkg");
            var (sha, packed) = ForgePackageSigner.PackAndSign(stage, hpkg, privPem, pubPem);
            Assert.Equal(64, sha.Length);
            Assert.Equal("demo-forge-app", packed.Id);
            Assert.True(File.Exists(hpkg));

            using (var stream = File.OpenRead(hpkg))
            {
                var (_, sig, verifiedManifest) = HpkgPackageInstaller.ParseAndVerifyArchiveStructure(stream);
                Assert.Equal("demo-forge-app", verifiedManifest.Id);
                Assert.Equal(PackageSigner.ComputeKeyId(pubPem), sig.KeyId);
            }

            File.WriteAllText(Path.Combine(stage, "signature.json"), "{}", Encoding.UTF8);
            Assert.Throws<InvalidOperationException>(() =>
                ForgePackageSigner.PackAndSign(stage, Path.Combine(temp, "bad.hpkg"), privPem, pubPem));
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
    /// 在临时目录初始化仅含最小表结构的核心数据库供治理单测复用
    /// </summary>
    /// <param name="dir">临时目录路径</param>
    /// <returns>已打开的核心数据库</returns>
    private static Task<Harbor.Sqlite.SqliteDatabase> CreateTempCoreDbAsync(string dir) =>
        Task.FromResult(new Harbor.Sqlite.SqliteDatabase(Path.Combine(dir, "core.db")));
}
