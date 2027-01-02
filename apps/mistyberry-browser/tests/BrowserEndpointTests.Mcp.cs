using System.Net.WebSockets;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk.Testing;
using MistyBerry.Browser.Server;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 使用内核转发契约验证主脑观察, 指纹复核, 人工接管和同屏输入
/// </summary>
public sealed partial class BrowserEndpointTests
{
    /// <summary>
    /// 构造绑定指定仓与活动会话的匿名观察请求
    /// </summary>
    /// <param name="profile">账号名下的匿名会话仓</param>
    /// <param name="id">已运行会话的标识</param>
    /// <param name="action">观察动作, 默认读取语义树</param>
    /// <returns>内核转发的请求体</returns>
    private static JsonObject Observe(string profile, string id, string action = "snapshot") => new()
    {
        ["sessionId"] = id, ["profileId"] = profile, ["profileKind"] = "anonymous", ["action"] = action,
    };

    /// <summary>
    /// 为刚刚观察到的元素生成交互输入, 默认不携带治理批准
    /// </summary>
    /// <param name="id">目标会话标识</param>
    /// <param name="node">观察结果中具有引用编号和摘要的节点</param>
    /// <param name="action">需要执行的操作类型</param>
    /// <returns>带独立操作编号的交互请求</returns>
    private static JsonObject Interact(string id, JsonNode node, string action) => new()
    {
        ["sessionId"] = id, ["operationId"] = Guid.NewGuid().ToString("N"), ["action"] = action,
        ["refId"] = node["refId"]!.ToString(), ["expectedNodeDigest"] = node["nodeDigest"]!.ToString(),
        ["consentVerified"] = false,
    };

    /// <summary>
    /// 请求必须经过工具网关且仓类型与账号一致, 人工接管阻止所有观察和交互直至用户主动解除
    /// </summary>
    /// <returns>隐私幕布开启, 拒绝和恢复的验证任务</returns>
    [Fact]
    public async Task PrivacyCurtainBlocksAllMindAccessUntilHumanRelease()
    {
        var profile = await ProfileAsync();
        var id = await StartAsync(profile, "collaboration");
        var observe = Observe(profile, id);
        var direct = await RequestAsync("/mcp-service/observe", observe, 403);
        Assert.Equal("mcp_dispatch_required", direct["code"]!.ToString());
        await RequestAsync("/mcp-service/observe", observe, 404, Other, dispatch: true);
        await RequestAsync("/mcp-service/observe", Observe("missing", id), 404, dispatch: true);
        var wrongKind = Observe(profile, id);
        wrongKind["profileKind"] = "authenticated";
        var mismatch = await RequestAsync("/mcp-service/observe", wrongKind, 400, dispatch: true);
        Assert.Equal("profile_kind_mismatch", mismatch["code"]!.ToString());
        var snapshot = await RequestAsync("/mcp-service/observe", observe, dispatch: true);
        Assert.Contains("<untrusted_web_data", snapshot["snapshot"]!.ToString());
        var command = Interact(id, snapshot["refs"]![1]!, "type");
        command["text"] = "not-entered";
        var takeover = await RequestAsync("/mcp-service/takeover", new JsonObject
        {
            ["sessionId"] = id, ["reason"] = "Human sign-in",
        }, dispatch: true);
        Assert.True(takeover["takeoverActive"]!.GetValue<bool>());
        Assert.Single(_sdk.SentNotifications);
        foreach (var action in new[] { "navigate", "snapshot", "screenshot" })
        {
            var body = Observe(profile, id, action);
            body["url"] = "https://docs.mistyberry.test/blocked";
            var denied = await RequestAsync("/mcp-service/observe", body, 423, dispatch: true);
            Assert.Equal("privacy_curtain_active", denied["code"]!.ToString());
            Assert.False(denied.ContainsKey("snapshot"));
            Assert.False(denied.ContainsKey("screenshotBase64"));
        }
        observe.Remove("sessionId");
        await RequestAsync("/mcp-service/observe", observe, 423, dispatch: true);
        var blocked = await RequestAsync("/mcp-service/interact", command, 423, dispatch: true);
        Assert.Equal("privacy_curtain_active", blocked["code"]!.ToString());
        Assert.Empty(_cdp.InsertedTexts);
        var released = await RequestAsync($"/sessions/{id}/takeover", new JsonObject { ["active"] = false });
        Assert.False(released["takeoverActive"]!.GetValue<bool>());
        await RequestAsync("/mcp-service/interact", command, 409, dispatch: true);
        var capture = await RequestAsync("/mcp-service/observe", Observe(profile, id, "screenshot"), dispatch: true);
        Assert.NotEmpty(Convert.FromBase64String(capture["screenshotBase64"]!.ToString()));
        Assert.Equal("https://docs.mistyberry.test/start", capture["url"]!.ToString());
    }

    /// <summary>
    /// 伪造摘要, 遮罩变化和同名后端节点替换均不得触发输入, 目标稳定时允许写入
    /// </summary>
    /// <returns>主脑防点击劫持验证任务</returns>
    [Fact]
    public async Task InteractionRechecksDigestBackendAndHitTargetBeforeTyping()
    {
        var profile = await ProfileAsync();
        var id = await StartAsync(profile, "collaboration");
        var observe = Observe(profile, id, "navigate");
        observe["url"] = "https://docs.mistyberry.test/forms?key=private";
        var result = await RequestAsync("/mcp-service/observe", observe, dispatch: true);
        var node = result["refs"]![1]!;
        var command = Interact(id, node, "type");
        command["text"] = "verified";
        command["expectedNodeDigest"] = new string('0', 64);
        var mismatch = await RequestAsync("/mcp-service/interact", command, 409, dispatch: true);
        Assert.Equal("clickjacking_detected", mismatch["code"]!.ToString());
        command["expectedNodeDigest"] = node["nodeDigest"]!.ToString();
        var hits = 0;
        _cdp.HitTargetOverride = (_, _, _) => ++hits == 1;
        await RequestAsync("/mcp-service/interact", command, 409, dispatch: true);
        Assert.Equal(2, hits);
        _cdp.HitTargetOverride = null;
        var original = await _cdp.GetRawAxNodesAsync();
        _cdp.SetSimulatedAxNodes(original.Select(n => n with { BackendNodeId = n.BackendNodeId + 1 }).ToArray());
        await RequestAsync("/mcp-service/interact", command, 409, dispatch: true);
        Assert.Empty(_cdp.InsertedTexts);
        _cdp.SetSimulatedAxNodes(original);
        var success = await RequestAsync("/mcp-service/interact", command, dispatch: true);
        Assert.Equal("ok", success["status"]!.ToString());
        Assert.Equal(command["operationId"]!.ToString(), success["operationId"]!.ToString());
        Assert.Equal("verified", Assert.Single(_cdp.InsertedTexts));
        Assert.DoesNotContain("private", Assert.Single(_sdk.AuditEntries).Target);
    }

    /// <summary>
    /// 本地识别的敏感控件拒绝仅带编号的请求, 只有网关核销的匹配审批才可提交
    /// </summary>
    /// <returns>治理标记与请求通道联合验证任务</returns>
    [Fact]
    public async Task SensitiveClickRequiresKernelApprovalAndCannotUsePlainProxy()
    {
        var profile = await ProfileAsync();
        var id = await StartAsync(profile, "collaboration");
        _cdp.SetSimulatedAxNodes([new RawAxNodeInput("pay", "button", "Delete", null, 1, 1, 80, 20, false, false, false, 301)]);
        var result = await RequestAsync("/mcp-service/observe", Observe(profile, id), dispatch: true);
        var command = Interact(id, result["refs"]![0]!, "click");
        command["consentId"] = "42";
        var refused = await RequestAsync("/mcp-service/interact", command, 403, dispatch: true);
        Assert.Equal("sensitive_approval_required", refused["code"]!.ToString());
        command["action"] = "submit_sensitive";
        command["consentVerified"] = true;
        await RequestAsync("/mcp-service/interact", command, 403);
        Assert.Empty(_sdk.AuditEntries);
        var accepted = await RequestAsync("/mcp-service/interact", command, dispatch: true);
        Assert.Equal("ok", accepted["status"]!.ToString());
        Assert.Single(_sdk.AuditEntries);
    }

    /// <summary>
    /// 通过真实 WebSocket 接收状态与图像, 传递缩放和用户输入后验证自动接管阻断观察
    /// </summary>
    /// <param name="input">桌面发送的鼠标, 键盘或输入法消息</param>
    /// <returns>同屏握手和帧往返任务, 最多等待十秒</returns>
    [Theory]
    [InlineData("""{"type":"mouse","eventType":"mousePressed","x":5,"y":6,"button":"left"}""")]
    [InlineData("""{"type":"key","eventType":"keyDown","key":"a","code":"KeyA","keyCode":65}""")]
    [InlineData("""{"type":"ime","text":"测试"}""")]
    public async Task ViewportStreamSendsBinaryFramesAndTurnsHumanInputIntoTakeover(string input)
    {
        var profile = await ProfileAsync();
        var id = await StartAsync(profile, "collaboration");
        await RequestAsync("/mcp-service/observe", Observe(profile, id), dispatch: true);
        var path = "/_stream/sessions/" + id;
        await RequestAsync(path, status: 400);
        using var socket = new ClientWebSocket();
        using var request = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Get, path), Caller);
        foreach (var pair in request.Headers)
        {
            socket.Options.SetRequestHeader(pair.Key, pair.Value.Single());
        }
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = deadline.Token;
        await socket.ConnectAsync(new UriBuilder(_http.BaseAddress!) { Scheme = "ws", Path = path }.Uri, ct);
        var first = await ReadTextFrameAsync(socket, ct);
        Assert.Equal("session", first["type"]!.ToString());
        Assert.True(first["session"]!["mindActive"]!.GetValue<bool>());
        var buffer = new byte[8192];
        var image = await socket.ReceiveAsync(buffer.AsMemory(), ct);
        Assert.Equal(WebSocketMessageType.Binary, image.MessageType);
        Assert.True(image.Count > 0);
        await socket.SendAsync("""{"type":"viewport","width":920,"height":620}"""u8.ToArray(), WebSocketMessageType.Text, true, ct);
        var resized = await ReadTextFrameAsync(socket, ct);
        Assert.Equal(920, resized["session"]!["viewportWidth"]!.GetValue<int>());
        await socket.SendAsync(System.Text.Encoding.UTF8.GetBytes(input),
            WebSocketMessageType.Text, true, ct);
        var manual = await ReadTextFrameAsync(socket, ct);
        Assert.True(manual["session"]!["takeoverActive"]!.GetValue<bool>());
        await RequestAsync("/mcp-service/observe", Observe(profile, id), 423, dispatch: true);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", ct);
    }

    /// <summary>
    /// 跳过同屏画面并合并分片, 返回下一条完整的文本消息
    /// </summary>
    /// <param name="socket">已建立的桌面连接</param>
    /// <param name="ct">用例总超时令牌</param>
    /// <returns>从文本帧解析的消息对象</returns>
    private static async Task<JsonObject> ReadTextFrameAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[65536];
        while (true)
        {
            var size = 0;
            ValueWebSocketReceiveResult frame;
            do
            {
                frame = await socket.ReceiveAsync(buffer.AsMemory(size), ct);
                Assert.NotEqual(WebSocketMessageType.Close, frame.MessageType);
                size += frame.Count;
            }
            while (!frame.EndOfMessage);
            if (frame.MessageType == WebSocketMessageType.Text)
            {
                return JsonNode.Parse(buffer.AsSpan(0, size))!.AsObject();
            }
        }
    }
}
