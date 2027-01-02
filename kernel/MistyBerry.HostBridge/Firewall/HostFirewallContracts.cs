namespace MistyBerry.HostBridge.Firewall;

/// <summary>
/// 表示从 iptables-save 解析或由可视化规则输入双向编译生成的单条防火墙规则契约
/// </summary>
/// <param name="RuleId">链内定位标识如 INPUT-1</param>
/// <param name="Chain">所属链名称如 INPUT, OUTPUT 或 DOCKER</param>
/// <param name="Index">从 1 开始的链内顺序号</param>
/// <param name="Target">匹配后的动作目标如 ACCEPT, DROP 或 REJECT</param>
/// <param name="Protocol">传输协议如 tcp, udp, icmp 或 all</param>
/// <param name="ProtocolNegated">协议条件是否取反</param>
/// <param name="Source">源 IP 或 CIDR 网段</param>
/// <param name="SourceNegated">源地址条件是否取反</param>
/// <param name="Destination">目的 IP 或 CIDR 网段</param>
/// <param name="DestinationNegated">目的地址条件是否取反</param>
/// <param name="InInterface">入站网卡名称如 lo 或 eth0</param>
/// <param name="InInterfaceNegated">入站网卡条件是否取反</param>
/// <param name="OutInterface">出站网卡名称</param>
/// <param name="OutInterfaceNegated">出站网卡条件是否取反</param>
/// <param name="SourcePorts">源端口或逗号分隔多端口范围</param>
/// <param name="DestinationPorts">目的端口或逗号分隔多端口范围</param>
/// <param name="ConnectionStates">连接跟踪状态集合如 RELATED, ESTABLISHED</param>
/// <param name="IcmpType">可选 ICMP 类型参数</param>
/// <param name="Comment">规则备注文本</param>
/// <param name="PacketCount">内核已匹配的数据包计数</param>
/// <param name="ByteCount">内核已匹配的字节总数</param>
/// <param name="HumanSummary">面向普通管理员生成的中文白话语义摘要</param>
/// <param name="RawSpec">无损保留的原始 -A 规则行文本</param>
/// <param name="IsEditable">该规则是否允许在平民化面板中结构化编辑</param>
public sealed record HostFirewallRule(
    string RuleId,
    string Chain,
    int Index,
    string Target,
    string? Protocol,
    bool ProtocolNegated,
    string? Source,
    bool SourceNegated,
    string? Destination,
    bool DestinationNegated,
    string? InInterface,
    bool InInterfaceNegated,
    string? OutInterface,
    bool OutInterfaceNegated,
    string? SourcePorts,
    string? DestinationPorts,
    IReadOnlyList<string> ConnectionStates,
    string? IcmpType,
    string? Comment,
    long PacketCount,
    long ByteCount,
    string HumanSummary,
    string RawSpec,
    bool IsEditable = true);

/// <summary>
/// 表示防火墙 filter 表中的单条内置链或自定义链及其规则列表
/// </summary>
/// <param name="Name">链名称如 INPUT, FORWARD, OUTPUT 或 DOCKER</param>
/// <param name="Policy">内置链默认策略 ACCEPT, DROP 或自定义链占位符 -</param>
/// <param name="PolicyPacketCount">默认策略命中的数据包计数</param>
/// <param name="PolicyByteCount">默认策略命中的字节计数</param>
/// <param name="IsBuiltIn">是否为内核内置链</param>
/// <param name="IsEditable">是否允许工作台修改该链</param>
/// <param name="IsProtectedSystemChain">是否为 DOCKER 等必须原样无损保留的系统或容器链</param>
/// <param name="Rules">链内按匹配顺序排列的规则列表</param>
public sealed record HostFirewallChain(
    string Name,
    string Policy,
    long PolicyPacketCount,
    long PolicyByteCount,
    bool IsBuiltIn,
    bool IsEditable,
    bool IsProtectedSystemChain,
    IReadOnlyList<HostFirewallRule> Rules);

/// <summary>
/// 表示 iptables-save 快照中单个表的链数, 规则数与无损保留标记摘要
/// </summary>
/// <param name="TableName">表名称如 filter, nat 或 mangle</param>
/// <param name="ChainCount">表内链总数</param>
/// <param name="RuleCount">表内规则总数</param>
/// <param name="PreservedLosslessly">应用变更时是否 100% 原样保留非编辑内容</param>
public sealed record HostFirewallTableSummary(
    string TableName,
    int ChainCount,
    int RuleCount,
    bool PreservedLosslessly = true);

/// <summary>
/// 表示当前正在倒计时的 30 秒死人开关待确认回滚状态
/// </summary>
/// <param name="Active">当前是否存在待确认的防火墙变更</param>
/// <param name="AppliedAtUtc">新规则应用的 UTC 时间</param>
/// <param name="ExpiresAtUtc">未确认将自动回滚的截止 UTC 时间</param>
/// <param name="RemainingSeconds">距离自动回滚剩余的秒数</param>
public sealed record HostFirewallPendingRollback(
    bool Active,
    DateTimeOffset? AppliedAtUtc = null,
    DateTimeOffset? ExpiresAtUtc = null,
    int RemainingSeconds = 0);

/// <summary>
/// 表示宿主机 iptables 防火墙的完整解析状态与回滚协调器运行视图
/// </summary>
/// <param name="Available">宿主机是否安装了可用的 iptables-save 与 iptables-restore</param>
/// <param name="HostAgentConnected">特权守护进程是否在线</param>
/// <param name="Backend">防火墙后端名称固定为 iptables</param>
/// <param name="InputPolicy">filter 表 INPUT 链当前默认策略</param>
/// <param name="ForwardPolicy">filter 表 FORWARD 链当前默认策略</param>
/// <param name="OutputPolicy">filter 表 OUTPUT 链当前默认策略</param>
/// <param name="DetectedSshPorts">宿主机探测到的 sshd 监听端口集合</param>
/// <param name="FilterChains">filter 表全部内置链与自定义链详情</param>
/// <param name="Tables">全部已加载表的无损摘要列表</param>
/// <param name="PendingRollback">当前待确认死人开关倒计时状态</param>
/// <param name="LastAutoRollbackAtUtc">最近一次触发超时自动回滚的 UTC 时间</param>
public sealed record HostFirewallState(
    bool Available,
    bool HostAgentConnected,
    string Backend,
    string InputPolicy,
    string ForwardPolicy,
    string OutputPolicy,
    IReadOnlyList<int> DetectedSshPorts,
    IReadOnlyList<HostFirewallChain> FilterChains,
    IReadOnlyList<HostFirewallTableSummary> Tables,
    HostFirewallPendingRollback PendingRollback,
    DateTimeOffset? LastAutoRollbackAtUtc = null);

/// <summary>
/// 表示用户在平民化防火墙界面编辑或新建的单条规则输入模型
/// </summary>
/// <param name="Chain">目标链名 INPUT 或 OUTPUT</param>
/// <param name="Target">执行动作 ACCEPT, DROP 或 REJECT</param>
/// <param name="Protocol">可选协议 tcp, udp, icmp 或 all</param>
/// <param name="Source">可选源 IP 或 CIDR 网段, 支持前缀 ! 表示取反</param>
/// <param name="Destination">可选目的 IP 或 CIDR 网段</param>
/// <param name="InInterface">可选入站网卡名如 lo 或 eth0</param>
/// <param name="OutInterface">可选出站网卡名</param>
/// <param name="DestinationPorts">可选目的端口如 80, 80,443 或 8000:8010</param>
/// <param name="SourcePorts">可选源端口或范围</param>
/// <param name="ConnectionStates">可选连接状态集合如 RELATED, ESTABLISHED</param>
/// <param name="IcmpType">可选 ICMP 类型如 echo-request</param>
/// <param name="Comment">可选单行备注说明</param>
/// <param name="RawSpec">可选无损透传的既有复杂规则原始 -A 表达式</param>
public sealed record HostFirewallRuleInput(
    string Chain = "INPUT",
    string Target = "ACCEPT",
    string? Protocol = null,
    string? Source = null,
    string? Destination = null,
    string? InInterface = null,
    string? OutInterface = null,
    string? DestinationPorts = null,
    string? SourcePorts = null,
    IReadOnlyList<string>? ConnectionStates = null,
    string? IcmpType = null,
    string? Comment = null,
    string? RawSpec = null);

/// <summary>
/// 表示执行防自锁死校验所需的当前 SSH 端口与管理会话连接保护上下文
/// </summary>
/// <param name="SshPorts">必须放行的 SSH 监听端口集合, 为空时自动探测默认 22</param>
/// <param name="ManagementPorts">必须放行的 MistyBerry 管理台与包应用端口集合如 8080 与 8081</param>
/// <param name="CurrentClientIp">发起当前管理请求的客户端源 IP 地址</param>
/// <param name="CurrentLocalManagementIp">当前管理请求命中的宿主机本机网卡 IP 地址</param>
public sealed record HostFirewallProtectionContext(
    IReadOnlyList<int>? SshPorts = null,
    IReadOnlyList<int>? ManagementPorts = null,
    string? CurrentClientIp = null,
    string? CurrentLocalManagementIp = null);

/// <summary>
/// 表示预览或原子应用防火墙变更的请求载荷契约
/// </summary>
/// <param name="InputPolicy">目标 INPUT 链默认策略 ACCEPT 或 DROP</param>
/// <param name="InputRules">按优先匹配顺序排列的 INPUT 链规则列表</param>
/// <param name="OutputPolicy">可选目标 OUTPUT 链默认策略, 为空时保持原状</param>
/// <param name="OutputRules">可选目标 OUTPUT 链规则列表, 为空时原样无损保留既有 OUTPUT 规则</param>
/// <param name="Protection">防自锁死校验上下文</param>
/// <param name="AutoPrependAntiLockoutRules">是否在编译前自动补齐缺失的回环, 已建立回包与管理端口保护规则</param>
/// <param name="RollbackTimeoutSeconds">未确认自动回滚倒计时秒数, 默认 30 秒</param>
public sealed record HostFirewallChangeSetRequest(
    string InputPolicy,
    IReadOnlyList<HostFirewallRuleInput> InputRules,
    string? OutputPolicy = null,
    IReadOnlyList<HostFirewallRuleInput>? OutputRules = null,
    HostFirewallProtectionContext? Protection = null,
    bool AutoPrependAntiLockoutRules = false,
    int RollbackTimeoutSeconds = 30);

/// <summary>
/// 表示防火墙规则变更编译与防自锁死预检的预览响应
/// </summary>
/// <param name="Valid">语法与参数校验是否通过</param>
/// <param name="AntiLockoutPassed">防自锁死包路径模拟校验是否全部放行</param>
/// <param name="LockoutViolations">触发防自锁死拦截的具体中文告警列表</param>
/// <param name="Warnings">可选非阻断风险提示列表</param>
/// <param name="CompiledInputRules">编译生成的 INPUT 链结构化规则与中文白话摘要列表</param>
/// <param name="CompiledRestoreText">即将喂入 iptables-restore 且无损保留其他表与 DOCKER 链的完整快照文本</param>
public sealed record HostFirewallPreviewResult(
    bool Valid,
    bool AntiLockoutPassed,
    IReadOnlyList<string> LockoutViolations,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<HostFirewallRule> CompiledInputRules,
    string CompiledRestoreText);

/// <summary>
/// 表示原子应用新防火墙规则并启动 30 秒自动回滚计时器后的返回结果
/// </summary>
/// <param name="Applied">新规则是否已成功原子加载</param>
/// <param name="RollbackToken">用于确认保留或立即手动回滚的一次性随机令牌</param>
/// <param name="AppliedAtUtc">规则生效的 UTC 时间</param>
/// <param name="ExpiresAtUtc">未收到确认时将自动回滚的截止 UTC 时间</param>
/// <param name="TimeoutSeconds">回滚窗口总秒数</param>
/// <param name="State">应用完成后的最新防火墙状态快照</param>
public sealed record HostFirewallApplyResult(
    bool Applied,
    string RollbackToken,
    DateTimeOffset AppliedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    int TimeoutSeconds,
    HostFirewallState State);

/// <summary>
/// 表示确认防火墙变更或执行手动立即回滚后的响应结果
/// </summary>
/// <param name="Success">操作是否成功</param>
/// <param name="Status">最终状态 confirmed 或 rolled_back</param>
/// <param name="TimestampUtc">操作完成的 UTC 时间</param>
/// <param name="State">操作完成后的最新防火墙状态快照</param>
public sealed record HostFirewallRollbackActionResult(
    bool Success,
    string Status,
    DateTimeOffset TimestampUtc,
    HostFirewallState State);

/// <summary>
/// 表示确认挂起防火墙变更的守护进程 RPC 载荷
/// </summary>
/// <param name="RollbackToken">apply 返回的一次性确认令牌</param>
public sealed record HostFirewallConfirmPayload(string RollbackToken);

/// <summary>
/// 表示手动回滚挂起防火墙变更的守护进程 RPC 载荷
/// </summary>
/// <param name="RollbackToken">可选校验令牌</param>
public sealed record HostFirewallRollbackPayload(string? RollbackToken = null);
