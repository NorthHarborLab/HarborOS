using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.HostBridge.Disks;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证受限工具的静态输入, 跨应用投递和拒绝交付规则
/// </summary>
public sealed partial class KernelBusMcpAndSdkTests
{
    /// <summary>
    /// 只提供两种合成宿主快照, 测试不得向真实宿主请求资源
    /// </summary>
    private sealed class McpReadOnlyBridge : IMistyBerryHostBridge
    {
        /// <summary>
        /// 在隔离内核内模拟在线特权桥接
        /// </summary>
        public bool IsSocketPresent => true;

        /// <summary>
        /// 返回合成守护进程状态
        /// </summary>
        /// <param name="cancellationToken">测试退出信号</param>
        /// <returns>模拟的在线状态</returns>
        public Task<HostAgentStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new HostAgentStatus("0.1.0", 42, 0, "Linux", 1000));

        /// <summary>
        /// 仅接受受控的存储拓扑与服务列表读取请求
        /// </summary>
        /// <typeparam name="TResult">固定的宿主返回契约</typeparam>
        /// <param name="operation">桥接方法</param>
        /// <param name="payloadJson">可选输入</param>
        /// <param name="resultTypeInfo">响应类型的源生成描述</param>
        /// <param name="cancellationToken">内核停止信号</param>
        /// <returns>带不可交付哨兵值的合成摘要</returns>
        public Task<TResult> InvokeAsync<TResult>(string operation, string? payloadJson, JsonTypeInfo<TResult> resultTypeInfo,
            CancellationToken cancellationToken = default)
        {
            object result = operation switch
            {
                "host.disks.topology" => new HostStorageTopologySnapshot(true, true, "private-topology", "private-boot", "now",
                    null, new HostDiskToolCapabilities(true, true, true, true, true, true, true, true, true, true,
                        true, true, true, true, true, true, true, true, true, true), [], [], [], []),
                "host.services.list" => new HostServiceEntry[]
                {
                    new("demo.service", "loaded", "active", "running", "private-description", "enabled")
                },
                _ => throw new InvalidOperationException(operation)
            };
            return Task.FromResult((TResult)result);
        }
    }

    /// <summary>
    /// 生成面向单个固定工具的短期授权, 由真实 SDK 序列化并调用
    /// </summary>
    /// <param name="name">目录中的显式工具名</param>
    /// <param name="args">精确绑定的 JSON 参数</param>
    /// <returns>签发一次性前台工具票的请求</returns>
    private static MistyBerrySdkMcpTicketIssueRequest SingleCall(string name, JsonObject args)
    {
        var scope = new JsonObject { ["purpose"] = name, ["argumentDigest"] = McpArgumentDigest.Compute(args) };
        if (name == "events.publish")
        {
            scope["allowedTopics"] = new JsonArray("demo.*");
        }
        return new MistyBerrySdkMcpTicketIssueRequest("test-task", [name], scope.ToJsonString(), 1, 60);
    }

    /// <summary>
    /// 通过同一在途账号与真实 SDK 套接字验证六个系统工具, 仅信任有效的缓存索引
    /// </summary>
    /// <param name="sdk">隔离应用客户端</param>
    /// <param name="core">本用例独占的核心数据库</param>
    /// <param name="app">调用应用</param>
    /// <returns>工具发现, 成功和撤销后拒绝的验证任务</returns>
    private static async Task VerifyMcpSystemToolsAsync(MistyBerryKernelSdkClient sdk, SqliteDatabase core, string app)
    {
        foreach (var provider in new[] { "host-services", "host-disks", "mistyberry-store" })
        {
            await core.ExecuteWriteAsync("""
                INSERT OR IGNORE INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,manifest_json,installed_at_ms,updated_at_ms)
                VALUES($id,'test','1.0.0',1,0,'test','{}',1,1)
                """, p => p.AddWithValue("$id", provider));
        }
        await core.ExecuteWriteAsync("""
            INSERT INTO trusted_publishers(key_id,name,public_key_pem,created_at_ms) VALUES('mcp-demo','test','test',1);
            INSERT INTO package_sources(id,name,kind,url,enabled,created_at_ms,updated_at_ms,index_key_id,cached_index_json)
            VALUES('mcp-demo','Example','remote','https://example.invalid/',1,1,1,'mcp-demo',
              json_object('expiresAtMs',9999999999999,'indexDigest','ok','packages',json_array(
                json_object('appId',$id,'version','2.0.0','publisherKeyId','mcp-demo','sha256',lower(hex(zeroblob(32)))))));
            """, p => p.AddWithValue("$id", app));
        var args = new JsonObject { ["appId"] = app };
        var methods = new (string Name, JsonObject Args, string Expected)[]
        {
            ("host.storage", new(), "capacityBytes"),
            ("host.services", new JsonObject { ["unit"] = "demo.service" }, "running"),
            ("host.pressure", new(), "paused"),
            ("packages.list", new(), "items"),
            ("packages.inspect", args, app),
            ("packages.checkUpdates", args, "2.0.0")
        };
        foreach (var (name, input, expected) in methods)
        {
            var ticket = await sdk.IssueMcpTicketAsync(SingleCall(name, input));
            Assert.Equal(name, Assert.Single((await sdk.ListMcpToolsAsync(ticket.SignedToken)).Tools).Name);
            var changed = input.DeepClone().AsObject();
            changed["unexpected"] = true;
            await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdk.CallMcpToolAsync(ticket.SignedToken, name, changed));
            var result = await sdk.CallMcpToolAsync(ticket.SignedToken, name, input.DeepClone().AsObject());
            var text = Assert.Single(result.Content).Text;
            Assert.False(result.IsError, text);
            Assert.Contains(expected, text);
            Assert.DoesNotContain("private-", text);
            await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdk.CallMcpToolAsync(ticket.SignedToken, name, input.DeepClone().AsObject()));
        }
        await core.ExecuteWriteAsync("""
            UPDATE package_sources SET cached_index_json=json_set(cached_index_json,'$.expiresAtMs',1) WHERE id='mcp-demo'
            """);
        var expired = await sdk.IssueMcpTicketAsync(SingleCall("packages.checkUpdates", args));
        var reply = await sdk.CallMcpToolAsync(expired.SignedToken, "packages.checkUpdates", args.DeepClone().AsObject());
        Assert.False(reply.IsError);
        Assert.DoesNotContain("2.0.0", Assert.Single(reply.Content).Text);
        var missing = await sdk.IssueMcpTicketAsync(SingleCall("host.storage", new()));
        await core.ExecuteWriteAsync("UPDATE installed_apps SET enabled=0 WHERE app_id='host-disks'");
        Assert.Empty((await sdk.ListMcpToolsAsync(missing.SignedToken)).Tools);
        Assert.True((await sdk.CallMcpToolAsync(missing.SignedToken, "host.storage", new JsonObject())).IsError);
        var publish = SingleCall("events.publish", new JsonObject
        {
            ["operationId"] = Guid.NewGuid().ToString("N"), ["topic"] = "demo.public", ["payloadJson"] = "{}"
        });
        await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdk.IssueMcpTicketAsync(publish));
        await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
            sdk.ProxySecretRequestAsync(new MistyBerrySdkSecretProxyRequest("POST", "https://example.invalid/")));
    }

    /// <summary>
    /// 目录必须唯一且与执行白名单一致, 所有新工具均拒绝通配票和重复字段
    /// </summary>
    [Fact]
    public void McpCatalogRejectsExtraneousFieldsAndPreservesArrayOrder()
    {
        Assert.Equal(44, McpToolCatalog.Entries.Select(t => t.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.NotNull(McpToolCatalog.Find("agent.tasks.create"));
        Assert.True(McpToolCatalog.Find("agent.tasks.status")!.AllowBackgroundRead);
        Assert.False(McpToolCatalog.Find("agent.tasks.create")!.AllowBackgroundRead);
        Assert.NotNull(McpToolCatalog.Find("agent.tasks.cancel"));
        Assert.NotNull(McpToolCatalog.Find("ai.quota"));
        Assert.True(McpToolCatalog.Find("ai.quota")!.AllowBackgroundRead);
        Assert.True(McpToolCatalog.Find("ai.quota")!.Reusable);
        Assert.Null(McpToolCatalog.Find("*"));
        foreach (var tool in McpToolCatalog.Entries)
        {
            var schema = JsonNode.Parse(tool.Describe().InputSchemaJson)!;
            Assert.False(schema["additionalProperties"]!.GetValue<bool>());
            Assert.Equal(tool.Fields.Length, schema["properties"]!.AsObject().Count);
            Assert.False(tool.Accepts(new JsonObject { ["unexpected"] = true }));
        }
        var original = JsonNode.Parse("""{"z":[1,2],"a":{"b":1,"c":"原始"}}""")!.AsObject();
        var reordered = JsonNode.Parse("""{"a":{"c":"原始","b":1},"z":[1,2]}""")!.AsObject();
        Assert.Equal(McpArgumentDigest.Compute(original), McpArgumentDigest.Compute(reordered));
        reordered["z"] = new JsonArray(2, 1);
        Assert.NotEqual(McpArgumentDigest.Compute(original), McpArgumentDigest.Compute(reordered));
    }

    /// <summary>
    /// 真实票据并发消费只允许一次, 在处理器返回前撤销则拒绝交付, 事件重试不重复广播
    /// </summary>
    /// <returns>原子消费, 事后核权和事件去重的验证任务</returns>
    [Fact]
    public async Task McpSingleUseAndRevocationAreEnforcedAtDelivery()
    {
        var (opts, core, secrets, ops, ai, audit, vault) = await CreateMigratedStoresAsync("mcp-boundaries");
        await using var c = core;
        await using var s = secrets;
        await using var o = ops;
        await using var a = ai;
        using var log = audit;
        using var client = new HttpClient();
        var tickets = new McpTicketManager(ops, RandomNumberGenerator.GetBytes(32));
        var bus = new KernelEventBus(ops);
        var gateway = new McpStaticGateway(tickets, bus, new SentinelSecretProxy(vault, client), ops, audit);
        var args = new JsonObject { ["appId"] = "example" };
        var request = SingleCall("packages.inspect", args);
        var ticket = await tickets.IssueTicketAsync("test-app", 8, request, binding: "trace");
        var stale = ticket.SignedToken.Replace("hmt2.", "hmt1.", StringComparison.Ordinal);
        Assert.False((await tickets.InspectTicketAsync(stale, "test-app", binding: "trace")).Allowed);
        Assert.False((await tickets.InspectTicketAsync(ticket.SignedToken, "test-app", binding: "another")).Allowed);
        var changed = new JsonObject { ["appId"] = "other" };
        var denied = await tickets.ValidateAndConsumeAsync(ticket.SignedToken, "test-app", "packages.inspect", changed, binding: "trace");
        Assert.Equal("ticket_scope_denied", denied.ErrorCode);
        var attempts = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            tickets.ValidateAndConsumeAsync(ticket.SignedToken, "test-app", "packages.inspect", args, binding: "trace")));
        Assert.Single(attempts, result => result.Allowed);

        var next = await tickets.IssueTicketAsync("test-app", 8, request);
        var dispatch = new McpDispatch("", (_, _, _) => Task.FromResult(true), async (call, ct) =>
        {
            Assert.True(await tickets.RevokeTicketAsync(call.TicketId, "test-app", ct, call.Account));
            return """{"private":"must-not-be-delivered"}""";
        }, (_, _, _) => throw new InvalidOperationException());
        var reply = await gateway.HandleRpcAsync(new MistyBerrySdkMcpRpcRequest("2.0", "id", "tools/call",
            new JsonObject { ["name"] = "packages.inspect", ["arguments"] = args }), next.SignedToken, "test-app",
            _ => throw new InvalidOperationException(), opts.WorkspaceDirectory, dispatch: dispatch, callerAccount: 8);
        Assert.DoesNotContain("must-not-be-delivered", reply.Result!.ToJsonString());
        Assert.Contains("access_denied", reply.Result!.ToJsonString());

        var input = new MistyBerrySdkEventPublishRequest("demo.test", "{}");
        var op = Guid.NewGuid().ToString("N");
        var published = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            bus.PublishAsync("test-app", input, 8, operationId: op, digest: "test-digest")));
        Assert.Single(published.Distinct());
        Assert.Single((await bus.PollAsync("demo.test", 0, 10, callerAccountId: 8)).Items);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            bus.PublishAsync("test-app", input, 8, operationId: op, digest: "changed"));
    }
}
