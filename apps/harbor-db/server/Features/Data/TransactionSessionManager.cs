using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using Harbor.AppSdk;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;
using SQLitePCL;

namespace Harbor.DataStudio;

/// <summary>
/// 表示带底层数据源生命周期托管的已打开关系型连接句柄
/// </summary>
/// <param name="Connection">已打开的 ADO.NET 数据库连接</param>
/// <param name="OwnedDataSource">可选关联的数据源实例, 释放时一并销毁</param>
internal sealed record ManagedRelationalConnection(
    DbConnection Connection,
    IAsyncDisposable? OwnedDataSource) : IAsyncDisposable
{
    /// <summary>
    /// 按顺序异步关闭并释放连接与底层数据源
    /// </summary>
    /// <returns>异步释放完成任务</returns>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await Connection.DisposeAsync();
        }
        catch (Exception)
        {
        }

        if (OwnedDataSource != null)
        {
            try
            {
                await OwnedDataSource.DisposeAsync();
            }
            catch (Exception)
            {
            }
        }
    }
}

/// <summary>
/// 按桌面账号与会话标识隔离管理跨请求有状态交互式数据库事务, 含串行锁与超时回滚
/// </summary>
internal sealed class TransactionSessionManager : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// 单账号允许同时保持的活跃交互式事务上限
    /// </summary>
    private const int MaxSessionsPerAccount = 8;

    /// <summary>
    /// 默认空闲自动回滚超时时长 5 分钟
    /// </summary>
    private static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// 后台超时巡检周期 15 秒
    /// </summary>
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(15);

    /// <summary>
    /// 封装单个活跃交互式事务的连接, 事务句柄, 串行互斥信号量与活动时间戳
    /// </summary>
    private sealed class ActiveSession
    {
        /// <summary>
        /// 所属桌面账号标识
        /// </summary>
        public required long AccountId { get; init; }

        /// <summary>
        /// 事务会话唯一标识
        /// </summary>
        public required string TransactionId { get; init; }

        /// <summary>
        /// 关联连接档案标识
        /// </summary>
        public required string? ConnectionId { get; init; }

        /// <summary>
        /// 已解析连接配置
        /// </summary>
        public required DataStudioConnectionSettings Settings { get; init; }

        /// <summary>
        /// 绑定的默认模式名
        /// </summary>
        public required string? Schema { get; init; }

        /// <summary>
        /// 规范化隔离级别名称
        /// </summary>
        public required string IsolationName { get; init; }

        /// <summary>
        /// 受管连接与数据源包装器
        /// </summary>
        public required ManagedRelationalConnection ManagedConnection { get; init; }

        /// <summary>
        /// 已开启的底层数据库事务
        /// </summary>
        public required DbTransaction Transaction { get; init; }

        /// <summary>
        /// 保护同一连接跨请求并发访问的串行互斥锁
        /// </summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>
        /// 事务开启的 UTC 时间
        /// </summary>
        public DateTimeOffset StartedAt { get; init; }

        /// <summary>
        /// 最近一次访问或语句执行完成的 UTC 时间
        /// </summary>
        public DateTimeOffset LastActiveAt { get; set; }

        /// <summary>
        /// 事务内累计执行的语句或批次数量
        /// </summary>
        public int StatementCount { get; set; }

        /// <summary>
        /// 会话是否已被提交, 回滚或关闭
        /// </summary>
        public bool IsClosed { get; set; }
    }

    /// <summary>
    /// 按账号与事务标识索引的全局活跃事务表
    /// </summary>
    private readonly ConcurrentDictionary<(long AccountId, string TransactionId), ActiveSession> _sessions = new();

    /// <summary>
    /// 当前实例生效的空闲超时阈值
    /// </summary>
    private readonly TimeSpan _idleTimeout;

    /// <summary>
    /// 控制后台超时清理循环退出的取消令牌源
    /// </summary>
    private readonly CancellationTokenSource _shutdownCts = new();

    /// <summary>
    /// 后台空闲事务巡检循环任务
    /// </summary>
    private readonly Task _sweepLoopTask;

    /// <summary>
    /// 防止重复停止释放的原子标志位
    /// </summary>
    private int _disposed;

    /// <summary>
    /// 初始化事务会话管理器并启动后台空闲超时自动回滚巡检任务
    /// </summary>
    /// <param name="idleTimeout">可选自定义空闲超时时长, 为空时默认 5 分钟</param>
    internal TransactionSessionManager(TimeSpan? idleTimeout = null)
    {
        _idleTimeout = idleTimeout is { TotalSeconds: > 1 } ? idleTimeout.Value : DefaultIdleTimeout;
        _sweepLoopTask = Task.Run(() => RunIdleSweepLoopAsync(_shutdownCts.Token));
    }

    /// <summary>
    /// 按连接参数打开支持引擎级安全限制的关系型数据库连接
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <param name="forceReadOnly">是否强制以只读模式打开 SQLite 连接</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>受管连接句柄</returns>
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
                if (string.IsNullOrWhiteSpace(settings.Host))
                {
                    throw new DataStudioException(400, "db_host_required", "PostgreSQL 连接必须指定主机地址");
                }

                var sslMode = settings.SslMode?.Trim().ToLowerInvariant() switch
                {
                    "disable" or "none" => SslMode.Disable,
                    "require" => SslMode.Require,
                    "verify-ca" => SslMode.VerifyCA,
                    "verify-full" => SslMode.VerifyFull,
                    _ => SslMode.Prefer,
                };
                var builder = new NpgsqlConnectionStringBuilder
                {
                    Host = settings.Host.Trim(),
                    Port = settings.Port is > 0 ? settings.Port.Value : 5432,
                    Database = string.IsNullOrWhiteSpace(settings.Database) ? "postgres" : settings.Database.Trim(),
                    Username = string.IsNullOrWhiteSpace(settings.Username) ? "postgres" : settings.Username.Trim(),
                    Password = settings.Password,
                    SslMode = sslMode,
                    Pooling = false,
                    Timeout = Math.Min(15, clampedTimeout),
                    CommandTimeout = clampedTimeout,
                    ApplicationName = "Harbor.DataStudio",
                };
                var source = new NpgsqlSlimDataSourceBuilder(builder.ConnectionString)
                    .EnableTransportSecurity()
                    .EnableArrays()
                    .Build();
                try
                {
                    var connection = source.CreateConnection();
                    await connection.OpenAsync(ct);
                    return new ManagedRelationalConnection(connection, source);
                }
                catch
                {
                    await source.DisposeAsync();
                    throw;
                }
            }
            case DataStudioEngines.MySql:
            {
                if (string.IsNullOrWhiteSpace(settings.Host))
                {
                    throw new DataStudioException(400, "db_host_required", "MySQL 连接必须指定主机地址");
                }

                var sslMode = settings.SslMode?.Trim().ToLowerInvariant() switch
                {
                    "disable" or "none" => MySqlSslMode.None,
                    "require" => MySqlSslMode.Required,
                    "verify-ca" => MySqlSslMode.VerifyCA,
                    "verify-full" => MySqlSslMode.VerifyFull,
                    _ => MySqlSslMode.Preferred,
                };
                var builder = new MySqlConnectionStringBuilder
                {
                    Server = settings.Host.Trim(),
                    Port = settings.Port is > 0 ? (uint)settings.Port.Value : 3306u,
                    Database = string.IsNullOrWhiteSpace(settings.Database) ? string.Empty : settings.Database.Trim(),
                    UserID = string.IsNullOrWhiteSpace(settings.Username) ? "root" : settings.Username.Trim(),
                    Password = settings.Password ?? string.Empty,
                    SslMode = sslMode,
                    Pooling = false,
                    AllowLoadLocalInfile = false,
                    AllowUserVariables = true,
                    ConnectionTimeout = (uint)Math.Min(15, clampedTimeout),
                    DefaultCommandTimeout = (uint)clampedTimeout,
                    ApplicationName = "Harbor.DataStudio",
                };
                var connection = new MySqlConnection(builder.ConnectionString);
                try
                {
                    await connection.OpenAsync(ct);
                    return new ManagedRelationalConnection(connection, null);
                }
                catch
                {
                    await connection.DisposeAsync();
                    throw;
                }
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

                    return new ManagedRelationalConnection(connection, null);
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
    /// 开启一个新的有状态交互式写事务会话, 拒绝只读连接与临时 SQLite 文件
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="studio">工作台连接协调器</param>
    /// <param name="sdk">系统内核审计客户端</param>
    /// <param name="input">开启事务请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新建事务会话快照</returns>
    internal async Task<TransactionSessionInfo> BeginAsync(
        long owner,
        Studio studio,
        IHarborKernelSdkClient sdk,
        TransactionBeginInput input,
        CancellationToken ct)
    {
        await SweepExpiredSessionsAsync();

        if (string.IsNullOrWhiteSpace(input.ConnectionId))
        {
            throw new DataStudioException(403, "db_connection_readonly", "临时授权 SQLite 文件处于只读保护模式, 禁止开启写事务");
        }

        var settings = await studio.ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, input.Database, ct);
        if (settings.Engine == DataStudioEngines.Redis)
        {
            throw new DataStudioException(400, "db_not_relational", "Redis 连接不支持关系型 SQL 交互式事务");
        }
        if (settings.ReadOnly)
        {
            throw new DataStudioException(403, "db_connection_readonly", "只读连接禁止开启交互式写事务");
        }

        var currentCount = _sessions.Keys.Count(k => k.AccountId == owner);
        if (currentCount >= MaxSessionsPerAccount)
        {
            throw new DataStudioException(429, "db_transaction_limit_exceeded", $"单账号同时开启的交互式事务不能超过 {MaxSessionsPerAccount} 个");
        }

        var (isolationLevel, isolationName) = ParseIsolationLevel(settings.Engine, input.IsolationLevel);
        var managed = await OpenRelationalConnectionAsync(settings, DataStudioLimits.DefaultTimeoutSeconds, forceReadOnly: false, ct);
        DbTransaction? tx = null;
        try
        {
            tx = settings.Engine == DataStudioEngines.Sqlite
                ? await managed.Connection.BeginTransactionAsync(ct)
                : await managed.Connection.BeginTransactionAsync(isolationLevel, ct);

            if (settings.Engine == DataStudioEngines.Postgres && !string.IsNullOrWhiteSpace(input.Schema))
            {
                var cleanSchema = input.Schema.Trim();
                Drivers.DataStudioDriverHelpers.ValidateIdentifier(cleanSchema);
                await using (var schemaCmd = managed.Connection.CreateCommand())
                {
                    schemaCmd.Transaction = tx;
                    schemaCmd.CommandText = $"SET LOCAL search_path TO {Drivers.DataStudioDriverHelpers.QuoteDoubleQuote(cleanSchema)}, public;";
                    await schemaCmd.ExecuteNonQueryAsync(ct);
                }
            }
            else if (settings.Engine == DataStudioEngines.MySql && !string.IsNullOrWhiteSpace(input.Schema))
            {
                var cleanDb = input.Schema.Trim();
                Drivers.DataStudioDriverHelpers.ValidateIdentifier(cleanDb);
                await using (var useCmd = managed.Connection.CreateCommand())
                {
                    useCmd.Transaction = tx;
                    useCmd.CommandText = $"USE {Drivers.DataStudioDriverHelpers.QuoteBacktick(cleanDb)};";
                    await useCmd.ExecuteNonQueryAsync(ct);
                }
            }

            var now = DateTimeOffset.UtcNow;
            var txId = Guid.NewGuid().ToString("N");
            var session = new ActiveSession
            {
                AccountId = owner,
                TransactionId = txId,
                ConnectionId = input.ConnectionId.Trim(),
                Settings = settings,
                Schema = string.IsNullOrWhiteSpace(input.Schema) ? null : input.Schema.Trim(),
                IsolationName = isolationName,
                ManagedConnection = managed,
                Transaction = tx,
                StartedAt = now,
                LastActiveAt = now,
                StatementCount = 0,
                IsClosed = false,
            };

            if (!_sessions.TryAdd((owner, txId), session))
            {
                throw new DataStudioException(409, "db_transaction_conflict", "创建事务会话冲突, 请重试");
            }

            await sdk.WriteAuditAsync(
                new("harbor-db", "transaction.begin", session.ConnectionId!, "success", $"account={owner} engine={settings.Engine} tx={txId}"),
                ct);
            return ToInfo(session);
        }
        catch
        {
            if (tx != null)
            {
                try
                {
                    await tx.RollbackAsync(CancellationToken.None);
                }
                catch (Exception)
                {
                }
                await tx.DisposeAsync();
            }

            await managed.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// 在指定活跃事务会话的串行锁保护下执行数据库读写操作并刷新空闲计时器
    /// </summary>
    /// <typeparam name="T">操作返回值类型</typeparam>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="transactionId">活跃事务标识</param>
    /// <param name="incrementStatementCount">是否累加会话内执行语句计数</param>
    /// <param name="work">绑定连接与事务句柄的异步委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>委托执行结果</returns>
    internal async Task<T> ExecuteInTransactionAsync<T>(
        long owner,
        string transactionId,
        bool incrementStatementCount,
        Func<DbConnection, DbTransaction, DataStudioConnectionSettings, CancellationToken, Task<T>> work,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(transactionId) ||
            !_sessions.TryGetValue((owner, transactionId.Trim()), out var session))
        {
            throw new DataStudioException(404, "db_transaction_not_found", "目标交互式事务不存在, 已结束或已超时回滚");
        }

        await session.Gate.WaitAsync(ct);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (session.IsClosed || now - session.LastActiveAt > _idleTimeout)
            {
                await CloseAndRollbackLockedAsync(session);
                throw new DataStudioException(404, "db_transaction_expired", "交互式事务已超过 5 分钟空闲上限并自动回滚");
            }

            session.LastActiveAt = now;
            if (incrementStatementCount)
            {
                session.StatementCount++;
            }

            var result = await work(session.ManagedConnection.Connection, session.Transaction, session.Settings, ct);
            session.LastActiveAt = DateTimeOffset.UtcNow;
            return result;
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>
    /// 提交指定账号名下的活跃交互式事务并释放底层连接
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">提交请求</param>
    /// <param name="sdk">系统内核审计客户端</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>事务提交结果</returns>
    internal async Task<TransactionActionResult> CommitAsync(
        long owner,
        TransactionActionInput input,
        IHarborKernelSdkClient sdk,
        CancellationToken ct)
    {
        if (!input.ConfirmWrite)
        {
            throw new DataStudioException(428, "db_write_confirmation_required", "提交事务将持久化未保存修改, 请确认后继续");
        }

        var key = (owner, input.TransactionId?.Trim() ?? string.Empty);
        if (!_sessions.TryGetValue(key, out var session))
        {
            throw new DataStudioException(404, "db_transaction_not_found", "目标交互式事务不存在或已超时自动回滚");
        }

        await session.Gate.WaitAsync(ct);
        try
        {
            if (session.IsClosed)
            {
                throw new DataStudioException(404, "db_transaction_not_found", "目标交互式事务已关闭");
            }

            session.IsClosed = true;
            _sessions.TryRemove(key, out _);
            try
            {
                await session.Transaction.CommitAsync(ct);
                await sdk.WriteAuditAsync(
                    new("harbor-db", "transaction.commit", session.ConnectionId ?? "sqlite", "success", $"account={owner} tx={session.TransactionId}"),
                    ct);
            }
            finally
            {
                await DisposeSessionResourcesAsync(session);
            }

            return new TransactionActionResult(session.TransactionId, "committed", DateTimeOffset.UtcNow);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>
    /// 回滚指定账号名下的活跃交互式事务并释放底层连接
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">回滚请求</param>
    /// <param name="sdk">系统内核审计客户端</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>事务回滚结果</returns>
    internal async Task<TransactionActionResult> RollbackAsync(
        long owner,
        TransactionActionInput input,
        IHarborKernelSdkClient sdk,
        CancellationToken ct)
    {
        var key = (owner, input.TransactionId?.Trim() ?? string.Empty);
        if (!_sessions.TryGetValue(key, out var session))
        {
            throw new DataStudioException(404, "db_transaction_not_found", "目标交互式事务不存在或已结束");
        }

        await session.Gate.WaitAsync(ct);
        try
        {
            await CloseAndRollbackLockedAsync(session);
            await sdk.WriteAuditAsync(
                new("harbor-db", "transaction.rollback", session.ConnectionId ?? "sqlite", "success", $"account={owner} tx={session.TransactionId}"),
                ct);
            return new TransactionActionResult(session.TransactionId, "rolled_back", DateTimeOffset.UtcNow);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>
    /// 列出指定账号当前全部未过期的活跃交互式事务快照
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <returns>按开启时间倒序排列的活跃事务列表</returns>
    internal async Task<TransactionSessionList> ListAsync(long owner)
    {
        await SweepExpiredSessionsAsync();
        var items = new List<TransactionSessionInfo>();
        foreach (var pair in _sessions)
        {
            if (pair.Key.AccountId == owner && !pair.Value.IsClosed)
            {
                items.Add(ToInfo(pair.Value));
            }
        }

        var ordered = items.OrderByDescending(static x => x.StartedAt).ToArray();
        return new TransactionSessionList(ordered, ordered.Length);
    }

    /// <summary>
    /// 在进程退出或服务停止时安全回滚并关闭全部未提交的交互式事务会话
    /// </summary>
    /// <returns>全部会话回滚完成任务</returns>
    internal async Task RollbackAllAsync()
    {
        var keys = _sessions.Keys.ToArray();
        foreach (var key in keys)
        {
            if (!_sessions.TryGetValue(key, out var session))
            {
                continue;
            }

            await session.Gate.WaitAsync(CancellationToken.None);
            try
            {
                await CloseAndRollbackLockedAsync(session);
            }
            finally
            {
                session.Gate.Release();
            }
        }
    }

    /// <summary>
    /// 供宿主生命周期同步回调使用的全量事务安全回滚入口
    /// </summary>
    internal void RollbackAll() =>
        RollbackAllAsync().GetAwaiter().GetResult();

    /// <summary>
    /// 异步停止后台超时巡检并回滚全部活跃事务会话
    /// </summary>
    /// <returns>异步释放完成任务</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _shutdownCts.CancelAsync();
        try
        {
            await _sweepLoopTask;
        }
        catch (OperationCanceledException)
        {
        }

        await RollbackAllAsync();
        _shutdownCts.Dispose();
    }

    /// <summary>
    /// 同步停止后台巡检并安全回滚全部活跃事务
    /// </summary>
    public void Dispose() =>
        DisposeAsync().AsTask().GetAwaiter().GetResult();

    /// <summary>
    /// 周期扫描空闲超过 5 分钟的会话并自动回滚释放连接
    /// </summary>
    /// <param name="ct">停止信号</param>
    /// <returns>巡检循环任务</returns>
    private async Task RunIdleSweepLoopAsync(CancellationToken ct)
    {
        using (var timer = new PeriodicTimer(SweepInterval))
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                await SweepExpiredSessionsAsync();
            }
        }
    }

    /// <summary>
    /// 执行一次过期空闲事务清理扫描
    /// </summary>
    /// <returns>清理完成任务</returns>
    private async Task SweepExpiredSessionsAsync()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var pair in _sessions)
        {
            var session = pair.Value;
            if (session.IsClosed || now - session.LastActiveAt <= _idleTimeout)
            {
                continue;
            }

            if (!await session.Gate.WaitAsync(0))
            {
                continue;
            }

            try
            {
                if (!session.IsClosed && DateTimeOffset.UtcNow - session.LastActiveAt > _idleTimeout)
                {
                    await CloseAndRollbackLockedAsync(session);
                }
            }
            finally
            {
                session.Gate.Release();
            }
        }
    }

    /// <summary>
    /// 在持有会话串行锁的前提下执行底层回滚, 移除字典注册并销毁连接句柄
    /// </summary>
    /// <param name="session">已加锁的目标会话</param>
    /// <returns>异步回滚清理任务</returns>
    private async Task CloseAndRollbackLockedAsync(ActiveSession session)
    {
        if (session.IsClosed)
        {
            return;
        }

        session.IsClosed = true;
        _sessions.TryRemove((session.AccountId, session.TransactionId), out _);
        try
        {
            await session.Transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception)
        {
        }
        finally
        {
            await DisposeSessionResourcesAsync(session);
        }
    }

    /// <summary>
    /// 安全销毁事务句柄与底层受管连接
    /// </summary>
    /// <param name="session">待清理会话</param>
    /// <returns>异步释放任务</returns>
    private static async Task DisposeSessionResourcesAsync(ActiveSession session)
    {
        try
        {
            await session.Transaction.DisposeAsync();
        }
        catch (Exception)
        {
        }

        await session.ManagedConnection.DisposeAsync();
    }

    /// <summary>
    /// 将活跃会话内部状态映射为对外不可变快照
    /// </summary>
    /// <param name="session">内部事务会话</param>
    /// <returns>对外事务元数据</returns>
    private TransactionSessionInfo ToInfo(ActiveSession session) =>
        new(
            TransactionId: session.TransactionId,
            ConnectionId: session.ConnectionId,
            Engine: session.Settings.Engine,
            Database: session.Settings.Database,
            Schema: session.Schema,
            IsolationLevel: session.IsolationName,
            StartedAt: session.StartedAt,
            LastActiveAt: session.LastActiveAt,
            ExpiresAt: session.LastActiveAt.Add(_idleTimeout),
            StatementCount: session.StatementCount);

    /// <summary>
    /// 解析并规范化客户端请求的事务隔离级别, SQLite 固定采用 Serializable
    /// </summary>
    /// <param name="engine">数据库引擎标识</param>
    /// <param name="requested">请求的隔离级别字符串</param>
    /// <returns>ADO.NET 隔离级别枚举与规范化名称</returns>
    private static (IsolationLevel Level, string Name) ParseIsolationLevel(string engine, string? requested)
    {
        if (engine == DataStudioEngines.Sqlite)
        {
            return (IsolationLevel.Serializable, "serializable");
        }

        var clean = requested?.Trim().ToLowerInvariant();
        return clean switch
        {
            null or "" or "readcommitted" or "read_committed" => (IsolationLevel.ReadCommitted, "readCommitted"),
            "repeatableread" or "repeatable_read" => (IsolationLevel.RepeatableRead, "repeatableRead"),
            "serializable" => (IsolationLevel.Serializable, "serializable"),
            "readuncommitted" or "read_uncommitted" => (IsolationLevel.ReadUncommitted, "readUncommitted"),
            _ => throw new DataStudioException(400, "db_isolation_invalid", $"不支持的事务隔离级别: {requested}"),
        };
    }
}
