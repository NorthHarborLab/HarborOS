using System.Text.Json.Nodes;
using Xunit;

namespace MistyBerry.Mind.Tests;

/// <summary>
/// 验证主脑的多浏览器目标选择与每次操作前的目录复核
/// </summary>
public sealed partial class MindServerTests
{
    /// <summary>
    /// 显式目标可读取和滚动, 只读, 离线及受托请求不可操作其他已连接设备
    /// </summary>
    /// <returns>主脑前台接口与静态 MCP 参数验证任务</returns>
    [Fact]
    public async Task BrowserPickerNeverFallsBackToAnotherTarget()
    {
        const string id = "ext_0123456789abcdef0123456789abcdef";
        var mode = "scroll";
        _sdk.OnInvokeAppServiceAsync = (app, service, method, path, _, _) =>
        {
            Assert.Equal("mistyberry-browser", app);
            Assert.Equal("browser-mcp", service);
            Assert.Equal(HttpMethod.Get, method);
            Assert.Equal("targets", path);
            var json = $$"""
                [{"id":"{{id}}","name":"Desk","profileId":"{{id}}","profileKind":"authenticated","engine":"chrome","mode":"{{mode}}"},
                {"id":"ses_0123456789abcdef","name":"Other","profileId":"profile","profileKind":"anonymous","engine":"selkies","mode":"scroll"}]
                """;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            });
        };
        var calls = 0;
        _sdk.RegisterMcpTool("browser.observe", args =>
        {
            Assert.Equal(id, args["sessionId"]!.ToString());
            Assert.Equal(id, args["profileId"]!.ToString());
            Assert.Equal("authenticated", args["profileKind"]!.ToString());
            calls++;
            return new JsonObject
            {
                ["sessionId"] = id, ["profileId"] = id, ["profileKind"] = "authenticated",
                ["snapshot"] = "[ref=1] role=StaticText name=\"Hello &amp; world\" digest=ignored"
            }.ToJsonString();
        });
        _sdk.RegisterMcpTool("browser.interact", args =>
        {
            Assert.Equal(id, args["sessionId"]!.ToString());
            Assert.Equal("down", args["text"]!.ToString());
            calls++;
            return new JsonObject
            {
                ["sessionId"] = id, ["operationId"] = args["operationId"]!.ToString(), ["status"] = "ok"
            }.ToJsonString();
        });
        var body = new JsonObject { ["id"] = id, ["action"] = "read" };
        var read = await SendJsonAsync(HttpMethod.Post, "/browser/action", body);
        Assert.Equal("Hello & world", read["text"]?.ToString());
        body["action"] = "down";
        await SendJsonAsync(HttpMethod.Post, "/browser/action", body);
        mode = "read";
        await SendJsonAsync(HttpMethod.Post, "/browser/action", body, 409);
        mode = "paused";
        await SendJsonAsync(HttpMethod.Post, "/browser/action", body, 409);
        body["id"] = "ses_0000000000000000";
        await SendJsonAsync(HttpMethod.Post, "/browser/action", body, 409);
        await SendJsonAsync(HttpMethod.Post, "/browser/action", body, 403, delegatedToken: "test");
        Assert.Equal(2, calls);
    }
}
