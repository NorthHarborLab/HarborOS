namespace MistyBerry.Network.Server;

/// <summary>
/// 表示宿主机网卡管理与 WireGuard 服务返回的双语结构化业务异常
/// </summary>
internal sealed class NetworkError : Exception
{
    /// <summary>
    /// 初始化携带 HTTP 状态码, 机器错误码与中英文说明的业务异常
    /// </summary>
    /// <param name="status">HTTP 响应状态码</param>
    /// <param name="code">稳定机器可读错误码</param>
    /// <param name="zhMessage">简体中文错误说明</param>
    /// <param name="enMessage">英文错误说明</param>
    public NetworkError(int status, string code, string zhMessage, string enMessage)
        : base(zhMessage)
    {
        Status = status;
        Code = code;
        ZhMessage = zhMessage;
        EnMessage = enMessage;
    }

    /// <summary>
    /// 获取 HTTP 响应状态码
    /// </summary>
    public int Status { get; }

    /// <summary>
    /// 获取稳定机器可读错误码
    /// </summary>
    public string Code { get; }

    /// <summary>
    /// 获取简体中文错误消息
    /// </summary>
    public string ZhMessage { get; }

    /// <summary>
    /// 获取英文错误消息
    /// </summary>
    public string EnMessage { get; }

    /// <summary>
    /// 按请求语言偏好选择本地化错误消息
    /// </summary>
    /// <param name="english">是否返回英文消息</param>
    /// <returns>对应语言的错误说明文本</returns>
    public string Localize(bool english) => english ? EnMessage : ZhMessage;

    /// <summary>
    /// 构造缺少管理员身份时的 403 拒绝异常
    /// </summary>
    /// <returns>管理员权限不足异常实例</returns>
    public static NetworkError AdminRequired() => new(
        StatusCodes.Status403Forbidden,
        "auth_admin_required",
        "仅系统管理员可执行宿主机网络变更",
        "Only OS administrators can modify host network settings");

    /// <summary>
    /// 构造未开启短时 Sudo 提权时的 403 拒绝异常
    /// </summary>
    /// <returns>需要短时 Sudo 提权异常实例</returns>
    public static NetworkError SudoRequired() => new(
        StatusCodes.Status403Forbidden,
        "sudo_elevation_required",
        "需要系统管理员权限并完成短时 Sudo 提权确认",
        "Administrator privilege with active Sudo elevation is required");

    /// <summary>
    /// 构造目标对象不存在时的 404 异常
    /// </summary>
    /// <param name="zhMessage">简体中文未找到说明</param>
    /// <param name="enMessage">英文未找到说明</param>
    /// <returns>资源不存在异常实例</returns>
    public static NetworkError NotFound(string zhMessage, string enMessage) => new(
        StatusCodes.Status404NotFound,
        "not_found",
        zhMessage,
        enMessage);

    /// <summary>
    /// 构造乐观并发版本冲突或唯一名称冲突时的 409 异常
    /// </summary>
    /// <param name="code">冲突错误码</param>
    /// <param name="zhMessage">简体中文冲突说明</param>
    /// <param name="enMessage">英文冲突说明</param>
    /// <returns>并发或重名冲突异常实例</returns>
    public static NetworkError Conflict(string code, string zhMessage, string enMessage) => new(
        StatusCodes.Status409Conflict,
        code,
        zhMessage,
        enMessage);

    /// <summary>
    /// 构造输入参数校验失败时的 400 异常
    /// </summary>
    /// <param name="code">参数校验错误码</param>
    /// <param name="zhMessage">简体中文参数错误说明</param>
    /// <param name="enMessage">英文参数错误说明</param>
    /// <returns>请求参数无效异常实例</returns>
    public static NetworkError Invalid(string code, string zhMessage, string enMessage) => new(
        StatusCodes.Status400BadRequest,
        code,
        zhMessage,
        enMessage);
}
