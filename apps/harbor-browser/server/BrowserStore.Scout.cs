using System.Text.Json;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 前台用户明确发起的单次探索或主动分享请求
/// </summary>
/// <param name="Action">固定动作名称</param>
/// <param name="Id">本账号授权或分享编号</param>
/// <param name="Url">确认授权的完整目标地址</param>
/// <param name="Kind">来源类型或分享媒介</param>
/// <param name="IntervalMinutes">两次访问的最小间隔分钟数</param>
/// <param name="Budget">本次授权最多尝试次数</param>
/// <param name="Text">选中的文字或链接</param>
/// <param name="Image">用户选择的截图编码</param>
/// <param name="SessionId">交还的指定会话</param>
internal sealed record ScoutCommand(string Action, string? Id = null, string? Url = null, string? Kind = null,
    int IntervalMinutes = 0, int Budget = 0, string? Text = null, string? Image = null, string? SessionId = null);

/// <summary>
/// 手机入口只返回投递结果, 不附带其他收件或浏览数据
/// </summary>
/// <param name="Saved">是否已完成本地保存</param>
internal sealed record ScoutShareReceipt(bool Saved);

/// <summary>
/// 保留可核对的采集时间, 完整内容摘要和受限长度的纯文本摘录
/// </summary>
/// <param name="Time">采集时间戳</param>
/// <param name="Digest">原始响应或可见文本的完整摘要</param>
/// <param name="Excerpt">不可信文本摘录</param>
internal sealed record ScoutEvidence(long Time, string Digest, string Excerpt);

/// <summary>
/// 单个来源及其剩余额度, 初次证据只读并保留最近一次复核供对照
/// </summary>
/// <param name="Id">每次授权重新生成的随机编号</param>
/// <param name="Url">授权的完整地址</param>
/// <param name="Kind">公开接口, 订阅或人工浏览</param>
/// <param name="IntervalMinutes">最短访问间隔分钟数</param>
/// <param name="Remaining">剩余访问次数</param>
/// <param name="ExpiresAt">最迟可用时间戳</param>
/// <param name="NextAt">下次可访问时间戳</param>
/// <param name="First">首次成功采集的基准证据</param>
/// <param name="Latest">最近一次复核证据</param>
internal sealed record ScoutSource(string Id, string Url, string Kind, int IntervalMinutes, int Remaining, long ExpiresAt,
    long NextAt = 0, ScoutEvidence? First = null, ScoutEvidence? Latest = null);

/// <summary>
/// 用户主动投递到本机的单条资料, 不具备授权或触发网络访问的能力
/// </summary>
/// <param name="Id">分享编号</param>
/// <param name="Kind">分享内容分类</param>
/// <param name="Time">接收时间戳</param>
/// <param name="Text">整理后的纯文本或原链接</param>
/// <param name="Image">独立截图或空值</param>
internal sealed record ScoutShare(string Id, string Kind, long Time, string Text, string? Image);

/// <summary>
/// 私有数据库中随账号隔离的有限资料
/// </summary>
/// <param name="Sources">授权来源</param>
/// <param name="Inbox">用户分享收件箱</param>
internal sealed record ScoutJournal(List<ScoutSource> Sources, List<ScoutShare> Inbox);

/// <summary>
/// 前台探索舱返回的账号私有视图
/// </summary>
/// <param name="Journal">本地资料和授权</param>
/// <param name="Session">本账号正在人工接管的临时浏览器</param>
internal sealed record ScoutState(ScoutJournal Journal, BrowserSessionDto? Session);

/// <summary>
/// 在浏览器私库保存账号范围的探索资料
/// </summary>
internal sealed partial class BrowserStore
{
    /// <summary>
    /// 在探索舱的串行门控内读取指定账号资料
    /// </summary>
    /// <param name="account">网关核验的账号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>独立的可修改副本</returns>
    internal async Task<ScoutJournal> ReadScoutAsync(long account, CancellationToken ct)
    {
        var content = await _db.QueryScalarStringAsync("SELECT content FROM browser_scout WHERE account_id = $account;",
            p => p.AddWithValue("$account", account), ct);
        return content is null ? new ScoutJournal([], []) :
            JsonSerializer.Deserialize(content, BrowserJsonContext.Default.ScoutJournal)
                ?? throw new InvalidDataException("探索资料损坏");
    }

    /// <summary>
    /// 在账号锁内完成截图与资料序列化, 避免占用全库写事务
    /// </summary>
    /// <param name="account">网关核验的账号</param>
    /// <param name="journal">有界的私有资料</param>
    /// <param name="ct">取消信号</param>
    /// <returns>数据库写入任务</returns>
    internal Task SaveScoutAsync(long account, ScoutJournal journal, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var content = JsonSerializer.Serialize(journal, BrowserJsonContext.Default.ScoutJournal);
        return _db.ExecuteWriteAsync(
            """
            INSERT INTO browser_scout (account_id, content) VALUES ($account, $content)
            ON CONFLICT(account_id) DO UPDATE SET content = excluded.content;
            """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$content", content);
            }, ct);
    }
}
