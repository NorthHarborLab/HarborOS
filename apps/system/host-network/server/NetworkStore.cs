using System.Text.Json;
using MistyBerry.Sqlite;

namespace MistyBerry.Network.Server;

/// <summary>
/// 表示私库 host_network.db 中持久化的单条 WireGuard 对端加密记录
/// </summary>
/// <param name="Id">对端唯一标识</param>
/// <param name="InterfaceId">归属虚拟网卡记录唯一标识</param>
/// <param name="Name">对端设备或节点显示名</param>
/// <param name="PublicKey">对端 X25519 公钥 Base64</param>
/// <param name="EncryptedPresharedKey">AES-256-GCM 加密的预共享密钥信封</param>
/// <param name="EncryptedClientPrivateKey">AES-256-GCM 加密的客户端私钥信封</param>
/// <param name="AssignedIp">Hub 模式分配的客户端内网 CIDR</param>
/// <param name="AllowedIps">允许经该对端路由的 CIDR 数组</param>
/// <param name="Endpoint">配置的对端公网接入地址</param>
/// <param name="PersistentKeepaliveSec">保活秒数</param>
/// <param name="Enabled">该对端是否启用</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
internal sealed record StoredWireGuardPeer(
    string Id,
    string InterfaceId,
    string Name,
    string PublicKey,
    string? EncryptedPresharedKey,
    string? EncryptedClientPrivateKey,
    string? AssignedIp,
    string[] AllowedIps,
    string? Endpoint,
    int? PersistentKeepaliveSec,
    bool Enabled,
    long CreatedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 表示私库 host_network.db 中持久化的单张 WireGuard 虚拟网卡加密档案及下属对端集合
/// </summary>
/// <param name="Id">虚拟网卡档案唯一标识</param>
/// <param name="InterfaceName">Linux WireGuard 接口名 (如 wg0)</param>
/// <param name="DisplayName">界面展示名称</param>
/// <param name="Mode">组网模式 (hub, site-to-site, client)</param>
/// <param name="Enabled">持久化启用状态</param>
/// <param name="ListenPort">可选 UDP 监听端口</param>
/// <param name="Addresses">绑定的 IPv4/IPv6 CIDR 数组</param>
/// <param name="ClientPoolCidr">Hub 模式客户端地址池 CIDR</param>
/// <param name="Mtu">可选接口 MTU</param>
/// <param name="DnsServers">关联 DNS IP 数组</param>
/// <param name="PublicEndpoint">Hub 公网接入域名或 IP</param>
/// <param name="EnableNatMasquerade">是否启用受控 NAT 伪装</param>
/// <param name="NatOutInterface">可选 NAT 出站网卡名</param>
/// <param name="AllowLanForwarding">是否允许局域网子网转发</param>
/// <param name="TableMode">路由表模式 (auto, off, custom)</param>
/// <param name="CustomTable">自定义路由表编号</param>
/// <param name="PublicKey">本机接口 X25519 公钥 Base64</param>
/// <param name="EncryptedPrivateKey">AES-256-GCM 加密的本机接口私钥信封</param>
/// <param name="Version">乐观并发控制版本号</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
/// <param name="Peers">归属该接口的对端列表</param>
internal sealed record StoredWireGuardInterface(
    string Id,
    string InterfaceName,
    string DisplayName,
    string Mode,
    bool Enabled,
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
    string EncryptedPrivateKey,
    int Version,
    long CreatedAtMs,
    long UpdatedAtMs,
    StoredWireGuardPeer[] Peers);

/// <summary>
/// 严格经由 MistyBerry.Sqlite 管理应用私有数据库 host_network.db 的 WireGuard 档案与对端持久化仓库
/// </summary>
internal sealed class NetworkStore : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// 初始数据库表结构迁移脚本集合
    /// </summary>
    private static readonly IReadOnlyList<SqliteMigration> Migrations =
    [
        new(
            1,
            "0001_init_wireguard_profiles",
            """
            CREATE TABLE IF NOT EXISTS wg_interfaces (
                id TEXT PRIMARY KEY,
                interface_name TEXT NOT NULL UNIQUE,
                display_name TEXT NOT NULL,
                mode TEXT NOT NULL,
                enabled INTEGER NOT NULL DEFAULT 1,
                listen_port INTEGER,
                addresses_json TEXT NOT NULL,
                client_pool_cidr TEXT,
                mtu INTEGER,
                dns_servers_json TEXT NOT NULL,
                public_endpoint TEXT,
                enable_nat_masquerade INTEGER NOT NULL DEFAULT 0,
                nat_out_interface TEXT,
                allow_lan_forwarding INTEGER NOT NULL DEFAULT 0,
                table_mode TEXT NOT NULL DEFAULT 'auto',
                custom_table INTEGER,
                public_key TEXT NOT NULL,
                encrypted_private_key TEXT NOT NULL,
                version INTEGER NOT NULL DEFAULT 1,
                created_at_ms INTEGER NOT NULL,
                updated_at_ms INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS wg_peers (
                id TEXT PRIMARY KEY,
                interface_id TEXT NOT NULL REFERENCES wg_interfaces(id) ON DELETE CASCADE,
                name TEXT NOT NULL,
                public_key TEXT NOT NULL,
                encrypted_preshared_key TEXT,
                encrypted_client_private_key TEXT,
                assigned_ip TEXT,
                allowed_ips_json TEXT NOT NULL,
                endpoint TEXT,
                persistent_keepalive_sec INTEGER,
                enabled INTEGER NOT NULL DEFAULT 1,
                created_at_ms INTEGER NOT NULL,
                updated_at_ms INTEGER NOT NULL,
                UNIQUE(interface_id, public_key)
            );

            CREATE INDEX IF NOT EXISTS idx_wg_peers_interface_id ON wg_peers(interface_id);
            """),
    ];

    /// <summary>
    /// 底层 MistyBerry.Sqlite 受管数据库实例
    /// </summary>
    private readonly SqliteDatabase _db;

    /// <summary>
    /// 在软件私有数据目录下打开 host_network.db 实例
    /// </summary>
    /// <param name="dataDirectory">经过权限核验的应用私有数据目录</param>
    public NetworkStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        var dbPath = Path.Combine(dataDirectory, "host_network.db");
        _db = new SqliteDatabase(dbPath);
    }

    /// <summary>
    /// 执行私库表结构版本化迁移初始化
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>迁移完成任务</returns>
    public Task InitializeAsync(CancellationToken ct = default) =>
        _db.ApplyMigrationsAsync(Migrations, ct);

    /// <summary>
    /// 读取全部已持久化的 WireGuard 虚拟网卡档案及其对端列表 (按接口名排序)
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>完整加密档案列表</returns>
    public async Task<StoredWireGuardInterface[]> ListInterfacesAsync(CancellationToken ct = default)
    {
        var interfaces = await _db.QueryListAsync(
            """
            SELECT id, interface_name, display_name, mode, enabled, listen_port,
                   addresses_json, client_pool_cidr, mtu, dns_servers_json, public_endpoint,
                   enable_nat_masquerade, nat_out_interface, allow_lan_forwarding,
                   table_mode, custom_table, public_key, encrypted_private_key,
                   version, created_at_ms, updated_at_ms
            FROM wg_interfaces
            ORDER BY interface_name ASC;
            """,
            MapInterfaceRow,
            cancellationToken: ct).ConfigureAwait(false);

        if (interfaces.Count == 0)
        {
            return [];
        }

        var allPeers = await _db.QueryListAsync(
            """
            SELECT id, interface_id, name, public_key, encrypted_preshared_key,
                   encrypted_client_private_key, assigned_ip, allowed_ips_json,
                   endpoint, persistent_keepalive_sec, enabled, created_at_ms, updated_at_ms
            FROM wg_peers
            ORDER BY created_at_ms ASC, id ASC;
            """,
            MapPeerRow,
            cancellationToken: ct).ConfigureAwait(false);

        var peersByInterface = allPeers
            .GroupBy(static p => p.InterfaceId, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);

        var output = new StoredWireGuardInterface[interfaces.Count];
        for (var i = 0; i < interfaces.Count; i++)
        {
            var item = interfaces[i];
            output[i] = peersByInterface.TryGetValue(item.Id, out var matchedPeers)
                ? item with { Peers = matchedPeers }
                : item;
        }

        return output;
    }

    /// <summary>
    /// 按主键 ID 查询单张 WireGuard 虚拟网卡档案及其对端列表
    /// </summary>
    /// <param name="id">接口记录主键 ID</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>匹配的档案记录, 不存在时返回 null</returns>
    public async Task<StoredWireGuardInterface?> GetInterfaceByIdAsync(string id, CancellationToken ct = default)
    {
        var item = await _db.QuerySingleOrDefaultAsync(
            """
            SELECT id, interface_name, display_name, mode, enabled, listen_port,
                   addresses_json, client_pool_cidr, mtu, dns_servers_json, public_endpoint,
                   enable_nat_masquerade, nat_out_interface, allow_lan_forwarding,
                   table_mode, custom_table, public_key, encrypted_private_key,
                   version, created_at_ms, updated_at_ms
            FROM wg_interfaces
            WHERE id = $id;
            """,
            MapInterfaceRow,
            p => p.AddWithValue("$id", id),
            ct).ConfigureAwait(false);

        if (item is null)
        {
            return null;
        }

        var peers = await _db.QueryListAsync(
            """
            SELECT id, interface_id, name, public_key, encrypted_preshared_key,
                   encrypted_client_private_key, assigned_ip, allowed_ips_json,
                   endpoint, persistent_keepalive_sec, enabled, created_at_ms, updated_at_ms
            FROM wg_peers
            WHERE interface_id = $id
            ORDER BY created_at_ms ASC, id ASC;
            """,
            MapPeerRow,
            p => p.AddWithValue("$id", id),
            ct).ConfigureAwait(false);

        return item with { Peers = peers.ToArray() };
    }

    /// <summary>
    /// 按接口名称查询单张 WireGuard 虚拟网卡档案
    /// </summary>
    /// <param name="interfaceName">Linux WireGuard 接口名称 (如 wg0)</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>匹配的档案记录, 不存在时返回 null</returns>
    public async Task<StoredWireGuardInterface?> GetInterfaceByNameAsync(string interfaceName, CancellationToken ct = default)
    {
        var id = await _db.QueryScalarStringAsync(
            "SELECT id FROM wg_interfaces WHERE interface_name = $name;",
            p => p.AddWithValue("$name", interfaceName),
            ct).ConfigureAwait(false);

        return string.IsNullOrEmpty(id)
            ? null
            : await GetInterfaceByIdAsync(id, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 在单一写事务中插入新建的 WireGuard 虚拟网卡及其初始对端集合
    /// </summary>
    /// <param name="record">待插入的加密接口与对端记录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入完成的档案记录</returns>
    public async Task<StoredWireGuardInterface> InsertInterfaceWithPeersAsync(
        StoredWireGuardInterface record,
        CancellationToken ct = default)
    {
        await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var conflict = await tx.QueryScalarInt64Async(
                "SELECT COUNT(1) FROM wg_interfaces WHERE interface_name = $name;",
                p => p.AddWithValue("$name", record.InterfaceName),
                token).ConfigureAwait(false);
            if (conflict > 0)
            {
                throw NetworkError.Conflict(
                    "interface_exists",
                    $"WireGuard 接口 '{record.InterfaceName}' 已存在",
                    $"WireGuard interface '{record.InterfaceName}' already exists");
            }

            await tx.ExecuteAsync(
                """
                INSERT INTO wg_interfaces (
                    id, interface_name, display_name, mode, enabled, listen_port,
                    addresses_json, client_pool_cidr, mtu, dns_servers_json, public_endpoint,
                    enable_nat_masquerade, nat_out_interface, allow_lan_forwarding,
                    table_mode, custom_table, public_key, encrypted_private_key,
                    version, created_at_ms, updated_at_ms
                ) VALUES (
                    $id, $name, $display, $mode, $enabled, $port,
                    $addrs, $pool, $mtu, $dns, $endpoint,
                    $nat, $natOut, $lanFwd,
                    $tableMode, $customTable, $pubKey, $encPriv,
                    $version, $created, $updated
                );
                """,
                p => BindInterfaceParameters(p, record),
                token).ConfigureAwait(false);

            foreach (var peer in record.Peers)
            {
                await InsertPeerInSessionAsync(tx, peer, token).ConfigureAwait(false);
            }
        }, ct).ConfigureAwait(false);

        return record;
    }

    /// <summary>
    /// 校验乐观锁版本号并更新 WireGuard 虚拟网卡属性 (可选原子替换全部对端记录用于 .conf 导入覆盖)
    /// </summary>
    /// <param name="updated">更新后的加密接口记录</param>
    /// <param name="expectedVersion">前端传入的期望乐观锁版本号</param>
    /// <param name="replaceAllPeers">是否在同事务内替换全部下属对端集合</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>提交并递增版本后的最新档案记录</returns>
    public async Task<StoredWireGuardInterface> UpdateInterfaceAsync(
        StoredWireGuardInterface updated,
        int? expectedVersion,
        bool replaceAllPeers,
        CancellationToken ct = default)
    {
        return await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var currentVersion = await tx.QuerySingleOrDefaultAsync(
                "SELECT version FROM wg_interfaces WHERE id = $id;",
                static r => (int?)r.GetInt32(0),
                p => p.AddWithValue("$id", updated.Id),
                token).ConfigureAwait(false);

            if (!currentVersion.HasValue)
            {
                throw NetworkError.NotFound("未找到目标 WireGuard 虚拟网卡", "WireGuard interface was not found");
            }

            if (expectedVersion.HasValue && expectedVersion.Value != currentVersion.Value)
            {
                throw NetworkError.Conflict(
                    "version_conflict",
                    "该 WireGuard 接口配置已被其他会话更新, 请刷新后重试",
                    "WireGuard interface was modified concurrently; refresh and retry");
            }

            var nameClash = await tx.QueryScalarInt64Async(
                "SELECT COUNT(1) FROM wg_interfaces WHERE interface_name = $name AND id <> $id;",
                p =>
                {
                    p.AddWithValue("$name", updated.InterfaceName);
                    p.AddWithValue("$id", updated.Id);
                },
                token).ConfigureAwait(false);
            if (nameClash > 0)
            {
                throw NetworkError.Conflict(
                    "interface_exists",
                    $"WireGuard 接口名 '{updated.InterfaceName}' 已被占用",
                    $"WireGuard interface name '{updated.InterfaceName}' is already in use");
            }

            var next = updated with { Version = currentVersion.Value + 1 };
            await tx.ExecuteAsync(
                """
                UPDATE wg_interfaces SET
                    interface_name = $name,
                    display_name = $display,
                    mode = $mode,
                    enabled = $enabled,
                    listen_port = $port,
                    addresses_json = $addrs,
                    client_pool_cidr = $pool,
                    mtu = $mtu,
                    dns_servers_json = $dns,
                    public_endpoint = $endpoint,
                    enable_nat_masquerade = $nat,
                    nat_out_interface = $natOut,
                    allow_lan_forwarding = $lanFwd,
                    table_mode = $tableMode,
                    custom_table = $customTable,
                    public_key = $pubKey,
                    encrypted_private_key = $encPriv,
                    version = $version,
                    updated_at_ms = $updated
                WHERE id = $id;
                """,
                p => BindInterfaceParameters(p, next),
                token).ConfigureAwait(false);

            if (replaceAllPeers)
            {
                await tx.ExecuteAsync(
                    "DELETE FROM wg_peers WHERE interface_id = $id;",
                    p => p.AddWithValue("$id", next.Id),
                    token).ConfigureAwait(false);

                foreach (var peer in next.Peers)
                {
                    await InsertPeerInSessionAsync(tx, peer, token).ConfigureAwait(false);
                }
            }

            return next;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 校验可选乐观锁版本并原子删除指定 WireGuard 虚拟网卡及全部级联对端
    /// </summary>
    /// <param name="id">接口主键 ID</param>
    /// <param name="expectedVersion">可选期望乐观锁版本号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>删除完成任务</returns>
    public async Task DeleteInterfaceAsync(string id, int? expectedVersion, CancellationToken ct = default)
    {
        await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var currentVersion = await tx.QuerySingleOrDefaultAsync(
                "SELECT version FROM wg_interfaces WHERE id = $id;",
                static r => (int?)r.GetInt32(0),
                p => p.AddWithValue("$id", id),
                token).ConfigureAwait(false);

            if (!currentVersion.HasValue)
            {
                throw NetworkError.NotFound("未找到目标 WireGuard 虚拟网卡", "WireGuard interface was not found");
            }

            if (expectedVersion.HasValue && expectedVersion.Value != currentVersion.Value)
            {
                throw NetworkError.Conflict(
                    "version_conflict",
                    "该 WireGuard 接口配置已被更新, 请刷新后重试",
                    "WireGuard interface version changed; refresh and retry");
            }

            await tx.ExecuteAsync(
                "DELETE FROM wg_interfaces WHERE id = $id;",
                p => p.AddWithValue("$id", id),
                token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 在指定 WireGuard 接口下新增对端记录并递增父接口乐观锁版本号
    /// </summary>
    /// <param name="peer">待插入的加密对端记录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>插入完成任务</returns>
    public async Task InsertPeerAsync(StoredWireGuardPeer peer, CancellationToken ct = default)
    {
        await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var dupCount = await tx.QueryScalarInt64Async(
                "SELECT COUNT(1) FROM wg_peers WHERE interface_id = $iface AND public_key = $pub;",
                p =>
                {
                    p.AddWithValue("$iface", peer.InterfaceId);
                    p.AddWithValue("$pub", peer.PublicKey);
                },
                token).ConfigureAwait(false);
            if (dupCount > 0)
            {
                throw NetworkError.Conflict(
                    "peer_public_key_exists",
                    "当前 WireGuard 接口中已存在相同公钥的对端节点",
                    "A peer with the same PublicKey already exists on this WireGuard interface");
            }

            await InsertPeerInSessionAsync(tx, peer, token).ConfigureAwait(false);
            await tx.ExecuteAsync(
                "UPDATE wg_interfaces SET version = version + 1, updated_at_ms = $now WHERE id = $iface;",
                p =>
                {
                    p.AddWithValue("$now", peer.UpdatedAtMs);
                    p.AddWithValue("$iface", peer.InterfaceId);
                },
                token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 更新指定对端记录并同步递增父接口乐观锁版本号
    /// </summary>
    /// <param name="peer">更新后的加密对端记录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>更新完成任务</returns>
    public async Task UpdatePeerAsync(StoredWireGuardPeer peer, CancellationToken ct = default)
    {
        await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var dupCount = await tx.QueryScalarInt64Async(
                "SELECT COUNT(1) FROM wg_peers WHERE interface_id = $iface AND public_key = $pub AND id <> $id;",
                p =>
                {
                    p.AddWithValue("$iface", peer.InterfaceId);
                    p.AddWithValue("$pub", peer.PublicKey);
                    p.AddWithValue("$id", peer.Id);
                },
                token).ConfigureAwait(false);
            if (dupCount > 0)
            {
                throw NetworkError.Conflict(
                    "peer_public_key_exists",
                    "当前 WireGuard 接口中已存在相同公钥的其他对端",
                    "Another peer on this interface already uses this PublicKey");
            }

            var affected = await tx.ExecuteAsync(
                """
                UPDATE wg_peers SET
                    name = $name,
                    public_key = $pub,
                    encrypted_preshared_key = $encPsk,
                    encrypted_client_private_key = $encClientPriv,
                    assigned_ip = $assignedIp,
                    allowed_ips_json = $allowedIps,
                    endpoint = $endpoint,
                    persistent_keepalive_sec = $keepalive,
                    enabled = $enabled,
                    updated_at_ms = $updated
                WHERE id = $id AND interface_id = $iface;
                """,
                p => BindPeerParameters(p, peer),
                token).ConfigureAwait(false);

            if (affected == 0)
            {
                throw NetworkError.NotFound("未找到目标 WireGuard 对端节点", "WireGuard peer was not found");
            }

            await tx.ExecuteAsync(
                "UPDATE wg_interfaces SET version = version + 1, updated_at_ms = $now WHERE id = $iface;",
                p =>
                {
                    p.AddWithValue("$now", peer.UpdatedAtMs);
                    p.AddWithValue("$iface", peer.InterfaceId);
                },
                token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 删除指定对端记录并同步递增父接口乐观锁版本号
    /// </summary>
    /// <param name="interfaceId">所属虚拟网卡主键 ID</param>
    /// <param name="peerId">待删除对端主键 ID</param>
    /// <param name="nowMs">当前 UTC 毫秒时间戳</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>删除完成任务</returns>
    public async Task DeletePeerAsync(string interfaceId, string peerId, long nowMs, CancellationToken ct = default)
    {
        await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var affected = await tx.ExecuteAsync(
                "DELETE FROM wg_peers WHERE id = $id AND interface_id = $iface;",
                p =>
                {
                    p.AddWithValue("$id", peerId);
                    p.AddWithValue("$iface", interfaceId);
                },
                token).ConfigureAwait(false);

            if (affected == 0)
            {
                throw NetworkError.NotFound("未找到目标 WireGuard 对端节点", "WireGuard peer was not found");
            }

            await tx.ExecuteAsync(
                "UPDATE wg_interfaces SET version = version + 1, updated_at_ms = $now WHERE id = $iface;",
                p =>
                {
                    p.AddWithValue("$now", nowMs);
                    p.AddWithValue("$iface", interfaceId);
                },
                token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 在现有写事务会话内插入单条对端记录
    /// </summary>
    /// <param name="tx">当前写事务会话</param>
    /// <param name="peer">待插入的加密对端记录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>受影响行数任务</returns>
    private static Task<int> InsertPeerInSessionAsync(
        SqliteWriteSession tx,
        StoredWireGuardPeer peer,
        CancellationToken ct) =>
        tx.ExecuteAsync(
            """
            INSERT INTO wg_peers (
                id, interface_id, name, public_key,
                encrypted_preshared_key, encrypted_client_private_key,
                assigned_ip, allowed_ips_json, endpoint,
                persistent_keepalive_sec, enabled, created_at_ms, updated_at_ms
            ) VALUES (
                $id, $iface, $name, $pub,
                $encPsk, $encClientPriv,
                $assignedIp, $allowedIps, $endpoint,
                $keepalive, $enabled, $created, $updated
            );
            """,
            p => BindPeerParameters(p, peer),
            ct);

    /// <summary>
    /// 绑定 wg_interfaces 表写入参数集合
    /// </summary>
    /// <param name="parameters">SQLite 参数集合</param>
    /// <param name="record">源接口记录</param>
    private static void BindInterfaceParameters(
        Microsoft.Data.Sqlite.SqliteParameterCollection parameters,
        StoredWireGuardInterface record)
    {
        parameters.AddWithValue("$id", record.Id);
        parameters.AddWithValue("$name", record.InterfaceName);
        parameters.AddWithValue("$display", record.DisplayName);
        parameters.AddWithValue("$mode", record.Mode);
        parameters.AddWithValue("$enabled", record.Enabled ? 1 : 0);
        parameters.AddWithValue("$port", (object?)record.ListenPort ?? DBNull.Value);
        parameters.AddWithValue("$addrs", JsonSerializer.Serialize(record.Addresses, NetworkJsonContext.Default.StringArray));
        parameters.AddWithValue("$pool", (object?)record.ClientPoolCidr ?? DBNull.Value);
        parameters.AddWithValue("$mtu", (object?)record.Mtu ?? DBNull.Value);
        parameters.AddWithValue("$dns", JsonSerializer.Serialize(record.DnsServers, NetworkJsonContext.Default.StringArray));
        parameters.AddWithValue("$endpoint", (object?)record.PublicEndpoint ?? DBNull.Value);
        parameters.AddWithValue("$nat", record.EnableNatMasquerade ? 1 : 0);
        parameters.AddWithValue("$natOut", (object?)record.NatOutInterface ?? DBNull.Value);
        parameters.AddWithValue("$lanFwd", record.AllowLanForwarding ? 1 : 0);
        parameters.AddWithValue("$tableMode", record.TableMode);
        parameters.AddWithValue("$customTable", (object?)record.CustomTable ?? DBNull.Value);
        parameters.AddWithValue("$pubKey", record.PublicKey);
        parameters.AddWithValue("$encPriv", record.EncryptedPrivateKey);
        parameters.AddWithValue("$version", record.Version);
        parameters.AddWithValue("$created", record.CreatedAtMs);
        parameters.AddWithValue("$updated", record.UpdatedAtMs);
    }

    /// <summary>
    /// 绑定 wg_peers 表写入参数集合
    /// </summary>
    /// <param name="parameters">SQLite 参数集合</param>
    /// <param name="peer">源对端记录</param>
    private static void BindPeerParameters(
        Microsoft.Data.Sqlite.SqliteParameterCollection parameters,
        StoredWireGuardPeer peer)
    {
        parameters.AddWithValue("$id", peer.Id);
        parameters.AddWithValue("$iface", peer.InterfaceId);
        parameters.AddWithValue("$name", peer.Name);
        parameters.AddWithValue("$pub", peer.PublicKey);
        parameters.AddWithValue("$encPsk", (object?)peer.EncryptedPresharedKey ?? DBNull.Value);
        parameters.AddWithValue("$encClientPriv", (object?)peer.EncryptedClientPrivateKey ?? DBNull.Value);
        parameters.AddWithValue("$assignedIp", (object?)peer.AssignedIp ?? DBNull.Value);
        parameters.AddWithValue("$allowedIps", JsonSerializer.Serialize(peer.AllowedIps, NetworkJsonContext.Default.StringArray));
        parameters.AddWithValue("$endpoint", (object?)peer.Endpoint ?? DBNull.Value);
        parameters.AddWithValue("$keepalive", (object?)peer.PersistentKeepaliveSec ?? DBNull.Value);
        parameters.AddWithValue("$enabled", peer.Enabled ? 1 : 0);
        parameters.AddWithValue("$created", peer.CreatedAtMs);
        parameters.AddWithValue("$updated", peer.UpdatedAtMs);
    }

    /// <summary>
    /// 将 wg_interfaces 查询结果行映射为强类型记录
    /// </summary>
    /// <param name="row">当前只读行视图</param>
    /// <returns>尚未装填对端列表的接口记录</returns>
    private static StoredWireGuardInterface MapInterfaceRow(SqliteRow row)
    {
        var addressesJson = row.GetString(6);
        var dnsJson = row.GetString(9);
        var addresses = JsonSerializer.Deserialize(addressesJson, NetworkJsonContext.Default.StringArray) ?? [];
        var dnsServers = JsonSerializer.Deserialize(dnsJson, NetworkJsonContext.Default.StringArray) ?? [];

        return new StoredWireGuardInterface(
            Id: row.GetString(0),
            InterfaceName: row.GetString(1),
            DisplayName: row.GetString(2),
            Mode: row.GetString(3),
            Enabled: row.GetInt64(4) != 0,
            ListenPort: row.GetNullableInt32(5),
            Addresses: addresses,
            ClientPoolCidr: row.GetNullableString(7),
            Mtu: row.GetNullableInt32(8),
            DnsServers: dnsServers,
            PublicEndpoint: row.GetNullableString(10),
            EnableNatMasquerade: row.GetInt64(11) != 0,
            NatOutInterface: row.GetNullableString(12),
            AllowLanForwarding: row.GetInt64(13) != 0,
            TableMode: row.GetString(14),
            CustomTable: row.GetNullableInt32(15),
            PublicKey: row.GetString(16),
            EncryptedPrivateKey: row.GetString(17),
            Version: row.GetInt32(18),
            CreatedAtMs: row.GetInt64(19),
            UpdatedAtMs: row.GetInt64(20),
            Peers: []);
    }

    /// <summary>
    /// 将 wg_peers 查询结果行映射为强类型对端记录
    /// </summary>
    /// <param name="row">当前只读行视图</param>
    /// <returns>强类型加密对端记录</returns>
    private static StoredWireGuardPeer MapPeerRow(SqliteRow row)
    {
        var allowedJson = row.GetString(7);
        var allowedIps = JsonSerializer.Deserialize(allowedJson, NetworkJsonContext.Default.StringArray) ?? [];

        return new StoredWireGuardPeer(
            Id: row.GetString(0),
            InterfaceId: row.GetString(1),
            Name: row.GetString(2),
            PublicKey: row.GetString(3),
            EncryptedPresharedKey: row.GetNullableString(4),
            EncryptedClientPrivateKey: row.GetNullableString(5),
            AssignedIp: row.GetNullableString(6),
            AllowedIps: allowedIps,
            Endpoint: row.GetNullableString(8),
            PersistentKeepaliveSec: row.GetNullableInt32(9),
            Enabled: row.GetInt64(10) != 0,
            CreatedAtMs: row.GetInt64(11),
            UpdatedAtMs: row.GetInt64(12));
    }

    /// <summary>
    /// 同步关闭底层 MistyBerry.Sqlite 数据库实例
    /// </summary>
    public void Dispose() => _db.Dispose();

    /// <summary>
    /// 异步关闭底层 MistyBerry.Sqlite 数据库实例
    /// </summary>
    /// <returns>释放完成任务</returns>
    public ValueTask DisposeAsync() => _db.DisposeAsync();
}
