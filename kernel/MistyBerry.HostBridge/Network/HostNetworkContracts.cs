namespace MistyBerry.HostBridge.Network;

/// <summary>
/// 描述采样宿主机网络接口, 路由, DNS 与挂起回滚状态的可选查询参数
/// </summary>
/// <param name="ClientIp">可选当前管理会话的客户端源 IP 地址, 用于精准识别承载管理流量的物理网卡</param>
/// <param name="ManagementPorts">可选管理端口集合, 默认自动纳入 SSH 与 MistyBerry 管理端口 22, 81, 82, 83</param>
public sealed record HostNetSnapshotQuery(
    string? ClientIp = null,
    int[]? ManagementPorts = null);

/// <summary>
/// 描述 WireGuard 虚拟网卡中单个对端节点的实时内核握手与流量统计快照
/// </summary>
/// <param name="PublicKey">对端节点的 32 字节 Base64 X25519 公钥</param>
/// <param name="HasPresharedKey">内核中该对端是否已配置预共享对称密钥, 绝不暴露密钥明文</param>
/// <param name="Endpoint">对端最近活动或静态配置的远端 IP 与端口地址</param>
/// <param name="AllowedIps">允许经由该对端路由与解密的 IPv4 或 IPv6 CIDR 网段数组</param>
/// <param name="LatestHandshakeUnixSec">最近一次成功完成密钥握手的 Unix 秒级时间戳, 未握手时为 0</param>
/// <param name="RxBytes">自接口创建以来从该对端接收的解密字节总数</param>
/// <param name="TxBytes">自接口创建以来发往该对端的加密字节总数</param>
/// <param name="PersistentKeepaliveSec">NAT 穿透保活心跳间隔秒数, 关闭时为 0</param>
public sealed record HostWireGuardPeerRuntimeSnapshot(
    string PublicKey,
    bool HasPresharedKey,
    string? Endpoint,
    string[] AllowedIps,
    long LatestHandshakeUnixSec,
    long RxBytes,
    long TxBytes,
    int PersistentKeepaliveSec);

/// <summary>
/// 描述单个 WireGuard 虚拟网卡的实时内核监听状态与对端列表快照, 不含私钥明文
/// </summary>
/// <param name="PublicKey">当前接口由内核私钥推导出的 Base64 X25519 公钥</param>
/// <param name="ListenPort">当前内核监听的 UDP 端口号</param>
/// <param name="FwMark">策略路由使用的十六进制防火墙标记如 0xca6c, 未设置时为 null</param>
/// <param name="Peers">当前已加载至内核的对端运行快照数组</param>
public sealed record HostWireGuardRuntimeSnapshot(
    string PublicKey,
    int ListenPort,
    string? FwMark,
    HostWireGuardPeerRuntimeSnapshot[] Peers);

/// <summary>
/// 描述宿主机单个物理或虚拟网络接口的链路指标, 地址配置, 持久化后端归属与防失联标记快照
/// </summary>
/// <param name="Name">内核网络接口名称如 eth0, enp3s0 或 wg0</param>
/// <param name="Kind">接口分类标识, 取值为 physical, wireguard, bridge, tun, vlan, veth, loopback 或 virtual</param>
/// <param name="OperState">内核链路运行状态如 up, down 或 unknown</param>
/// <param name="IsUp">接口管理标志 IFF_UP 是否处于启用状态</param>
/// <param name="Carrier">物理载波或虚拟通道是否连通</param>
/// <param name="MacAddress">接口链路层硬件地址, 三层隧道无硬件地址时为空字符串</param>
/// <param name="Mtu">当前生效的最大传输单元字节数</param>
/// <param name="SpeedMbps">物理协商速率 Mbps, 虚拟网卡或未插线无法读取时为 null</param>
/// <param name="Ipv4Addresses">当前绑定的 IPv4 CIDR 地址数组</param>
/// <param name="Ipv6Addresses">当前绑定的 IPv6 CIDR 地址数组</param>
/// <param name="GatewayIpv4">该网卡在主路由表关联的默认 IPv4 网关地址</param>
/// <param name="GatewayIpv6">该网卡在主路由表关联的默认 IPv6 网关地址</param>
/// <param name="DnsServers">归属于该网卡或系统生效的 DNS 服务器地址数组</param>
/// <param name="RxBytes">累计接收字节数</param>
/// <param name="TxBytes">累计发送字节数</param>
/// <param name="RxPackets">累计接收数据包数</param>
/// <param name="TxPackets">累计发送数据包数</param>
/// <param name="RxErrors">累计接收错误包数</param>
/// <param name="TxErrors">累计发送错误包数</param>
/// <param name="RxDropped">累计接收丢包数</param>
/// <param name="TxDropped">累计发送丢包数</param>
/// <param name="PersistenceBackend">检测到的持久化配置后端, 取值为 network-manager, systemd-networkd, netplan, ifupdown 或 unmanaged</param>
/// <param name="Ipv4Mode">IPv4 地址获取模式, 取值为 dhcp, static 或 unknown</param>
/// <param name="IsManagementInterface">当前网卡是否承载 MistyBerry 管理端口或管理客户端会话路由</param>
/// <param name="WireGuard">当 Kind 为 wireguard 时的内核实时隧道运行快照</param>
/// <param name="Ipv6Mode">IPv6 地址获取模式, 取值为 auto, static, disabled 或 unknown</param>
public sealed record HostNetInterfaceSnapshot(
    string Name,
    string Kind,
    string OperState,
    bool IsUp,
    bool Carrier,
    string MacAddress,
    int Mtu,
    int? SpeedMbps,
    string[] Ipv4Addresses,
    string[] Ipv6Addresses,
    string? GatewayIpv4,
    string? GatewayIpv6,
    string[] DnsServers,
    long RxBytes,
    long TxBytes,
    long RxPackets,
    long TxPackets,
    long RxErrors,
    long TxErrors,
    long RxDropped,
    long TxDropped,
    string PersistenceBackend,
    string Ipv4Mode,
    bool IsManagementInterface,
    HostWireGuardRuntimeSnapshot? WireGuard = null,
    string Ipv6Mode = "unknown");

/// <summary>
/// 描述宿主机内核路由表中的单条 IPv4 或 IPv6 单播路由记录
/// </summary>
/// <param name="Destination">目标网段 CIDR 或 default</param>
/// <param name="Gateway">下一跳网关 IP 地址, 直连链路路由为 null</param>
/// <param name="InterfaceName">出站网络接口名称</param>
/// <param name="Protocol">路由来源协议标识如 kernel, dhcp, static, boot 或 ra</param>
/// <param name="Metric">路由优先级度量值</param>
/// <param name="Scope">路由作用域如 global, link 或 host</param>
/// <param name="Table">所属路由表名称或编号如 main 或 51820</param>
/// <param name="IsIpv6">是否为 IPv6 路由条目</param>
public sealed record HostNetRouteEntry(
    string Destination,
    string? Gateway,
    string InterfaceName,
    string Protocol,
    int Metric,
    string Scope,
    string Table,
    bool IsIpv6);

/// <summary>
/// 描述当前处于 30 秒防失联确认倒计时窗口内的挂起网络变更信息
/// </summary>
/// <param name="RollbackToken">用于确认保留或立即回滚的一次性高熵随机令牌</param>
/// <param name="Reason">触发本次回滚保护的变更摘要原因</param>
/// <param name="ExpiresAtUnixMs">未确认将自动执行回滚的截止 UTC 毫秒时间戳</param>
/// <param name="RemainingSeconds">距离自动回滚剩余的整秒数</param>
public sealed record HostNetPendingRollback(
    string RollbackToken,
    string Reason,
    long ExpiresAtUnixMs,
    int RemainingSeconds);

/// <summary>
/// 描述宿主机全部网络接口, 路由表, 全局 DNS, 持久化后端与防失联倒计时状态的完整快照
/// </summary>
/// <param name="Interfaces">按接口名称稳定排序的全部宿主机网络接口快照数组</param>
/// <param name="Routes">主路由表与受管策略路由表中的单播路由条目数组</param>
/// <param name="DnsServers">宿主机当前生效的上游 DNS 服务器地址数组</param>
/// <param name="PrimaryPersistenceBackend">宿主机主用网络持久化后端名称</param>
/// <param name="ManagementInterfaces">被识别为承载当前管理流量的受保护网卡名称数组</param>
/// <param name="PendingRollback">当前挂起的 30 秒自动回滚会话状态, 无挂起变更时为 null</param>
/// <param name="SampledAtUnixMs">快照采样的 UTC 毫秒时间戳</param>
public sealed record HostNetSnapshot(
    HostNetInterfaceSnapshot[] Interfaces,
    HostNetRouteEntry[] Routes,
    string[] DnsServers,
    string PrimaryPersistenceBackend,
    string[] ManagementInterfaces,
    HostNetPendingRollback? PendingRollback = null,
    long SampledAtUnixMs = 0);

/// <summary>
/// 描述对宿主机物理网卡应用链路状态, MTU, IPv4/IPv6 地址, 网关及 DNS 持久化配置的请求契约
/// </summary>
/// <param name="InterfaceName">目标网卡名称</param>
/// <param name="IsUp">目标网卡管理启用状态</param>
/// <param name="Mtu">可选自定义 MTU 字节数, 范围 576 至 9216</param>
/// <param name="Ipv4Mode">IPv4 模式, 支持 dhcp 或 static</param>
/// <param name="StaticIpv4Cidrs">当 Ipv4Mode 为 static 时绑定的 IPv4 CIDR 地址列表</param>
/// <param name="GatewayIpv4">当 Ipv4Mode 为 static 时可选配置的默认 IPv4 网关</param>
/// <param name="Ipv6Mode">IPv6 模式, 支持 auto, static 或 disabled</param>
/// <param name="StaticIpv6Cidrs">当 Ipv6Mode 为 static 时绑定的 IPv6 CIDR 地址列表</param>
/// <param name="GatewayIpv6">当 Ipv6Mode 为 static 时可选配置的默认 IPv6 网关</param>
/// <param name="DnsServers">可选自定义 DNS 服务器 IP 列表</param>
/// <param name="ClientIp">可选发起本次变更的管理客户端源 IP, 用于防自锁死路由预检</param>
/// <param name="ManagementPorts">可选受保护的管理监听端口数组</param>
/// <param name="RequireConfirm">是否启用 30 秒未确认自动回滚保护, 默认为 true</param>
/// <param name="RollbackTimeoutSeconds">未确认自动回滚超时秒数, 默认 30 秒</param>
public sealed record HostNetNicApplyRequest(
    string InterfaceName,
    bool IsUp = true,
    int? Mtu = null,
    string Ipv4Mode = "dhcp",
    string[]? StaticIpv4Cidrs = null,
    string? GatewayIpv4 = null,
    string Ipv6Mode = "auto",
    string[]? StaticIpv6Cidrs = null,
    string? GatewayIpv6 = null,
    string[]? DnsServers = null,
    string? ClientIp = null,
    int[]? ManagementPorts = null,
    bool RequireConfirm = true,
    int RollbackTimeoutSeconds = 30);

/// <summary>
/// 描述应用物理网卡变更, WireGuard 变更或执行回滚确认后的统一返回结果
/// </summary>
/// <param name="Snapshot">变更完成后的最新宿主机完整网络快照</param>
/// <param name="PendingRollback">若启用了防失联确认机制则返回挂起回滚令牌与截止时间, 否则为 null</param>
public sealed record HostNetApplyResult(
    HostNetSnapshot Snapshot,
    HostNetPendingRollback? PendingRollback = null);

/// <summary>
/// 描述确认保留挂起网络变更或立即触发手动回滚的令牌请求载荷
/// </summary>
/// <param name="RollbackToken">待确认的一次性回滚令牌, 手动立即回滚时若为空则回滚当前活动会话</param>
public sealed record HostNetRollbackTokenPayload(
    string? RollbackToken = null);

/// <summary>
/// 描述在内存中生成全新 X25519 WireGuard 密钥对或由已有私钥推导公钥的请求契约
/// </summary>
/// <param name="PrivateKey">可选已有 32 字节 Base64 私钥, 提供时推导其对应公钥, 为空时生成全新私钥</param>
public sealed record HostWireGuardKeygenRequest(
    string? PrivateKey = null);

/// <summary>
/// 描述生成的 WireGuard X25519 密钥对及 32 字节预共享对称密钥结果
/// </summary>
/// <param name="PrivateKey">经 RFC 7748 钳位后的 32 字节 Base64 X25519 私钥</param>
/// <param name="PublicKey">对应的 32 字节 Base64 X25519 公钥</param>
/// <param name="PresharedKey">随机生成的 32 字节 Base64 预共享对称密钥</param>
public sealed record HostWireGuardKeyPair(
    string PrivateKey,
    string PublicKey,
    string PresharedKey);

/// <summary>
/// 描述单个待下发至内核 WireGuard 接口的对端配置规格
/// </summary>
/// <param name="PublicKey">对端 32 字节 Base64 X25519 公钥</param>
/// <param name="PresharedKey">可选 32 字节 Base64 预共享密钥, 仅通过标准输入管道传入内核</param>
/// <param name="Endpoint">可选对端远端公网地址与 UDP 端口如 203.0.113.10:51820</param>
/// <param name="AllowedIps">允许经由该对端通信的 IPv4 或 IPv6 CIDR 数组</param>
/// <param name="PersistentKeepaliveSec">可选保活心跳秒数, 0 表示禁用</param>
public sealed record HostWireGuardPeerSpec(
    string PublicKey,
    string? PresharedKey = null,
    string? Endpoint = null,
    string[]? AllowedIps = null,
    int PersistentKeepaliveSec = 0);

/// <summary>
/// 描述创建或热同步 WireGuard 虚拟网卡, 策略路由及受控 NAT 转发链的请求契约
/// </summary>
/// <param name="InterfaceName">WireGuard 接口名称, 必须匹配 ^wg[a-zA-Z0-9_-]{0,13}$ 且严禁覆盖物理网卡</param>
/// <param name="PrivateKey">接口 32 字节 Base64 X25519 私钥, 严格经进程标准输入管道喂给 wg syncconf</param>
/// <param name="ListenPort">可选 UDP 监听端口, 范围 1 至 65535, 为空或 0 时由内核自动分配</param>
/// <param name="Addresses">绑定到该虚拟网卡的 IPv4 或 IPv6 CIDR 地址数组</param>
/// <param name="Mtu">可选接口 MTU 字节数, 范围 1280 至 9000</param>
/// <param name="DnsServers">可选关联到该隧道接口的 DNS 服务器 IP 数组</param>
/// <param name="Peers">待同步到内核的对端节点配置列表</param>
/// <param name="EnableNatMasquerade">是否启用 IPv4 转发并在 MISTYBERRY-WG-NAT 自定义链对隧道网段执行出站源地址伪装</param>
/// <param name="NatOutInterface">可选指定 NAT 伪装的出站物理网卡名, 为空时匹配非本隧道接口的所有出站流量</param>
/// <param name="AllowLanForwarding">是否在 MISTYBERRY-WG-FWD 自定义链允许隧道与宿主机局域网双向转发</param>
/// <param name="TableMode">路由下发策略, 支持 auto, off 或 custom</param>
/// <param name="CustomTable">当 TableMode 为 custom 时使用的自定义策略路由表编号</param>
/// <param name="ClientIp">可选当前管理会话的客户端源 IP, 用于全局路由下保护原路回包</param>
/// <param name="ManagementPorts">可选管理端口数组</param>
/// <param name="RequireConfirm">是否启用 30 秒未确认自动回滚保护, 开机恢复时传 false</param>
/// <param name="RollbackTimeoutSeconds">启用自动回滚保护时的确认窗口秒数, 默认 30 秒</param>
public sealed record HostWireGuardApplyRequest(
    string InterfaceName,
    string PrivateKey,
    int? ListenPort = null,
    string[]? Addresses = null,
    int? Mtu = null,
    string[]? DnsServers = null,
    HostWireGuardPeerSpec[]? Peers = null,
    bool EnableNatMasquerade = false,
    string? NatOutInterface = null,
    bool AllowLanForwarding = false,
    string TableMode = "auto",
    int? CustomTable = null,
    string? ClientIp = null,
    int[]? ManagementPorts = null,
    bool RequireConfirm = false,
    int RollbackTimeoutSeconds = 30);

/// <summary>
/// 描述停止并移除指定 WireGuard 虚拟网卡及其专属策略路由和 iptables 规则的请求契约
/// </summary>
/// <param name="InterfaceName">待清理的 WireGuard 接口名称</param>
public sealed record HostWireGuardDownRequest(
    string InterfaceName);

/// <summary>
/// 描述面向合法 IP 或 RFC 标准域名执行受控 ICMP Ping 或 TCP 端口连通测速的请求契约
/// </summary>
/// <param name="Mode">诊断模式, 支持 ping 或 tcp</param>
/// <param name="Target">目标 IPv4/IPv6 地址或标准 RFC 1123 域名, 严禁命令选项或特殊字符</param>
/// <param name="Port">当 Mode 为 tcp 时的目标端口号, 范围 1 至 65535</param>
/// <param name="InterfaceName">可选指定绑定出站的宿主机网卡名称</param>
/// <param name="TimeoutSeconds">单次探测超时秒数, 范围 1 至 15, 默认 5 秒</param>
public sealed record HostNetDiagnoseRequest(
    string Mode,
    string Target,
    int? Port = null,
    string? InterfaceName = null,
    int TimeoutSeconds = 5);

/// <summary>
/// 描述宿主机网络连通性诊断的结构化执行结果与延迟测量指标
/// </summary>
/// <param name="Ok">探测是否成功连通目标</param>
/// <param name="Summary">简明可读的探测状态摘要</param>
/// <param name="Output">完整诊断输出或错误信息</param>
/// <param name="LatencyMs">测量得到的平均往返或建连毫秒耗时, 不可达时为 null</param>
public sealed record HostNetDiagnoseResult(
    bool Ok,
    string Summary,
    string Output,
    double? LatencyMs = null);
