using Microsoft.AspNetCore.Http;
using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 校验独立后端按权重选择支持的语言并保留缺省中文提示
/// </summary>
public sealed class LanguageTests
{
    /// <summary>
    /// 校验不支持的区域, 禁用语言与同权偏好的优先级与缺省回退策略
    /// </summary>
    /// <param name="header">网关转发的语言偏好列表</param>
    /// <param name="expected">本次应呈现的用户提示</param>
    [Theory]
    [InlineData("", "请求无效")]
    [InlineData("fr-FR", "请求无效")]
    [InlineData("en;q=0, zh-CN;q=0.4", "请求无效")]
    [InlineData("zh-CN;q=0.2, en-US;q=0.8", "Invalid request")]
    [InlineData("en-GB, zh-CN", "Invalid request")]
    public void HonorsSupportedLanguageWeights(string header, string expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.AcceptLanguage = header;
        Assert.Equal(expected, Program.Localize(context, "请求无效", "Invalid request"));
    }
}
