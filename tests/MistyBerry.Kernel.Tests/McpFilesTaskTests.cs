using System.Text.Json.Nodes;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 核对只读目录选择器和任务变更的账号, 应用, 参数与操作号边界
/// </summary>
public sealed partial class KernelBusMcpAndSdkTests
{
    /// <summary>
    /// 搜索只接受本人当前应用获得的只读目录, 拒绝写令牌, 过期和宿主身份变化
    /// </summary>
    [Fact]
    public void McpDiscoveryRequiresReadOnlyDirectoryAndBoundIdentity()
    {
        var store = new FileGrantStore();
        var grant = new FileGrantStore.Grant("agent", "1", 123, _tempDir, _tempDir, true, false,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000);
        var token = store.Issue(grant);
        Assert.Equal(grant, KernelSdkSocketHost.ResolveDiscoveryGrant(store, token, "agent", 1, 123));
        Assert.Throws<UnauthorizedAccessException>(() => KernelSdkSocketHost.ResolveDiscoveryGrant(store, token, "other", 1, 123));
        Assert.Throws<UnauthorizedAccessException>(() => KernelSdkSocketHost.ResolveDiscoveryGrant(store, token, "agent", 2, 123));
        Assert.Throws<UnauthorizedAccessException>(() => KernelSdkSocketHost.ResolveDiscoveryGrant(store, token, "agent", 1, 124));
        foreach (var invalid in new[] { grant with { Writable = true }, grant with { IsDirectory = false }, grant with { ExpiresAtMs = 1 } })
        {
            var denied = store.Issue(invalid);
            Assert.Throws<UnauthorizedAccessException>(() => KernelSdkSocketHost.ResolveDiscoveryGrant(store, denied, "agent", 1, 123));
        }
    }

    /// <summary>
    /// 执行并发重复请求和版本变更, 验证取消请求不等于取消完成且只读重试只领取一次
    /// </summary>
    /// <returns>私有临时运维库内的事务与投影检查任务</returns>
    [Fact]
    public async Task McpTaskOperationsCommitExactlyOneRetryAndRespectVersions()
    {
        var (_, core, secrets, db, ai, audit, _) = await CreateMigratedStoresAsync("mcp-task-actions");
        await using var coreLifetime = core;
        await using var secretsLifetime = secrets;
        await using var opsLifetime = db;
        await using var aiLifetime = ai;
        using var auditLifetime = audit;
        const string app = "mistyberry-agent";
        const string probe = "mistyberry-agent:workspace-check-0123456789abcdef0123456789abcdef";
        await db.ExecuteWriteAsync("""
            INSERT INTO sdk_app_tasks(account_id,app_id,task_id,title,message,status,cancellable,created_at_ms,updated_at_ms)
            VALUES (1,'mistyberry-agent','run','secret','secret','running',1,1,100),
                   (2,'mistyberry-agent','run','secret','secret','running',1,1,100),
                   (1,'mistyberry-agent','unsafe','secret','secret','failed',0,1,100),
                   (1,'mistyberry-agent',$probe,'secret','secret','failed',0,1,100)
            """, p => p.AddWithValue("$probe", probe));
        var before = await McpTaskOperations.GetAsync(db, app, 1, "run", default);
        Assert.DoesNotContain("secret", before.ToJsonString());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => McpTaskOperations.GetAsync(db, "other", 1, "run", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => McpTaskOperations.GetAsync(db, app, 3, "run", default));
        var cancel = new McpToolCall("tasks.cancel", 1, "ticket", "batch", new JsonObject
        {
            ["taskId"] = "run", ["operationId"] = Guid.NewGuid().ToString("N"), ["expectedUpdatedAtMs"] = 100L
        }, new McpTicketScopeConfig());
        var stale = cancel with { Arguments = cancel.Arguments.DeepClone().AsObject() };
        stale.Arguments["expectedUpdatedAtMs"] = 99L;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => McpTaskOperations.ClaimAsync(db, app, stale, default));
        var cancellations = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => McpTaskOperations.ClaimAsync(db, app, cancel, default)));
        Assert.All(cancellations, item => Assert.Equal(("run", false), item));
        var after = await McpTaskOperations.GetAsync(db, app, 1, "run", default);
        Assert.True(after["cancelRequested"]!.GetValue<bool>());
        Assert.Equal("running", after["status"]!.GetValue<string>());
        Assert.False((await McpTaskOperations.GetAsync(db, app, 2, "run", default))["cancelRequested"]!.GetValue<bool>());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => McpTaskOperations.ClaimAsync(db, app, stale, default));
        var retry = new McpToolCall("tasks.retry", 1, "ticket2", "batch", new JsonObject
        {
            ["taskId"] = "unsafe", ["operationId"] = Guid.NewGuid().ToString("N"), ["expectedUpdatedAtMs"] = 100L
        }, new McpTicketScopeConfig());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => McpTaskOperations.ClaimAsync(db, app, retry, default));
        retry.Arguments["taskId"] = probe;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => McpTaskOperations.ClaimAsync(db, app, retry with { Account = 2 }, default));
        var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => McpTaskOperations.ClaimAsync(db, app, retry, default)));
        var dispatched = Assert.Single(claims, item => item.Dispatch);
        Assert.NotEqual(probe, dispatched.Result);
        Assert.All(claims, item => Assert.Equal(dispatched.Result, item.Result));
        var old = await McpTaskOperations.GetAsync(db, app, 1, probe, default);
        Assert.Equal("failed", old["status"]!.GetValue<string>());
        var next = await McpTaskOperations.GetAsync(db, app, 1, dispatched.Result, default);
        Assert.Equal("running", next["status"]!.GetValue<string>());
        retry.Arguments["operationId"] = Guid.NewGuid().ToString("N");
        retry.Arguments["expectedUpdatedAtMs"] = old["updatedAtMs"]!.GetValue<long>();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => McpTaskOperations.ClaimAsync(db, app, retry, default));
        Assert.Equal(2, await db.QueryScalarInt64Async("SELECT count(*) FROM mcp_task_operations"));
    }
}
