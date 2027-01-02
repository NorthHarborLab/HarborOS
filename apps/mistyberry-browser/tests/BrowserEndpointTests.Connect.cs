using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.AppSdk.Testing;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 使用真实前台 WebSocket 验证配对, 多浏览器和逐页授权
/// </summary>
public sealed partial class BrowserEndpointTests
{
    /// <summary>
    /// 按已验证账号读取前台目标目录
    /// </summary>
    /// <param name="caller">测试账号</param>
    /// <returns>目标列表</returns>
    private async Task<JsonArray> TargetsAsync(MistyBerryCallerIdentity caller)
    {
        using var request = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
            new HttpRequestMessage(HttpMethod.Get, "/mcp-service/targets"), caller);
        using var response = await _http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsArray();
    }

    /// <summary>
    /// 建立已登录桌面与本机扩展的连接并发布初始授权
    /// </summary>
    /// <param name="name">设备显示名</param>
    /// <param name="mode">页面权限</param>
    /// <param name="ct">最大测试时间</param>
    /// <returns>连接与随机文档编号</returns>
    private async Task<(ClientWebSocket Client, string Id)> PairAsync(string name, string mode, CancellationToken ct)
    {
        const string path = "/_stream/connect";
        var socket = new ClientWebSocket();
        using var request = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Get, path), Caller);
        foreach (var pair in request.Headers)
        {
            socket.Options.SetRequestHeader(pair.Key, pair.Value.Single());
        }
        await socket.ConnectAsync(new UriBuilder(_http.BaseAddress!) { Scheme = "ws", Path = path }.Uri, ct);
        await socket.SendAsync(Encoding.UTF8.GetBytes($$"""{"kind":"hello","name":"{{name}}"}"""), WebSocketMessageType.Text, true, ct);
        Assert.Equal("ready", (await ReadTextFrameAsync(socket, ct))["kind"]?.ToString());
        await socket.SendAsync(Encoding.UTF8.GetBytes($$"""{"kind":"state","mode":"{{mode}}","generation":1}"""),
            WebSocketMessageType.Text, true, ct);
        while (true)
        {
            var entry = (await TargetsAsync(Caller)).FirstOrDefault(x => x!["name"]?.ToString() == name);
            if (entry is not null)
            {
                return (socket, entry["id"]!.ToString());
            }
            await Task.Delay(10, ct);
        }
    }

    /// <summary>
    /// 两个设备各自授权, 只能按目标派发, 接管和换页后旧请求失效
    /// </summary>
    /// <returns>真实套接字和模拟会话联测任务</returns>
    [Fact]
    public async Task ConnectedPagesAreExplicitAndRevokeInFlightReads()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = deadline.Token;
        await StartAsync();
        var container = await StartAsync(mode: "collaboration");
        var first = await PairAsync("one", "read", ct);
        using var reader = first.Client;
        var second = await PairAsync("two", "scroll", ct);
        using var writer = second.Client;
        var targets = await TargetsAsync(Caller);
        Assert.Equal(3, targets.Count);
        Assert.Contains(targets, x => x!["id"]!.ToString() == container);
        Assert.DoesNotContain("docs.mistyberry", targets.ToJsonString());
        Assert.Empty(await TargetsAsync(Other));
        var observe = new JsonObject
        {
            ["sessionId"] = first.Id, ["profileKind"] = "authenticated", ["profileId"] = first.Id, ["action"] = "snapshot"
        };
        await RequestAsync("/mcp-service/observe", observe, 404, Other, dispatch: true);
        observe["profileKind"] = "anonymous";
        await RequestAsync("/mcp-service/observe", observe, 404, dispatch: true);
        observe["profileKind"] = "authenticated";
        var pending = RequestAsync("/mcp-service/observe", observe, dispatch: true);
        var command = await ReadTextFrameAsync(reader, ct);
        Assert.Equal("snapshot", command["action"]!.ToString());
        Assert.Equal(1, command["generation"]!.GetValue<int>());
        await reader.SendAsync("""{"kind":"reply","id":1,"ok":true,"text":"<hello>"}"""u8.ToArray(), WebSocketMessageType.Text, true, ct);
        Assert.Contains("&lt;hello&gt;", (await pending)["snapshot"]?.ToString());
        var scroll = new JsonObject
        {
            ["sessionId"] = first.Id, ["action"] = "scroll", ["text"] = "down", ["operationId"] = Guid.NewGuid().ToString("N")
        };
        await RequestAsync("/mcp-service/interact", scroll, 404, dispatch: true);
        scroll["sessionId"] = second.Id;
        pending = RequestAsync("/mcp-service/interact", scroll, dispatch: true);
        Assert.Equal("down", (await ReadTextFrameAsync(writer, ct))["action"]!.ToString());
        await writer.SendAsync("""{"kind":"reply","id":1,"ok":true}"""u8.ToArray(), WebSocketMessageType.Text, true, ct);
        Assert.Equal("ok", (await pending)["status"]?.ToString());
        pending = RequestAsync("/mcp-service/observe", observe, 404, dispatch: true);
        _ = await ReadTextFrameAsync(reader, ct);
        await reader.SendAsync("""{"kind":"state","mode":"idle"}"""u8.ToArray(), WebSocketMessageType.Text, true, ct);
        await pending;
        await RequestAsync("/mcp-service/observe", observe, 404, dispatch: true);
        pending = RequestAsync("/mcp-service/takeover", new JsonObject { ["sessionId"] = second.Id, ["reason"] = "mine" }, dispatch: true);
        Assert.Equal("takeover", (await ReadTextFrameAsync(writer, ct))["action"]!.ToString());
        await writer.SendAsync("""{"kind":"reply","id":2,"ok":true}"""u8.ToArray(), WebSocketMessageType.Text, true, ct);
        Assert.True((await pending)["takeoverActive"]!.GetValue<bool>());
        await RequestAsync("/mcp-service/interact", scroll, 404, dispatch: true);
    }
}
