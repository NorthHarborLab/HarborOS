namespace MistyBerry.HostBridge;

/// <summary>
/// 描述宿主机防火墙单条托管规则载荷
/// </summary>
/// <param name="Id">规则唯一标识</param>
/// <param name="Priority">优先级序号 (越小越靠前)</param>
/// <param name="Direction">方向 (INPUT 或 OUTPUT)</param>
/// <param name="Action">动作 (ACCEPT, DROP, REJECT)</param>
/// <param name="Protocol">协议 (tcp, udp, icmp, all)</param>
/// <param name="PortRange">端口或端口范围 (如 443 或 8000:8010, 空表示不限)</param>
/// <param name="SourceCidr">来源网段 CIDR (空或 0.0.0.0/0 表示任意来源)</param>
/// <param name="Comment">规则备注</param>
/// <param name="Enabled">是否启用</param>
public sealed record HostFirewallRulePayload(
    string Id,
    int Priority,
    string Direction,
    string Action,
    string Protocol,
    string PortRange,
    string SourceCidr,
    string Comment,
    bool Enabled);

/// <summary>
/// 描述发往宿主机特权守护进程的防火墙下发与 30 秒防失联自动回滚请求载荷
/// </summary>
/// <param name="DefaultInputPolicy">INPUT 链默认策略 (ACCEPT 或 DROP)</param>
/// <param name="ProtectedPorts">强制保底放行的管理 TCP 端口列表</param>
/// <param name="Rules">有序托管规则集合</param>
/// <param name="RollbackSeconds">未确认自动回滚倒计时秒数</param>
public sealed record HostFirewallApplyPayload(
    string DefaultInputPolicy,
    int[] ProtectedPorts,
    HostFirewallRulePayload[] Rules,
    int RollbackSeconds = 30);

/// <summary>
/// 描述宿主机防火墙待确认回滚事务状态载荷
/// </summary>
/// <param name="ChangeId">本次下发变更标识</param>
/// <param name="ExpiresAtMs">自动回滚截止 UTC 毫秒时间戳</param>
/// <param name="RemainingSeconds">剩余确认秒数</param>
public sealed record HostFirewallPendingPayload(
    string ChangeId,
    long ExpiresAtMs,
    int RemainingSeconds);

/// <summary>
/// 描述宿主机防火墙守护进程实时状态载荷
/// </summary>
/// <param name="LiveBackend">当前生效后端 (iptables 或 managed-preview)</param>
/// <param name="GeneratedRuleset">生成的 iptables-restore 规则集文本</param>
/// <param name="PendingConfirmation">当前倒计时中的待确认事务 (无则为 null)</param>
/// <param name="LastError">最近一次应用或回滚错误摘要</param>
public sealed record HostFirewallDaemonStatusPayload(
    string LiveBackend,
    string GeneratedRuleset,
    HostFirewallPendingPayload? PendingConfirmation,
    string? LastError = null);
