namespace MistyBerry.DataStudio;

/// <summary>
/// 表示数据工作台驱动可直接映射为 HTTP 错误响应的业务异常
/// </summary>
public sealed class DataStudioException : Exception
{
    /// <summary>
    /// 使用 HTTP 状态码, 稳定错误码与中文说明初始化数据工作台异常
    /// </summary>
    /// <param name="statusCode">建议返回的 HTTP 状态码</param>
    /// <param name="code">稳定机器可读错误码</param>
    /// <param name="message">面向用户的中文错误说明</param>
    /// <param name="innerException">可选的底层驱动异常</param>
    public DataStudioException(int statusCode, string code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        Code = code;
    }

    /// <summary>
    /// 获取建议返回的 HTTP 状态码
    /// </summary>
    public int StatusCode { get; }

    /// <summary>
    /// 获取稳定机器可读错误码
    /// </summary>
    public string Code { get; }
}
