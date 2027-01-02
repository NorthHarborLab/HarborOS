using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Data.Sqlite;

namespace MistyBerry.ApiMan.Server;

/// <summary>
/// 管理私有数据库和串行写入事务
/// </summary>
internal sealed class Database
{
    /// <summary>
    /// 私有连接配置
    /// </summary>
    private readonly string connectionString;

    /// <summary>
    /// 防止同一进程并发争抢写锁
    /// </summary>
    private readonly Lock gate = new();

    /// <summary>
    /// 建立独立表和账户范围内的级联关系
    /// </summary>
    /// <param name="directory">应用数据目录</param>
    public Database(string directory)
    {
        Directory.CreateDirectory(directory);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "apiman.db"),
            ForeignKeys = true
        }.ToString();
        using (var db = Open())
        {
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    PRAGMA journal_mode=WAL;
                    CREATE TABLE IF NOT EXISTS collections(
                        owner INTEGER, id TEXT, data TEXT NOT NULL, PRIMARY KEY(owner,id));
                    CREATE TABLE IF NOT EXISTS requests(
                        owner INTEGER, id TEXT, data TEXT NOT NULL,
                        parent TEXT AS (json_extract(data,'$.collectionId')) STORED NOT NULL,
                        PRIMARY KEY(owner,id),
                        FOREIGN KEY(owner,parent) REFERENCES collections(owner,id) ON DELETE CASCADE);
                    CREATE INDEX IF NOT EXISTS by_collection ON requests(owner,parent);
                    CREATE TABLE IF NOT EXISTS environments(
                        owner INTEGER, id TEXT, data TEXT NOT NULL, PRIMARY KEY(owner,id));
                    CREATE TABLE IF NOT EXISTS history(
                        owner INTEGER, id TEXT, data TEXT NOT NULL, summary TEXT NOT NULL, PRIMARY KEY(owner,id));
                    CREATE INDEX IF NOT EXISTS by_owner ON history(owner);
                    """;
                cmd.ExecuteNonQuery();
            }
        }
    }

    /// <summary>
    /// 通过提供程序工厂打开私有连接
    /// </summary>
    /// <returns>已打开的数据库连接</returns>
    private SqliteConnection Open()
    {
        var db = (SqliteConnection)SqliteFactory.Instance.CreateConnection();
        db.ConnectionString = connectionString;
        db.Open();
        return db;
    }

    /// <summary>
    /// 在单个事务内执行同步读写, 网络操作均在事务外完成
    /// </summary>
    /// <typeparam name="T">返回值类型</typeparam>
    /// <param name="owner">账号标识</param>
    /// <param name="action">数据库操作</param>
    /// <returns>操作结果</returns>
    public T Access<T>(long owner, Func<Store, T> action)
    {
        lock (gate)
        {
            using (var db = Open())
            {
                using (var transaction = db.BeginTransaction())
                {
                    var result = action(new Store(owner, transaction));
                    transaction.Commit();
                    return result;
                }
            }
        }
    }
}

/// <summary>
/// 在当前账户的事务中读写源生成的 JSON 文档
/// </summary>
/// <param name="owner">账户标识</param>
/// <param name="transaction">当前事务</param>
internal sealed class Store(long owner, SqliteTransaction transaction)
{
    /// <summary>
    /// 共享的序列化元数据
    /// </summary>
    private static readonly ApiJson Json = ApiJson.Default;

    /// <summary>
    /// 绑定受信任的表名之外的所有用户输入
    /// </summary>
    /// <param name="sql">数据库语句</param>
    /// <param name="id">可选记录标识</param>
    /// <returns>事务内的命令</returns>
    private SqliteCommand Command(string sql, string? id = null)
    {
        var cmd = transaction.Connection!.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$owner", owner);
        cmd.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
        return cmd;
    }

    /// <summary>
    /// 读取当前账户下的有序记录
    /// </summary>
    /// <typeparam name="T">文档类型</typeparam>
    /// <param name="table">内部表名</param>
    /// <param name="type">序列化契约</param>
    /// <param name="id">可选记录标识</param>
    /// <param name="column">内部列名</param>
    /// <returns>匹配的记录</returns>
    public T[] Read<T>(string table, JsonTypeInfo<T> type, string? id = null, string column = "data")
    {
        using (var cmd = Command($"SELECT {column} FROM {table} WHERE owner=$owner AND ($id IS NULL OR id=$id) ORDER BY rowid DESC", id))
        {
            using (var reader = cmd.ExecuteReader())
            {
                var rows = new List<T>();
                while (reader.Read())
                {
                    rows.Add(JsonSerializer.Deserialize(reader.GetString(0), type)!);
                }
                if (id != null && rows.Count == 0)
                {
                    throw ApiError.Missing();
                }
                return rows.ToArray();
            }
        }
    }

    /// <summary>
    /// 按集合和请求的排序值构造工作区
    /// </summary>
    /// <returns>不包含历史正文的工作区</returns>
    public Workspace Workspace()
    {
        var requests = Read("requests", Json.RequestSpec).OrderBy(r => r.SortOrder).ToLookup(r => r.CollectionId);
        var collections = Read("collections", Json.Collection).OrderBy(c => c.SortOrder)
            .Select(c => c with { Requests = requests[c.Id].ToArray() }).ToArray();
        var environments = Read("environments", Json.ApiEnvironment);
        var keys = environments.SelectMany(e => e.Variables).Select(v => v.SecretReference)
            .OfType<string>().Distinct().ToArray();
        return new(collections, environments, Read("history", Json.Summary, column: "summary"), keys);
    }

    /// <summary>
    /// 写入集合元数据并返回所属请求
    /// </summary>
    /// <param name="item">集合草稿</param>
    /// <param name="id">更新目标</param>
    /// <returns>保存的集合</returns>
    public Collection Save(Collection item, string? id = null)
    {
        var saved = item with { Id = id ?? Guid.NewGuid().ToString("N"), Requests = [], Version = Next(id, item.Version) };
        Put("collections", saved.Id, saved.Name, saved.Version, JsonSerializer.Serialize(saved, Json.Collection));
        return id == null ? saved : GetCollection(id);
    }

    /// <summary>
    /// 查询集合及其请求
    /// </summary>
    /// <param name="id">集合标识</param>
    /// <returns>完整集合</returns>
    public Collection GetCollection(string id)
    {
        var item = Read("collections", Json.Collection, id)[0];
        return item with { Requests = Read("requests", Json.RequestSpec).Where(r => r.CollectionId == id).OrderBy(r => r.SortOrder).ToArray() };
    }

    /// <summary>
    /// 保存请求并确认集合归属
    /// </summary>
    /// <param name="item">请求配置</param>
    /// <param name="id">更新目标</param>
    /// <returns>保存的请求</returns>
    public RequestSpec Save(RequestSpec item, string? id = null)
    {
        if (string.IsNullOrWhiteSpace(item.CollectionId))
        {
            throw ApiError.Invalid();
        }
        Read("collections", Json.Collection, item.CollectionId);
        var saved = item with { Id = id ?? Guid.NewGuid().ToString("N"), Version = Next(id, item.Version) };
        Put("requests", saved.Id, saved.Name, saved.Version, JsonSerializer.Serialize(saved, Json.RequestSpec));
        return saved;
    }

    /// <summary>
    /// 保存环境并清除密钥引用旁的冗余明文
    /// </summary>
    /// <param name="item">环境配置</param>
    /// <param name="id">更新目标</param>
    /// <returns>已保存的环境</returns>
    public ApiEnvironment Save(ApiEnvironment item, string? id = null)
    {
        if (item.Variables == null || item.Variables.Any(v => v == null || string.IsNullOrWhiteSpace(v.Key)) ||
            item.Variables.DistinctBy(v => v.Key).Count() != item.Variables.Length)
        {
            throw ApiError.Invalid();
        }
        var saved = item with
        {
            Id = id ?? Guid.NewGuid().ToString("N"), Version = Next(id, item.Version),
            Variables = item.Variables.Select(v => string.IsNullOrWhiteSpace(v.SecretReference)
                ? v with { SecretReference = null } : v with { Value = "" }).ToArray()
        };
        Put("environments", saved.Id, saved.Name, saved.Version, JsonSerializer.Serialize(saved, Json.ApiEnvironment));
        return saved;
    }

    /// <summary>
    /// 为新记录或更新记录计算版本
    /// </summary>
    /// <param name="id">更新目标</param>
    /// <param name="version">原始版本</param>
    /// <returns>新版本</returns>
    private static int Next(string? id, int version) =>
        id == null ? 1 : version is > 0 and < int.MaxValue ? version + 1 : throw ApiError.Conflict();

    /// <summary>
    /// 按版本原子更新或插入新记录
    /// </summary>
    /// <param name="table">内部表名</param>
    /// <param name="id">记录标识</param>
    /// <param name="name">显示名称</param>
    /// <param name="version">新版本</param>
    /// <param name="data">文档内容</param>
    private void Put(string table, string id, string name, int version, string data)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Contains('\n') || name.Contains('\r'))
        {
            throw ApiError.Invalid();
        }
        using (var cmd = Command(version == 1
            ? $"INSERT INTO {table}(owner,id,data) VALUES($owner,$id,$data)"
            : $"UPDATE {table} SET data=$data WHERE owner=$owner AND id=$id AND json_extract(data,'$.version')=$version", id))
        {
            cmd.Parameters.AddWithValue("$data", data);
            cmd.Parameters.AddWithValue("$version", version - 1);
            if (cmd.ExecuteNonQuery() != 1)
            {
                throw ApiError.Conflict();
            }
        }
    }

    /// <summary>
    /// 按可选版本删除单项或清空当前账户历史
    /// </summary>
    /// <param name="table">内部表名</param>
    /// <param name="id">记录标识</param>
    /// <param name="version">期望版本</param>
    /// <returns>删除状态</returns>
    public Change Delete(string table, string? id = null, int? version = null)
    {
        using (var cmd = Command($"DELETE FROM {table} WHERE owner=$owner AND ($id IS NULL OR id=$id) AND ($v IS NULL OR json_extract(data,'$.version')=$v)", id))
        {
            cmd.Parameters.AddWithValue("$v", (object?)version ?? DBNull.Value);
            if (cmd.ExecuteNonQuery() == 0 && id != null)
            {
                throw version == null ? ApiError.Missing() : ApiError.Conflict();
            }
            return new(true, id == null);
        }
    }

    /// <summary>
    /// 写入脱敏快照并保留最近两百条记录
    /// </summary>
    /// <param name="history">脱敏快照</param>
    /// <returns>响应详情</returns>
    public Reply Record(History history)
    {
        var r = history.Response;
        var summary = new Summary(history.Id, history.Request.Method, r.ResolvedUrl, r.StatusCode, r.Timings.TotalMs, r.SizeBytes, history.OccurredAt);
        using (var cmd = Command("""
            INSERT INTO history(owner,id,data,summary) VALUES($owner,$id,$data,$summary);
            DELETE FROM history WHERE rowid IN
                (SELECT rowid FROM history WHERE owner=$owner ORDER BY rowid DESC LIMIT -1 OFFSET 200);
            """, history.Id))
        {
            cmd.Parameters.AddWithValue("$data", JsonSerializer.Serialize(history, Json.History));
            cmd.Parameters.AddWithValue("$summary", JsonSerializer.Serialize(summary, Json.Summary));
            cmd.ExecuteNonQuery();
        }
        return r;
    }
}
