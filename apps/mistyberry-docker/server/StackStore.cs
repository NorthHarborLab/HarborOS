using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace MistyBerry.Docker.Server;

/// <summary>
/// 串行管理私有编排目录和 SQLite 项目索引
/// </summary>
internal sealed class StackStore
{
    /// <summary>
    /// 跨文件和数据库操作的进程内写门控
    /// </summary>
    private readonly Lock gate = new();

    /// <summary>
    /// 部署期间禁止覆盖正在使用的编排文件
    /// </summary>
    private readonly HashSet<string> running = new(StringComparer.Ordinal);

    /// <summary>
    /// 应用私有编排根目录
    /// </summary>
    private readonly string root;

    /// <summary>
    /// 私有数据库连接参数
    /// </summary>
    private readonly string connectionString;

    /// <summary>
    /// 创建编排根目录并初始化项目索引
    /// </summary>
    /// <param name="dataDir">应用私有数据目录</param>
    internal StackStore(string dataDir)
    {
        root = Path.Combine(dataDir, "stacks");
        Directory.CreateDirectory(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        if (new DirectoryInfo(root).LinkTarget != null)
        {
            throw new IOException("Invalid stack root");
        }
        connectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(dataDir, "docker.db") }.ToString();
        using (var db = Open())
        {
            using (var command = db.CreateCommand())
            {
                command.CommandText = """
                    PRAGMA journal_mode=WAL;
                    CREATE TABLE IF NOT EXISTS stacks (
                      name TEXT PRIMARY KEY, updated TEXT NOT NULL, content TEXT NOT NULL, env TEXT NOT NULL
                    );
                    """;
                command.ExecuteNonQuery();
            }
        }
    }

    /// <summary>
    /// 通过提供程序工厂打开私有数据库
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
    /// 限制名称为不含路径分隔符的项目标识
    /// </summary>
    /// <param name="name">项目名称</param>
    /// <returns>安全项目名</returns>
    internal static string Name(string name)
    {
        if (name.Length is < 1 or > 64 || !char.IsAsciiLetterOrDigit(name[0]) ||
            name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
        {
            throw new ArgumentException(nameof(name));
        }
        return name;
    }

    /// <summary>
    /// 验证编排文本与可选环境文件的大小和字符
    /// </summary>
    /// <param name="content">文件内容</param>
    /// <param name="env">环境变量文件内容</param>
    internal static void Validate(string content, string env)
    {
        if (string.IsNullOrWhiteSpace(content) || content.Length > 524288 || env.Length > 131072 ||
            content.Contains('\0') || env.Contains('\0'))
        {
            throw new ArgumentException(nameof(content));
        }
    }

    /// <summary>
    /// 更新单个项目文件并避免截断现有文件
    /// </summary>
    /// <param name="file">文件路径</param>
    /// <param name="content">文件内容</param>
    private static void Replace(string file, string content)
    {
        var temp = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, content);
            File.Move(temp, file, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// 将数据库中的项目内容写入受管目录
    /// </summary>
    /// <param name="name">项目名称</param>
    /// <param name="content">文件内容</param>
    /// <param name="env">环境变量文件内容</param>
    private void Materialize(string name, string content, string env)
    {
        var dir = Path.Combine(root, name);
        Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        if (new DirectoryInfo(dir).LinkTarget != null)
        {
            throw new IOException("Invalid stack directory");
        }
        Replace(Path.Combine(dir, "compose.yaml"), content);
        Replace(Path.Combine(dir, ".env"), env);
    }

    /// <summary>
    /// 在同一写门控下保存项目和部署文件
    /// </summary>
    /// <param name="name">项目名称</param>
    /// <param name="input">操作参数</param>
    /// <returns>保存后的编排详情</returns>
    internal JsonObject Save(string name, JsonObject input)
    {
        var content = input.Text("content");
        var env = input.Text("envContent");
        Validate(content, env);
        lock (gate)
        {
            if (running.Contains(name))
            {
                throw new MistyBerry.AppSdk.MistyBerrySdkException(409, "job_busy", name);
            }
            using (var db = Open())
            {
                using (var transaction = db.BeginTransaction())
                {
                    using (var command = db.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = """
                            INSERT INTO stacks(name, updated, content, env) VALUES($name, $updated, $content, $env)
                            ON CONFLICT(name) DO UPDATE SET updated=excluded.updated, content=excluded.content, env=excluded.env
                            """;
                        command.Parameters.AddWithValue("$name", name);
                        command.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
                        command.Parameters.AddWithValue("$content", content);
                        command.Parameters.AddWithValue("$env", env);
                        command.ExecuteNonQuery();
                        Materialize(name, content, env);
                        transaction.Commit();
                    }
                }
            }
            return Read(name);
        }
    }

    /// <summary>
    /// 部署前从已提交版本恢复文件并持有项目写锁至命令结束
    /// </summary>
    /// <param name="name">项目名称</param>
    /// <param name="operation">使用该项目的异步操作</param>
    /// <returns>命令退出码</returns>
    internal async Task<int> Run(string name, Func<JsonObject, Task<int>> operation)
    {
        JsonObject stack;
        lock (gate)
        {
            stack = Read(name);
            Materialize(name, stack.Text("content"), stack.Text("envContent"));
            running.Add(name);
        }
        try
        {
            return await operation(stack);
        }
        finally
        {
            lock (gate)
            {
                running.Remove(name);
            }
        }
    }

    /// <summary>
    /// 构建统一的项目路径和版本信息
    /// </summary>
    /// <param name="name">项目名称</param>
    /// <param name="version">版本标识</param>
    /// <returns>基础项目信息</returns>
    private JsonObject Summary(string name, string? version)
    {
        var dir = Path.Combine(root, Name(name));
        return new JsonObject
        {
            ["name"] = name, ["directory"] = dir, ["composeFile"] = Path.Combine(dir, "compose.yaml"),
            ["managed"] = version != null, ["updatedAt"] = version
        };
    }

    /// <summary>
    /// 从私有数据库读取项目详情
    /// </summary>
    /// <param name="name">项目名称</param>
    /// <returns>编排内容和版本</returns>
    internal JsonObject Read(string name)
    {
        lock (gate)
        {
            using (var db = Open())
            {
                using (var command = db.CreateCommand())
                {
                    command.CommandText = "SELECT updated, content, env FROM stacks WHERE name=$name";
                    command.Parameters.AddWithValue("$name", name);
                    using (var reader = command.ExecuteReader())
                    {
                        if (!reader.Read())
                        {
                            throw new KeyNotFoundException();
                        }
                        var item = Summary(name, reader.GetString(0));
                        item["content"] = reader.GetString(1);
                        item["envContent"] = reader.GetString(2);
                        return item;
                    }
                }
            }
        }
    }

    /// <summary>
    /// 合并受管项目与容器标签发现的外部项目
    /// </summary>
    /// <param name="items">容器快照</param>
    /// <returns>不含编排内容的项目清单</returns>
    internal JsonArray List(JsonArray items)
    {
        var projects = items.Items().ToLookup(Engine.Project);
        var versions = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        lock (gate)
        {
            using (var db = Open())
            {
                using (var command = db.CreateCommand())
                {
                    command.CommandText = "SELECT name, updated FROM stacks";
                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            versions[reader.GetString(0)] = reader.GetString(1);
                        }
                    }
                }
            }
        }
        foreach (var group in projects.Where(x => x.Key.Length > 0))
        {
            try
            {
                versions.TryAdd(Name(group.Key), null);
            }
            catch (ArgumentException)
            {
                // 外部容器标签不能作为路径使用
            }
        }
        var result = new JsonArray();
        foreach (var (name, version) in versions)
        {
            var item = Summary(name, version);
            var services = projects[name].GroupBy(x => x["Labels"].Text("com.docker.compose.service") is { Length: > 0 } service
                ? service : x.Text("Id")).ToArray();
            var running = services.Count(g => g.Any(x => x.Text("State") == "running"));
            item["totalServices"] = services.Length;
            item["runningServices"] = running;
            item["status"] = services.Length == 0 ? "defined" : running == 0 ? "stopped" :
                running == services.Length ? "running" : "partial";
            result.Add((JsonNode)item);
        }
        return result;
    }
}
