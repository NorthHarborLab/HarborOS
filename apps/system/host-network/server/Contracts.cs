using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MistyBerry.Network.Server;

/// <summary>
/// 兼容字符串或整数形式的路由标记与防火墙标记反序列化转换器
/// </summary>
internal sealed class FlexibleNullableStringConverter : JsonConverter<string?>
{
    /// <summary>
    /// 读取 JSON 字符串, 数值或布尔标量并统一转换为字符串表示
    /// </summary>
    /// <param name="reader">UTF-8 JSON 读取器</param>
    /// <param name="typeToConvert">目标属性类型</param>
    /// <param name="options">序列化选项</param>
    /// <returns>转换后的字符串或空值</returns>
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number when reader.TryGetInt64(out var num) => num.ToString(CultureInfo.InvariantCulture),
            JsonTokenType.Number => reader.GetDouble().ToString(CultureInfo.InvariantCulture),
            JsonTokenType.True => "true",
            JsonTokenType.False => "false",
            _ => throw new JsonException("无法将该 JSON 节点转换为字符串"),
        };
    }

    /// <summary>
    /// 将可空字符串按标准 JSON 字符串或 null 写出
    /// </summary>
    /// <param name="writer">UTF-8 JSON 写入器</param>
    /// <param name="value">待写出的字符串值</param>
    /// <param name="options">序列化选项</param>
    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }
}

/// <summary>
/// 兼容整数或可解析数字字符串的整数转换器
/// </summary>
internal sealed class FlexibleNullableInt32Converter : JsonConverter<int?>
{
    /// <summary>
    /// 读取 JSON 数值或数字字符串并转换为可空 32 位整数
    /// </summary>
    /// <param name="reader">UTF-8 JSON 读取器</param>
    /// <param name="typeToConvert">目标属性类型</param>
    /// <param name="options">序列化选项</param>
    /// <returns>解析得到的整数或空值</returns>
    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType == JsonTokenType.Number)
        {
            if (reader.TryGetInt32(out var exact))
            {
                return exact;
            }

            return (int)Math.Round(reader.GetDouble(), MidpointRounding.AwayFromZero);
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var raw = reader.GetString()?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                return null;
            }

            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
        }

        throw new JsonException("无法将该 JSON 节点转换为整数");
    }

    /// <summary>
    /// 将可空整数按标准 JSON 数值或 null 写出
    /// </summary>
    /// <param name="writer">UTF-8 JSON 写入器</param>
    /// <param name="value">待写出的整数值</param>
    /// <param name="options">序列化选项</param>
    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteNumberValue(value.Value);
        }
    }
}

/// <summary>
/// 描述后端健康检查接口的最小响应
/// </summary>
/// <param name="Status">服务健康状态标识</param>
/// <param name="Version">软件包语义版本号</param>
internal sealed record ServiceStatusDto(
    string Status,
    string Version);

/// <summary>
/// 描述当前请求调用方的权限与短时 Sudo 提权状态摘要
/// </summary>
/// <param name="Username">当前已认证 OS 登录用户名</param>
/// <param name="IsAdmin">是否为 OS 系统管理员</param>
/// <param name="SudoActive">当前会话是否处于有效短时 Sudo 提权期</param>
internal sealed record CallerSummaryDto(
    string Username,
    bool IsAdmin,
    bool SudoActive);

/// <summary>
/// 描述处于 30 秒防失联确认窗口内的待确认网络变更回滚状态
/// </summary>
/// <param name="RollbackToken">待确认或回滚令牌</param>
/// <param name="Reason">触发回滚保护的变更摘要</param>
/// <param name="ExpiresAtUnixMs">自动回滚截止时间戳 (UTC 毫秒)</param>
/// <param name="RemainingSeconds">距离自动回滚的剩余秒数</param>
internal sealed record PendingRollbackDto(
    string RollbackToken,
    string Reason,
    long ExpiresAtUnixMs,
    int RemainingSeconds);

/// <summary>
/// 描述宿主机实时采样到的 WireGuard 对端运行时握手与流量快照
/// </summary>
/// <param name="PublicKey">对端 X25519 公钥 Base64</param>
/// <param name="HasPresharedKey">运行时是否已装载预共享密钥</param>
/// <param name="Endpoint">对端当前连接源地址与端口</param>
/// <param name="AllowedIps">运行时生效的允许路由 CIDR 列表</param>
/// <param name="LatestHandshakeUnixSec">最近一次成功握手的 Unix 秒级时间戳</param>
/// <param name="RxBytes">累计从该对端接收的字节数</param>
/// <param name="TxBytes">累计向该对端发送的字节数</param>
/// <param name="PersistentKeepaliveSec">保活探测间隔秒数</param>
internal sealed record WireGuardPeerRuntimeDto(
    string PublicKey,
    bool HasPresharedKey = false,
    string? Endpoint = null,
    string[]? AllowedIps = null,
    long LatestHandshakeUnixSec = 0,
    long RxBytes = 0,
    long TxBytes = 0,
    int PersistentKeepaliveSec = 0);

/// <summary>
/// 描述宿主机实时采样到的 WireGuard 接口内核态运行参数
/// </summary>
/// <param name="PublicKey">本机接口 X25519 公钥 Base64</param>
/// <param name="ListenPort">当前监听的 UDP 端口号</param>
/// <param name="FwMark">策略路由防火墙标记文本</param>
/// <param name="Peers">内核态已挂载的对端运行时快照列表</param>
internal sealed record WireGuardRuntimeDto(
    string? PublicKey = null,
    int? ListenPort = null,
    [property: JsonConverter(typeof(FlexibleNullableStringConverter))]
    string? FwMark = null,
    WireGuardPeerRuntimeDto[]? Peers = null);

/// <summary>
/// 描述宿主机单张物理或虚拟网络接口的实时状态与持久化配置归属
/// </summary>
/// <param name="Name">内核网络接口名</param>
/// <param name="Kind">网卡分类 (physical, wireguard, bridge, tun, vlan, veth, loopback, virtual)</param>
/// <param name="OperState">链路操作状态文本</param>
/// <param name="IsUp">网卡是否处于管理启用状态</param>
/// <param name="Carrier">物理载波或虚拟链路是否连通</param>
/// <param name="MacAddress">硬件链路层地址</param>
/// <param name="Mtu">最大传输单元字节数</param>
/// <param name="SpeedMbps">物理协商速率 (Mbps)</param>
/// <param name="Ipv4Addresses">当前绑定的 IPv4 CIDR 地址列表</param>
/// <param name="Ipv6Addresses">当前绑定的 IPv6 CIDR 地址列表</param>
/// <param name="GatewayIpv4">当前接口关联的默认 IPv4 网关</param>
/// <param name="GatewayIpv6">当前接口关联的默认 IPv6 网关</param>
/// <param name="DnsServers">当前接口关联的 DNS 服务器列表</param>
/// <param name="RxBytes">累计接收字节数</param>
/// <param name="TxBytes">累计发送字节数</param>
/// <param name="RxPackets">累计接收数据包数</param>
/// <param name="TxPackets">累计发送数据包数</param>
/// <param name="RxErrors">累计接收错误包数</param>
/// <param name="TxErrors">累计发送错误包数</param>
/// <param name="RxDropped">累计接收丢包数</param>
/// <param name="TxDropped">累计发送丢包数</param>
/// <param name="PersistenceBackend">所属宿主机网络持久化后端标识</param>
/// <param name="Ipv4Mode">IPv4 地址配置模式 (dhcp, static, unknown)</param>
/// <param name="Ipv6Mode">IPv6 地址配置模式 (auto, static, disabled, unknown)</param>
/// <param name="IsManagementInterface">是否为当前承载管理流量的受保护网卡</param>
/// <param name="WireGuard">当类型为 wireguard 时的内核态运行详情</param>
internal sealed record HostInterfaceDto(
    string Name,
    string Kind = "virtual",
    string OperState = "unknown",
    bool IsUp = false,
    bool Carrier = false,
    string? MacAddress = null,
    int Mtu = 1500,
    long? SpeedMbps = null,
    string[]? Ipv4Addresses = null,
    string[]? Ipv6Addresses = null,
    string? GatewayIpv4 = null,
    string? GatewayIpv6 = null,
    string[]? DnsServers = null,
    long RxBytes = 0,
    long TxBytes = 0,
    long RxPackets = 0,
    long TxPackets = 0,
    long RxErrors = 0,
    long TxErrors = 0,
    long RxDropped = 0,
    long TxDropped = 0,
    string PersistenceBackend = "unmanaged",
    string Ipv4Mode = "unknown",
    string Ipv6Mode = "auto",
    bool IsManagementInterface = false,
    WireGuardRuntimeDto? WireGuard = null);

/// <summary>
/// 描述宿主机路由表中的单条 IPv4 或 IPv6 路由记录
/// </summary>
/// <param name="Destination">目标网段 CIDR 或 default</param>
/// <param name="Gateway">下一跳网关 IP 地址</param>
/// <param name="InterfaceName">出站网络接口名称</param>
/// <param name="Protocol">路由来源协议标识</param>
/// <param name="Metric">路由优先级度量值</param>
/// <param name="Scope">路由作用域标识</param>
/// <param name="Table">所属路由表名称或编号</param>
/// <param name="IsIpv6">是否为 IPv6 路由条目</param>
internal sealed record HostRouteEntryDto(
    string Destination,
    string? Gateway = null,
    string InterfaceName = "",
    string? Protocol = null,
    [property: JsonConverter(typeof(FlexibleNullableInt32Converter))]
    int? Metric = null,
    string? Scope = null,
    [property: JsonConverter(typeof(FlexibleNullableStringConverter))]
    string? Table = null,
    bool IsIpv6 = false);

/// <summary>
/// 描述融合私库元数据与实时握手指标后的 WireGuard 对端视图 (绝不含私钥或预共享密钥明文)
/// </summary>
/// <param name="Id">对端记录唯一标识</param>
/// <param name="Name">对端设备或节点显示名称</param>
/// <param name="PublicKey">对端 X25519 公钥 Base64</param>
/// <param name="HasPresharedKey">是否已加密托管预共享密钥</param>
/// <param name="HasClientPrivateKey">是否已加密托管客户端私钥以支持导出和扫码</param>
/// <param name="AssignedIp">Hub 模式下由 IPAM 分配的客户端内网 CIDR</param>
/// <param name="AllowedIps">允许经该对端路由的 CIDR 列表</param>
/// <param name="Endpoint">配置或运行时探测到的对端公网接入地址</param>
/// <param name="PersistentKeepaliveSec">NAT 穿透保活秒数</param>
/// <param name="Enabled">该对端是否启用</param>
/// <param name="LatestHandshakeUnixSec">最近一次握手成功的 Unix 秒级时间戳</param>
/// <param name="RxBytes">累计从该对端接收字节数</param>
/// <param name="TxBytes">累计向该对端发送字节数</param>
/// <param name="IsOnline">是否在最近 180 秒内完成过有效握手</param>
internal sealed record WireGuardPeerDto(
    string Id,
    string Name,
    string PublicKey,
    bool HasPresharedKey,
    bool HasClientPrivateKey,
    string? AssignedIp,
    string[] AllowedIps,
    string? Endpoint,
    int? PersistentKeepaliveSec,
    bool Enabled,
    long LatestHandshakeUnixSec,
    long RxBytes,
    long TxBytes,
    bool IsOnline);

/// <summary>
/// 描述融合私库持久化档案与宿主机实时运行指标的 WireGuard 虚拟网卡详情 (绝不含私钥明文)
/// </summary>
/// <param name="Id">虚拟网卡档案唯一标识</param>
/// <param name="InterfaceName">Linux WireGuard 接口名 (如 wg0)</param>
/// <param name="DisplayName">界面展示名称</param>
/// <param name="Mode">组网模式 (hub, site-to-site, client)</param>
/// <param name="Enabled">持久化的目标启用状态 (开机自动恢复依据)</param>
/// <param name="IsUp">当前宿主机内核中该接口是否实际在线运行</param>
/// <param name="ListenPort">UDP 监听端口</param>
/// <param name="Addresses">本机隧道接口绑定的 IPv4/IPv6 CIDR 列表</param>
/// <param name="ClientPoolCidr">Hub 模式客户端地址分配池 CIDR</param>
/// <param name="Mtu">隧道接口 MTU 值</param>
/// <param name="DnsServers">下发给客户端或本机隧道关联的 DNS 列表</param>
/// <param name="PublicEndpoint">Hub 模式供外部客户端拨入的公网域名或 IP</param>
/// <param name="EnableNatMasquerade">是否开启出站 NAT 伪装内网穿透</param>
/// <param name="NatOutInterface">可选指定的 NAT 出站物理网卡名</param>
/// <param name="AllowLanForwarding">是否允许转发访问宿主机局域网子网</param>
/// <param name="TableMode">路由表策略模式 (auto, off, custom)</param>
/// <param name="CustomTable">自定义策略路由表编号</param>
/// <param name="PublicKey">本机接口 X25519 公钥 Base64</param>
/// <param name="RxBytes">接口累计接收字节数</param>
/// <param name="TxBytes">接口累计发送字节数</param>
/// <param name="Peers">下属对端节点列表</param>
/// <param name="Version">乐观并发控制版本号</param>
/// <param name="UpdatedAtMs">最后修改的 UTC 毫秒时间戳</param>
internal sealed record WireGuardProfileDto(
    string Id,
    string InterfaceName,
    string DisplayName,
    string Mode,
    bool Enabled,
    bool IsUp,
    int? ListenPort,
    string[] Addresses,
    string? ClientPoolCidr,
    int? Mtu,
    string[] DnsServers,
    string? PublicEndpoint,
    bool EnableNatMasquerade,
    string? NatOutInterface,
    bool AllowLanForwarding,
    string TableMode,
    int? CustomTable,
    string PublicKey,
    long RxBytes,
    long TxBytes,
    WireGuardPeerDto[] Peers,
    int Version,
    long UpdatedAtMs);

/// <summary>
/// 描述 GET /overview 返回的宿主机网络全量视图
/// </summary>
/// <param name="HostAgentConnected">底层特权 HostAgent 是否在线可用</param>
/// <param name="Caller">当前请求调用方身份与 Sudo 状态</param>
/// <param name="PrimaryPersistenceBackend">宿主机主网络持久化后端类型</param>
/// <param name="ManagementInterfaces">受防断网保护的管理网卡名列表</param>
/// <param name="PendingRollback">当前倒计时中的 30 秒待确认回滚任务</param>
/// <param name="Interfaces">全部宿主机网卡实时快照列表</param>
/// <param name="WireGuardProfiles">已纳管的 WireGuard 虚拟组网档案列表</param>
/// <param name="Routes">宿主机 IPv4 与 IPv6 路由表条目</param>
/// <param name="DnsServers">宿主机全局生效 DNS 服务器列表</param>
/// <param name="SampledAtMs">本次采样生成的 UTC 毫秒时间戳</param>
internal sealed record NetworkOverviewResponse(
    bool HostAgentConnected,
    CallerSummaryDto Caller,
    string PrimaryPersistenceBackend,
    string[] ManagementInterfaces,
    PendingRollbackDto? PendingRollback,
    HostInterfaceDto[] Interfaces,
    WireGuardProfileDto[] WireGuardProfiles,
    HostRouteEntryDto[] Routes,
    string[] DnsServers,
    long SampledAtMs);

/// <summary>
/// 描述前端提交的物理网卡持久化配置变更请求
/// </summary>
/// <param name="IsUp">目标启用状态</param>
/// <param name="Mtu">可选自定义 MTU (576 到 9000)</param>
/// <param name="Ipv4Mode">IPv4 配置模式 (dhcp 或 static)</param>
/// <param name="StaticIpv4Cidrs">静态 IPv4 CIDR 列表</param>
/// <param name="GatewayIpv4">静态默认 IPv4 网关</param>
/// <param name="Ipv6Mode">IPv6 配置模式 (auto, static, disabled)</param>
/// <param name="StaticIpv6Cidrs">静态 IPv6 CIDR 列表</param>
/// <param name="GatewayIpv6">静态默认 IPv6 网关</param>
/// <param name="DnsServers">自定义 DNS 服务器 IP 列表</param>
/// <param name="RequireConfirm">是否启用 30 秒未确认自动回滚保护 (默认开启)</param>
internal sealed record NicApplyInput(
    bool IsUp = true,
    int? Mtu = null,
    string Ipv4Mode = "dhcp",
    string[]? StaticIpv4Cidrs = null,
    string? GatewayIpv4 = null,
    string? Ipv6Mode = "auto",
    string[]? StaticIpv6Cidrs = null,
    string? GatewayIpv6 = null,
    string[]? DnsServers = null,
    bool? RequireConfirm = true);

/// <summary>
/// 描述前端提交的 30 秒回滚确认或立即恢复请求
/// </summary>
/// <param name="RollbackToken">可选回滚令牌标识</param>
internal sealed record RollbackTokenInput(
    string? RollbackToken = null);

/// <summary>
/// 描述新建或更新 WireGuard 虚拟网卡的输入载荷
/// </summary>
/// <param name="InterfaceName">WireGuard 接口名称 (如 wg0)</param>
/// <param name="DisplayName">界面显示名称</param>
/// <param name="Mode">组网模式 (hub, site-to-site, client)</param>
/// <param name="Enabled">是否启用并立即拉起隧道</param>
/// <param name="PrivateKey">可选自定义 X25519 私钥 Base64, 为空时自动生成或保留既有私钥</param>
/// <param name="ListenPort">可选 UDP 监听端口</param>
/// <param name="Addresses">本机隧道 CIDR 地址列表</param>
/// <param name="ClientPoolCidr">Hub 模式客户端地址池 CIDR</param>
/// <param name="Mtu">可选隧道 MTU</param>
/// <param name="DnsServers">可选关联或下发的 DNS 服务器列表</param>
/// <param name="PublicEndpoint">Hub 模式外部拨入公网域名或 IP</param>
/// <param name="EnableNatMasquerade">是否启用 NAT 出站伪装</param>
/// <param name="NatOutInterface">可选 NAT 出站物理网卡名</param>
/// <param name="AllowLanForwarding">是否允许局域网子网转发</param>
/// <param name="TableMode">策略路由表模式 (auto, off, custom)</param>
/// <param name="CustomTable">自定义路由表号</param>
/// <param name="Version">更新时的乐观并发版本号</param>
/// <param name="RequireConfirm">包含全局默认路由时是否启用 30 秒回滚确认</param>
internal sealed record WireGuardInterfaceInput(
    string? InterfaceName = null,
    string? DisplayName = null,
    string? Mode = null,
    bool? Enabled = null,
    string? PrivateKey = null,
    [property: JsonConverter(typeof(FlexibleNullableInt32Converter))]
    int? ListenPort = null,
    string[]? Addresses = null,
    string? ClientPoolCidr = null,
    [property: JsonConverter(typeof(FlexibleNullableInt32Converter))]
    int? Mtu = null,
    string[]? DnsServers = null,
    string? PublicEndpoint = null,
    bool? EnableNatMasquerade = null,
    string? NatOutInterface = null,
    bool? AllowLanForwarding = null,
    string? TableMode = null,
    [property: JsonConverter(typeof(FlexibleNullableInt32Converter))]
    int? CustomTable = null,
    int? Version = null,
    bool? RequireConfirm = null);

/// <summary>
/// 描述切换 WireGuard 虚拟网卡启停状态的请求
/// </summary>
/// <param name="Enabled">目标启用状态</param>
/// <param name="Version">可选乐观并发版本号</param>
/// <param name="RequireConfirm">拉起全局路由隧道时是否启用 30 秒确认保护</param>
internal sealed record WireGuardToggleInput(
    bool Enabled,
    int? Version = null,
    bool? RequireConfirm = null);

/// <summary>
/// 描述导入标准 WireGuard .conf 文本的请求载荷
/// </summary>
/// <param name="InterfaceName">目标虚拟网卡名称 (如 wg0)</param>
/// <param name="DisplayName">可选界面展示名称</param>
/// <param name="ConfigText">原始 WireGuard .conf 配置文本</param>
/// <param name="Enabled">导入后是否立即拉起生效</param>
/// <param name="Mode">可选显式指定组网模式</param>
/// <param name="EnableNatMasquerade">可选同时开启受控 NAT 伪装</param>
/// <param name="AllowLanForwarding">可选同时开启受控局域网转发</param>
/// <param name="RequireConfirm">包含全局路由时是否启用 30 秒回滚确认</param>
internal sealed record WireGuardImportInput(
    string? InterfaceName = null,
    string? DisplayName = null,
    string ConfigText = "",
    bool Enabled = true,
    string? Mode = null,
    bool? EnableNatMasquerade = null,
    bool? AllowLanForwarding = null,
    bool? RequireConfirm = null);

/// <summary>
/// 描述导入标准 WireGuard .conf 后的最新视图与安全剥离告警列表
/// </summary>
/// <param name="Overview">导入完成后的最新宿主机网络全量视图</param>
/// <param name="Warnings">已安全拦截剥离的高危钩子或非标字段双语提示</param>
internal sealed record WireGuardImportResponse(
    NetworkOverviewResponse Overview,
    string[] Warnings);

/// <summary>
/// 描述新建或更新 WireGuard 对端节点的输入载荷
/// </summary>
/// <param name="Name">对端设备或节点名称</param>
/// <param name="PublicKey">对端 X25519 公钥 Base64 (Hub 自动生成时可留空)</param>
/// <param name="PresharedKey">可选预共享密钥 Base64</param>
/// <param name="ClearPresharedKey">更新时是否显式移除既有预共享密钥</param>
/// <param name="AutoGenerateKeys">是否由后端代生成客户端 X25519 密钥对</param>
/// <param name="GeneratePresharedKey">自动生成密钥时是否一并生成预共享密钥</param>
/// <param name="AssignedIp">可选显式指定的客户端隧道内网 IP 或 /32 CIDR</param>
/// <param name="AllowedIps">允许经该对端路由的 CIDR 列表</param>
/// <param name="Endpoint">可选对端公网接入地址 host:port</param>
/// <param name="PersistentKeepaliveSec">可选保活秒数 (0 表示关闭)</param>
/// <param name="Enabled">该对端是否启用</param>
internal sealed record WireGuardPeerInput(
    string? Name = null,
    string? PublicKey = null,
    string? PresharedKey = null,
    bool? ClearPresharedKey = null,
    bool? AutoGenerateKeys = null,
    bool? GeneratePresharedKey = null,
    string? AssignedIp = null,
    string[]? AllowedIps = null,
    string? Endpoint = null,
    [property: JsonConverter(typeof(FlexibleNullableInt32Converter))]
    int? PersistentKeepaliveSec = null,
    bool? Enabled = null);

/// <summary>
/// 描述新增 WireGuard 对端后的响应及可选一次性导出的客户端配置
/// </summary>
/// <param name="Overview">新增对端并热同步后的最新网络总览</param>
/// <param name="PeerId">新建对端的唯一标识</param>
/// <param name="ClientConfigText">当托管生成客户端私钥时组装的标准客户端 .conf 文本</param>
/// <param name="FileName">推荐下载保存的 .conf 文件名</param>
internal sealed record WireGuardPeerCreateResponse(
    NetworkOverviewResponse Overview,
    string PeerId,
    string? ClientConfigText,
    string? FileName);

/// <summary>
/// 描述导出受托管客户端标准 WireGuard .conf 与本地二维码渲染能力的响应
/// </summary>
/// <param name="FileName">推荐下载保存的 .conf 文件名</param>
/// <param name="ConfigText">完整标准 WireGuard 客户端配置文本</param>
/// <param name="CanRenderQr">是否满足本地二维码编码长度与渲染条件</param>
internal sealed record WireGuardClientConfigResponse(
    string FileName,
    string ConfigText,
    bool CanRenderQr);

/// <summary>
/// 描述前端提交的受控连通性探测请求
/// </summary>
/// <param name="Mode">探测模式 (ping 或 tcp)</param>
/// <param name="Target">目标 IP 地址或 RFC 域名</param>
/// <param name="Port">TCP 探测目标端口</param>
/// <param name="InterfaceName">可选绑定的出站源网卡名称 (如 wg0)</param>
/// <param name="TimeoutSeconds">可选探测超时秒数</param>
internal sealed record NetworkDiagnoseInput(
    string Mode,
    string Target,
    [property: JsonConverter(typeof(FlexibleNullableInt32Converter))]
    int? Port = null,
    string? InterfaceName = null,
    [property: JsonConverter(typeof(FlexibleNullableInt32Converter))]
    int? TimeoutSeconds = null);

/// <summary>
/// 描述受控连通性探测的执行结果与延迟
/// </summary>
/// <param name="Ok">探测是否成功连通</param>
/// <param name="Summary">简明状态摘要</param>
/// <param name="Output">受控诊断原始输出明细</param>
/// <param name="LatencyMs">往返或握手耗时毫秒数</param>
internal sealed record NetworkDiagnoseResponse(
    bool Ok,
    string Summary,
    string Output,
    double? LatencyMs);

/// <summary>
/// 描述内核 /sdk/v1/host/net/snapshot 返回的宿主机网络快照契约
/// </summary>
/// <param name="Interfaces">网卡列表</param>
/// <param name="Routes">路由表列表</param>
/// <param name="DnsServers">全局 DNS 列表</param>
/// <param name="PrimaryPersistenceBackend">宿主机主持久化网络后端</param>
/// <param name="ManagementInterfaces">管理网卡名列表</param>
/// <param name="PendingRollback">待确认回滚信息</param>
internal sealed record KernelHostNetSnapshot(
    HostInterfaceDto[]? Interfaces = null,
    HostRouteEntryDto[]? Routes = null,
    string[]? DnsServers = null,
    string? PrimaryPersistenceBackend = null,
    string[]? ManagementInterfaces = null,
    PendingRollbackDto? PendingRollback = null);

/// <summary>
/// 描述内核 /sdk/v1/host/net/* 变更操作返回的快照与回滚令牌契约
/// </summary>
/// <param name="Snapshot">变更后的最新宿主机快照</param>
/// <param name="PendingRollback">若启用了 30 秒保护则返回待确认回滚状态</param>
internal sealed record KernelHostNetApplyResult(
    KernelHostNetSnapshot? Snapshot = null,
    PendingRollbackDto? PendingRollback = null);

/// <summary>
/// 描述发往内核 /sdk/v1/host/net/nic/apply 的物理网卡变更请求契约
/// </summary>
/// <param name="InterfaceName">目标物理网卡名称</param>
/// <param name="IsUp">目标启用状态</param>
/// <param name="Mtu">可选 MTU 值</param>
/// <param name="Ipv4Mode">IPv4 模式 (dhcp 或 static)</param>
/// <param name="StaticIpv4Cidrs">静态 IPv4 CIDR 列表</param>
/// <param name="GatewayIpv4">默认 IPv4 网关</param>
/// <param name="Ipv6Mode">IPv6 模式 (auto, static, disabled)</param>
/// <param name="StaticIpv6Cidrs">静态 IPv6 CIDR 列表</param>
/// <param name="GatewayIpv6">默认 IPv6 网关</param>
/// <param name="DnsServers">自定义 DNS 服务器列表</param>
/// <param name="ClientIp">可选触发请求的客户端源 IP</param>
/// <param name="ManagementPorts">受保护的管理端口列表</param>
/// <param name="RequireConfirm">是否启用 30 秒防失联确认</param>
/// <param name="RollbackTimeoutSeconds">自动回滚超时秒数</param>
internal sealed record KernelHostNetNicApplyRequest(
    string InterfaceName,
    bool IsUp,
    int? Mtu,
    string Ipv4Mode,
    string[] StaticIpv4Cidrs,
    string? GatewayIpv4,
    string Ipv6Mode,
    string[] StaticIpv6Cidrs,
    string? GatewayIpv6,
    string[] DnsServers,
    string? ClientIp,
    int[] ManagementPorts,
    bool RequireConfirm,
    int RollbackTimeoutSeconds = 30);

/// <summary>
/// 描述发往内核 /sdk/v1/host/net/keygen 的密钥生成或公钥推导请求
/// </summary>
/// <param name="PrivateKey">可选已有私钥 Base64, 提供时仅推导对应公钥</param>
internal sealed record KernelWireGuardKeygenRequest(
    string? PrivateKey = null);

/// <summary>
/// 描述内核 /sdk/v1/host/net/keygen 返回的 X25519 密钥对与预共享密钥
/// </summary>
/// <param name="PrivateKey">X25519 私钥 Base64</param>
/// <param name="PublicKey">X25519 公钥 Base64</param>
/// <param name="PresharedKey">32 字节对称预共享密钥 Base64</param>
internal sealed record KernelWireGuardKeyPair(
    string PrivateKey,
    string PublicKey,
    string PresharedKey);

/// <summary>
/// 描述发往内核 /sdk/v1/host/net/wg/apply 的单个对端同步规格
/// </summary>
/// <param name="PublicKey">对端 X25519 公钥 Base64</param>
/// <param name="PresharedKey">可选解密后的预共享密钥 Base64 (仅经内核内存与 stdin 传递)</param>
/// <param name="AllowedIps">允许路由 CIDR 列表</param>
/// <param name="Endpoint">可选对端接入点 host:port</param>
/// <param name="PersistentKeepaliveSec">保活秒数 (0 表示禁用)</param>
internal sealed record KernelWireGuardPeerApplySpec(
    string PublicKey,
    string? PresharedKey,
    string[] AllowedIps,
    string? Endpoint,
    int PersistentKeepaliveSec = 0);

/// <summary>
/// 描述发往内核 /sdk/v1/host/net/wg/apply 的完整虚拟网卡同步请求
/// </summary>
/// <param name="InterfaceName">WireGuard 接口名称</param>
/// <param name="PrivateKey">解密后的本机接口私钥 Base64 (仅经内核内存与 stdin 传递)</param>
/// <param name="ListenPort">可选 UDP 监听端口</param>
/// <param name="Addresses">接口绑定的 CIDR 地址列表</param>
/// <param name="Mtu">可选接口 MTU</param>
/// <param name="DnsServers">关联 DNS 列表</param>
/// <param name="TableMode">路由表模式 (auto, off, custom)</param>
/// <param name="CustomTable">自定义路由表号</param>
/// <param name="EnableNatMasquerade">是否启用受控 NAT 伪装链</param>
/// <param name="NatOutInterface">可选指定 NAT 出站网卡名</param>
/// <param name="AllowLanForwarding">是否允许局域网子网转发链</param>
/// <param name="RequireConfirm">是否启用 30 秒回滚保护</param>
/// <param name="Peers">已启用的对端配置集合</param>
internal sealed record KernelWireGuardApplyRequest(
    string InterfaceName,
    string PrivateKey,
    int? ListenPort,
    string[] Addresses,
    int? Mtu,
    string[] DnsServers,
    string TableMode,
    int? CustomTable,
    bool EnableNatMasquerade,
    string? NatOutInterface,
    bool AllowLanForwarding,
    bool RequireConfirm,
    KernelWireGuardPeerApplySpec[] Peers);

/// <summary>
/// 描述发往内核 /sdk/v1/host/net/wg/down 的虚拟网卡拆除请求
/// </summary>
/// <param name="InterfaceName">待关闭并清理规则的 WireGuard 接口名</param>
internal sealed record KernelWireGuardDownRequest(
    string InterfaceName);

/// <summary>
/// 描述发往内核 /sdk/v1/host/net/reconcile 的开机幂等状态恢复请求
/// </summary>
/// <param name="UpInterfaces">重启前处于启用状态, 需幂等拉起的 WireGuard 接口集合</param>
/// <param name="DownInterfaceNames">重启前处于停用状态, 需确保清理拆除的接口名集合</param>
internal sealed record KernelWireGuardReconcileRequest(
    KernelWireGuardApplyRequest[] UpInterfaces,
    string[] DownInterfaceNames);

/// <summary>
/// 描述发往内核 /sdk/v1/host/net/diagnose 的受控连通性诊断请求
/// </summary>
/// <param name="Mode">诊断模式 (ping 或 tcp)</param>
/// <param name="Target">目标 IP 或域名</param>
/// <param name="Port">可选 TCP 目标端口</param>
/// <param name="InterfaceName">可选绑定出站网卡名</param>
/// <param name="TimeoutSeconds">超时秒数</param>
internal sealed record KernelHostNetDiagnoseRequest(
    string Mode,
    string Target,
    int? Port,
    string? InterfaceName,
    int TimeoutSeconds);

/// <summary>
/// 为宿主机网卡管理与 WireGuard 服务提供零反射 Native AOT JSON 源生成上下文
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(ServiceStatusDto))]
[JsonSerializable(typeof(CallerSummaryDto))]
[JsonSerializable(typeof(PendingRollbackDto))]
[JsonSerializable(typeof(WireGuardPeerRuntimeDto))]
[JsonSerializable(typeof(WireGuardPeerRuntimeDto[]))]
[JsonSerializable(typeof(WireGuardRuntimeDto))]
[JsonSerializable(typeof(HostInterfaceDto))]
[JsonSerializable(typeof(HostInterfaceDto[]))]
[JsonSerializable(typeof(HostRouteEntryDto))]
[JsonSerializable(typeof(HostRouteEntryDto[]))]
[JsonSerializable(typeof(WireGuardPeerDto))]
[JsonSerializable(typeof(WireGuardPeerDto[]))]
[JsonSerializable(typeof(WireGuardProfileDto))]
[JsonSerializable(typeof(WireGuardProfileDto[]))]
[JsonSerializable(typeof(NetworkOverviewResponse))]
[JsonSerializable(typeof(NicApplyInput))]
[JsonSerializable(typeof(RollbackTokenInput))]
[JsonSerializable(typeof(WireGuardInterfaceInput))]
[JsonSerializable(typeof(WireGuardToggleInput))]
[JsonSerializable(typeof(WireGuardImportInput))]
[JsonSerializable(typeof(WireGuardImportResponse))]
[JsonSerializable(typeof(WireGuardPeerInput))]
[JsonSerializable(typeof(WireGuardPeerCreateResponse))]
[JsonSerializable(typeof(WireGuardClientConfigResponse))]
[JsonSerializable(typeof(NetworkDiagnoseInput))]
[JsonSerializable(typeof(NetworkDiagnoseResponse))]
[JsonSerializable(typeof(KernelHostNetSnapshot))]
[JsonSerializable(typeof(KernelHostNetApplyResult))]
[JsonSerializable(typeof(KernelHostNetNicApplyRequest))]
[JsonSerializable(typeof(KernelWireGuardKeygenRequest))]
[JsonSerializable(typeof(KernelWireGuardKeyPair))]
[JsonSerializable(typeof(KernelWireGuardPeerApplySpec))]
[JsonSerializable(typeof(KernelWireGuardPeerApplySpec[]))]
[JsonSerializable(typeof(KernelWireGuardApplyRequest))]
[JsonSerializable(typeof(KernelWireGuardApplyRequest[]))]
[JsonSerializable(typeof(KernelWireGuardDownRequest))]
[JsonSerializable(typeof(KernelWireGuardReconcileRequest))]
[JsonSerializable(typeof(KernelHostNetDiagnoseRequest))]
internal sealed partial class NetworkJsonContext : JsonSerializerContext;
