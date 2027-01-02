using MistyBerry.Sqlite;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 隔离会修改进程全局节点编号的数据库测试
/// </summary>
[CollectionDefinition(nameof(SqliteTests), DisableParallelization = true)]
public sealed class SqliteTestCollection
{
}

/// <summary>
/// 验证标识生成, 数据库迁移, 并发访问和类型映射
/// </summary>
[Collection(nameof(SqliteTests))]
public sealed class SqliteTests : IDisposable
{
    /// <summary>
    /// 保存当前测试独占的临时目录
    /// </summary>
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("mistyberry-sqlite-");

    /// <summary>
    /// 创建位于独立子目录中的测试数据库
    /// </summary>
    /// <returns>由测试方法释放的数据库实例</returns>
    private SqliteDatabase CreateDatabase() =>
        new(Path.Combine(directory.FullName, "data", "test.db"), 1234);

    /// <summary>
    /// 清理当前用例的数据库及日志文件
    /// </summary>
    public void Dispose()
    {
        directory.Delete(true);
    }

    /// <summary>
    /// 验证节点位布局, 递增顺序和多线程发号唯一性
    /// </summary>
    [Fact]
    public void SnowflakeIdsRemainUniqueAndIncreasing()
    {
        var original = SnowflakeId.CurrentWorkerId;
        try
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => SnowflakeId.Configure(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => SnowflakeId.Configure(64));
            SnowflakeId.Configure(63);
            Assert.Equal(63, SnowflakeId.CurrentWorkerId);
            var previous = 0L;
            for (var i = 0; i < 10000; i++)
            {
                var id = SnowflakeId.NewId();
                Assert.True(id > previous);
                Assert.Equal(63L, (id >> 12) & 63);
                previous = id;
            }

            SnowflakeId.Configure(0);
            Assert.True(SnowflakeId.NewId() > previous);
            var ids = new long[16384];
            Parallel.For(0, ids.Length, i => ids[i] = SnowflakeId.NewId());
            Assert.Distinct(ids);
        }
        finally
        {
            SnowflakeId.Configure(original);
        }
    }

    /// <summary>
    /// 验证标识解析拒绝符号, 空白, 非半角数字, 零值及溢出
    /// </summary>
    [Fact]
    public void SnowflakeParsingRequiresPositiveAsciiDigits()
    {
        Assert.Equal(long.MaxValue, SnowflakeId.Parse("9223372036854775807"));
        Assert.True(SnowflakeId.TryParse("001", out var parsed));
        Assert.Equal(1L, parsed);
        foreach (var input in new[] { null, "", "0", "+1", "-1", " 1", "1\n", "1\0", "１", "9223372036854775808" })
        {
            Assert.False(SnowflakeId.TryParse(input, out var id));
            Assert.Equal(0L, id);
            Assert.Throws<FormatException>(() => SnowflakeId.Parse(input!));
        }
    }

    /// <summary>
    /// 验证独立连接均启用预写日志, 外键及指定的繁忙等待时间
    /// </summary>
    /// <returns>连接配置验证任务</returns>
    [Fact]
    public async Task ConnectionsUseWalAndConfiguredPragmas()
    {
        await using var db = CreateDatabase();
        Assert.Equal("wal", await db.QueryScalarStringAsync("PRAGMA journal_mode;"));
        Assert.Equal(1L, await db.QueryScalarInt64Async("PRAGMA synchronous;"));
        Assert.Equal(1L, await db.QueryScalarInt64Async("PRAGMA foreign_keys;"));
        Assert.Equal(2L, await db.QueryScalarInt64Async("PRAGMA temp_store;"));
        Assert.Equal(1234L, await db.QueryScalarInt64Async("PRAGMA busy_timeout;"));
        Assert.Equal(1L, await db.QueryScalarInt64Async("PRAGMA query_only;"));
    }

    /// <summary>
    /// 验证按版本迁移, 换行归一化, 重复执行及脚本篡改拦截
    /// </summary>
    /// <returns>迁移历史验证任务</returns>
    [Fact]
    public async Task MigrationsAreOrderedIdempotentAndChecked()
    {
        await using var db = CreateDatabase();
        var first = new SqliteMigration(1, "initial", "CREATE TABLE items(id INTEGER PRIMARY KEY);\r\n");
        var second = new SqliteMigration(2, "seed", "INSERT INTO items VALUES(1);");
        await db.ApplyMigrationsAsync([second, first]);
        await db.ApplyMigrationsAsync([first with { Sql = first.Sql.Replace("\r\n", "\n") }, second]);
        Assert.Equal(2L, await db.QueryScalarInt64Async("SELECT COUNT(*) FROM _schema_migrations;"));
        Assert.Equal(1L, await db.QueryScalarInt64Async("SELECT COUNT(*) FROM items;"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            db.ApplyMigrationsAsync([first, second with { Sql = "INSERT INTO items VALUES(2);" }]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.ApplyMigrationsAsync([first, first]));
        Assert.Equal(1L, await db.QueryScalarInt64Async("SELECT COUNT(*) FROM items;"));
    }

    /// <summary>
    /// 验证脚本中途失败时保留已提交的版本并回滚当前版本的表和记录
    /// </summary>
    /// <returns>迁移失败恢复验证任务</returns>
    [Fact]
    public async Task FailedMigrationCanBeRetriedWithoutPartialChanges()
    {
        await using var db = CreateDatabase();
        var first = new SqliteMigration(1, "initial", "CREATE TABLE items(id INTEGER);");
        var second = new SqliteMigration(2, "extra", "CREATE TABLE extra(id INTEGER);");
        var broken = second with { Sql = second.Sql + " INSERT INTO missing VALUES(1);" };
        await Assert.ThrowsAsync<SqliteException>(() => db.ApplyMigrationsAsync([first, broken]));
        Assert.Equal(1L, await db.QueryScalarInt64Async("SELECT COUNT(*) FROM _schema_migrations;"));
        Assert.Equal(0L, await db.QueryScalarInt64Async("SELECT COUNT(*) FROM sqlite_schema WHERE name = 'extra';"));
        await db.ApplyMigrationsAsync([first, second]);
        Assert.Equal(2L, await db.QueryScalarInt64Async("SELECT COUNT(*) FROM _schema_migrations;"));
    }

    /// <summary>
    /// 验证多个线程的写请求在时限内全部提交且没有丢失更新
    /// </summary>
    /// <returns>并发写入验证任务</returns>
    [Fact]
    public async Task ConcurrentWritesCompleteWithoutLostUpdates()
    {
        await using var db = CreateDatabase();
        await db.ExecuteWriteAsync("CREATE TABLE items(id INTEGER PRIMARY KEY);");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var writes = Enumerable.Range(1, 128).Select(id => Task.Run(() =>
            db.ExecuteWriteAsync("INSERT INTO items VALUES($id);",
                parameters => parameters.AddWithValue("$id", id), timeout.Token), timeout.Token)).ToArray();
        await Task.WhenAll(writes).WaitAsync(timeout.Token);
        var ids = await db.QueryListAsync("SELECT id FROM items ORDER BY id;", row => row.GetInt32(0));
        Assert.Equal(Enumerable.Range(1, 128), ids);
    }

    /// <summary>
    /// 验证事务内可见的多条写入对独立读取不可见且在异常后全部回滚
    /// </summary>
    /// <returns>事务隔离与回滚验证任务</returns>
    [Fact]
    public async Task FailedTransactionRollsBackAllStatements()
    {
        await using var db = CreateDatabase();
        await db.ExecuteWriteAsync("CREATE TABLE items(name TEXT);");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var failure = new InvalidOperationException("主动中止事务");
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            db.ExecuteInWriteTransactionAsync(async (session, token) =>
            {
                await session.ExecuteAsync("INSERT INTO items VALUES('a');", cancellationToken: token);
                await session.ExecuteAsync("INSERT INTO items VALUES('b');", cancellationToken: token);
                Assert.Equal(2L, await session.QueryScalarInt64Async("SELECT COUNT(*) FROM items;"));
                Assert.Equal("a", await session.QueryScalarStringAsync("SELECT MIN(name) FROM items;"));
                Assert.Equal("b", await session.QuerySingleOrDefaultAsync(
                    "SELECT MAX(name) FROM items;", row => row.GetString(0)));
                Assert.Equal(0L, await db.QueryScalarInt64Async(
                    "SELECT COUNT(*) FROM items;", cancellationToken: token));
                throw failure;
            }, timeout.Token));
        Assert.Same(failure, actual);
        Assert.Equal(0L, await db.QueryScalarInt64Async("SELECT COUNT(*) FROM items;"));
        Assert.Equal(1, await db.ExecuteWriteAsync("INSERT INTO items VALUES('c');", cancellationToken: timeout.Token));
    }

    /// <summary>
    /// 验证整数, 布尔值, 文本, 字节数组, 时间及空值的列映射
    /// </summary>
    /// <returns>行读取验证任务</returns>
    [Fact]
    public async Task RowReadsTypedAndNullableColumns()
    {
        await using var db = CreateDatabase();
        var mapped = await db.QuerySingleOrDefaultAsync(
            "SELECT 5000000000, 42, 1, 'mistyberry', X'00FF', 1234, NULL;", row =>
            {
                Assert.Equal(5000000000L, row.GetInt64(0));
                Assert.Equal(row.GetInt64(0), row.GetNullableInt64(0));
                Assert.Equal(42, row.GetInt32(1));
                Assert.Equal(row.GetInt32(1), row.GetNullableInt32(1));
                Assert.True(row.GetBoolean(2));
                Assert.Equal("mistyberry", row.GetString(3));
                Assert.Equal("mistyberry", row.GetNullableString(3));
                Assert.Equal(new byte[] { 0, 255 }, row.GetBytes(4));
                Assert.Equal(row.GetBytes(4), row.GetNullableBytes(4));
                Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1234), row.GetUtcFromUnixMs(5));
                Assert.Equal(row.GetUtcFromUnixMs(5), row.GetNullableUtcFromUnixMs(5));
                Assert.True(row.IsNull(6));
                Assert.Null(row.GetNullableInt64(6));
                Assert.Null(row.GetNullableInt32(6));
                Assert.Null(row.GetNullableString(6));
                Assert.Null(row.GetNullableBytes(6));
                Assert.Null(row.GetNullableUtcFromUnixMs(6));
                return true;
            });
        Assert.True(mapped);
        Assert.Null(await db.QuerySingleOrDefaultAsync("SELECT 1 WHERE 0;", row => row.GetString(0)));
    }
}
