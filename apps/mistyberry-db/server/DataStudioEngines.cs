namespace MistyBerry.DataStudio;

/// <summary>
/// 定义数据工作台支持的四种目标数据库引擎稳定标识
/// </summary>
public static class DataStudioEngines
{
    /// <summary>
    /// SQLite 本机文件数据库引擎标识
    /// </summary>
    public const string Sqlite = "sqlite";

    /// <summary>
    /// PostgreSQL 网络数据库引擎标识
    /// </summary>
    public const string Postgres = "postgres";

    /// <summary>
    /// MySQL 与 MariaDB 网络数据库引擎标识
    /// </summary>
    public const string MySql = "mysql";

    /// <summary>
    /// Redis 键值数据库引擎标识
    /// </summary>
    public const string Redis = "redis";

    /// <summary>
    /// 全部受支持引擎标识的有序只读集合
    /// </summary>
    public static IReadOnlyList<string> All { get; } = [Sqlite, Postgres, MySql, Redis];

    /// <summary>
    /// 将用户提交的引擎名称规范化为稳定小写标识
    /// </summary>
    /// <param name="engine">请求提交的引擎名称</param>
    /// <returns>受支持的小写引擎标识</returns>
    public static string Normalize(string? engine)
    {
        var normalized = engine?.Trim().ToLowerInvariant() switch
        {
            "postgresql" or "pg" => Postgres,
            "mariadb" => MySql,
            var value => value,
        };
        if (normalized is null || !All.Contains(normalized, StringComparer.Ordinal))
        {
            throw new DataStudioException(400, "db_engine_unsupported", "数据库引擎仅支持 sqlite, postgres, mysql 或 redis");
        }

        return normalized;
    }
}
