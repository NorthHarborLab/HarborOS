using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Core;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 通过真实核心迁移和隔离滚动审计验证审批与补偿
/// </summary>
public sealed class OperationReceiptTests : IDisposable
{
    /// <summary>
    /// 不接触生产库或真实代理的独立工作区
    /// </summary>
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();

    /// <summary>
    /// 清理当前用例使用的数据库和日志
    /// </summary>
    public void Dispose() => root.Delete(true);

    /// <summary>
    /// 建立一个有代理授权的应用和一个人工审批账号
    /// </summary>
    /// <param name="db">独立核心库</param>
    /// <returns>初始化任务</returns>
    private static async Task InitializeAsync(SqliteDatabase db)
    {
        await db.ApplyMigrationsAsync(SqliteEmbeddedMigrations.LoadFromAssembly(typeof(KernelApplication).Assembly,
            "MistyBerry.Kernel.Migrations.Core."));
        await db.ExecuteWriteAsync("""
            INSERT INTO accounts(id,username,display_name,password_hash,is_admin,created_at_ms,updated_at_ms)
              VALUES(11,'operator','operator','none',1,1,1);
            INSERT INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,manifest_json,installed_at_ms,updated_at_ms)
              VALUES('writer','Writer','1',1,1,'publisher','{}',1,1);
            INSERT INTO app_capability_grants VALUES('writer','mcp.write',11,1),('writer','secrets.proxy',11,1);
            """);
    }

    /// <summary>
    /// 核对同号申请, 变参, 越权, 人工拒绝, 原子派发与故障恢复
    /// </summary>
    /// <returns>隔离验证结果</returns>
    [Fact]
    public async Task RejectsChangesAndReconcilesInterruptedDispatchWithoutReplaying()
    {
        var path = Path.Combine(root.FullName, "core.db");
        using var audit = new RollingAuditStore(root.FullName);
        var now = DateTimeOffset.UtcNow;
        var request = new OperationIntent(11, "writer", "1", "task1", new string('a', 32), "proxy.write",
            "POST https://example.invalid/endpoint", new string('b', 64), 0, 60);
        using (var db = new SqliteDatabase(path))
        {
            await InitializeAsync(db);
            var service = new GovernanceService(db, audit, utcClock: () => now);
            var ticket = await service.RequestOperationAsync(request, default);
            Assert.Equal(ticket, await service.RequestOperationAsync(request, default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.FindOperationAsync(12, "writer", request.Id, default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.FindOperationAsync(11, "reader", request.Id, default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RequestOperationAsync(request with { Batch = "other" }, default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ClaimOperationAsync(request, default));
            var reject = request with { Id = new string('b', 32) };
            var rejected = await service.RequestOperationAsync(reject, default);
            await service.DecideConsentTicketAsync(rejected.ToString(), false, new DecideConsentTicketRequest("no"), 12, "admin", "local");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ClaimOperationAsync(reject, default));
            await service.DecideConsentTicketAsync(ticket.ToString(), true, new DecideConsentTicketRequest("ok"), 12, "admin", "local");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ClaimOperationAsync(request with { Input = new string('f', 64) }, default));
            await db.ExecuteWriteAsync("UPDATE installed_apps SET enabled=0");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ClaimOperationAsync(request, default));
            await db.ExecuteWriteAsync("UPDATE installed_apps SET enabled=1");
            var attempts = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
            {
                try
                {
                    return await service.ClaimOperationAsync(request, default);
                }
                catch (UnauthorizedAccessException)
                {
                    return 0L;
                }
            }));
            Assert.Equal(ticket, Assert.Single(attempts, x => x != 0));
        }
        now = now.AddMinutes(3);
        using var reopened = new SqliteDatabase(path);
        var recovered = new GovernanceService(reopened, audit, utcClock: () => now);
        var receipt = await recovered.OperationReceiptAsync(11, "writer", request.Id, true, default);
        Assert.Equal("unknown", receipt["status"]!.ToString());
        Assert.Equal(4, receipt["events"]!.AsArray().Count);
        Assert.All(receipt["events"]!.AsArray(), x => Assert.True(x!["recorded"]!.GetValue<bool>()));
        Assert.DoesNotContain("endpoint", receipt.ToJsonString());
        var original = SnowflakeId.Parse(receipt["consentId"]!.ToString());
        Assert.False(await recovered.ResolveProxyAsync(original, 12, new string('e', 64), true, default));
        Assert.True(await recovered.ResolveProxyAsync(original, 11, new string('e', 64), true, default));
        Assert.False(await recovered.ResolveProxyAsync(original, 11, new string('a', 64), false, default));
        Assert.Equal("executed", (await recovered.OperationReceiptAsync(11, "writer", request.Id, false, default))["status"]!.ToString());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => recovered.ClaimOperationAsync(request, default));
    }

    /// <summary>
    /// 验证已派发费用按人工核实的上限至多结算一次, 不允许承诺撤销
    /// </summary>
    /// <returns>模拟渠道对账结果</returns>
    [Fact]
    public async Task SettlesOnlyOneConfirmedChargeAndRejectsExpiredDispatch()
    {
        using var db = new SqliteDatabase(Path.Combine(root.FullName, "core.db"));
        using var audit = new RollingAuditStore(root.FullName);
        await InitializeAsync(db);
        var now = DateTimeOffset.UtcNow;
        var service = new GovernanceService(db, audit, utcClock: () => now);
        var request = new OperationIntent(11, "writer", "1", "task1", new string('c', 32), "ai.paid",
            "isolated-v1", new string('d', 64), 50, 120);
        var ticket = await service.RequestOperationAsync(request, default);
        await service.DecideConsentTicketAsync(ticket.ToString(), true, new DecideConsentTicketRequest("ok"), 12, "admin", "local");
        var other = request with { Id = new string('e', 32) };
        var expired = await service.RequestOperationAsync(other, default);
        await service.DecideConsentTicketAsync(expired.ToString(), true, new DecideConsentTicketRequest("ok"), 12, "admin", "local");
        Assert.Equal(ticket, await service.ClaimOperationAsync(request, default));
        Assert.True(await service.AdvanceOperationAsync(ticket, "executing", "unknown", null, default));
        now = now.AddHours(1);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ClaimOperationAsync(other, default));
        Assert.False(await service.AdvanceOperationAsync(ticket, "unknown", "executed", 51, default));
        Assert.True(await service.AdvanceOperationAsync(ticket, "unknown", "executed", 33, default));
        Assert.False(await service.AdvanceOperationAsync(ticket, "unknown", "executed", 22, default));
        Assert.False(await service.AdvanceOperationAsync(ticket, "executed", "compensating", null, default));
        var receipt = await service.OperationReceiptAsync(11, "writer", request.Id, false, default);
        Assert.Equal(33, receipt["settledMicros"]!.GetValue<long>());
        Assert.Equal("expired", (await service.OperationReceiptAsync(11, "writer", other.Id, false, default))["status"]!.ToString());
    }

    /// <summary>
    /// 模拟宿主桥的配置变更和丢失响应, 修改后拒绝补偿且核对不会重复写入
    /// </summary>
    /// <returns>服务启用位的往返验证</returns>
    [Fact]
    public async Task RevertsServiceOnlyWhileTheOriginalSnapshotStillMatches()
    {
        using var db = new SqliteDatabase(Path.Combine(root.FullName, "core.db"));
        using var audit = new RollingAuditStore(root.FullName);
        await InitializeAsync(db);
        await db.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,manifest_json,installed_at_ms,updated_at_ms)
              VALUES('host-services','Services','1',1,1,'publisher','{}',1,1);
            """);
        var service = new GovernanceService(db, audit);
        var id = new string('f', 32);
        var entry = new HostServiceEntry("sample.service", "loaded", "active", "running", "", "disabled");
        var detail = new HostServiceDetailEntry(entry, null, 0, 0, "original");
        var writes = 0;
        var request = await ApprovedService.RunAsync(service, 11, "1", id, entry.Unit, "enable", "request",
            _ => Task.FromResult(detail), (_, _) => throw new InvalidOperationException(), default);
        await service.DecideConsentTicketAsync(request["consentId"]!.ToString(), true,
            new DecideConsentTicketRequest("ok"), 12, "admin", "local");
        var result = await ApprovedService.RunAsync(service, 11, "1", id, entry.Unit, "enable", "apply",
            _ => Task.FromResult(detail), (change, _) =>
            {
                Assert.Equal("enable", change);
                writes++;
                detail = detail with { Service = entry with { EnabledState = "enabled" } };
                return Task.FromResult(true);
            }, default);
        Assert.Equal("executed", result["status"]!.ToString());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ApprovedService.RunAsync(service, 11, "1", id,
            entry.Unit, "enable", "revert", _ => Task.FromResult(detail with { UnitFileContent = "user edit" }),
            (_, _) => throw new InvalidOperationException(), default));
        await Assert.ThrowsAsync<IOException>(() => ApprovedService.RunAsync(service, 11, "1", id, entry.Unit,
            "enable", "revert", _ => Task.FromResult(detail), (change, _) =>
            {
                Assert.Equal("disable", change);
                writes++;
                detail = detail with { Service = entry };
                throw new IOException();
            }, default));
        var checkedReceipt = await ApprovedService.RunAsync(service, 11, "1", id, entry.Unit, "enable", "check",
            _ => Task.FromResult(detail), (_, _) => throw new InvalidOperationException(), default);
        Assert.Equal("reverted", checkedReceipt["status"]!.ToString());
        Assert.Equal(2, writes);
    }

    /// <summary>
    /// 以无网络的代理模拟器核对方法, 目标, 正文和最终响应
    /// </summary>
    /// <param name="status">模拟的响应码</param>
    /// <param name="outcome">允许对外报告的状态</param>
    /// <returns>单次外发测试</returns>
    [Theory]
    [InlineData(200, "executed")]
    [InlineData(202, "unknown")]
    [InlineData(503, "unknown")]
    public async Task BindsProxyBodyAndWaitsForDefinitiveReceipt(int status, string outcome)
    {
        using var db = new SqliteDatabase(Path.Combine(root.FullName, "core.db"));
        using var audit = new RollingAuditStore(root.FullName);
        await InitializeAsync(db);
        var service = new GovernanceService(db, audit);
        var identity = new MistyBerrySdkContextResponse("writer", "1", [], "");
        var args = new JsonObject { ["method"] = "POST", ["url"] = "https://example.invalid/call?x=1", ["body"] = "original" };
        var intent = new OperationIntent(11, "writer", "1", "work", Guid.NewGuid().ToString("N"), "proxy.write",
            "POST https://example.invalid/call", McpArgumentDigest.Compute(args), 0, 600);
        var ticket = await service.RequestOperationAsync(intent, default);
        await service.DecideConsentTicketAsync(ticket.ToString(), true, new DecideConsentTicketRequest("ok"), 11, "admin", "local");
        args["operationId"] = intent.Id;
        var call = new McpToolCall("secrets.proxy", 11, "ticket", "work", args, new());
        var count = 0;
        Func<CancellationToken, Task<string>> proxy = _ =>
        {
            count++;
            return Task.FromResult(JsonSerializer.Serialize(new MistyBerrySdkSecretProxyResponse(status,
                new Dictionary<string, string>(), "private"), KernelJsonContext.Default.MistyBerrySdkSecretProxyResponse));
        };
        foreach (var (key, value) in new[] { ("method", "PUT"), ("body", "changed"), ("url", "https://example.invalid/call?x=2") })
        {
            var altered = args.DeepClone().AsObject();
            altered[key] = value;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                KernelSdkSocketHost.DispatchApprovedProxyAsync(service, identity, call with { Arguments = altered }, proxy, default));
        }
        Assert.Equal(0, count);
        await KernelSdkSocketHost.DispatchApprovedProxyAsync(service, identity, call, proxy, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            KernelSdkSocketHost.DispatchApprovedProxyAsync(service, identity, call, proxy, default));
        Assert.Equal(1, count);
        var receipt = await service.OperationReceiptAsync(11, "writer", intent.Id, true, default);
        Assert.Equal(outcome, receipt["status"]!.ToString());
        Assert.DoesNotContain("private", receipt.ToJsonString());
    }
}
