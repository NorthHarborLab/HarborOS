using System.Text.Json;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 表示携带 HTTP 状态码, 稳定错误码与中英双语本地化说明的主脑业务异常
/// </summary>
internal sealed class MindApiException : Exception
{
 /// <summary>
 /// 关联的 HTTP 响应状态码
 /// </summary>
    public int StatusCode { get; }

 /// <summary>
 /// 客户端分支判断依赖的稳定机器错误码
 /// </summary>
    public string ErrorCode { get; }

 /// <summary>
 /// 简体中文错误说明
 /// </summary>
    public string ZhMessage { get; }

 /// <summary>
 /// 英文错误说明
 /// </summary>
    public string EnMessage { get; }

 /// <summary>
 /// 构造带稳定错误码与双语文案的主脑接口异常
 /// </summary>
 /// <param name="statusCode">HTTP 状态码</param>
 /// <param name="errorCode">稳定机器错误码</param>
 /// <param name="zhMessage">简体中文提示</param>
 /// <param name="enMessage">英文提示</param>
    public MindApiException(int statusCode, string errorCode, string zhMessage, string enMessage)
        : base(zhMessage)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
        ZhMessage = zhMessage;
        EnMessage = enMessage;
    }
}

/// <summary>
/// 协调主脑常驻守护进程收到内核关机钩子回调后的优雅停机信号
/// </summary>
internal sealed class MindShutdownCoordinator : IDisposable
{
 /// <summary>
 /// 内部取消信号源, 在收到关机回调或宿主释放时触发
 /// </summary>
    private readonly CancellationTokenSource _cts = new();

 /// <summary>
 /// 供常驻后台循环与流式连接订阅的关机取消令牌
 /// </summary>
    public CancellationToken Token => _cts.Token;

 /// <summary>
 /// 触发平滑停机信号, 重复调用保持幂等
 /// </summary>
    public void SignalShutdown()
    {
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

 /// <summary>
 /// 释放内部取消令牌源
 /// </summary>
    public void Dispose()
    {
        _cts.Dispose();
    }
}

/// <summary>
/// 根据请求头提供主脑接口错误与系统文案的中英双语本地化输出辅助方法
/// </summary>
internal static class MindLocalizer
{
 /// <summary>
 /// 判断当前请求上下文是否偏好英文文案
 /// </summary>
 /// <param name="ctx">HTTP 请求上下文</param>
 /// <returns>偏好英文时返回真, 默认返回假 (zh-CN)</returns>
    public static bool PrefersEnglish(HttpContext ctx)
    {
        var accept = ctx.Request.Headers.AcceptLanguage.ToString();
        return accept.StartsWith("en", StringComparison.OrdinalIgnoreCase);
    }

 /// <summary>
 /// 按稳定错误码与请求语言偏好向响应流写入标准 JSON 错误信封
 /// </summary>
 /// <param name="ctx">HTTP 请求上下文</param>
 /// <param name="statusCode">HTTP 状态码</param>
 /// <param name="code">稳定错误码</param>
 /// <param name="zhMessage">简体中文说明</param>
 /// <param name="enMessage">英文说明</param>
 /// <returns>响应写入任务</returns>
    public static Task WriteErrorAsync(
        HttpContext ctx,
        int statusCode,
        string code,
        string zhMessage,
        string enMessage)
    {
        ctx.Response.StatusCode = statusCode;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        var msg = PrefersEnglish(ctx) ? enMessage : zhMessage;
        var payload = new MindErrorEnvelope(code, msg);
        return JsonSerializer.SerializeAsync(
            ctx.Response.Body,
            payload,
            MindJsonContext.Default.MindErrorEnvelope,
            ctx.RequestAborted);
    }
}
