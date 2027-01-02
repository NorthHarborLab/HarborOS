namespace MistyBerry.Kernel.Core;

/// <summary>
/// 为浏览器原生视频的多次拖动请求提供独立的短时会话绑定, 普通流票据仍单次消费
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 仅存于进程的播放引用, 最多保留两千项并按会话和完整路径隔离
    /// </summary>
    private static readonly Dictionary<string, (string Purpose, string Session, long Until)> Playback = [];

    /// <summary>
    /// 为显式播放路径生成随机引用, 仅用于本会话的原生视频请求
    /// </summary>
    /// <param name="purpose">含应用及路径的用途</param>
    /// <param name="session">已认证登录摘要</param>
    /// <returns>不可猜测的播放引用</returns>
    internal static string IssuePlayback(string purpose, string session)
    {
        var id = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        lock (Playback)
        {
            if (Playback.Count >= 2048)
            {
                Playback.Remove(Playback.MinBy(p => p.Value.Until).Key);
            }
            Playback[id] = (purpose, session, Environment.TickCount64 + 1800000);
        }
        return id;
    }

    /// <summary>
    /// 拖动时逐次核验目标和原会话, 不替代下游账号及应用权限检查
    /// </summary>
    /// <param name="request">浏览器原始视频请求</param>
    /// <param name="ticket">播放引用</param>
    /// <param name="purpose">规范化完整路径</param>
    /// <param name="session">由当前请求取得的登录摘要</param>
    /// <returns>是否允许使用现有登录会话发起本段请求</returns>
    internal static bool IsPlayback(HttpRequest request, string ticket, string purpose, string session)
    {
        if (!HttpMethods.IsGet(request.Method) || request.Query.Count != 1 ||
            !(request.Headers["Sec-Fetch-Dest"] == "video" || !request.Headers.ContainsKey("Sec-Fetch-Dest") && request.Headers.ContainsKey("Range")) || session.Length == 0)
        {
            return false;
        }
        lock (Playback)
        {
            return Playback.TryGetValue(ticket, out var lease) && lease.Until > Environment.TickCount64 &&
                lease.Purpose == purpose && session == lease.Session;
        }
    }
}
