using System.Text.Json.Nodes;
using MistyBerry.Browser.NetBridge;
using MistyBerry.Browser.Server;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 验证桌面与主脑创建会话的默认权限分界
/// </summary>
public sealed partial class BrowserEndpointTests
{
    /// <summary>
    /// 个人会话禁止按编号访问或按仓复用, 协作会话仍可复用并请求人工接管
    /// </summary>
    /// <param name="desktop">使用模拟容器桌面或系统沙箱</param>
    /// <returns>跨模式生命周期及访问隔离验证任务</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PersonalAndMindSessionsAreDistinct(bool desktop)
    {
        if (desktop)
        {
            await RequestAsync("/engine", new JsonObject { ["engine"] = "selkies" },
                caller: Caller with { IsAdmin = true, SudoActive = true });
        }
        var profile = await ProfileAsync();
        await RequestAsync("/sessions", new JsonObject { ["profileId"] = profile, ["mode"] = "unknown" }, 400);
        var launch = new JsonObject { ["profileId"] = profile };
        var personal = await RequestAsync("/sessions", launch);
        var id = personal["id"]!.ToString();
        Assert.Equal("personal", personal["mode"]!.ToString());
        await RequestAsync("/sessions/" + id + "/takeover", new JsonObject { ["active"] = false }, 409);
        if (desktop)
        {
            await RequestAsync("/sessions/" + id + "/action", new JsonObject { ["action"] = "current-page" }, 409);
        }
        foreach (var action in new[] { "snapshot", "screenshot", "navigate" })
        {
            var denied = await RequestAsync("/mcp-service/observe", Observe(profile, id, action), 404, dispatch: true);
            Assert.Equal("session_not_found", denied["code"]!.ToString());
        }
        await RequestAsync("/mcp-service/takeover", new JsonObject { ["sessionId"] = id }, 404, dispatch: true);
        Assert.Empty(_sdk.SentNotifications);
        var observation = await RequestAsync("/mcp-service/observe", Observe("anon-ephemeral", ""), dispatch: true);
        var other = observation["sessionId"]!.ToString();
        Assert.NotEqual(id, other);
        Assert.False(observation.ContainsKey("mode"));
        Assert.Equal("collaboration", (await RequestAsync("/sessions/" + other))["mode"]!.ToString());
        await RequestAsync("/mcp-service/interact", Interact(id, observation["refs"]![1]!, "click"), 404, dispatch: true);
        await RequestAsync("/sessions", launch);
        Assert.Equal(other, (await RequestAsync("/mcp-service/observe", Observe(profile, ""), dispatch: true))["sessionId"]!.ToString());
        await RequestAsync("/mcp-service/takeover", new JsonObject { ["sessionId"] = other }, dispatch: true);
        await RequestAsync("/mcp-service/observe", Observe(profile, ""), 423, dispatch: true);
        var current = await RequestAsync("/sessions/" + id);
        Assert.False(current["mindActive"]!.GetValue<bool>());
        Assert.False(current["takeoverActive"]!.GetValue<bool>());
        await RequestAsync("/sessions/" + other, delete: true);
        Assert.Equal("running", (await RequestAsync("/sessions/" + id))["status"]!.ToString());
    }

    /// <summary>
    /// 验证双启动规格共同纳入授权, 两种桌面都挂载只读文件选择服务
    /// </summary>
    [Fact]
    public void DesktopSpecsBindBothModes()
    {
        var template = new SelkiesContainer.Template("image", "[]", "/assets/bridge", "first", "/assets/portal");
        Assert.NotEqual(template.Fingerprint(1), new SelkiesContainer.Template("image", "[]", "/assets/bridge", "second").Fingerprint(1));
        var personal = JsonNode.Parse(template.BuildBody(new string('1', 24), 960, 600, true))!;
        var collaboration = JsonNode.Parse(template.BuildBody(new string('1', 24), 960, 600))!;
        Assert.Equal("personal", personal["Cmd"]![2]!.ToString());
        Assert.Equal("collaboration", collaboration["Cmd"]![2]!.ToString());
        var mounts = personal["HostConfig"]!["Mounts"]!.AsArray();
        Assert.Equal(3, mounts.Count);
        Assert.True(mounts[1]!["ReadOnly"]!.GetValue<bool>());
        Assert.Equal("/assets/bridge", mounts[1]!["Source"]!.ToString());
        var shared = collaboration["HostConfig"]!["Mounts"]!.AsArray();
        Assert.Equal(2, shared.Count);
        Assert.Equal("/assets/portal", shared[1]!["Source"]!.ToString());
        Assert.True(shared[1]!["ReadOnly"]!.GetValue<bool>());
        Assert.True(JsonNode.DeepEquals(mounts[2], shared[1]));
        Assert.Throws<ArgumentException>(() => NetBridgeRelay.ParseArguments(["--window-sock", "a", "--cdp-sock", "b"]));
    }
}
