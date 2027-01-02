namespace MistyBerry.Gateway.Server;

/// <summary>
/// 表示面向桌面的稳定错误码和双语消息
/// </summary>
/// <param name="status">响应状态码</param>
/// <param name="code">机器错误码</param>
/// <param name="zh">中文消息</param>
/// <param name="en">英文消息</param>
internal sealed class GatewayError(int status, string code, string zh, string en) : Exception(zh)
{
    /// <summary>
    /// 网关错误映射到客户端的 HTTP 状态码
    /// </summary>
    internal int Status { get; } = status;

    /// <summary>
    /// 用于客户端分支判断的稳定错误码
    /// </summary>
    internal string Code { get; } = code;

    /// <summary>
    /// 客户端首选英文时返回的错误描述
    /// </summary>
    internal string English { get; } = en;

    /// <summary>
    /// 构造无效输入错误
    /// </summary>
    /// <returns>输入错误</returns>
    internal static GatewayError Invalid() => new(400, "invalid_request", "请检查网关参数", "Invalid gateway parameters");

    /// <summary>
    /// 构造记录缺失错误
    /// </summary>
    /// <returns>查询错误</returns>
    internal static GatewayError Missing() => new(404, "not_found", "记录不存在", "Record not found");

    /// <summary>
    /// 构造并发更新错误
    /// </summary>
    /// <returns>版本冲突</returns>
    internal static GatewayError Conflict() => new(409, "gateway_version_conflict", "数据已更改, 请刷新后重试", "Version conflict, refresh and retry");

    /// <summary>
    /// 拒绝过期的修改
    /// </summary>
    /// <param name="actual">当前版本</param>
    /// <param name="expected">用户提交的版本</param>
    internal static void CheckVersion(int actual, int expected)
    {
        if (actual != expected)
        {
            throw Conflict();
        }
    }
}
