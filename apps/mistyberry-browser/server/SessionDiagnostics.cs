using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 只汇总本次会话的代理建连结果, 不保存网址, 地址, 账号或请求内容
/// </summary>
/// <param name="Route">最后成功的浏览器出口类型, 不推测宿主机分流结果</param>
/// <param name="Rule">最后成功的目标放行范围</param>
/// <param name="ConnectMs">最近一次建连耗时, 不含网页传输及解析</param>
/// <param name="Connected">成功建连次数</param>
/// <param name="SystemDns">系统域名解析尝试次数</param>
/// <param name="FallbackDns">遇到虚拟地址后补查的次数</param>
/// <param name="Literals">地址字面量次数</param>
/// <param name="DnsErrors">解析失败次数</param>
/// <param name="Blocked">策略拒绝次数</param>
/// <param name="Timeouts">建连超时次数</param>
/// <param name="ConnectErrors">其他建连失败次数</param>
public sealed record EgressSnapshot(string? Route = null, string? Rule = null, long? ConnectMs = null,
    long Connected = 0, long SystemDns = 0, long FallbackDns = 0, long Literals = 0,
    long DnsErrors = 0, long Blocked = 0, long Timeouts = 0, long ConnectErrors = 0);

/// <summary>
/// 来自当前会话容器的单次资源采样
/// </summary>
/// <param name="UsageBytes">容器内存记账总量, 含缓存</param>
/// <param name="LimitBytes">容器内存上限</param>
/// <param name="Throttled">自启动以来受到处理器限流的调度周期数</param>
public sealed record ContainerSample(long UsageBytes, long LimitBytes, long? Throttled);

/// <summary>
/// 供桌面手动查看的诊断快照, 独立于页面操作与主脑状态
/// </summary>
/// <param name="Network">会话代理的累计计数</param>
/// <param name="Desktop">容器启动时的实际配置, 系统沙箱为空</param>
/// <param name="Resources">内核可用时的容器资源样本</param>
public sealed record SessionDiagnostics(EgressSnapshot Network, DesktopOptions? Desktop, ContainerSample? Resources);

/// <summary>
/// 只读取调用人现存的会话, 不延长其空闲期限
/// </summary>
internal sealed partial class BrowserSessionManager
{
    /// <summary>
    /// 读取代理快照与单个已启动容器的资源计数, 兼容系统沙箱
    /// </summary>
    /// <param name="caller">经过网关校验的前台账号</param>
    /// <param name="id">归属该账号的会话编号</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>无网址和身份信息的聚合诊断样本</returns>
    internal async Task<SessionDiagnostics> DiagnosticsAsync(MistyBerryCallerIdentity caller, string id, CancellationToken ct)
    {
        var session = Find(caller, id);
        var container = session.Container;
        var sample = container is null ? null : await container.SampleAsync(ct);
        return new SessionDiagnostics(session.Proxy.Snapshot, container?.Desktop, sample);
    }
}

/// <summary>
/// 通过已绑定应用身份的内核代理获取自身容器的瞬时状态
/// </summary>
internal sealed partial class SelkiesContainer
{
    /// <summary>
    /// 在启动时固定实际配置, 不随账号偏好变化
    /// </summary>
    internal DesktopOptions? Desktop { get; private set; }

    /// <summary>
    /// 查询完整容器编号的一次性统计, 引擎繁忙或采样缺失时仅省略资源数据
    /// </summary>
    /// <param name="ct">前台请求取消信号</param>
    /// <returns>可选的内存和处理器采样</returns>
    internal async Task<ContainerSample?> SampleAsync(CancellationToken ct)
    {
        if (_id is not { } id)
        {
            return null;
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var result = await send(new("GET", $"/v1.45/containers/{id}/stats?stream=false&one-shot=true"), deadline.Token);
            if (result.StatusCode != 200)
            {
                return null;
            }
            using var doc = JsonDocument.Parse(result.Body);
            var root = doc.RootElement;
            if (!root.TryGetProperty("memory_stats", out var memory) ||
                !memory.TryGetProperty("usage", out var used) || !used.TryGetInt64(out var usage) || usage < 0 ||
                !memory.TryGetProperty("limit", out var max) || !max.TryGetInt64(out var limit) || limit <= 0)
            {
                return null;
            }
            long? throttled = root.TryGetProperty("cpu_stats", out var cpu) &&
                cpu.TryGetProperty("throttling_data", out var data) && data.TryGetProperty("throttled_periods", out var periods) &&
                periods.TryGetInt64(out var value) && value >= 0 ? value : null;
            return new ContainerSample(usage, limit, throttled);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or HttpRequestException or
            MistyBerrySdkException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
