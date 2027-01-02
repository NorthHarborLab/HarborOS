using System.Data.Common;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;
using SQLitePCL;

namespace MistyBerry.DataStudio.Drivers;

/// <summary>
/// 封装共享 PostgreSQL 数据源的非拥有租约句柄, 防止外层 await using 误销毁全局连接池
/// </summary>
/// <param name="settings">用于瞬断重试时重新获取池化数据源的连接参数</param>
/// <param name="dataSource">由全局连接池托管的底层 NpgsqlDataSource 实例</param>
internal readonly struct PooledPostgresSourceLease(
    DataStudioConnectionSettings settings,
    NpgsqlDataSource dataSource) : IAsyncDisposable
{
    /// <summary>
    /// 从当前共享数据源借用一条未打开的池化 PostgreSQL 连接
    /// </summary>
    /// <returns>归还时自动回池的 NpgsqlConnection 实例</returns>
    public NpgsqlConnection CreateConnection() => dataSource.CreateConnection();

    /// <summary>
    /// 从全局连接池异步打开一条 PostgreSQL 连接并启用瞬断自动清池重试一次机制
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>已打开的池化 NpgsqlConnection 实例</returns>
    public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct) =>
        RelationalConnectionPool.OpenPostgresConnectionAsync(settings, DataStudioLimits.DefaultTimeoutSeconds, ct);

    /// <summary>
    /// 空操作异步释放, 保持底层全局共享 NpgsqlDataSource 存活复用
    /// </summary>
    /// <returns>已完成的异步释放任务</returns>
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
/// 线程安全的关系型数据库连接池管理器, 缓存复用 NpgsqlDataSource 与 MySQL 池化连接串并提供瞬断自动清池重试
/// </summary>
internal static class RelationalConnectionPool
{
    /// <summary>
    /// 单连接池允许保持的最大并发物理连接数
    /// </summary>
    private const int MaxPoolSizeLimit = 12;

    /// <summary>
    /// 空闲物理连接在池中的最大存活秒数
    /// </summary>
    private const int IdleLifetimeSeconds = 60;

    /// <summary>
    /// PostgreSQL 空闲池修剪巡检间隔秒数
    /// </summary>
    private const int PruningIntervalSeconds = 10;

    /// <summary>
    /// PostgreSQL TCP 保活探测间隔秒数
    /// </summary>
    private const int KeepAliveSeconds = 30;

    /// <summary>
    /// 建立底层 TCP 与认证握手的超时秒数
    /// </summary>
    private const int ConnectTimeoutSeconds = 20;

    /// <summary>
    /// 标识唯一 PostgreSQL 数据源连接池的不可变复合键, 密码仅存储 SHA-256 摘要
    /// </summary>
    /// <param name="Host">规范化小写主机名或 IP</param>
    /// <param name="Port">数据库监听端口</param>
    /// <param name="Database">区分大小写的目标数据库名</param>
    /// <param name="Username">区分大小写的登录角色名</param>
    /// <param name="PasswordHash">密码明文的 SHA-256 十六进制摘要</param>
    /// <param name="SslMode">解析后的传输层加密模式</param>
    private readonly record struct PostgresPoolKey(
        string Host,
        int Port,
        string Database,
        string Username,
        string PasswordHash,
        SslMode SslMode);

    /// <summary>
    /// 标识唯一 MySQL 连接池配置的不可变复合键, 用于按档案精准清池
    /// </summary>
    /// <param name="Host">规范化小写主机名或 IP</param>
    /// <param name="Port">数据库监听端口</param>
    /// <param name="Database">目标数据库名称</param>
    /// <param name="Username">登录用户名</param>
    /// <param name="PasswordHash">密码明文的 SHA-256 十六进制摘要</param>
    /// <param name="SslMode">解析后的传输层加密模式</param>
    private readonly record struct MySqlPoolKey(
        string Host,
        uint Port,
        string Database,
        string Username,
        string PasswordHash,
        MySqlSslMode SslMode);

    /// <summary>
    /// 保护连接池字典读写与数据源原子驱逐的互斥锁对象
    /// </summary>
    private static readonly object SyncRoot = new();

    /// <summary>
    /// 按连接属性摘要缓存的全局 PostgreSQL 数据源连接池表
    /// </summary>
    private static readonly Dictionary<PostgresPoolKey, NpgsqlDataSource> PostgresSources = new();

    /// <summary>
    /// 按连接属性摘要登记的活跃 MySQL 池化连接串表, 供档案变更时精准清理底层池
    /// </summary>
    private static readonly Dictionary<MySqlPoolKey, string> MySqlConnectionStrings = new();

    /// <summary>
    /// 获取或创建与指定连接参数匹配的共享池化 PostgreSQL 数据源租约
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <returns>不会销毁全局池的非拥有数据源租约</returns>
    public static PooledPostgresSourceLease BorrowPostgresSource(DataStudioConnectionSettings settings)
    {
        var (_, source) = GetOrCreatePostgresSource(settings);
        return new PooledPostgresSourceLease(settings, source);
    }

    /// <summary>
    /// 从池化数据源异步打开一条 PostgreSQL 连接, 遇到空闲断连等瞬态传输故障时自动清池并重试一次
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="timeoutSeconds">期望命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已完成握手或池复用的已打开 NpgsqlConnection</returns>
    public static async Task<NpgsqlConnection> OpenPostgresConnectionAsync(
        DataStudioConnectionSettings settings,
        int timeoutSeconds,
        CancellationToken ct)
    {
        _ = timeoutSeconds;
        var (key, source) = GetOrCreatePostgresSource(settings);
        var connection = source.CreateConnection();
        try
        {
            await connection.OpenAsync(ct);
            return connection;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && IsTransientPostgresOpenError(ex))
        {
            await DisposeQuietlyAsync(connection);
            await EvictPostgresSourceAsync(key, source);

            var (_, freshSource) = GetOrCreatePostgresSource(settings);
            var retryConnection = freshSource.CreateConnection();
            try
            {
                await retryConnection.OpenAsync(ct);
                return retryConnection;
            }
            catch
            {
                await DisposeQuietlyAsync(retryConnection);
                throw;
            }
        }
        catch
        {
            await DisposeQuietlyAsync(connection);
            throw;
        }
    }

    /// <summary>
    /// 构造启用连接池与会话状态自动重置的未打开 MySqlConnection
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="timeoutSeconds">期望命令超时秒数</param>
    /// <returns>绑定池化连接串的 MySqlConnection 实例</returns>
    public static MySqlConnection CreateMySqlConnection(
        DataStudioConnectionSettings settings,
        int timeoutSeconds = DataStudioLimits.DefaultTimeoutSeconds)
    {
        _ = timeoutSeconds;
        var connStr = GetOrRegisterMySqlConnectionString(settings);
        return new MySqlConnection(connStr);
    }

    /// <summary>
    /// 异步打开一条池化 MySQL 连接, 遇到瞬态断连异常时自动清理对应连接池并重试一次
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="timeoutSeconds">期望命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已完成握手或池复用的已打开 MySqlConnection</returns>
    public static async Task<MySqlConnection> OpenMySqlConnectionAsync(
        DataStudioConnectionSettings settings,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var connStr = GetOrRegisterMySqlConnectionString(settings);
        var connection = new MySqlConnection(connStr);
        try
        {
            await connection.OpenAsync(ct);
            return connection;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && IsTransientMySqlOpenError(ex))
        {
            try
            {
                await MySqlConnection.ClearPoolAsync(connection, CancellationToken.None);
            }
            catch
            {
            }

            await DisposeQuietlyAsync(connection);

            var retryConnection = new MySqlConnection(connStr);
            try
            {
                await retryConnection.OpenAsync(ct);
                return retryConnection;
            }
            catch
            {
                await DisposeQuietlyAsync(retryConnection);
                throw;
            }
        }
        catch
        {
            await DisposeQuietlyAsync(connection);
            throw;
        }
    }

    /// <summary>
    /// 按统一关系型连接参数打开池化 PostgreSQL/MySQL 连接或挂载单文件沙箱保护的 SQLite 连接
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="timeoutSeconds">默认命令超时秒数</param>
    /// <param name="forceReadOnly">是否强制以只读模式打开 SQLite 文件</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>关闭时自动归还连接池而不销毁共享数据源的受管连接句柄</returns>
    internal static async Task<ManagedRelationalConnection> OpenRelationalConnectionAsync(
        DataStudioConnectionSettings settings,
        int timeoutSeconds,
        bool forceReadOnly,
        CancellationToken ct)
    {
        var clampedTimeout = DataStudioLimits.ClampTimeout(timeoutSeconds);
        switch (settings.Engine)
        {
            case DataStudioEngines.Postgres:
            {
                var pgConn = await OpenPostgresConnectionAsync(settings, clampedTimeout, ct);
                return new ManagedRelationalConnection(pgConn, OwnedDataSource: null);
            }
            case DataStudioEngines.MySql:
            {
                var myConn = await OpenMySqlConnectionAsync(settings, clampedTimeout, ct);
                return new ManagedRelationalConnection(myConn, OwnedDataSource: null);
            }
            case DataStudioEngines.Sqlite:
            {
                var fileInfo = SqliteFileProbe.Inspect(settings.SqliteFilePath);
                var openReadOnly = forceReadOnly || settings.ReadOnly || !fileInfo.WritableByProcess;
                if (!forceReadOnly && !settings.ReadOnly && !fileInfo.WritableByProcess)
                {
                    throw new DataStudioException(403, "sqlite_file_readonly", "系统未授权写入该 SQLite 文件");
                }

                var builder = new SqliteConnectionStringBuilder
                {
                    DataSource = fileInfo.FilePath,
                    Mode = openReadOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
                    Pooling = false,
                    DefaultTimeout = clampedTimeout,
                };
                var connection = ProfileStore.CreateConnection(builder);
                try
                {
                    await connection.OpenAsync(ct);
                    var authCode = raw.sqlite3_set_authorizer(
                        connection.Handle,
                        static (_, action, arg, _, _, _) =>
                            action is raw.SQLITE_ATTACH or raw.SQLITE_DETACH ||
                            (action == raw.SQLITE_PRAGMA && arg?.ToLowerInvariant() is
                                "writable_schema" or "temp_store_directory" or "data_store_directory")
                                ? raw.SQLITE_DENY
                                : raw.SQLITE_OK,
                        null);
                    if (authCode != raw.SQLITE_OK)
                    {
                        throw new DataStudioException(403, "sqlite_authorizer", "无法启用 SQLite 文件沙箱保护");
                    }

                    return new ManagedRelationalConnection(connection, OwnedDataSource: null);
                }
                catch
                {
                    await connection.DisposeAsync();
                    throw;
                }
            }
            default:
                throw new DataStudioException(400, "db_not_relational", "仅关系型数据库连接支持该操作");
        }
    }

    /// <summary>
    /// 在连接档案被编辑或删除时按主机, 端口与登录用户驱逐并释放关联的全部连接池缓存
    /// </summary>
    /// <param name="profile">变更前或删除前的连接档案快照</param>
    internal static void InvalidateProfile(Profile? profile)
    {
        if (profile is null || string.IsNullOrWhiteSpace(profile.Host))
        {
            return;
        }

        var normHost = profile.Host.Trim().ToLowerInvariant();
        if (profile.Engine == DataStudioEngines.Postgres)
        {
            var port = profile.Port is > 0 ? profile.Port.Value : 5432;
            var user = string.IsNullOrWhiteSpace(profile.Username) ? "postgres" : profile.Username.Trim();
            List<NpgsqlDataSource>? toDispose = null;

            lock (SyncRoot)
            {
                var matchedKeys = PostgresSources.Keys
                    .Where(k => k.Port == port &&
                                string.Equals(k.Host, normHost, StringComparison.Ordinal) &&
                                string.Equals(k.Username, user, StringComparison.Ordinal))
                    .ToArray();
                if (matchedKeys.Length > 0)
                {
                    toDispose = new List<NpgsqlDataSource>(matchedKeys.Length);
                    foreach (var key in matchedKeys)
                    {
                        if (PostgresSources.Remove(key, out var src))
                        {
                            toDispose.Add(src);
                        }
                    }
                }
            }

            if (toDispose is not null)
            {
                foreach (var src in toDispose)
                {
                    DisposeSourceQuietly(src);
                }
            }
        }
        else if (profile.Engine == DataStudioEngines.MySql)
        {
            var port = profile.Port is > 0 ? (uint)profile.Port.Value : 3306u;
            var user = string.IsNullOrWhiteSpace(profile.Username) ? "root" : profile.Username.Trim();
            List<string>? connStrings = null;

            lock (SyncRoot)
            {
                var matchedKeys = MySqlConnectionStrings.Keys
                    .Where(k => k.Port == port &&
                                string.Equals(k.Host, normHost, StringComparison.Ordinal) &&
                                string.Equals(k.Username, user, StringComparison.Ordinal))
                    .ToArray();
                if (matchedKeys.Length > 0)
                {
                    connStrings = new List<string>(matchedKeys.Length);
                    foreach (var key in matchedKeys)
                    {
                        if (MySqlConnectionStrings.Remove(key, out var cs))
                        {
                            connStrings.Add(cs);
                        }
                    }
                }
            }

            if (connStrings is not null)
            {
                foreach (var cs in connStrings)
                {
                    ClearMySqlPoolQuietly(cs);
                }
            }
        }
    }

    /// <summary>
    /// 在宿主进程停止阶段释放全部已缓存的 NpgsqlDataSource 并清空全部 MySQL 连接池
    /// </summary>
    public static void DisposeAll()
    {
        NpgsqlDataSource[] pgToDispose;
        lock (SyncRoot)
        {
            pgToDispose = PostgresSources.Values.ToArray();
            PostgresSources.Clear();
            MySqlConnectionStrings.Clear();
        }

        foreach (var src in pgToDispose)
        {
            DisposeSourceQuietly(src);
        }

        try
        {
            MySqlConnection.ClearAllPools();
        }
        catch
        {
        }
    }

    /// <summary>
    /// 在互斥锁保护下查找或新建指定连接参数对应的池化 NpgsqlDataSource
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <returns>复合池键与对应共享 NpgsqlDataSource</returns>
    private static (PostgresPoolKey Key, NpgsqlDataSource Source) GetOrCreatePostgresSource(
        DataStudioConnectionSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Host))
        {
            throw new DataStudioException(400, "db_host_required", "PostgreSQL 连接必须指定主机地址");
        }

        var cleanHost = settings.Host.Trim();
        var port = settings.Port is > 0 ? settings.Port.Value : 5432;
        var database = string.IsNullOrWhiteSpace(settings.Database) ? "postgres" : settings.Database.Trim();
        var username = string.IsNullOrWhiteSpace(settings.Username) ? "postgres" : settings.Username.Trim();
        var sslMode = ParsePostgresSslMode(settings.SslMode);
        var key = new PostgresPoolKey(
            Host: cleanHost.ToLowerInvariant(),
            Port: port,
            Database: database,
            Username: username,
            PasswordHash: ComputePasswordDigest(settings.Password),
            SslMode: sslMode);

        lock (SyncRoot)
        {
            if (PostgresSources.TryGetValue(key, out var existing))
            {
                return (key, existing);
            }

            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = cleanHost,
                Port = port,
                Database = database,
                Username = username,
                Password = settings.Password,
                SslMode = sslMode,
                Pooling = true,
                MinPoolSize = 0,
                MaxPoolSize = MaxPoolSizeLimit,
                ConnectionIdleLifetime = IdleLifetimeSeconds,
                ConnectionPruningInterval = PruningIntervalSeconds,
                KeepAlive = KeepAliveSeconds,
                Timeout = ConnectTimeoutSeconds,
                CommandTimeout = DataStudioLimits.DefaultTimeoutSeconds,
                ApplicationName = "MistyBerry.DataStudio",
            };

            var created = new NpgsqlSlimDataSourceBuilder(builder.ConnectionString)
                .EnableTransportSecurity()
                .EnableArrays()
                .Build();
            PostgresSources[key] = created;
            return (key, created);
        }
    }

    /// <summary>
    /// 构造并登记启用连接池的规范化 MySQL 连接字符串
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <returns>启用池化与状态重置的 MySQL 连接字符串</returns>
    private static string GetOrRegisterMySqlConnectionString(DataStudioConnectionSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Host))
        {
            throw new DataStudioException(400, "db_host_required", "MySQL 连接必须指定主机地址");
        }

        var cleanHost = settings.Host.Trim();
        var port = settings.Port is > 0 ? (uint)settings.Port.Value : 3306u;
        var database = string.IsNullOrWhiteSpace(settings.Database) ? string.Empty : settings.Database.Trim();
        var username = string.IsNullOrWhiteSpace(settings.Username) ? "root" : settings.Username.Trim();
        var sslMode = ParseMySqlSslMode(settings.SslMode);
        var key = new MySqlPoolKey(
            Host: cleanHost.ToLowerInvariant(),
            Port: port,
            Database: database,
            Username: username,
            PasswordHash: ComputePasswordDigest(settings.Password),
            SslMode: sslMode);

        lock (SyncRoot)
        {
            if (MySqlConnectionStrings.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var builder = new MySqlConnectionStringBuilder
            {
                Server = cleanHost,
                Port = port,
                Database = database,
                UserID = username,
                Password = settings.Password ?? string.Empty,
                SslMode = sslMode,
                Pooling = true,
                MinimumPoolSize = 0u,
                MaximumPoolSize = (uint)MaxPoolSizeLimit,
                ConnectionLifeTime = (uint)IdleLifetimeSeconds,
                ConnectionReset = true,
                ConnectionTimeout = (uint)ConnectTimeoutSeconds,
                DefaultCommandTimeout = (uint)DataStudioLimits.DefaultTimeoutSeconds,
                AllowLoadLocalInfile = false,
                AllowUserVariables = true,
                ApplicationName = "MistyBerry.DataStudio",
            };

            var connStr = builder.ConnectionString;
            MySqlConnectionStrings[key] = connStr;
            return connStr;
        }
    }

    /// <summary>
    /// 仅当字典中仍驻留发生瞬态故障的同一 NpgsqlDataSource 实例时将其原子摘除并异步销毁
    /// </summary>
    /// <param name="key">连接池复合键</param>
    /// <param name="failedSource">触发打开异常的数据源实例</param>
    /// <returns>异步清理完成任务</returns>
    private static async Task EvictPostgresSourceAsync(PostgresPoolKey key, NpgsqlDataSource failedSource)
    {
        var removed = false;
        lock (SyncRoot)
        {
            if (PostgresSources.TryGetValue(key, out var current) && ReferenceEquals(current, failedSource))
            {
                PostgresSources.Remove(key);
                removed = true;
            }
        }

        if (removed)
        {
            try
            {
                await failedSource.DisposeAsync();
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// 判断 PostgreSQL 打开连接阶段的异常是否属于可清池重试的瞬态网络或服务端重启故障
    /// </summary>
    /// <param name="ex">捕获到的打开异常</param>
    /// <returns>属于可重试瞬态故障时返回 true, 认证失败或目标库不存在时返回 false</returns>
    private static bool IsTransientPostgresOpenError(Exception ex)
    {
        if (ex is PostgresException pgEx)
        {
            if (pgEx.IsTransient)
            {
                return true;
            }

            return pgEx.SqlState.StartsWith("08", StringComparison.Ordinal) ||
                   pgEx.SqlState.StartsWith("57P", StringComparison.Ordinal) ||
                   string.Equals(pgEx.SqlState, "53300", StringComparison.Ordinal);
        }

        return ex is NpgsqlException or IOException or SocketException or TimeoutException or ObjectDisposedException;
    }

    /// <summary>
    /// 判断 MySQL 打开连接阶段的异常是否属于可清池重试的瞬态网络或空闲断连故障
    /// </summary>
    /// <param name="ex">捕获到的打开异常</param>
    /// <returns>属于可重试瞬态故障时返回 true, 凭据错误或库不存在时返回 false</returns>
    private static bool IsTransientMySqlOpenError(Exception ex)
    {
        if (ex is MySqlException myEx)
        {
            if (myEx.Number is 1044 or 1045 or 1049 or 1130)
            {
                return false;
            }

            return true;
        }

        return ex is IOException or SocketException or TimeoutException or ObjectDisposedException;
    }

    /// <summary>
    /// 计算连接密码的不可逆 SHA-256 摘要以用于内存池键隔离而不平铺持有明文副本
    /// </summary>
    /// <param name="password">可选明文密码</param>
    /// <returns>区分空引用与具体口令的十六进制摘要</returns>
    private static string ComputePasswordDigest(string? password)
    {
        if (password is null)
        {
            return "null";
        }

        Span<byte> hash = stackalloc byte[32];
        var byteCount = Encoding.UTF8.GetByteCount(password);
        if (byteCount <= 256)
        {
            Span<byte> utf8 = stackalloc byte[byteCount];
            Encoding.UTF8.GetBytes(password, utf8);
            SHA256.HashData(utf8, hash);
            CryptographicOperations.ZeroMemory(utf8);
        }
        else
        {
            var rented = Encoding.UTF8.GetBytes(password);
            try
            {
                SHA256.HashData(rented, hash);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(rented);
            }
        }

        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// 将配置文本映射为 Npgsql SslMode 枚举
    /// </summary>
    /// <param name="sslMode">传输加密模式字符串</param>
    /// <returns>对应的 Npgsql SslMode</returns>
    private static SslMode ParsePostgresSslMode(string? sslMode) =>
        sslMode?.Trim().ToLowerInvariant() switch
        {
            "disable" or "none" => SslMode.Disable,
            "require" => SslMode.Require,
            "verify-ca" => SslMode.VerifyCA,
            "verify-full" => SslMode.VerifyFull,
            _ => SslMode.Prefer,
        };

    /// <summary>
    /// 将配置文本映射为 MySqlConnector MySqlSslMode 枚举
    /// </summary>
    /// <param name="sslMode">传输加密模式字符串</param>
    /// <returns>对应的 MySqlSslMode</returns>
    private static MySqlSslMode ParseMySqlSslMode(string? sslMode) =>
        sslMode?.Trim().ToLowerInvariant() switch
        {
            "disable" or "none" => MySqlSslMode.None,
            "require" => MySqlSslMode.Required,
            "verify-ca" => MySqlSslMode.VerifyCA,
            "verify-full" => MySqlSslMode.VerifyFull,
            _ => MySqlSslMode.Preferred,
        };

    /// <summary>
    /// 安静异步释放失败的连接对象以避免掩盖原始异常
    /// </summary>
    /// <param name="connection">待销毁的数据库连接</param>
    /// <returns>异步释放完成任务</returns>
    private static async Task DisposeQuietlyAsync(DbConnection connection)
    {
        try
        {
            await connection.DisposeAsync();
        }
        catch
        {
        }
    }

    /// <summary>
    /// 安静同步销毁已被驱逐的 NpgsqlDataSource 实例
    /// </summary>
    /// <param name="source">待释放的数据源</param>
    private static void DisposeSourceQuietly(NpgsqlDataSource source)
    {
        try
        {
            source.Dispose();
        }
        catch
        {
        }
    }

    /// <summary>
    /// 按连接串安静清理对应的 MySqlConnector 物理连接池
    /// </summary>
    /// <param name="connectionString">目标池化连接字符串</param>
    private static void ClearMySqlPoolQuietly(string connectionString)
    {
        try
        {
            using (var probe = new MySqlConnection(connectionString))
            {
                MySqlConnection.ClearPool(probe);
            }
        }
        catch
        {
        }
    }
}
