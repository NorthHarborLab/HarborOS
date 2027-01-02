using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MistyBerry.Gateway.Server;

/// <summary>
/// 管理网关私有数据库, 写入前在同一事务内检查站点和证书约束
/// </summary>
internal sealed partial class GatewayStore
{
    /// <summary>
    /// 私有数据库连接参数
    /// </summary>
    private readonly string connectionString;

    /// <summary>
    /// 创建网关表和初始调度配置
    /// </summary>
    /// <param name="directory">应用私有目录</param>
    internal GatewayStore(string directory)
    {
        Directory.CreateDirectory(directory);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "host-gateway.db"),
            Pooling = false,
            ForeignKeys = true
        }.ConnectionString;
        using (var db = Open())
        {
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    PRAGMA journal_mode=WAL;
                    CREATE TABLE IF NOT EXISTS gateway_certificates(
                        id TEXT PRIMARY KEY, name TEXT NOT NULL, domain TEXT NOT NULL, sansJson TEXT NOT NULL,
                        provider TEXT NOT NULL, certPem TEXT NOT NULL, keySecretRef TEXT NOT NULL,
                        issuer TEXT NOT NULL, subject TEXT NOT NULL, thumbprintSha256 TEXT NOT NULL,
                        notBefore INTEGER NOT NULL, notAfter INTEGER NOT NULL, autoRenew INTEGER NOT NULL,
                        renewBeforeDays INTEGER NOT NULL, status TEXT NOT NULL, version INTEGER NOT NULL,
                        updatedAtMs INTEGER NOT NULL, createdAtMs INTEGER NOT NULL, lastRenewedAtMs INTEGER
                    );
                    CREATE TABLE IF NOT EXISTS gateway_sites(
                        name TEXT NOT NULL, domain TEXT NOT NULL,
                        listenPort INTEGER NOT NULL, upstreamUrl TEXT NOT NULL,
                        enableTls INTEGER NOT NULL, forceHttps INTEGER NOT NULL,
                        certificateId TEXT REFERENCES gateway_certificates(id), enableWebSocket INTEGER NOT NULL,
                        maxBodySizeMb INTEGER NOT NULL, enabled INTEGER NOT NULL,
                        description TEXT, aliasesJson TEXT NOT NULL,
                        extraUpstreamsJson TEXT NOT NULL, loadBalancingPolicy TEXT NOT NULL,
                        connectTimeoutSeconds INTEGER NOT NULL, readWriteTimeoutSeconds INTEGER NOT NULL,
                        tlsSkipVerify INTEGER NOT NULL, preserveHostHeader INTEGER NOT NULL,
                        disableBuffering INTEGER NOT NULL, enableHttp3 INTEGER NOT NULL,
                        enableCompression INTEGER NOT NULL, enableHsts INTEGER NOT NULL,
                        allowCidrsJson TEXT NOT NULL, denyCidrsJson TEXT NOT NULL,
                        corsJson TEXT NOT NULL, requestHeadersJson TEXT NOT NULL,
                        responseHeadersJson TEXT NOT NULL, routesJson TEXT NOT NULL,
                        id TEXT PRIMARY KEY, version INTEGER NOT NULL,
                        updatedAtMs INTEGER NOT NULL, lastHealthStatus TEXT,
                        lastCheckedAtMs INTEGER, routesOnly INTEGER NOT NULL,
                        UNIQUE(domain, listenPort)
                    );
                    CREATE TABLE IF NOT EXISTS gateway_renewal_schedule(
                        id INTEGER PRIMARY KEY CHECK(id=1), config TEXT NOT NULL
                    );
                    INSERT OR IGNORE INTO gateway_renewal_schedule VALUES(1,$schedule);
                    """;
                cmd.Parameters.AddWithValue("$schedule", JsonSerializer.Serialize(
                    new Schedule(UpdatedAtUtc: DateTimeOffset.UtcNow), GatewayJson.Default.Schedule));
                cmd.ExecuteNonQuery();
            }
        }
    }

    /// <summary>
    /// 通过提供程序工厂打开连接
    /// </summary>
    /// <returns>已打开的独立连接</returns>
    private SqliteConnection Open()
    {
        var db = (SqliteConnection)SqliteFactory.Instance.CreateConnection();
        db.ConnectionString = connectionString;
        db.Open();
        return db;
    }

    /// <summary>
    /// 使用立即事务串行化读取校验和写入
    /// </summary>
    /// <typeparam name="T">写入结果类型</typeparam>
    /// <param name="change">同一事务内的操作</param>
    /// <returns>提交后的结果</returns>
    private T Write<T>(Func<SqliteConnection, T> change)
    {
        using (var db = Open())
        {
            using (var transaction = db.BeginTransaction(deferred: false))
            {
                var result = change(db);
                transaction.Commit();
                return result;
            }
        }
    }

    /// <summary>
    /// 读取站点和关联的证书名称
    /// </summary>
    /// <param name="db">当前连接</param>
    /// <param name="id">可选站点标识</param>
    /// <returns>按更新时间排序的站点</returns>
    private static Site[] ReadSites(SqliteConnection db, string? id = null)
    {
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                SELECT s.name, s.domain, s.listenPort, s.upstreamUrl, s.enableTls,
                       s.forceHttps, s.certificateId, s.enableWebSocket, s.maxBodySizeMb, s.enabled,
                       s.description, s.aliasesJson, s.extraUpstreamsJson, s.loadBalancingPolicy, s.connectTimeoutSeconds,
                       s.readWriteTimeoutSeconds, s.tlsSkipVerify, s.preserveHostHeader, s.disableBuffering, s.enableHttp3,
                       s.enableCompression, s.enableHsts, s.allowCidrsJson, s.denyCidrsJson, s.corsJson,
                       s.requestHeadersJson, s.responseHeadersJson, s.routesJson, s.id, s.version,
                       s.updatedAtMs, s.lastHealthStatus, s.lastCheckedAtMs, c.name, s.routesOnly
                FROM gateway_sites s LEFT JOIN gateway_certificates c ON s.certificateId=c.id
                WHERE $id IS NULL OR s.id=$id ORDER BY s.updatedAtMs DESC, s.id
                """;
            cmd.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
            using (var reader = cmd.ExecuteReader())
            {
                var sites = new List<Site>();
                while (reader.Read())
                {
                    sites.Add(new Site(
                        Name: reader.GetString(0),
                        Domain: reader.GetString(1),
                        ListenPort: reader.GetInt32(2),
                        UpstreamUrl: reader.GetString(3),
                        EnableTls: reader.GetBoolean(4),
                        ForceHttps: reader.GetBoolean(5),
                        CertificateId: reader.IsDBNull(6) ? null : reader.GetString(6),
                        EnableWebSocket: reader.GetBoolean(7),
                        MaxBodySizeMb: reader.GetInt32(8),
                        Enabled: reader.GetBoolean(9),
                        Description: reader.IsDBNull(10) ? null : reader.GetString(10),
                        DomainAliases: JsonSerializer.Deserialize(reader.GetString(11), GatewayJson.Default.StringArray),
                        ExtraUpstreams: JsonSerializer.Deserialize(reader.GetString(12), GatewayJson.Default.StringArray),
                        LoadBalancingPolicy: reader.GetString(13),
                        ConnectTimeoutSeconds: reader.GetInt32(14),
                        ReadWriteTimeoutSeconds: reader.GetInt32(15),
                        TlsSkipVerify: reader.GetBoolean(16),
                        PreserveHostHeader: reader.GetBoolean(17),
                        DisableBuffering: reader.GetBoolean(18),
                        EnableHttp3: reader.GetBoolean(19),
                        EnableCompression: reader.GetBoolean(20),
                        EnableHsts: reader.GetBoolean(21),
                        AllowCidrs: JsonSerializer.Deserialize(reader.GetString(22), GatewayJson.Default.StringArray),
                        DenyCidrs: JsonSerializer.Deserialize(reader.GetString(23), GatewayJson.Default.StringArray),
                        Cors: JsonSerializer.Deserialize(reader.GetString(24), GatewayJson.Default.CorsPolicy),
                        RequestHeaders: JsonSerializer.Deserialize(reader.GetString(25), GatewayJson.Default.HeaderRuleArray),
                        ResponseHeaders: JsonSerializer.Deserialize(reader.GetString(26), GatewayJson.Default.HeaderRuleArray),
                        Routes: JsonSerializer.Deserialize(reader.GetString(27), GatewayJson.Default.ProxyRouteArray),
                        Id: reader.GetString(28),
                        Version: reader.GetInt32(29),
                        UpdatedAtMs: reader.GetInt64(30),
                        LastHealthStatus: reader.IsDBNull(31) ? null : reader.GetString(31),
                        LastCheckedAtMs: reader.IsDBNull(32) ? null : reader.GetInt64(32),
                        CertificateName: reader.IsDBNull(33) ? null : reader.GetString(33),
                        UpdatedAt: DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(30)),
                        RoutesOnly: reader.GetBoolean(34)));
                }
                return sites.ToArray();
            }
        }
    }

    /// <summary>
    /// 列出网关站点
    /// </summary>
    /// <param name="id">可选的站点标识</param>
    /// <returns>匹配的站点</returns>
    internal Site[] Sites(string? id = null)
    {
        using (var db = Open())
        {
            return ReadSites(db, id);
        }
    }

    /// <summary>
    /// 保存站点或将旧版路由修改合并到当前站点
    /// </summary>
    /// <param name="id">更新时的站点标识</param>
    /// <param name="input">站点配置</param>
    /// <param name="route">可选的兼容路由配置</param>
    /// <returns>写入后的站点</returns>
    internal Site Save(string? id, Site? input, GatewayRoute? route = null) => Write(db =>
    {
        var sites = ReadSites(db);
        var current = id == null ? null : sites.FirstOrDefault(s => s.Id == id) ?? throw GatewayError.Missing();
        var draft = input ?? SiteRules.FromRoute(route!, current);
        GatewayError.CheckVersion(current?.Version ?? 0, draft.Version);
        var site = SiteRules.Normalize(draft, current);
        foreach (var other in sites.Where(s => s.Id != site.Id))
        {
            SiteRules.CheckConflict(site, other);
        }
        if (site.CertificateId != null && ReadCertificates(db, site.CertificateId).Length == 0)
        {
            throw GatewayError.Missing();
        }
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO gateway_sites(
                    name, domain, listenPort, upstreamUrl, enableTls,
                    forceHttps, certificateId, enableWebSocket, maxBodySizeMb, enabled,
                    description, aliasesJson, extraUpstreamsJson, loadBalancingPolicy, connectTimeoutSeconds,
                    readWriteTimeoutSeconds, tlsSkipVerify, preserveHostHeader, disableBuffering, enableHttp3,
                    enableCompression, enableHsts, allowCidrsJson, denyCidrsJson, corsJson,
                    requestHeadersJson, responseHeadersJson, routesJson, id, version,
                    updatedAtMs, lastHealthStatus, lastCheckedAtMs, routesOnly
                ) VALUES(
                    json_extract($site,'$.name'), json_extract($site,'$.domain'),
                    json_extract($site,'$.listenPort'), json_extract($site,'$.upstreamUrl'),
                    json_extract($site,'$.enableTls'), json_extract($site,'$.forceHttps'),
                    json_extract($site,'$.certificateId'), json_extract($site,'$.enableWebSocket'),
                    json_extract($site,'$.maxBodySizeMb'), json_extract($site,'$.enabled'),
                    json_extract($site,'$.description'), json_extract($site,'$.domainAliases'),
                    json_extract($site,'$.extraUpstreams'), json_extract($site,'$.loadBalancingPolicy'),
                    json_extract($site,'$.connectTimeoutSeconds'), json_extract($site,'$.readWriteTimeoutSeconds'),
                    json_extract($site,'$.tlsSkipVerify'), json_extract($site,'$.preserveHostHeader'),
                    json_extract($site,'$.disableBuffering'), json_extract($site,'$.enableHttp3'),
                    json_extract($site,'$.enableCompression'), json_extract($site,'$.enableHsts'),
                    json_extract($site,'$.allowCidrs'), json_extract($site,'$.denyCidrs'),
                    json_extract($site,'$.cors'), json_extract($site,'$.requestHeaders'),
                    json_extract($site,'$.responseHeaders'), json_extract($site,'$.routes'),
                    json_extract($site,'$.id'), json_extract($site,'$.version'),
                    json_extract($site,'$.updatedAtMs'), json_extract($site,'$.lastHealthStatus'),
                    json_extract($site,'$.lastCheckedAtMs'), json_extract($site,'$.routesOnly')
                )
                ON CONFLICT(id) DO UPDATE SET
                    name=excluded.name, domain=excluded.domain,
                    listenPort=excluded.listenPort, upstreamUrl=excluded.upstreamUrl,
                    enableTls=excluded.enableTls, forceHttps=excluded.forceHttps,
                    certificateId=excluded.certificateId, enableWebSocket=excluded.enableWebSocket,
                    maxBodySizeMb=excluded.maxBodySizeMb, enabled=excluded.enabled,
                    description=excluded.description, aliasesJson=excluded.aliasesJson,
                    extraUpstreamsJson=excluded.extraUpstreamsJson, loadBalancingPolicy=excluded.loadBalancingPolicy,
                    connectTimeoutSeconds=excluded.connectTimeoutSeconds, readWriteTimeoutSeconds=excluded.readWriteTimeoutSeconds,
                    tlsSkipVerify=excluded.tlsSkipVerify, preserveHostHeader=excluded.preserveHostHeader,
                    disableBuffering=excluded.disableBuffering, enableHttp3=excluded.enableHttp3,
                    enableCompression=excluded.enableCompression, enableHsts=excluded.enableHsts,
                    allowCidrsJson=excluded.allowCidrsJson, denyCidrsJson=excluded.denyCidrsJson,
                    corsJson=excluded.corsJson, requestHeadersJson=excluded.requestHeadersJson,
                    responseHeadersJson=excluded.responseHeadersJson, routesJson=excluded.routesJson,
                    version=excluded.version, updatedAtMs=excluded.updatedAtMs,
                    lastHealthStatus=excluded.lastHealthStatus, lastCheckedAtMs=excluded.lastCheckedAtMs,
                    routesOnly=excluded.routesOnly
                """;
            cmd.Parameters.AddWithValue("$site", JsonSerializer.Serialize(site, GatewayJson.Default.Site));
            cmd.ExecuteNonQuery();
        }
        return ReadSites(db, site.Id).Single();
    });

    /// <summary>
    /// 删除指定版本站点
    /// </summary>
    /// <param name="id">站点标识</param>
    /// <param name="version">期望版本, 兼容路由可省略</param>
    /// <returns>删除状态</returns>
    internal Deletion DeleteSite(string id, int? version) => Write(db =>
    {
        var site = ReadSites(db, id).SingleOrDefault() ?? throw GatewayError.Missing();
        GatewayError.CheckVersion(site.Version, version ?? site.Version);
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM gateway_sites WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            return new Deletion(cmd.ExecuteNonQuery() == 1);
        }
    });

    /// <summary>
    /// 仅为探测时的站点版本更新健康信息
    /// </summary>
    /// <param name="site">探测目标</param>
    /// <param name="result">探测结果</param>
    internal void RecordHealth(Site site, ProbeResult result)
    {
        using (var db = Open())
        {
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    UPDATE gateway_sites SET lastHealthStatus=$status,lastCheckedAtMs=$now
                    WHERE id=$id AND version=$version
                    """;
                cmd.Parameters.AddWithValue("$status", result.Healthy ? $"healthy:{result.StatusCode}:{result.LatencyMs}ms" : "unreachable");
                cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                cmd.Parameters.AddWithValue("$id", site.Id);
                cmd.Parameters.AddWithValue("$version", site.Version);
                cmd.ExecuteNonQuery();
            }
        }
    }
}
