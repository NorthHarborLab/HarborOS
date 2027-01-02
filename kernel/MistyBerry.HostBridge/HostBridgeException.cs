namespace MistyBerry.HostBridge;

/// <summary>
/// 表示宿主机特权桥接通信或守护端业务拒绝的结构化异常
/// </summary>
public sealed class HostBridgeException : Exception
{
    /// <summary>
    /// 初始化包含状态码, 稳定错误码与错误说明的宿主机桥接异常
    /// </summary>
    /// <param name="statusCode">映射的 HTTP 语义状态码</param>
    /// <param name="errorCode">稳定机器可读错误标识</param>
    /// <param name="message">面向诊断与日志的中文说明</param>
    /// <param name="innerException">可选底层引发异常</param>
    public HostBridgeException(
        int statusCode,
        string errorCode,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }

    /// <summary>
    /// 获取映射的 HTTP 语义状态码
    /// </summary>
    public int StatusCode { get; }

    /// <summary>
    /// 获取稳定机器可读错误标识
    /// </summary>
    public string ErrorCode { get; }
}
