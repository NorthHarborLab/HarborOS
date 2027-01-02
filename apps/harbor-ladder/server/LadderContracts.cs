namespace MistyBerry.Ladder.Server;

/// <summary>
/// 透明接管与本机代理入口
/// </summary>
/// <param name="Tun">接管宿主流量</param>
/// <param name="Ipv6">同时接管双栈</param>
/// <param name="Dns">处理标准域名查询</param>
/// <param name="FakeIp">使用虚拟地址池</param>
/// <param name="MixedPort">本机混合代理端口</param>
/// <param name="Outbound">缺省出站标识</param>
/// <param name="Resolver">上游解析地址</param>
/// <param name="Exclusions">排除的目标网段</param>
/// <param name="LanCidr">允许使用代理端口的可信内网范围, 默认仅本机</param>
/// <param name="DesktopProxy">兼容旧版草稿的保留值, 发布时忽略</param>
/// <param name="AllFailed">所有可用代理均无法连接时的处理方式, 默认拒绝且仅显式配置允许直连</param>
public sealed record LadderSettings(
    bool Tun,
    bool Ipv6,
    bool Dns,
    bool FakeIp,
    int MixedPort,
    string Outbound,
    string Resolver,
    string[] Exclusions,
    string LanCidr = "",
    bool DesktopProxy = false,
    string AllFailed = "reject");

/// <summary>
/// 系统程序与出口的持久绑定
/// </summary>
/// <param name="Name">应用显示名称</param>
/// <param name="Path">绝对路径或进程名称</param>
/// <param name="Outbound">节点或组标识</param>
/// <param name="Forced">优先于目标例外</param>
/// <param name="Fallback">代理故障时的候选范围, 支持自动, 仅组内和锁定单节点</param>
/// <param name="AllFailed">候选耗尽时继承全局, 拒绝或显式直连, 锁定时始终拒绝</param>
public sealed record LadderAppBinding(
    string Name,
    string Path,
    string Outbound,
    bool Forced = false,
    string Fallback = "auto",
    string AllFailed = "inherit");

/// <summary>
/// 节点选择策略
/// </summary>
/// <param name="Name">组标识</param>
/// <param name="Mode">内核选择算法</param>
/// <param name="Members">按优先级排列的节点标识</param>
public sealed record LadderGroup(
    string Name,
    string Mode,
    string[] Members);

/// <summary>
/// 可组合的单个匹配条件
/// </summary>
/// <param name="Kind">匹配字段</param>
/// <param name="Value">目标值</param>
/// <param name="Negate">反转条件</param>
public sealed record LadderCondition(
    string Kind,
    string Value,
    bool Negate);

/// <summary>
/// 有序的分流决策
/// </summary>
/// <param name="Name">规则名称</param>
/// <param name="Enabled">参与编译</param>
/// <param name="MatchAll">全部条件同时满足</param>
/// <param name="Conditions">条件集合</param>
/// <param name="Outbound">命中后的出口</param>
/// <param name="Id">稳定规则标识</param>
/// <param name="General">在应用绑定之后执行的基础规则</param>
public sealed record LadderRule(
    string Name,
    bool Enabled,
    bool MatchAll,
    LadderCondition[] Conditions,
    string Outbound,
    string Id = "",
    bool General = false);

/// <summary>
/// 一次提交的完整应用分流策略
/// </summary>
/// <param name="Settings">入口和域名策略</param>
/// <param name="Bindings">应用出口</param>
/// <param name="Groups">节点组</param>
/// <param name="Rules">有序的条件规则</param>
/// <param name="Sets">只含规范化快照的集合</param>
/// <param name="DnsPolicy">独立域名解析配置</param>
/// <param name="Engine">运行内核标识</param>
public sealed record LadderPolicy(
    LadderSettings Settings,
    LadderAppBinding[] Bindings,
    LadderGroup[] Groups,
    LadderRule[] Rules,
    LadderRuleSet[]? Sets = null,
    LadderDnsPolicy? DnsPolicy = null,
    string Engine = "mihomo");

/// <summary>
/// 允许传入受控内核的代理协议参数
/// </summary>
/// <param name="Id">稳定节点标识</param>
/// <param name="Name">用户可见名称</param>
/// <param name="Protocol">协议类型</param>
/// <param name="Server">主机地址</param>
/// <param name="Port">服务端口</param>
/// <param name="Subscription">所属订阅</param>
/// <param name="Available">最近更新仍存在</param>
/// <param name="Options">仅用于生成运行配置的凭据与传输选项</param>
/// <param name="Reality">仅用于脱敏视图的 REALITY 传输标识</param>
public sealed record LadderNode(
    string Id,
    string Name,
    string Protocol,
    string Server,
    int Port,
    string Subscription,
    bool Available,
    Dictionary<string, string> Options,
    bool Reality = false);

/// <summary>
/// 按宿主程序路径合并的进程
/// </summary>
/// <param name="Name">桌面显示名称</param>
/// <param name="Path">真实程序路径</param>
/// <param name="Processes">当前进程数量</param>
/// <param name="Icon">本地应用图标名称</param>
public sealed record LadderApp(
    string Name,
    string Path,
    int Processes,
    string Icon);

/// <summary>
/// 核心报告的实际连接
/// </summary>
/// <param name="Id">内核连接标识</param>
/// <param name="Path">所属进程路径</param>
/// <param name="Target">目标主机与端口</param>
/// <param name="Network">传输协议</param>
/// <param name="Outbound">代理链实际节点</param>
/// <param name="Rule">命中规则</param>
/// <param name="Upload">已上传字节</param>
/// <param name="Download">已下载字节</param>
/// <param name="Started">建连时刻</param>
public sealed record LadderConnection(
    string Id,
    string Path,
    string Target,
    string Network,
    string Outbound,
    string Rule,
    long Upload,
    long Download,
    string Started);

/// <summary>
/// 单次内核运行状态与有界连接快照
/// </summary>
/// <param name="Installed">已安装受控服务</param>
/// <param name="Running">控制接口可用</param>
/// <param name="Tun">虚拟接口实际存在</param>
/// <param name="Conflict">接管阻塞原因</param>
/// <param name="Pending">待确认截止时间</param>
/// <param name="ActiveVersion">已应用配置版本</param>
/// <param name="Upload">累计上传字节</param>
/// <param name="Download">累计下载字节</param>
/// <param name="Connections">活跃连接</param>
/// <param name="Apps">宿主应用集合</param>
/// <param name="Delays">最近节点延迟</param>
/// <param name="Message">异常或操作摘要</param>
public sealed record LadderRuntime(
    bool Installed,
    bool Running,
    bool Tun,
    string Conflict,
    string Pending,
    int ActiveVersion,
    long Upload,
    long Download,
    LadderConnection[] Connections,
    LadderApp[] Apps,
    Dictionary<string, int> Delays,
    string Message);

/// <summary>
/// 限定在本机 Ladder 实例上的操作
/// </summary>
/// <param name="Action">允许的操作标识</param>
/// <param name="Version">目标配置版本</param>
/// <param name="Target">节点或连接标识或待确认时间</param>
/// <param name="Client">受保护的管理来源地址</param>
/// <param name="Policy">仅发布和预检时携带的策略</param>
/// <param name="Nodes">编译所需节点</param>
/// <param name="Geo">本次发布指定的离线数据版本</param>
public sealed record LadderRequest(
    string Action,
    int Version,
    string Target,
    string Client,
    LadderPolicy? Policy,
    LadderNode[] Nodes,
    LadderGeoRelease? Geo = null);

/// <summary>
/// 代理执行结果
/// </summary>
/// <param name="Runtime">真实运行状态</param>
/// <param name="Lines">脱敏预览或日志</param>
/// <param name="Delay">测速毫秒数</param>
public sealed record LadderResult(
    LadderRuntime Runtime,
    string[] Lines,
    int Delay);

/// <summary>
/// 描述经内核流式进程网关传输的双向帧
/// </summary>
/// <param name="Kind">帧类型 (stdout, stderr, stdin, eof, signal 或 exit)</param>
/// <param name="Data">文本或 Base64 编码的负载数据</param>
/// <param name="ExitCode">进程退出码 (仅 exit 帧携带)</param>
/// <param name="Signal">目标信号编号 (仅 signal 帧携带)</param>
/// <param name="IsBase64">负载数据是否采用 Base64 编码</param>
internal sealed record LadderProcessFrame(
    string Kind,
    string? Data = null,
    int? ExitCode = null,
    int? Signal = null,
    bool IsBase64 = false);
