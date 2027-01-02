using System.Text.Json.Nodes;
using Xunit;

namespace MistyBerry.Mind.Tests;

/// <summary>
/// 验证浏览器前台指令与普通对话, 记忆和外部网页内容的隔离
/// </summary>
public sealed partial class MindServerTests
{
    /// <summary>
    /// 不指定引擎或初始会话, 后续操作先复核匿名仓再签发独立动作票据
    /// </summary>
    /// <returns>前台接口验证任务</returns>
    [Fact]
    public async Task BrowserCommandsUseAnonymousSessionsAndKeepPagesOutOfChat()
    {
        const string id = "ses_0123456789abcdef";
        var operations = new List<string>();
        _sdk.RegisterMcpTool("browser.observe", args =>
        {
            Assert.Equal("anonymous", args["profileKind"]!.ToString());
            Assert.Equal("anon-ephemeral", args["profileId"]!.ToString());
            Assert.False(args.ContainsKey("engine"));
            operations.Add(args["action"]!.ToString());
            if (operations.Count == 1)
            {
                Assert.False(args.ContainsKey("sessionId"));
                Assert.Equal("https://example.com/?private=1", args["url"]!.ToString());
            }
            else
            {
                Assert.Equal(id, args["sessionId"]!.ToString());
            }
            return new JsonObject { ["sessionId"] = id, ["profileKind"] = "anonymous", ["snapshot"] = "web-secret" }.ToJsonString();
        });
        _sdk.RegisterMcpTool("browser.interact", args =>
        {
            Assert.Equal(id, args["sessionId"]!.ToString());
            Assert.Equal("down", args["text"]!.ToString());
            operations.Add(args["action"]!.ToString());
            return new JsonObject { ["sessionId"] = id, ["operationId"] = args["operationId"]!.ToString(), ["status"] = "ok" }.ToJsonString();
        });
        _sdk.RegisterMcpTool("browser.takeover", args =>
        {
            Assert.Equal(id, args["sessionId"]!.ToString());
            operations.Add("takeover");
            return new JsonObject { ["sessionId"] = id, ["takeoverActive"] = true }.ToJsonString();
        });
        var response = await SendJsonAsync(HttpMethod.Post, "/turns", new JsonObject
        {
            ["text"] = "/browser open https://example.com/?private=1", ["brainCoreOverride"] = "offline"
        });
        Assert.Contains(id, response["assistantTurn"]!["content"]!.ToString());
        Assert.DoesNotContain("private=1", response.ToJsonString());
        Assert.DoesNotContain("web-secret", response.ToJsonString());
        Assert.Contains(id, await AskMemoryAsync($"/browser scroll {id} down"));
        Assert.Contains(id, await AskMemoryAsync($"/browser takeover {id}"));
        Assert.Equal(["navigate", "snapshot", "scroll", "snapshot", "takeover"], operations);
    }

    /// <summary>
    /// 语音, 非法网址和多行指令均不得执行浏览器调用
    /// </summary>
    /// <returns>拒绝路径验证任务</returns>
    [Fact]
    public async Task BrowserCommandsRejectIndirectOrInvalidRequests()
    {
        var called = false;
        _sdk.RegisterMcpTool("browser.observe", _ =>
        {
            called = true;
            return "{}";
        });
        await AskMemoryAsync("/browser open file:///etc/hosts");
        await AskMemoryAsync("/browser open https://name:pwd@example.com/");
        await AskMemoryAsync("/browser open\nhttps://example.com/");
        await AskMemoryAsync("/browser scroll invalid down");
        await SendJsonAsync(HttpMethod.Post, "/turns", new JsonObject
        {
            ["text"] = "/browser open https://example.com/", ["inputModality"] = "voice"
        });
        Assert.False(called);
    }
}
