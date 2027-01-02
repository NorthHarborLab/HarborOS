namespace MistyBerry.HostBridge;

/// <summary>
/// 当前 Linux 用户的默认输出状态
/// </summary>
/// <param name="Volume">输出音量百分比</param>
/// <param name="Muted">输出是否静音</param>
/// <param name="Available">输出设备是否可用</param>
/// <param name="Backend">实际后端名称</param>
public sealed record HostAudioState(int Volume, bool Muted, bool Available, string? Backend);

/// <summary>
/// 可选修改默认输出并读取新状态
/// </summary>
/// <param name="Uid">桌面用户编号</param>
/// <param name="Volume">音量百分比</param>
/// <param name="Muted">静音开关</param>
public sealed record HostAudioPayload(int? Uid = null, int? Volume = null, bool? Muted = null);

/// <summary>
/// 无线网卡看到的单个接入点
/// </summary>
/// <param name="Device">无线接口名</param>
/// <param name="Bssid">接入点物理地址</param>
/// <param name="Ssid">广播名称</param>
/// <param name="Signal">信号强度百分比</param>
/// <param name="Security">安全类型, 空串表示开放网络</param>
/// <param name="Connected">当前接口是否连接到此接入点</param>
public sealed record HostWifiNetwork(
    string Device,
    string Bssid,
    string Ssid,
    int Signal,
    string Security,
    bool Connected);

/// <summary>
/// 无线电开关及可见接入点快照
/// </summary>
/// <param name="Enabled">无线电是否已开启</param>
/// <param name="Networks">按无线接口和接入点区分的网络</param>
public sealed record HostWifiState(bool Enabled, HostWifiNetwork[] Networks);

/// <summary>
/// 仅限本机代理的无线网络操作
/// </summary>
/// <param name="Operation">状态读取, 扫描, 开关无线电, 连接或断开</param>
/// <param name="Device">列表返回的无线接口名</param>
/// <param name="Bssid">列表返回的接入点物理地址</param>
/// <param name="Password">可选的单次连接口令</param>
/// <param name="Enabled">执行 radio 时的目标开关状态, 空值表示仅读取</param>
public sealed record HostWifiRequest(
    string Operation = "status",
    string? Device = null,
    string? Bssid = null,
    string? Password = null,
    bool? Enabled = null)
{
    /// <summary>
    /// 防止诊断文本带出网络信息及凭据
    /// </summary>
    /// <returns>仅包含操作名的摘要</returns>
    public override string ToString() => Operation;
}
