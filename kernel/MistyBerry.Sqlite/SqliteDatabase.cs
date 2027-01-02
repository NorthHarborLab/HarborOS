using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace MistyBerry.Sqlite;

/// <summary>
/// 管理文件数据库连接, 串行写事务和独立只读查询
/// </summary>
public sealed class SqliteDatabase : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// 串行化当前数据库实例上的迁移与业务写入
    /// </summary>
    private readonly SemaphoreSlim writeGate = new(1, 1);

    /// <summary>
    /// 保存使用独立文件连接的连接字符串
    /// </summary>
    private readonly string connectionString;

    /// <summary>
    /// 保存每个新连接都要执行的初始化语句
    /// </summary>
    private readonly string initializationSql;

    /// <summary>
    /// 标记当前数据库实例是否为只读无写入模式
    /// </summary>
    private readonly bool isReadOnly;

    /// <summary>
    /// 标记数据库实例是否已释放
    /// </summary>
    private volatile bool disposed;

    /// <summary>
    /// 获取数据库文件的绝对路径
    /// </summary>
    public string FilePath { get; }

    /// <summary>
    /// 创建数据库父目录并配置连接参数
    /// </summary>
    /// <param name="databaseFilePath">数据库文件路径</param>
    /// <param name="busyTimeoutMs">数据库繁忙时的等待毫秒数</param>
    /// <param name="readOnly">是否以严格只读模式打开现有数据库而不切换 WAL 日志模式</param>
    public SqliteDatabase(string databaseFilePath, int busyTimeoutMs = 5000, bool readOnly = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseFilePath);
        ArgumentOutOfRangeException.ThrowIfNegative(busyTimeoutMs);
        isReadOnly = readOnly;
        FilePath = Path.GetFullPath(databaseFilePath);
        if (!readOnly)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        }

        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = Math.Max(1, (int)Math.Ceiling(busyTimeoutMs / 1000d))
        }.ToString();
        initializationSql = readOnly
            ? FormattableString.Invariant($"""
                PRAGMA busy_timeout = {busyTimeoutMs};
                PRAGMA query_only = ON;
                PRAGMA temp_store = MEMORY;
                """)
            : FormattableString.Invariant($"""
                PRAGMA busy_timeout = {busyTimeoutMs};
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;
                PRAGMA foreign_keys = ON;
                PRAGMA temp_store = MEMORY;
                """);
    }

    /// <summary>
    /// 打开独立连接并设置日志模式及会话参数
    /// </summary>
    /// <param name="readOnly">是否限制连接仅用于查询</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>已完成初始化的连接</returns>
    private async Task<SqliteConnection> OpenAsync(bool readOnly, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (!isReadOnly && readOnly)
        {
            // 查询路径在读写实例上附加只读保护
        }

        var connection = new SqliteConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = !isReadOnly && readOnly ? initializationSql + " PRAGMA query_only = ON;" : initializationSql;
            await command.ExecuteNonQueryAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// 按版本逐项核验迁移历史并在独立的立即写事务中应用新脚本
    /// </summary>
    /// <param name="migrations">待核验和执行的迁移列表</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>全部迁移处理完成的任务</returns>
    public async Task ApplyMigrationsAsync(
        IReadOnlyList<SqliteMigration> migrations, CancellationToken cancellationToken = default)
    {
        var ordered = SqliteEmbeddedMigrations.ValidateAndSort(migrations);
        await writeGate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenAsync(false, cancellationToken);
            foreach (var migration in ordered)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await using var transaction = connection.BeginTransaction(deferred: false);
                var session = new SqliteWriteSession(connection, transaction);
                if (migration == ordered[0])
                {
                    await session.ExecuteAsync("""
                        CREATE TABLE IF NOT EXISTS _schema_migrations (
                            version INTEGER PRIMARY KEY,
                            name TEXT NOT NULL,
                            checksum TEXT NOT NULL,
                            applied_at_ms INTEGER NOT NULL
                        );
                        """, cancellationToken: cancellationToken);
                }

                await ApplyMigrationAsync(session, migration, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
        }
        finally
        {
            writeGate.Release();
        }
    }

    /// <summary>
    /// 核对单个脚本的名称和摘要或将脚本与执行记录一同写入
    /// </summary>
    /// <param name="session">当前迁移事务会话</param>
    /// <param name="migration">当前版本的迁移脚本</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>单个版本处理完成的任务</returns>
    private static async Task ApplyMigrationAsync(
        SqliteWriteSession session, SqliteMigration migration, CancellationToken cancellationToken)
    {
        var sql = migration.Sql.Replace("\r\n", "\n").Replace('\r', '\n');
        var checksum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sql)));
        var existing = await session.QuerySingleOrDefaultAsync(
            "SELECT name, checksum FROM _schema_migrations WHERE version = $version;",
            row => new { Name = row.GetString(0), Checksum = row.GetString(1) },
            parameters => parameters.AddWithValue("$version", migration.Version), cancellationToken);
        if (existing != null)
        {
            if (existing.Name != migration.Name || existing.Checksum != checksum)
            {
                throw new InvalidOperationException($"迁移名称或校验和不一致: {migration.Version}");
            }

            return;
        }

        await session.ExecuteAsync(sql, cancellationToken: cancellationToken);
        await session.ExecuteAsync("""
            INSERT INTO _schema_migrations (version, name, checksum, applied_at_ms)
            VALUES ($version, $name, $checksum, $now);
            """, parameters =>
            {
                parameters.AddWithValue("$version", migration.Version);
                parameters.AddWithValue("$name", migration.Name);
                parameters.AddWithValue("$checksum", checksum);
                parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }, cancellationToken);
    }

    /// <summary>
    /// 在立即写事务中运行回调并在成功提交后返回结果
    /// </summary>
    /// <typeparam name="TResult">事务回调结果类型</typeparam>
    /// <param name="action">在同一事务内执行的操作</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>已提交事务的回调结果</returns>
    public async Task<TResult> ExecuteInWriteTransactionAsync<TResult>(
        Func<SqliteWriteSession, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        await writeGate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenAsync(false, cancellationToken);
            await using var transaction = connection.BeginTransaction(deferred: false);
            var result = await action(new SqliteWriteSession(connection, transaction), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        finally
        {
            writeGate.Release();
        }
    }

    /// <summary>
    /// 在立即写事务中执行操作并在异常或取消时回滚
    /// </summary>
    /// <param name="action">在同一事务内执行的操作</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>事务提交完成的任务</returns>
    public Task ExecuteInWriteTransactionAsync(
        Func<SqliteWriteSession, CancellationToken, Task> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return ExecuteInWriteTransactionAsync(async (session, token) =>
        {
            await action(session, token);
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// 在进程内写门控保护下执行无外层事务包裹的在线 VACUUM INTO 一致性备份快照
    /// </summary>
    /// <param name="destinationFilePath">目标快照文件绝对路径</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>快照完成任务</returns>
    public async Task VacuumIntoAsync(string destinationFilePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFilePath);
        await writeGate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenAsync(false, cancellationToken);
            await using var command = new SqliteCommand("VACUUM INTO $dest;", connection);
            command.Parameters.AddWithValue("$dest", Path.GetFullPath(destinationFilePath));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            writeGate.Release();
        }
    }

    /// <summary>
    /// 执行写入语句
    /// </summary>
    /// <param name="sql">待执行的参数化语句</param>
    /// <param name="bind">命令参数绑定操作</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>受影响的行数</returns>
    public Task<int> ExecuteWriteAsync(
        string sql,
        Action<SqliteParameterCollection>? bind = null,
        CancellationToken cancellationToken = default)
    {
        return ExecuteInWriteTransactionAsync(
            (session, token) => session.ExecuteAsync(sql, bind, token), cancellationToken);
    }

    /// <summary>
    /// 查询首行首列的长整数
    /// </summary>
    /// <param name="sql">待执行的参数化语句</param>
    /// <param name="bind">命令参数绑定操作</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>查询得到的长整数</returns>
    public async Task<long> QueryScalarInt64Async(
        string sql,
        Action<SqliteParameterCollection>? bind = null,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(true, cancellationToken);
        var session = new SqliteWriteSession(connection, null);
        return await session.QueryScalarInt64Async(sql, bind, cancellationToken);
    }

    /// <summary>
    /// 查询首行首列的字符串
    /// </summary>
    /// <param name="sql">待执行的参数化语句</param>
    /// <param name="bind">命令参数绑定操作</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>查询得到的字符串或空值</returns>
    public async Task<string?> QueryScalarStringAsync(
        string sql,
        Action<SqliteParameterCollection>? bind = null,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(true, cancellationToken);
        var session = new SqliteWriteSession(connection, null);
        return await session.QueryScalarStringAsync(sql, bind, cancellationToken);
    }

    /// <summary>
    /// 映射唯一结果行并拒绝多行结果
    /// </summary>
    /// <typeparam name="T">行映射的目标类型</typeparam>
    /// <param name="sql">待执行的参数化语句</param>
    /// <param name="map">当前行的映射函数</param>
    /// <param name="bind">命令参数绑定操作</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>映射结果或无记录时的默认值</returns>
    public async Task<T?> QuerySingleOrDefaultAsync<T>(
        string sql,
        Func<SqliteRow, T> map,
        Action<SqliteParameterCollection>? bind = null,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(true, cancellationToken);
        var session = new SqliteWriteSession(connection, null);
        return await session.QuerySingleOrDefaultAsync(sql, map, bind, cancellationToken);
    }

    /// <summary>
    /// 逐行映射查询结果
    /// </summary>
    /// <typeparam name="T">行映射的目标类型</typeparam>
    /// <param name="sql">待执行的参数化语句</param>
    /// <param name="map">当前行的映射函数</param>
    /// <param name="bind">命令参数绑定操作</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>按读取顺序排列的结果列表</returns>
    public async Task<List<T>> QueryListAsync<T>(
        string sql,
        Func<SqliteRow, T> map,
        Action<SqliteParameterCollection>? bind = null,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(true, cancellationToken);
        var session = new SqliteWriteSession(connection, null);
        return await session.QueryListAsync(sql, map, bind, cancellationToken);
    }

    /// <summary>
    /// 在一个只读快照内逐行处理有界查询, 不为每个结果创建列表
    /// </summary>
    /// <param name="sql">只读查询语句</param>
    /// <param name="visit">同步消费当前行的回调</param>
    /// <param name="bind">绑定查询参数</param>
    /// <param name="cancellationToken">在读取行之间检查的取消令牌</param>
    /// <returns>所有行的读取任务</returns>
    public async Task VisitAsync(string sql, Action<SqliteRow> visit, Action<SqliteParameterCollection> bind,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(true, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        bind(command.Parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            visit(new SqliteRow(reader));
        }
    }

    /// <summary>
    /// 释放写门控并停止接受新的连接
    /// </summary>
    public void Dispose()
    {
        disposed = true;
        writeGate.Dispose();
    }

    /// <summary>
    /// 通过异步释放接口关闭数据库实例
    /// </summary>
    /// <returns>资源释放完成的任务</returns>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
