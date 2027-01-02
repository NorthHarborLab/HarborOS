using System.Text.Json.Nodes;
using MistyBerry.Kernel.Packages;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 检查内核对相册工具参数及服务响应的独立白名单, 不依赖提供方主动隐藏额外字段
/// </summary>
public sealed class McpMediaModelsTests
{
    /// <summary>
    /// 已核验的相册提供方只能收到固定用途和经约束的参数
    /// </summary>
    /// <param name="name">只读工具名称</param>
    /// <param name="args">受限参数的紧凑表示</param>
    [Theory]
    [InlineData("media.search", """{"query":"示例"}""")]
    [InlineData("media.timeline", """{"from":1,"to":2}""")]
    [InlineData("media.locate", """{"album":"0123456789abcdef0123456789abcdef"}""")]
    [InlineData("media.albums", "{}")]
    [InlineData("models.list", "{}")]
    [InlineData("models.capabilities", "{}")]
    [InlineData("models.status", """{"model":"clip"}""")]
    public void RequestUsesOnlyTheCurrentCaller(string name, string args)
    {
        var input = JsonNode.Parse(args)!.AsObject();
        input["provider"] = "mistyberry-photos";
        var routed = KernelSdkSocketHost.PhotoToolInput(name, input, "agent");
        Assert.Equal("agent", routed["caller"]!.ToString());
        Assert.Null(routed["provider"]);
        input["caller"] = "other";
        Assert.Throws<ArgumentException>(() => KernelSdkSocketHost.PhotoToolInput(name, input, "agent"));
        input.Remove("caller");
        input["provider"] = "other";
        Assert.Throws<ArgumentException>(() => KernelSdkSocketHost.PhotoToolInput(name, input, "agent"));
    }

    /// <summary>
    /// 过大时间段, 错误模型路径, 非法相册号与未知工具全部拒绝
    /// </summary>
    /// <param name="name">工具名称</param>
    /// <param name="args">预期拒绝的参数</param>
    [Theory]
    [InlineData("media.search", """{"query":" "}""")]
    [InlineData("media.timeline", """{"from":1,"to":1}""")]
    [InlineData("media.timeline", """{"from":0,"to":31622400001}""")]
    [InlineData("media.locate", """{"album":"not-an-album"}""")]
    [InlineData("models.status", """{"model":"/tmp/weight"}""")]
    [InlineData("models.enable", "{}")]
    public void InvalidTargetsNeverReachService(string name, string args)
    {
        var input = JsonNode.Parse(args)!.AsObject();
        input["provider"] = "mistyberry-photos";
        Assert.Throws<ArgumentException>(() => KernelSdkSocketHost.PhotoToolInput(name, input, "agent"));
    }

    /// <summary>
    /// 只传递指定模型状态, 拒绝响应移花接木或私有能力
    /// </summary>
    [Fact]
    public void ResponseRejectsUnrequestedModelsAndPrivateValues()
    {
        var input = new JsonObject { ["model"] = "clip" };
        var result = JsonNode.Parse("""
            {"models":[{"id":"clip","status":"partial","installed":false,"available":false,"enabled":false,"path":"private"}]}
            """)!.AsObject();
        var status = KernelSdkSocketHost.PhotoModelOutput("models.status", input, result);
        Assert.DoesNotContain("private", status);
        Assert.Contains("partial", status);
        input["model"] = "tiny";
        Assert.Throws<InvalidDataException>(() => KernelSdkSocketHost.PhotoModelOutput("models.status", input, result));
        var rows = result["models"]!.AsArray();
        foreach (var id in new[] { "tiny", "ssd", "landmark", "recognition", "privacy" })
        {
            rows.Add((JsonNode)new JsonObject { ["id"] = id, ["capabilities"] = new JsonArray("face.detect"), ["available"] = false });
        }
        Assert.DoesNotContain("private", KernelSdkSocketHost.PhotoModelOutput("models.list", input, result));
        rows[0]!["capabilities"] = new JsonArray("private");
        Assert.Throws<InvalidDataException>(() => KernelSdkSocketHost.PhotoModelOutput("models.capabilities", input, result));
        rows[0]!["capabilities"] = new JsonArray("image.search", "image.classify");
        Assert.DoesNotContain("private", KernelSdkSocketHost.PhotoModelOutput("models.capabilities", input, result));
    }
}
