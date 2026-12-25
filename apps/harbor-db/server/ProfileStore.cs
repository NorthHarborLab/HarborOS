using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Harbor.DataStudio;

/// <summary>
/// 按桌面账号隔离连接档案, 使用版本号保护并发更新
/// </summary>
internal sealed class ProfileStore
{
    /// <summary>
    /// 独立软件包通过提供程序工厂创建无共享状态的 SQLite 连接
    /// </summary>
    /// <param name="options">由应用构造的打开参数</param>
    /// <returns>未打开的连接</returns>
    internal static SqliteConnection CreateConnection(SqliteConnectionStringBuilder options)
    {
        var connection = (SqliteConnection)SqliteFactory.Instance.CreateConnection();
        connection.ConnectionString = options.ConnectionString;
        return connection;
    }

    /// <summary>
    /// 私有数据库连接参数
    /// </summary>
    private readonly SqliteConnectionStringBuilder options;

    /// <summary>
    /// 在私有目录初始化档案库
    /// </summary>
    /// <param name="directory">软件私有数据目录</param>
    internal ProfileStore(string directory)
    {
        Directory.CreateDirectory(directory);
        options = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "db-studio.db"),
            Pooling = false
        };
        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    PRAGMA journal_mode=WAL;
                    CREATE TABLE IF NOT EXISTS profiles(
                        owner INTEGER NOT NULL, id TEXT NOT NULL, version INTEGER NOT NULL,
                        content TEXT NOT NULL, PRIMARY KEY(owner,id)
                    );
                    """;
                cmd.ExecuteNonQuery();
            }
        }
    }

    /// <summary>
    /// 仅查询调用账号名下的档案
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="id">可选档案标识</param>
    /// <returns>按最近修改时间排序的档案</returns>
    internal Profile[] List(long owner, string? id = null)
    {
        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT content FROM profiles WHERE owner=$owner AND ($id IS NULL OR id=$id)";
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
                using (var reader = cmd.ExecuteReader())
                {
                    var items = new List<Profile>();
                    while (reader.Read())
                    {
                        items.Add(JsonSerializer.Deserialize(reader.GetString(0), DbJson.Default.Profile)!);
                    }
                    return items.OrderByDescending(p => p.UpdatedAt).ToArray();
                }
            }
        }
    }

    /// <summary>
    /// 查询单个连接并拒绝跨账号访问
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <returns>目标连接</returns>
    internal Profile Get(long owner, string id) =>
        List(owner, id).SingleOrDefault() ?? throw new DataStudioException(404, "db_missing", "连接不存在");

    /// <summary>
    /// 通过版本条件原子地新增, 替换或删除一份档案
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <param name="version">预期版本, 新增时为零</param>
    /// <param name="profile">剔除明文的档案, 删除时为空</param>
    internal void Change(long owner, string id, int version, Profile? profile)
    {
        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$id", id);
                if (profile != null)
                {
                    cmd.Parameters.AddWithValue("$content", JsonSerializer.Serialize(profile, DbJson.Default.Profile));
                }
                cmd.Parameters.AddWithValue("$version", version);
                cmd.CommandText = profile == null
                    ? "DELETE FROM profiles WHERE owner=$owner AND id=$id AND version=$version"
                    : version == 0
                        ? "INSERT INTO profiles VALUES($owner,$id,1,$content)"
                        : "UPDATE profiles SET content=$content, version=version+1 WHERE owner=$owner AND id=$id AND version=$version";
                if (cmd.ExecuteNonQuery() != 1)
                {
                    throw new DataStudioException(409, "db_conflict", "档案已变更, 请刷新后重试");
                }
            }
        }
    }
}
