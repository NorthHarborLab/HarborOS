using System.Net;
using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 校验多目标延迟测试与订阅合并过程的错误隔离和并发一致性
/// </summary>
public sealed class LadderBatchTests
{
    /// <summary>
    /// 仅在内存模拟一个可用节点和一个未发布节点, 同时核对固定 HTTPS 测试请求
    /// </summary>
    /// <param name="first">可测节点的稳定标识</param>
    private sealed class DelayEndpoint(string first) : HttpMessageHandler
    {
        /// <summary>
        /// 测试方主动放行首项, 以便在挂起期间检查并发情况
        /// </summary>
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// 本次测试已经到达的有效请求数量
        /// </summary>
        public int Count { get; private set; }

        /// <summary>
        /// 返回预置结果以模拟实际连接与未发布时的状态码
        /// </summary>
        /// <param name="request">发送给本地核心的固定请求</param>
        /// <param name="cancellationToken">测试取消令牌</param>
        /// <returns>模拟的延迟报告</returns>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Contains(Uri.EscapeDataString(LadderNodeHealth.TestUrl), request.RequestUri!.Query);
            Assert.Contains("expected=204", request.RequestUri.Query);
            var success = request.RequestUri.AbsolutePath == $"/proxies/{first}/delay";
            Count++;
            if (success)
            {
                await Release.Task.WaitAsync(cancellationToken);
            }

            return new HttpResponseMessage(success ? HttpStatusCode.OK : HttpStatusCode.NotFound)
            {
                Content = new StringContent("""{"delay":42}""")
            };
        }
    }

    /// <summary>
    /// 首项完成后才开始下一次测速, 后续失败保留已测速结果且不探测未导入节点
    /// </summary>
    /// <returns>离线模拟请求并检查各项结果的任务</returns>
    [Fact]
    public async Task ReturnsPerNodeOutcomes()
    {
        var nodes = LadderLogic.ParseNodes("trojan://a@a.test:443\ntrojan://b@b.test:443", "").Imported;
        var profile = LadderStore.DefaultProfile() with { Nodes = nodes };
        var endpoint = new DelayEndpoint(nodes[0].Id);
        using var client = new HttpClient(endpoint);
        var request = new LadderBatchRequest(0, [nodes[0].Id, nodes[1].Id, Guid.NewGuid().ToString("N")]);
        var running = LadderBatch.TestAsync(request, profile, client, default);
        Assert.Equal(1, endpoint.Count);
        endpoint.Release.SetResult();
        var result = await running;
        Assert.Equal(2, endpoint.Count);
        Assert.Equal(42, result.Items[0].Value);
        Assert.Equal("unpublished", result.Items[1].Error);
        Assert.Equal("missing", result.Items[2].Error);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            LadderBatch.TestAsync(new LadderBatchRequest(0, [nodes[0].Id, nodes[0].Id]), profile, client, default));
    }

    /// <summary>
    /// 验证订阅失败时保留原数据, 轮转地址复用标识, 撤回成员保留停用占位且并发编辑不会被覆盖
    /// </summary>
    /// <returns>使用临时私库完成模拟刷新与并发编辑的任务</returns>
    [Fact]
    public async Task RefreshPreservesBindingsAndConcurrentEdits()
    {
        var root = Directory.CreateTempSubdirectory("ladder-batch-");
        try
        {
            using var store = new LadderStore(root.FullName);
            await store.InitializeAsync(default);
            var a = Guid.NewGuid().ToString("N");
            var b = Guid.NewGuid().ToString("N");
            var nodes = LadderLogic.ParseNodes("trojan://a@a.test:443#A\ntrojan://b@b.test:443#B", a).Imported;
            var originalB = LadderLogic.ParseNodes("trojan://c@c.test:443#C", b).Imported.Single();
            var original = LadderStore.DefaultProfile();
            var current = await store.SaveProfileAsync(0, original with
            {
                Nodes = [.. nodes, originalB],
                Policy = original.Policy with { Groups = [new LadderGroupDto("Auto", "url-test", [nodes[0].Id, nodes[1].Id])] },
                Subscriptions = [new(a, "A", 24, "yesterday", "", Url: "https://a.test/"), new(b, "B", 0, "yesterday", "", Url: "https://b.test/")]
            }, default);
            var result = await LadderBatch.RefreshAsync(new(current.Version, [a, b]), store,
                (uri, _) => Task.FromResult(uri == "https://a.test/" ? "trojan://new@new.test:443#A\nunsupported://private" : "empty"), default);
            Assert.Equal(current.Version + 1, result.Version);
            Assert.Equal("invalid", result.Items[1].Error);
            var saved = await store.ReadProfileAsync(default);
            Assert.Equal("new.test", saved.Nodes.Single(n => n.Id == nodes[0].Id).Server);
            Assert.False(saved.Nodes.Single(n => n.Id == nodes[1].Id).Available);
            Assert.Null(saved.Nodes.Single(n => n.Id == nodes[1].Id).RawUri);
            Assert.Equal(originalB, saved.Nodes.Single(n => n.Id == originalB.Id));
            Assert.Equal(current.Subscriptions[1], saved.Subscriptions[1]);
            Assert.Equal("", saved.Subscriptions[0].Report!.Skipped.Single().Name);
            var conflict = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                LadderBatch.RefreshAsync(new(saved.Version, [a]), store, async (_, ct) =>
                {
                    await store.SaveProfileAsync(saved.Version, saved with { Sources = new() { ["edited"] = "yes" } }, ct);
                    return "trojan://again@another.test:443#A";
                }, default));
            Assert.Equal("ladder_conflict", conflict.Message);
            Assert.Equal("yes", (await store.ReadProfileAsync(default)).Sources["edited"]);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 锁定节点跟随本订阅内唯一原名换址, 删除来源后不能由另一订阅的同名节点接替
    /// </summary>
    /// <returns>用临时数据库验证真实刷新, 编译和试算路径的任务</returns>
    [Fact]
    public async Task LockedBindingFollowsUniqueNameOnlyWithinItsOriginalSubscription()
    {
        var root = Directory.CreateTempSubdirectory("ladder-locked-");
        try
        {
            using var store = new LadderStore(root.FullName);
            await store.InitializeAsync(default);
            var a = Guid.NewGuid().ToString("N");
            var b = Guid.NewGuid().ToString("N");
            var pin = LadderLogic.ParseNodes("trojan://one@pinned.test:443#A", a).Imported.Single();
            var original = LadderStore.DefaultProfile();
            var current = await store.SaveProfileAsync(0, original with
            {
                Nodes = [pin],
                Policy = original.Policy with
                {
                    Settings = original.Policy.Settings with { AllFailed = "direct" },
                    Bindings = [new("locked", "client", pin.Id, Fallback: "locked")],
                    Groups = [new("Auto", "url-test", [pin.Id])]
                },
                Subscriptions = [new(a, "A", 24, "", "", Url: "https://a.test/"), new(b, "B", 24, "", "", Url: "https://b.test/")]
            }, default);
            await LadderBatch.RefreshAsync(new(current.Version, [a, b]), store, (uri, _) =>
                Task.FromResult(uri == "https://a.test/" ? "trojan://two@other.test:443#A" : "trojan://one@pinned.test:443#A"), default);
            var refreshed = await store.ReadProfileAsync(default);
            var moved = refreshed.Nodes.Single(n => n.Id == pin.Id);
            Assert.True(moved.Available);
            Assert.Equal("other.test", moved.Server);
            Assert.Equal(a, moved.Subscription);
            Assert.Equal(2, refreshed.Nodes.Length);
            var policy = LadderMappers.ToEnginePolicy(refreshed.Policy);
            var probe = new LadderProbe("client", "example.org", "", "", 443, "TCP", "");
            Assert.Equal(pin.Id, LadderPolicyEvaluator.Evaluate(policy,
                refreshed.Nodes.Select(LadderMappers.ToEngineNode).ToArray(), probe).Outbound);
            var engine = refreshed.Nodes.Where(n => n.Subscription != a).Select(LadderMappers.ToEngineNode).ToArray();
            var config = LadderPolicyCompiler.Compile(new LadderRequest("preview", refreshed.Version, "", "", policy, engine));
            Assert.Contains(config["rules"]!.AsArray(), rule => rule!.ToString() == "PROCESS-NAME,client,REJECT");
            Assert.Equal("REJECT", LadderPolicyEvaluator.Evaluate(policy, engine, probe).Outbound);

            await LadderBatch.RefreshAsync(new(refreshed.Version, [a]), store,
                (_, _) => Task.FromResult("trojan://new@other.test:443#Changed"), default);
            var restored = await store.ReadProfileAsync(default);
            var recovered = restored.Nodes.Single(n => n.Id == pin.Id);
            Assert.True(recovered.Available);
            Assert.Equal("Changed", recovered.Name);
            Assert.Equal(pin.Id, LadderPolicyEvaluator.Evaluate(policy, restored.Nodes.Select(LadderMappers.ToEngineNode).ToArray(), probe).Outbound);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 同名来源中有一条精确匹配时, 余下的同名新地址不能继承另一节点的锁定或别名
    /// </summary>
    /// <returns>使用隔离数据库检查历史占位和新标识的任务</returns>
    [Fact]
    public async Task DuplicateNamesAreNeverMatchedByElimination()
    {
        var root = Directory.CreateTempSubdirectory("ladder-duplicate-");
        try
        {
            using var store = new LadderStore(root.FullName);
            await store.InitializeAsync(default);
            var source = Guid.NewGuid().ToString("N");
            var nodes = LadderLogic.ParseNodes("trojan://one@one.test:443#X\ntrojan://two@two.test:443#X", source).Imported;
            var profile = LadderStore.DefaultProfile();
            await store.SaveProfileAsync(0, profile with
            {
                Nodes = nodes,
                Policy = profile.Policy with { Bindings = [new("pin", "app", nodes[1].Id, Fallback: "locked")] },
                Subscriptions = [new(source, "demo", 1, "", "", Url: "https://demo.test/")]
            }, default);
            await store.SetAliasAsync(new(1, nodes[1].Id, "别名"), default);
            await LadderBatch.RefreshAsync(new(1, [source]), store, (_, _) =>
                Task.FromResult("trojan://one@one.test:443#X\ntrojan://new@new.test:443#X"), default);
            var saved = await store.ReadProfileAsync(default);
            Assert.True(saved.Nodes.Single(n => n.Id == nodes[0].Id).Available);
            Assert.False(saved.Nodes.Single(n => n.Id == nodes[1].Id).Available);
            var added = saved.Nodes.Single(n => n.Server == "new.test");
            Assert.NotEqual(nodes[1].Id, added.Id);
            Assert.Null(added.Alias);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 确认订阅只允许公网地址, 含凭据或非安全协议的链接在发出请求前失败
    /// </summary>
    /// <returns>无外部网络访问的校验任务</returns>
    [Fact]
    public async Task RefusesLocalOrCredentialBearingUrls()
    {
        foreach (var url in new[] { "http://example.test", "https://user:password@example.test", "https://127.0.0.1/",
            "https://169.254.169.254/", "https://[::1]/", "https://10.1.1.1/", "https://192.168.1.1/", "https://198.18.0.1/" })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => LadderSubscriptionSource.DownloadAsync(url, default));
        }
    }

    /// <summary>
    /// 订阅刷新下线未引用的节点时, 仍保留已有累计流量记录的节点脱敏元数据且不清理其标识
    /// </summary>
    /// <returns>使用隔离数据库验证历史流量节点保留的任务</returns>
    [Fact]
    public async Task RefreshRetainsUnreferencedNodesWithRecordedTraffic()
    {
        var root = Directory.CreateTempSubdirectory("ladder-metered-");
        try
        {
            using var store = new LadderStore(root.FullName);
            await store.InitializeAsync(default);
            var source = Guid.NewGuid().ToString("N");
            var nodes = LadderLogic.ParseNodes("trojan://one@one.test:443#A\ntrojan://two@two.test:443#B", source).Imported;
            var profile = LadderStore.DefaultProfile();
            await store.SaveProfileAsync(0, profile with
            {
                Nodes = nodes,
                Subscriptions = [new(source, "demo", 1, "", "", Url: "https://demo.test/")]
            }, default);

            var metered = new HashSet<string>(StringComparer.Ordinal) { nodes[1].Id };
            await LadderBatch.RefreshAsync(new(1, [source]), store,
                (_, _) => Task.FromResult("trojan://one@one.test:443#A"), default, metered);
            var saved = await store.ReadProfileAsync(default);
            Assert.True(saved.Nodes.Single(n => n.Id == nodes[0].Id).Available);
            var retained = saved.Nodes.Single(n => n.Id == nodes[1].Id);
            Assert.False(retained.Available);
            Assert.Null(retained.RawUri);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
