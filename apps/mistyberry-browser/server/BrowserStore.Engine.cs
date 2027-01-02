using System.Text.Json;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 账号引擎配置和绑定该账号的启动规格摘要, 不通过桌面或主脑接口返回摘要
/// </summary>
/// <param name="Engine">账号的普通会话引擎</param>
/// <param name="ApprovedSpec">前台批准的固定容器规格摘要, 未授权时为空</param>
/// <param name="Desktop">上次已授权的桌面规格, 旧配置或未设置时为空</param>
internal sealed record StoredBrowserEngine(string Engine, string? ApprovedSpec, DesktopOptions? Desktop = null);

/// <summary>
/// 存储账号的新会话引擎偏好, 不修改活动会话或个人仓
/// </summary>
internal sealed partial class BrowserStore
{
    /// <summary>
    /// 在同一条查询中取得账号偏好与授权, 无记录时沿用系统沙箱
    /// </summary>
    /// <param name="account">已验证账号</param>
    /// <param name="ct">数据库操作取消信号</param>
    /// <returns>用于新建会话的引擎和授权</returns>
    public async Task<StoredBrowserEngine> GetEngineAsync(long account, CancellationToken ct) =>
        await _db.QuerySingleOrDefaultAsync("SELECT engine, approved_spec, desktop_json FROM browser_engine WHERE account_id = $id",
            row => new StoredBrowserEngine(row.GetString(0), row.GetNullableString(1),
                row.GetNullableString(2) is { } json ? JsonSerializer.Deserialize(json, BrowserJsonContext.Default.DesktopOptions)?.Validate() : null),
            p => p.AddWithValue("$id", account), ct) ?? new StoredBrowserEngine("native", null);

    /// <summary>
    /// 在同一次受门控写入内变更引擎和授权, 切回系统沙箱时清空原摘要
    /// </summary>
    /// <param name="account">已验证账号</param>
    /// <param name="approvedSpec">服务端生成的规格摘要, 空值表示撤销并切回系统沙箱</param>
    /// <param name="desktop">已通过校验的桌面规格, 切回系统沙箱时保留已有设置</param>
    /// <param name="ct">提交前的取消信号</param>
    /// <returns>配置持久化任务</returns>
    public async Task SetEngineAsync(long account, string? approvedSpec, DesktopOptions? desktop, CancellationToken ct)
    {
        await _db.ExecuteWriteAsync("""
            INSERT INTO browser_engine(account_id, engine, approved_spec, desktop_json) VALUES ($id, $engine, $spec, $desktop)
            ON CONFLICT(account_id) DO UPDATE SET engine = excluded.engine, approved_spec = excluded.approved_spec,
                desktop_json = COALESCE(excluded.desktop_json, browser_engine.desktop_json)
            """, p =>
            {
                p.AddWithValue("$id", account);
                p.AddWithValue("$engine", approvedSpec is null ? "native" : "selkies");
                p.AddWithValue("$desktop", desktop is null ? DBNull.Value :
                    JsonSerializer.Serialize(desktop, BrowserJsonContext.Default.DesktopOptions));
                p.AddWithValue("$spec", (object?)approvedSpec ?? DBNull.Value);
            }, ct);
    }
}
