namespace MistyBerry.Ladder.Server;

/// <summary>
/// 规则集的可发布快照
/// </summary>
/// <param name="Id">集合标识</param>
/// <param name="Name">展示名</param>
/// <param name="Kind">域名或网段</param>
/// <param name="Entries">规范化条目</param>
/// <param name="Remote">是否远程来源</param>
/// <param name="Interval">刷新间隔小时数</param>
/// <param name="Updated">上次更新时间</param>
/// <param name="Added">新增数</param>
/// <param name="Removed">移除数</param>
public sealed record LadderRuleSet(
    string Id,
    string Name,
    string Kind,
    string[] Entries,
    bool Remote,
    int Interval,
    string Updated,
    int Added,
    int Removed);

/// <summary>
/// 按域名分配上游
/// </summary>
/// <param name="Servers">默认上游</param>
/// <param name="Bootstrap">引导与节点解析地址</param>
/// <param name="Rules">域名选择器</param>
/// <param name="Options">独立解析和缓存设置</param>
public sealed record LadderDnsPolicy(
    string[] Servers,
    string[] Bootstrap,
    LadderDnsRule[] Rules,
    LadderDnsOptions? Options = null);

/// <summary>
/// 可选的解析策略, 空列表沿用默认解析行为
/// </summary>
/// <param name="Direct">直连出站解析服务器</param>
/// <param name="Nodes">代理节点解析服务器</param>
/// <param name="Fallback">备用服务器</param>
/// <param name="Domains">优先使用备用服务器的域名</param>
/// <param name="Bypass">使用真实地址的域名</param>
/// <param name="Cache">缓存淘汰算法</param>
public sealed record LadderDnsOptions(
    string[] Direct, string[] Nodes, string[] Fallback, string[] Domains, string[] Bypass, string Cache);

/// <summary>
/// 指定域名与上游的关系
/// </summary>
/// <param name="Kind">域名条件类型</param>
/// <param name="Value">域名或集合标识</param>
/// <param name="Servers">上游地址</param>
/// <param name="Outbound">解析出口</param>
public sealed record LadderDnsRule(
    string Kind,
    string Value,
    string[] Servers,
    string Outbound);

/// <summary>
/// 不产生真实连接的匹配上下文
/// </summary>
/// <param name="Path">可执行路径或进程名</param>
/// <param name="Host">域名</param>
/// <param name="Ip">目标地址</param>
/// <param name="Source">来源地址</param>
/// <param name="Port">目标端口, 零表示未知</param>
/// <param name="Network">协议</param>
/// <param name="Uid">系统用户编号</param>
public sealed record LadderProbe(
    string Path,
    string Host,
    string Ip,
    string Source,
    int Port,
    string Network,
    string Uid);

/// <summary>
/// 按内核顺序排列的分流决策
/// </summary>
/// <param name="Layer">执行层级</param>
/// <param name="Rule">条件与策略</param>
/// <param name="Binding">仅应用规则具有独立的回退选项, 其他规则继承全局策略</param>
public sealed record LadderStep(
    int Layer,
    LadderRule Rule,
    LadderAppBinding? Binding = null);

/// <summary>
/// 单条决策的匹配结果
/// </summary>
/// <param name="Id">策略标识</param>
/// <param name="Name">策略名称</param>
/// <param name="Layer">顺序层级</param>
/// <param name="Status">是否参与或命中</param>
/// <param name="Detail">判断依据</param>
/// <param name="Outbound">预期出口</param>
public sealed record LadderTrace(
    string Id,
    string Name,
    int Layer,
    string Status,
    string Detail,
    string Outbound);

/// <summary>
/// 草稿试算和冲突检查结果
/// </summary>
/// <param name="Outbound">确定的出口, 空值表示信息不足</param>
/// <param name="Dns">预期解析策略</param>
/// <param name="Steps">决策过程</param>
/// <param name="Warnings">重叠与缺失提示</param>
public sealed record LadderEvaluation(
    string Outbound,
    string Dns,
    LadderTrace[] Steps,
    string[] Warnings);
