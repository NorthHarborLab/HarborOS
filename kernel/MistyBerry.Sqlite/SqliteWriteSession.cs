using System.Globalization;
using Microsoft.Data.Sqlite;

namespace MistyBerry.Sqlite;

/// <summary>
/// 在同一连接上执行事务命令并映射查询结果
/// </summary>
public sealed class SqliteWriteSession
{
    /// <summary>
    /// 保存由数据库管理生命周期的打开连接
    /// </summary>
    private readonly SqliteConnection connection;

    /// <summary>
    /// 关联当前写事务, 内部独立只读查询时为空
    /// </summary>
    private readonly SqliteTransaction? transaction;

    /// <summary>
    /// 关联打开的连接及其当前事务
    /// </summary>
    /// <param name="connection">已配置的数据库连接</param>
    /// <param name="transaction">当前写事务或只读查询时的空值</param>
    internal SqliteWriteSession(SqliteConnection connection, SqliteTransaction? transaction)
    {
        this.connection = connection;
        this.transaction = transaction;
    }

    /// <summary>
    /// 创建绑定至当前事务的命令
    /// </summary>
    /// <param name="sql">命令文本</param>
    /// <returns>由调用方释放的数据库命令</returns>
    private SqliteCommand CreateCommand(string sql)
    {
        return new SqliteCommand(sql, connection, transaction);
    }

    /// <summary>
    /// 执行写入语句
    /// </summary>
    /// <param name="sql">待执行的参数化语句</param>
    /// <param name="bind">命令参数绑定操作</param>
    /// <param name="cancellationToken">操作取消令牌</param>
    /// <returns>受影响的行数</returns>
    public async Task<int> ExecuteAsync(
        string sql,
        Action<SqliteParameterCollection>? bind = null,
        CancellationToken cancellationToken = default)
    {
        await using var command = CreateCommand(sql);
        bind?.Invoke(command.Parameters);
        return await command.ExecuteNonQueryAsync(cancellationToken);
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
        await using var command = CreateCommand(sql);
        bind?.Invoke(command.Parameters);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull
            ? throw new InvalidOperationException("整数查询未返回有效值")
            : Convert.ToInt64(value, CultureInfo.InvariantCulture);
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
        await using var command = CreateCommand(sql);
        bind?.Invoke(command.Parameters);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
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
        await using var command = CreateCommand(sql);
        bind?.Invoke(command.Parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return default;
        }

        var result = map(new SqliteRow(reader));
        if (await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("单行查询返回多条记录");
        }

        return result;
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
        await using var command = CreateCommand(sql);
        bind?.Invoke(command.Parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(map(new SqliteRow(reader)));
        }

        return results;
    }
}
