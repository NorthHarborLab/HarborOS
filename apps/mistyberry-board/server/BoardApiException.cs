using MistyBerry.AppSdk;

namespace MistyBerry.Board.Server;

/// <summary>
/// 表示个人白板业务校验或并发冲突引发的可本地化 HTTP 接口异常
/// </summary>
internal sealed class BoardApiException : Exception
{
    /// <summary>
    /// 获取返回给调用方的 HTTP 状态码
    /// </summary>
    public int StatusCode { get; }

    /// <summary>
    /// 获取稳定机器可读错误码
    /// </summary>
    public string ErrorCode { get; }

    /// <summary>
    /// 获取简体中文错误提示文案
    /// </summary>
    public string ZhMessage { get; }

    /// <summary>
    /// 获取英文错误提示文案
    /// </summary>
    public string EnMessage { get; }

    /// <summary>
    /// 使用指定状态码, 机器错误码及中英文提示创建白板接口异常
    /// </summary>
    /// <param name="statusCode">HTTP 状态码</param>
    /// <param name="errorCode">稳定机器错误码</param>
    /// <param name="zhMessage">默认中文消息</param>
    /// <param name="enMessage">首选英文时的消息</param>
    public BoardApiException(int statusCode, string errorCode, string zhMessage, string enMessage)
        : base(enMessage)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
        ZhMessage = zhMessage;
        EnMessage = enMessage;
    }
}

/// <summary>
/// 解析请求语言偏好并输出双语本地化响应消息的辅助工具
/// </summary>
internal static class BoardLocalizer
{
    /// <summary>
    /// 根据 Accept-Language 请求头权重判断调用方是否优先偏好英文而非默认中文
    /// </summary>
    /// <param name="ctx">当前 HTTP 请求上下文</param>
    /// <returns>首选英文时返回 true, 否则返回 false</returns>
    public static bool PrefersEnglish(HttpContext ctx)
    {
        var languages = ctx.Request.GetTypedHeaders().AcceptLanguage;
        if (languages is null || languages.Count == 0)
        {
            return false;
        }

        var selected = languages
            .Where(static item => item.Quality is null or > 0)
            .OrderByDescending(static item => item.Quality ?? 1.0)
            .Select(static item => item.Value.ToString().Split('-')[0].ToLowerInvariant())
            .FirstOrDefault(static lang => lang is "zh" or "en");
        return string.Equals(selected, "en", StringComparison.Ordinal);
    }

    /// <summary>
    /// 按当前请求语言偏好选择中文或英文消息并写入结构化错误 JSON 响应
    /// </summary>
    /// <param name="ctx">尚未开始写响应体的 HTTP 上下文</param>
    /// <param name="statusCode">HTTP 状态码</param>
    /// <param name="code">稳定机器错误码</param>
    /// <param name="zhMessage">默认中文消息</param>
    /// <param name="enMessage">英文消息</param>
    /// <returns>写入完成的异步任务</returns>
    public static Task WriteErrorAsync(
        HttpContext ctx,
        int statusCode,
        string code,
        string zhMessage,
        string enMessage)
    {
        var message = PrefersEnglish(ctx) ? enMessage : zhMessage;
        return Results.Json(
            new MistyBerrySdkErrorResponse(code, message),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse,
            statusCode: statusCode).ExecuteAsync(ctx);
    }
}
