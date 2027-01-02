using System.Text.Json;
using MistyBerry.Crypto;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Packager;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 在独立内核和签名包中验证审批安装及配套私库复原
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 建立仅包含测试软件中心与两个本地版本的仓库
    /// </summary>
    /// <returns>隔离的核心数据库</returns>
    private async Task<SqliteDatabase> StartApprovedPackageAsync()
    {
        await StartKernelAsync();
        var db = _app!.Services.GetRequiredService<SqliteDatabase>();
        await db.ExecuteWriteAsync("""
            INSERT OR IGNORE INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,
                manifest_json,installed_at_ms,updated_at_ms)
            VALUES('mistyberry-store','store','1.0.0',1,0,'test','{}',1,1)
            """);
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var (pub, key) = PackageSigner.GenerateKeyPair();
        await SendJsonAsync("system/apps/publishers", JsonSerializer.Serialize(new TrustPublisherInput("Lab", pub),
            KernelJsonContext.Default.TrustPublisherInput), 201);
        foreach (var version in new[] { "1.0.0", "2.0.0" })
        {
            var root = Directory.CreateDirectory(Path.Combine(_tempDir, "source", version));
            Directory.CreateDirectory(Path.Combine(root.FullName, "web"));
            File.WriteAllText(Path.Combine(root.FullName, "web", "index.html"), version);
            File.WriteAllText(Path.Combine(root.FullName, "manifest.json"), $$"""
                {
                    "schemaVersion":1, "id":"approval-demo", "name":"Test", "description":"Test",
                    "version":"{{version}}", "icon":"lucide:package", "webEntry":"index.html",
                    "defaultSize":{"width":640,"height":480}, "minSize":{"width":400,"height":320},
                    "capabilities":["notifications.send"]
                }
                """);
            var dir = Directory.CreateDirectory(Path.Combine(_tempDir, "package-repo"));
            using var archive = File.Create(Path.Combine(dir.FullName, $"demo-{version}.mbpkg"));
            MbpkgArchiveBuilder.PackDirectory(root.FullName, archive, key, pub);
        }
        return db;
    }

    /// <summary>
    /// 用真实人工审批接口决定测试申请
    /// </summary>
    /// <param name="route">本次操作路径</param>
    /// <param name="body">审批输入</param>
    /// <param name="decision">批准或拒绝</param>
    /// <returns>内部审批编号</returns>
    private async Task<string> DecidePackageAsync(string route, string body, string decision = "approve")
    {
        var receipt = await SendJsonAsync(route + "request", body);
        Assert.Equal("pending", receipt.GetProperty("status").GetString());
        var ticket = receipt.GetProperty("consentId").GetString()!;
        await SendJsonAsync($"governance/consents/{ticket}/{decision}", """{"reason":"test"}""");
        return ticket;
    }

    /// <summary>
    /// 覆盖拒绝, 变参, 重复, 回执丢失, 重启和新装撤回
    /// </summary>
    /// <returns>隔离请求链</returns>
    [Fact]
    public async Task ApprovedPackageRejectsChangedInputsAndReconcilesCommittedInstallation()
    {
        var db = await StartApprovedPackageAsync();
        const string input = """{"packageFileName":"demo-1.0.0.mbpkg","grantedCapabilities":[]}""";
        var rejected = $"governance/packages/{Guid.NewGuid():N}/";
        await DecidePackageAsync(rejected, input, "reject");
        await SendJsonAsync(rejected + "apply", input, 409);
        var route = $"governance/packages/{Guid.NewGuid():N}/";
        var ticket = await DecidePackageAsync(route, input);
        await SendJsonAsync(route + "apply", input.Replace("[]", """["notifications.send"]""", StringComparison.Ordinal), 409);
        await SendJsonAsync(route + "apply", input.Replace("1.0.0", "2.0.0", StringComparison.Ordinal), 409);
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM installed_apps WHERE app_id='approval-demo'"));
        Assert.Equal("executed", (await SendJsonAsync(route + "apply", input)).GetProperty("status").GetString());
        await SendJsonAsync(route + "apply", input, 409);
        await db.ExecuteWriteAsync("UPDATE governance_consent_tickets SET status='unknown' WHERE id=$id",
            p => p.AddWithValue("$id", ticket));
        await StartKernelAsync(restart: true);
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        Assert.Equal("executed", (await SendJsonAsync(route + "check", "{}")).GetProperty("status").GetString());
        Assert.Equal("reverted", (await SendJsonAsync(route + "revert", "{}")).GetProperty("status").GetString());
        await _app!.Services.GetRequiredService<SqliteDatabase>().ExecuteWriteAsync(
            "UPDATE governance_consent_tickets SET status='compensating' WHERE id=$id", p => p.AddWithValue("$id", ticket));
        Assert.Equal("reverted", (await SendJsonAsync(route + "check", "{}")).GetProperty("status").GetString());
        Assert.Equal("reverted", (await SendJsonAsync(route + "revert", "{}")).GetProperty("status").GetString());
        Assert.Equal(0, await _app!.Services.GetRequiredService<SqliteDatabase>().QueryScalarInt64Async(
            "SELECT count(*) FROM installed_apps WHERE app_id='approval-demo'"));
    }

    /// <summary>
    /// 验证升级后原授权和私库可以恢复, 用户变更及备份损坏必须保留现场
    /// </summary>
    /// <param name="edit">模拟目标变化的类型</param>
    /// <returns>受控升级和补偿链</returns>
    [Theory]
    [InlineData("none")]
    [InlineData("private")]
    [InlineData("backup")]
    [InlineData("permissions")]
    public async Task ApprovedPackageRestoresUnchangedUpgradeOnly(string edit)
    {
        var db = await StartApprovedPackageAsync();
        const string first = """{"packageFileName":"demo-1.0.0.mbpkg","grantedCapabilities":["notifications.send"]}""";
        const string next = """{"packageFileName":"demo-2.0.0.mbpkg","grantedCapabilities":[]}""";
        var install = $"governance/packages/{Guid.NewGuid():N}/";
        await DecidePackageAsync(install, first);
        await SendJsonAsync(install + "apply", first);
        var root = Directory.CreateDirectory(Path.Combine(_tempDir, "app-data", "approval-demo"));
        var data = Path.Combine(root.FullName, "sample.db");
        using (var fixture = new SqliteDatabase(data))
        {
            await fixture.ExecuteWriteAsync("CREATE TABLE demo(value TEXT); INSERT INTO demo VALUES('isolated-user-data')");
        }
        var route = $"governance/packages/{Guid.NewGuid():N}/";
        var ticket = await DecidePackageAsync(route, next);
        var applied = await SendJsonAsync(route + "apply", next);
        Assert.Equal("executed", applied.GetProperty("status").GetString());
        Assert.DoesNotContain("isolated-user-data", applied.GetRawText());
        var backup = Path.Combine(_tempDir, "package-recovery", ticket, "data", "sample.db");
        Assert.Equal(File.ReadAllBytes(data), File.ReadAllBytes(backup));
        if (edit == "private")
        {
            using var changed = new SqliteDatabase(data);
            await changed.ExecuteWriteAsync("UPDATE demo SET value='edited'");
        }
        if (edit == "backup")
        {
            File.AppendAllText(backup, "unexpected");
        }
        if (edit == "permissions")
        {
            await db.ExecuteWriteAsync("UPDATE installed_apps SET updated_at_ms=updated_at_ms+1 WHERE app_id='approval-demo'");
        }

        await SendJsonAsync(route + "revert", "{}", edit == "none" ? 200 : 409);
        var receipt = await SendJsonAsync(route + "check", "{}");
        Assert.Equal(edit == "none" ? "reverted" : "manual", receipt.GetProperty("status").GetString());
        Assert.Equal(edit == "none" ? "1.0.0" : "2.0.0",
            await db.QueryScalarStringAsync("SELECT active_version FROM installed_apps WHERE app_id='approval-demo'"));
        Assert.Equal(edit == "none" ? 1 : 0, await db.QueryScalarInt64Async(
            "SELECT count(*) FROM app_capability_grants WHERE app_id='approval-demo' AND capability='notifications.send'"));
        using var verified = new SqliteDatabase(data);
        Assert.Equal(edit == "private" ? "edited" : "isolated-user-data", await verified.QueryScalarStringAsync("SELECT value FROM demo"));
    }

    /// <summary>
    /// 在版本激活提交前模拟空间耗尽, 只隔离校验仍匹配的未发布程序
    /// </summary>
    /// <param name="modified">是否有人在失联后修改新程序</param>
    /// <returns>中断与人工核对任务</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApprovedPackageActivationFailureKeepsOldState(bool modified)
    {
        var db = await StartApprovedPackageAsync();
        const string first = """{"packageFileName":"demo-1.0.0.mbpkg","grantedCapabilities":["notifications.send"]}""";
        const string next = """{"packageFileName":"demo-2.0.0.mbpkg","grantedCapabilities":[]}""";
        var install = $"governance/packages/{Guid.NewGuid():N}/";
        await DecidePackageAsync(install, first);
        await SendJsonAsync(install + "apply", first);
        var route = $"governance/packages/{Guid.NewGuid():N}/";
        await DecidePackageAsync(route, next);
        await db.ExecuteWriteAsync("""
            CREATE TRIGGER fail_activation BEFORE UPDATE OF activated ON package_recovery
            WHEN NEW.activated=1 BEGIN SELECT RAISE(ABORT,'simulated disk full'); END;
            """);
        await SendJsonAsync(route + "apply", next, 409);
        await db.ExecuteWriteAsync("DROP TRIGGER fail_activation");
        var path = Path.Combine(_tempDir, "public-packages", "approval-demo", "2.0.0", "index.html");
        Assert.True(File.Exists(path));
        if (modified)
        {
            File.AppendAllText(path, "changed");
        }
        Assert.Equal(modified ? "manual" : "failed", (await SendJsonAsync(route + "check", "{}")).GetProperty("status").GetString());
        Assert.Equal(modified, File.Exists(path));
        Assert.Equal("1.0.0", await db.QueryScalarStringAsync("SELECT active_version FROM installed_apps WHERE app_id='approval-demo'"));
        await SendJsonAsync(route + "apply", next, 409);
    }

    /// <summary>
    /// 拒绝指向应用目录之外的链接
    /// </summary>
    /// <returns>静态文件边界校验</returns>
    [Fact]
    public async Task ApprovedPackageSnapshotRefusesSymlink()
    {
        var root = Directory.CreateDirectory(Path.Combine(_tempDir, "snapshot"));
        var other = Path.Combine(_tempDir, "other.file");
        File.WriteAllText(other, "sensitive");
        File.CreateSymbolicLink(Path.Combine(root.FullName, "alias"), other);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            PackageSnapshot.DigestAsync(root.FullName, Path.Combine(_tempDir, "backup"), default));
        Assert.False(File.Exists(Path.Combine(_tempDir, "backup", "alias")));
    }
}
