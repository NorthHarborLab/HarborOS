using System.Text.Json.Serialization;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 描述分流代理全局网络与接管设置
/// </summary>
/// <param name="Tun">是否启用透明接管</param>
/// <param name="Ipv6">是否同时接管双栈流量</param>
/// <param name="Dns">是否接管标准域名查询</param>
/// <param name="FakeIp">是否启用虚拟地址池</param>
/// <param name="MixedPort">本机混合代理端口</param>
/// <param name="Outbound">默认出站标识</param>
/// <param name="Resolver">默认上游解析地址</param>
/// <param name="Exclusions">排除的目标网段数组</param>
/// <param name="LanCidr">可选局域网允许范围</param>
/// <param name="DesktopProxy">兼容旧版草稿的保留值, 发布时忽略</param>
/// <param name="AllFailed">所有可用代理均无法连接时的处理方式, 默认拒绝且仅显式配置允许直连</param>
public sealed record LadderSettingsDto(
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
/// 描述单个程序与出站的持久绑定
/// </summary>
/// <param name="Name">显示名称</param>
/// <param name="Path">可执行路径或进程名</param>
/// <param name="Outbound">出口标识</param>
/// <param name="Forced">是否优先于例外规则</param>
/// <param name="Fallback">代理故障时的候选范围, 支持自动, 仅组内和锁定单节点</param>
/// <param name="AllFailed">候选耗尽时继承全局, 拒绝或显式直连, 锁定时始终拒绝</param>
public sealed record LadderAppBindingDto(
    string Name,
    string Path,
    string Outbound,
    bool Forced = false,
    string Fallback = "auto",
    string AllFailed = "inherit");

/// <summary>
/// 描述节点选择策略组
/// </summary>
/// <param name="Name">组名称</param>
/// <param name="Mode">调度模式</param>
/// <param name="Members">成员节点标识集合</param>
public sealed record LadderGroupDto(
    string Name,
    string Mode,
    string[] Members);

/// <summary>
/// 描述分流规则内的单条匹配条件
/// </summary>
/// <param name="Kind">字段类型</param>
/// <param name="Value">目标值</param>
/// <param name="Negate">是否取反</param>
public sealed record LadderConditionDto(
    string Kind,
    string Value,
    bool Negate);

/// <summary>
/// 描述有序的分流决策规则
/// </summary>
/// <param name="Name">规则名称</param>
/// <param name="Enabled">是否启用</param>
/// <param name="MatchAll">是否需要满足全部条件</param>
/// <param name="Conditions">条件数组</param>
/// <param name="Outbound">命中出口</param>
/// <param name="Id">规则唯一标识</param>
/// <param name="General">是否为基础规则</param>
public sealed record LadderRuleDto(
    string Name,
    bool Enabled,
    bool MatchAll,
    LadderConditionDto[] Conditions,
    string Outbound,
    string Id = "",
    bool General = false);

/// <summary>
/// 描述规则集条目快照
/// </summary>
/// <param name="Id">规则集标识</param>
/// <param name="Name">显示名称</param>
/// <param name="Kind">类型 (domain 或 ipcidr)</param>
/// <param name="Entries">规范化条目列表</param>
/// <param name="Remote">是否来自远程订阅</param>
/// <param name="Interval">刷新间隔小时数</param>
/// <param name="Updated">最后更新时间</param>
/// <param name="Added">本次新增数量</param>
/// <param name="Removed">本次移除数量</param>
public sealed record LadderRuleSetDto(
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
/// 描述指定域名的 DNS 路由规则
/// </summary>
/// <param name="Kind">条件类型</param>
/// <param name="Value">匹配值</param>
/// <param name="Servers">上游地址数组</param>
/// <param name="Outbound">解析出口</param>
public sealed record LadderDnsRuleDto(
    string Kind,
    string Value,
    string[] Servers,
    string Outbound);

/// <summary>
/// 描述域名解析总策略
/// </summary>
/// <param name="Servers">默认上游列表</param>
/// <param name="Bootstrap">引导解析地址</param>
/// <param name="Rules">特定域名规则</param>
/// <param name="Options">独立上游及缓存过滤策略</param>
public sealed record LadderDnsPolicyDto(
    string[] Servers,
    string[] Bootstrap,
    LadderDnsRuleDto[] Rules,
    LadderDnsOptions? Options = null);

/// <summary>
/// 描述完整的分流策略草稿
/// </summary>
/// <param name="Settings">入口设置</param>
/// <param name="Bindings">应用出口绑定</param>
/// <param name="Groups">策略组列表</param>
/// <param name="Rules">决策规则列表</param>
/// <param name="Sets">规则集快照</param>
/// <param name="DnsPolicy">DNS 策略</param>
/// <param name="Schema">策略版本</param>
/// <param name="Engine">运行内核标识</param>
public sealed record LadderPolicyDto(
    LadderSettingsDto Settings,
    LadderAppBindingDto[] Bindings,
    LadderGroupDto[] Groups,
    LadderRuleDto[] Rules,
    LadderRuleSetDto[]? Sets = null,
    LadderDnsPolicyDto? DnsPolicy = null,
    int? Schema = 2,
    string Engine = "mihomo");

/// <summary>
/// 描述节点视图或持久记录
/// </summary>
/// <param name="Id">节点标识</param>
/// <param name="Name">私库存储原名, 在展示视图中优先显示别名</param>
/// <param name="Protocol">协议类型</param>
/// <param name="Server">服务端主机</param>
/// <param name="Port">端口</param>
/// <param name="Subscription">归属订阅标识</param>
/// <param name="Available">当前是否可用</param>
/// <param name="Reality">是否启用 REALITY</param>
/// <param name="RawUri">仅服务端内部保存的原始链接</param>
/// <param name="Alias">用户自定义显示名称, 不参与节点身份匹配或内核编译</param>
/// <param name="OriginalName">只在展示视图中补充的订阅原名</param>
public sealed record LadderNodeDto(
    string Id,
    string Name,
    string Protocol,
    string Server,
    int Port,
    string Subscription,
    bool Available,
    bool Reality = false,
    string? RawUri = null,
    string? Alias = null,
    string? OriginalName = null);

/// <summary>
/// 修改单个已保存节点的显示名称, 同时核对草稿和上一次读取的别名
/// </summary>
/// <param name="Version">当前草稿版本号</param>
/// <param name="Id">节点稳定标识</param>
/// <param name="Alias">最多八十个字符, 清空时恢复原名</param>
/// <param name="PreviousAlias">界面打开时的别名, 未设置时为空</param>
internal sealed record LadderNodeAliasRequest(int Version, string Id, string Alias, string? PreviousAlias = null);

/// <summary>
/// 描述被跳过的节点导入明细
/// </summary>
/// <param name="Location">原始位置</param>
/// <param name="Name">节点名</param>
/// <param name="Reason">跳过原因</param>
public sealed record LadderSkippedNodeDto(
    string Location,
    string Name,
    string Reason);

/// <summary>
/// 描述单次订阅导入报告
/// </summary>
/// <param name="Imported">导入数量</param>
/// <param name="Skipped">跳过明细数组</param>
public sealed record LadderImportReportDto(
    int Imported,
    LadderSkippedNodeDto[] Skipped);

/// <summary>
/// 描述节点订阅源元数据
/// </summary>
/// <param name="Id">订阅标识</param>
/// <param name="Name">订阅名称</param>
/// <param name="Interval">自动刷新小时数</param>
/// <param name="Updated">最后更新时间</param>
/// <param name="Traffic">流量摘要</param>
/// <param name="Report">最近导入报告</param>
/// <param name="Url">仅服务端保存的订阅地址</param>
public sealed record LadderSubscriptionDto(
    string Id,
    string Name,
    int Interval,
    string Updated,
    string Traffic,
    LadderImportReportDto? Report = null,
    string? Url = null);

/// <summary>
/// 描述宿主机发现的活动应用信息
/// </summary>
/// <param name="Name">应用名称</param>
/// <param name="Path">路径或进程名</param>
/// <param name="Processes">活动进程数</param>
/// <param name="Icon">图标标识</param>
public sealed record LadderAppDto(
    string Name,
    string Path,
    int Processes,
    string Icon);

/// <summary>
/// 描述实时代理连接条目
/// </summary>
/// <param name="Id">连接标识</param>
/// <param name="Path">进程路径</param>
/// <param name="Target">目标地址</param>
/// <param name="Network">传输协议</param>
/// <param name="Outbound">出站标识</param>
/// <param name="Rule">命中规则</param>
/// <param name="Upload">上行字节</param>
/// <param name="Download">下行字节</param>
/// <param name="Started">开始时间</param>
public sealed record LadderConnectionDto(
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
/// 描述分流内核运行快照
/// </summary>
/// <param name="Installed">是否已安装内核</param>
/// <param name="Running">是否运行中</param>
/// <param name="Tun">是否启用 TUN</param>
/// <param name="Conflict">冲突信息</param>
/// <param name="Pending">待确认回滚截止时间</param>
/// <param name="ActiveVersion">当前运行版本</param>
/// <param name="Upload">累计上行字节</param>
/// <param name="Download">累计下行字节</param>
/// <param name="Connections">活动连接列表</param>
/// <param name="Apps">活动应用列表</param>
/// <param name="Delays">节点延迟毫秒表</param>
/// <param name="Message">状态说明</param>
/// <param name="Traffic">可选的主机流量累计, 未部署采样服务时省略</param>
/// <param name="Usage">可选的节点与应用持久化累计流量, 未部署新版采样服务时省略</param>
public sealed record LadderRuntimeDto(
    bool Installed,
    bool Running,
    bool Tun,
    string Conflict,
    string Pending,
    int ActiveVersion,
    long Upload,
    long Download,
    LadderConnectionDto[] Connections,
    LadderAppDto[] Apps,
    Dictionary<string, int> Delays,
    string Message,
    LadderTraffic? Traffic = null,
    LadderTrafficUsage? Usage = null);

/// <summary>
/// 描述完整的脱敏配置与运行状态视图
/// </summary>
/// <param name="Version">当前草稿版本</param>
/// <param name="Nodes">脱敏节点数组</param>
/// <param name="Subscriptions">脱敏订阅数组</param>
/// <param name="Policy">分流策略</param>
/// <param name="Runtime">运行快照</param>
public sealed record LadderStateDto(
    int Version,
    LadderNodeDto[] Nodes,
    LadderSubscriptionDto[] Subscriptions,
    LadderPolicyDto Policy,
    LadderRuntimeDto Runtime);

/// <summary>
/// 描述仅持久化在私有库中的完整档案
/// </summary>
/// <param name="Version">版本号</param>
/// <param name="Nodes">节点数组</param>
/// <param name="Subscriptions">订阅数组</param>
/// <param name="Policy">分流策略</param>
/// <param name="Sources">规则集私密来源字典</param>
/// <param name="Geo">已校验且随策略发布的数据版本</param>
public sealed record LadderProfileDocument(
    int Version,
    LadderNodeDto[] Nodes,
    LadderSubscriptionDto[] Subscriptions,
    LadderPolicyDto Policy,
    Dictionary<string, string> Sources,
    LadderGeoRelease? Geo = null);

/// <summary>
/// 描述模拟匹配探针上下文
/// </summary>
/// <param name="Host">目标域名</param>
/// <param name="Ip">目标地址</param>
/// <param name="Source">来源地址</param>
/// <param name="Path">进程路径</param>
/// <param name="Port">目标端口</param>
/// <param name="Network">网络协议</param>
/// <param name="Uid">系统用户编号</param>
public sealed record LadderProbeDto(
    string Host,
    string Ip,
    string Source,
    string Path,
    int Port,
    string Network,
    string Uid);

/// <summary>
/// 描述策略评估步骤记录
/// </summary>
/// <param name="Id">规则标识</param>
/// <param name="Name">规则名称</param>
/// <param name="Layer">层级编号</param>
/// <param name="Status">命中状态</param>
/// <param name="Detail">判定依据</param>
/// <param name="Outbound">输出出口</param>
public sealed record LadderTraceDto(
    string Id,
    string Name,
    int Layer,
    string Status,
    string Detail,
    string Outbound);

/// <summary>
/// 描述策略评估响应
/// </summary>
/// <param name="Outbound">命中出口</param>
/// <param name="Dns">解析策略说明</param>
/// <param name="Steps">步骤明细</param>
/// <param name="Warnings">提示与冲突列表</param>
public sealed record LadderEvaluationDto(
    string Outbound,
    string Dns,
    LadderTraceDto[] Steps,
    string[] Warnings);

/// <summary>
/// 描述保存策略请求
/// </summary>
/// <param name="Version">期望版本</param>
/// <param name="Policy">待保存策略</param>
/// <param name="GeoTag">指定已下载版本, 省略时保留原版本</param>
public sealed record LadderSavePolicyRequest(
    int Version,
    LadderPolicyDto Policy,
    string? GeoTag = null);

/// <summary>
/// 描述导入节点或订阅请求
/// </summary>
/// <param name="Version">期望版本</param>
/// <param name="Data">分享文本或订阅链接</param>
/// <param name="Name">订阅名</param>
/// <param name="Subscription">已有订阅标识</param>
/// <param name="Interval">刷新小时数</param>
public sealed record LadderImportNodesRequest(
    int Version,
    string Data,
    string Name = "",
    string Subscription = "",
    int Interval = 0);

/// <summary>
/// 描述移除节点或订阅请求
/// </summary>
/// <param name="Version">期望版本</param>
/// <param name="Id">目标标识</param>
public sealed record LadderRemoveRequest(
    int Version,
    string Id);

/// <summary>
/// 描述版本预览请求
/// </summary>
/// <param name="Version">目标版本</param>
public sealed record LadderVersionRequest(
    int Version);

/// <summary>
/// 描述模拟或 DNS 探测请求
/// </summary>
/// <param name="Version">目标版本</param>
/// <param name="Probe">探测参数</param>
public sealed record LadderSimulationRequest(
    int Version,
    LadderProbeDto Probe);

/// <summary>
/// 描述导入规则集请求
/// </summary>
/// <param name="Version">期望版本</param>
/// <param name="Id">已有规则集标识</param>
/// <param name="Name">名称</param>
/// <param name="Kind">类型</param>
/// <param name="Remote">是否远程来源</param>
/// <param name="Interval">刷新间隔</param>
/// <param name="Data">规则文本或 HTTPS 地址</param>
public sealed record LadderSetInputRequest(
    int Version,
    string Id,
    string Name,
    string Kind,
    bool Remote,
    int Interval,
    string Data);

/// <summary>
/// 描述刷新规则集请求
/// </summary>
/// <param name="Version">期望版本</param>
/// <param name="Id">规则集标识</param>
public sealed record LadderRefreshSetRequest(
    int Version,
    string Id);

/// <summary>
/// 描述内核控制指令请求
/// </summary>
/// <param name="Version">目标版本</param>
/// <param name="Action">动作 (apply, stop, confirm, rollback)</param>
/// <param name="Pending">待确认时间戳</param>
public sealed record LadderControlRequest(
    int Version,
    string Action,
    string Pending = "");

/// <summary>
/// 描述单个目标标识操作请求
/// </summary>
/// <param name="Id">目标标识</param>
public sealed record LadderIdRequest(
    string Id);

/// <summary>
/// 描述自动刷新调度配置响应
/// </summary>
/// <param name="AutoRefreshEnabled">是否启用自动刷新</param>
/// <param name="ScheduleKind">调度类型</param>
/// <param name="IntervalSeconds">间隔秒数</param>
/// <param name="CronExpression">Cron 表达式</param>
/// <param name="TimeZoneId">时区标识</param>
/// <param name="Revision">修订号</param>
/// <param name="UpdatedAtUtc">更新时间</param>
/// <param name="Synced">是否已同步内核</param>
/// <param name="NextRunAt">预计下次检查的世界时</param>
/// <param name="LastRunAt">最近一次实际检查的世界时</param>
/// <param name="LastStatus">最近一次实际检查结果</param>
/// <param name="Succeeded">最近一次成功刷新的项目数</param>
/// <param name="Failed">最近一次刷新失败的项目数</param>
/// <param name="LastSucceededAt">最后一次有项目刷新成功的时刻</param>
public sealed record LadderRefreshScheduleDto(
    bool AutoRefreshEnabled,
    string ScheduleKind,
    int IntervalSeconds,
    string? CronExpression,
    string TimeZoneId,
    string Revision,
    string UpdatedAtUtc,
    bool Synced = true,
    string? NextRunAt = null,
    string? LastRunAt = null,
    string? LastStatus = null,
    int Succeeded = 0,
    int Failed = 0,
    string? LastSucceededAt = null);

/// <summary>
/// 描述更新自动刷新调度请求
/// </summary>
/// <param name="AutoRefreshEnabled">是否启用</param>
/// <param name="ScheduleKind">调度类型</param>
/// <param name="IntervalSeconds">间隔秒数</param>
/// <param name="CronExpression">Cron 表达式</param>
/// <param name="TimeZoneId">时区标识</param>
/// <param name="Revision">修订号</param>
public sealed record LadderRefreshScheduleUpdateRequest(
    bool AutoRefreshEnabled,
    string ScheduleKind,
    int IntervalSeconds,
    string? CronExpression,
    string TimeZoneId,
    string? Revision = null);

/// <summary>
/// 描述 DNS 预览响应
/// </summary>
/// <param name="Description">解析结果说明</param>
public sealed record LadderDnsPreviewDto(
    string Description);

/// <summary>
/// 描述 DNS 在线探测响应
/// </summary>
/// <param name="Description">解析说明</param>
/// <param name="Elapsed">耗时毫秒</param>
/// <param name="Addresses">解析地址数组</param>
public sealed record LadderDnsTestDto(
    string Description,
    int Elapsed,
    string[] Addresses);

/// <summary>
/// 描述后端运行状态响应
/// </summary>
/// <param name="Username">调用用户名</param>
/// <param name="SudoActive">是否已提权</param>
/// <param name="Pid">后端进程号</param>
/// <param name="DataDirectory">私有数据目录</param>
/// <param name="Version">配置版本号</param>
public sealed record LadderStatusResponse(
    string Username,
    bool SudoActive,
    int Pid,
    string DataDirectory,
    int Version);

/// <summary>
/// 描述标准错误响应信封
/// </summary>
/// <param name="Code">稳定机器错误码</param>
/// <param name="Message">错误描述</param>
public sealed record LadderErrorDto(
    string Code,
    string Message);

/// <summary>
/// 提供 MistyBerry Ladder Native AOT 零反射 JSON 源生成上下文
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(Dictionary<string, int>), TypeInfoPropertyName = "GeoCounts")]
[JsonSerializable(typeof(LadderGeoSchedule))]
[JsonSerializable(typeof(LadderGeoSwitch))]
[JsonSerializable(typeof(LadderGeoStatus))]
[JsonSerializable(typeof(LadderGeoRelease))]
[JsonSerializable(typeof(LadderGeoDownload))]
[JsonSerializable(typeof(LadderEngine[]))]
[JsonSerializable(typeof(LadderInterface[]))]
[JsonSerializable(typeof(LadderInterfaceRequest))]
[JsonSerializable(typeof(LadderSettingsDto))]
[JsonSerializable(typeof(LadderAppBindingDto))]
[JsonSerializable(typeof(LadderGroupDto))]
[JsonSerializable(typeof(LadderConditionDto))]
[JsonSerializable(typeof(LadderRuleDto))]
[JsonSerializable(typeof(LadderRuleSetDto))]
[JsonSerializable(typeof(LadderDnsRuleDto))]
[JsonSerializable(typeof(LadderDnsPolicyDto))]
[JsonSerializable(typeof(LadderPolicyDto))]
[JsonSerializable(typeof(LadderNodeDto))]
[JsonSerializable(typeof(LadderNodeAliasRequest))]
[JsonSerializable(typeof(LadderSkippedNodeDto))]
[JsonSerializable(typeof(LadderImportReportDto))]
[JsonSerializable(typeof(LadderSubscriptionDto))]
[JsonSerializable(typeof(LadderAppDto))]
[JsonSerializable(typeof(LadderConnectionDto))]
[JsonSerializable(typeof(LadderConnectionDto[]))]
[JsonSerializable(typeof(LadderTrafficUsage))]
[JsonSerializable(typeof(Dictionary<string, LadderTrafficBytes>))]
[JsonSerializable(typeof(LadderRuntimeDto))]
[JsonSerializable(typeof(LadderStateDto))]
[JsonSerializable(typeof(LadderProfileDocument))]
[JsonSerializable(typeof(LadderProbeDto))]
[JsonSerializable(typeof(LadderTraceDto))]
[JsonSerializable(typeof(LadderEvaluationDto))]
[JsonSerializable(typeof(LadderSavePolicyRequest))]
[JsonSerializable(typeof(LadderImportNodesRequest))]
[JsonSerializable(typeof(LadderRemoveRequest))]
[JsonSerializable(typeof(LadderVersionRequest))]
[JsonSerializable(typeof(LadderSimulationRequest))]
[JsonSerializable(typeof(LadderSetInputRequest))]
[JsonSerializable(typeof(LadderRefreshSetRequest))]
[JsonSerializable(typeof(LadderControlRequest))]
[JsonSerializable(typeof(LadderIdRequest))]
[JsonSerializable(typeof(LadderRefreshScheduleDto))]
[JsonSerializable(typeof(LadderRefreshScheduleUpdateRequest))]
[JsonSerializable(typeof(LadderDnsPreviewDto))]
[JsonSerializable(typeof(LadderDnsTestDto))]
[JsonSerializable(typeof(LadderStatusResponse))]
[JsonSerializable(typeof(LadderErrorDto))]
[JsonSerializable(typeof(LadderProcessFrame))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(Dictionary<string, int>))]
internal sealed partial class LadderJsonContext : JsonSerializerContext
{
}
