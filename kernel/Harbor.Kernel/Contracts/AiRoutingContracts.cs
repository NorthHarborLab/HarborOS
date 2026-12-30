using System.Text.Json.Serialization;

namespace Harbor.Kernel.Contracts;

/// <summary>
/// 限定一个账号应用及用途的候选推理策略, 默认不允许委托或收费
/// </summary>
/// <param name="AppId">获准应用</param>
/// <param name="AccountId">账号十进制字符串</param>
/// <param name="Capability">决策或重排</param>
/// <param name="Purpose">固定用途标识</param>
/// <param name="Channels">按配置顺序的版本化渠道键</param>
/// <param name="Priority">顺序价格速度或质量优先</param>
/// <param name="AllowRemote">允许此目的使用所列远程渠道</param>
/// <param name="MaximumUsd">单次费用上限, 零为禁止付费</param>
/// <param name="Enabled">是否启用</param>
/// <param name="Revision">提交前读取的版本, 新建为零</param>
/// <param name="AllowTasks">是否另行允许经授权的委托任务</param>
public sealed record AiCandidatePolicy(string AppId, string AccountId, string Capability, string Purpose, string[] Channels,
    string Priority, bool AllowRemote, decimal MaximumUsd, bool Enabled, long Revision, bool AllowTasks = false);

/// <summary>
/// 由受信适配器发布的能力, 不接收应用提供的价格或位置
/// </summary>
/// <param name="Model">绑定提供商的逻辑名</param>
/// <param name="Version">不可变的运行版本</param>
/// <param name="Capability">单一能力</param>
/// <param name="Location">本地或线上</param>
/// <param name="PriceUsd">每单位最高美元价格</param>
/// <param name="Unit">按次或按候选计费</param>
/// <param name="LatencyMs">可选的实测延迟毫秒</param>
/// <param name="Quality">可选的同任务校准质量</param>
public sealed record AiCandidateChannel(string Model, string Version, string Capability, string Location,
    decimal PriceUsd, string Unit, int? LatencyMs = null, decimal? Quality = null)
{
    /// <summary>
    /// 固定提供方及版本的授权键, 变更版本需管理员重新选择
    /// </summary>
    public string Key => $"{Capability}/{Location}/{Model}/{Version}";
}

/// <summary>
/// 管理端允许读取的策略与已注册渠道快照
/// </summary>
/// <param name="Policies">已保存的范围规则</param>
/// <param name="Channels">可用模型能力</param>
/// <param name="AccountId">当前账号编号</param>
public sealed record AiRoutingSnapshot(AiCandidatePolicy[] Policies, AiCandidateChannel[] Channels, string AccountId);

/// <summary>
/// 受限的调用追溯信息, 不包含输入或结果正文
/// </summary>
/// <param name="Id">调用编号</param>
/// <param name="App">应用来源</param>
/// <param name="Account">账号</param>
/// <param name="Purpose">已授权用途</param>
/// <param name="Capability">能力</param>
/// <param name="Model">模型</param>
/// <param name="Version">版本</param>
/// <param name="Location">执行位置</param>
/// <param name="Revision">策略版本</param>
/// <param name="Attempt">选路候选序号</param>
/// <param name="Reason">回退原因</param>
/// <param name="Status">结算状态</param>
/// <param name="Error">固定错误类别</param>
/// <param name="Cost">预占或实际美元</param>
/// <param name="DurationMs">毫秒</param>
/// <param name="Unit">计量类型</param>
/// <param name="Units">计量数量</param>
/// <param name="CreatedAtMs">调用时间</param>
/// <param name="TaskScope">在途委托任务标识</param>
/// <param name="RequestId">应用生成的幂等请求标识</param>
public sealed record AiRouteUsage(string Id, string App, string Account, string Purpose, string Capability, string Model,
    string Version, string Location, long Revision, int Attempt, string? Reason, string Status, string? Error,
    string Cost, long DurationMs, string Unit, int Units, long CreatedAtMs, string? TaskScope, string RequestId);

/// <summary>
/// 注册路由配置与审计查询的静态序列化元数据
/// </summary>
[JsonSerializable(typeof(AiRoutingSnapshot))]
[JsonSerializable(typeof(AiCandidatePolicy))]
[JsonSerializable(typeof(AiRouteUsage[]))]
public sealed partial class KernelJsonContext
{
}
