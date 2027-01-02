using MistyBerry.Browser.Server;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 固定工作区页面验证的输入范围, 不依赖前端校验
/// </summary>
public sealed class VerificationTests
{
    /// <summary>
    /// 使用合法端口, 一次性编号和简单选择器生成验证样例
    /// </summary>
    /// <returns>仅包含页面读取的测试计划</returns>
    private static VerificationPlan Sample() =>
        new("work", Guid.NewGuid().ToString("N"), 5173, "/hello?lang=zh", false,
            [new("visible", "h1"), new("fill", "#title", "例子"), new("click", "[data-testid=go]"), new("expect", ".result", "完成")]);

    /// <summary>
    /// 拒绝非开发端口, 非法编号和超限步骤
    /// </summary>
    [Fact]
    public void RejectInvalidScopesAndLimits()
    {
        var plan = Sample();
        plan.Validate();
        Assert.Throws<BrowserApiException>(() => (plan with { Port = 80 }).Validate());
        Assert.Throws<BrowserApiException>(() => (plan with { Port = 65536 }).Validate());
        Assert.Throws<BrowserApiException>(() => (plan with { RunId = "" }).Validate());
        Assert.Throws<BrowserApiException>(() => (plan with { Steps = Enumerable.Repeat(plan.Steps[0], 13).ToArray() }).Validate());
        Assert.Throws<BrowserApiException>(() => (plan with { Steps = [new("fill", "#title", new string('a', 513))] }).Validate());
    }

    /// <summary>
    /// 入口和子资源路径均不可指向其他服务或票据交换路由
    /// </summary>
    /// <param name="path">拒绝的路径</param>
    [Theory]
    [InlineData("//example.invalid/")]
    [InlineData("https://example.invalid")]
    [InlineData("/%2fexample.invalid")]
    [InlineData("/a/../b")]
    [InlineData("/%2e./b")]
    [InlineData("/%252e%252e/b")]
    [InlineData("/%5cadmin")]
    [InlineData("/%00")]
    [InlineData("/foo#section")]
    [InlineData("/%5fMistyBerry/preview/bootstrap")]
    public void RejectOutOfScopePaths(string path)
    {
        Assert.False(PreviewChannel.AllowedPath(path));
        Assert.Throws<BrowserApiException>(() => (Sample() with { Path = path }).Validate());
    }

    /// <summary>
    /// 不允许可执行动作, 复合定位器和无关参数
    /// </summary>
    /// <param name="kind">操作种类</param>
    /// <param name="target">元素标识</param>
    /// <param name="value">可选内容</param>
    [Theory]
    [InlineData("eval", "input", "test")]
    [InlineData("fill", "input", "a\nb")]
    [InlineData("fill", "input", null)]
    [InlineData("expect", ".output", " ")]
    [InlineData("click", "input:checked", null)]
    [InlineData("click", "a,b", null)]
    [InlineData("click", "a", "parameter")]
    [InlineData("visible", "body *", null)]
    public void RejectUnapprovedSteps(string kind, string target, string? value)
    {
        Assert.Throws<BrowserApiException>(() => (Sample() with { Steps = [new(kind, target, value)] }).Validate());
    }
}
