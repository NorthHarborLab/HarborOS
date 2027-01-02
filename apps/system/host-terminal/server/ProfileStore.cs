using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MistyBerry.Terminal.Server;

/// <summary>
/// 按桌面账号隔离主机和信任关系
/// </summary>
internal sealed class ProfileStore
{
    /// <summary>
    /// 私有数据库参数
    /// </summary>
    private readonly SqliteConnectionStringBuilder options;

    /// <summary>
    /// 初始化独立的终端档案库
    /// </summary>
    /// <param name="directory">应用数据目录</param>
    internal ProfileStore(string directory)
    {
        Directory.CreateDirectory(directory);
        options = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "host-terminal.db"),
            Pooling = false
        };
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS ssh_profiles (
              id INTEGER PRIMARY KEY AUTOINCREMENT, owner INTEGER NOT NULL,
              name TEXT NOT NULL, groupName TEXT NOT NULL, host TEXT NOT NULL,
              port INTEGER NOT NULL, username TEXT NOT NULL, authType TEXT NOT NULL,
              secretReference TEXT NOT NULL, passphraseSecretReference TEXT, defaultCwd TEXT,
              defaultShell TEXT, pinnedFingerprint TEXT, description TEXT, tags TEXT NOT NULL,
              createdAtMs INTEGER NOT NULL, updatedAtMs INTEGER NOT NULL,
              lastProbedAt INTEGER, lastProbeStatus TEXT, lastOsSummary TEXT
            );
            CREATE INDEX IF NOT EXISTS by_owner ON ssh_profiles(owner, updatedAtMs);
            """;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 通过提供程序工厂打开连接
    /// </summary>
    /// <returns>已打开的连接</returns>
    private SqliteConnection Open()
    {
        var db = (SqliteConnection)SqliteFactory.Instance.CreateConnection();
        db.ConnectionString = options.ConnectionString;
        db.Open();
        return db;
    }

    /// <summary>
    /// 读取本账号的主机目录
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">可选档案标识</param>
    /// <returns>主机集合</returns>
    internal Profile[] List(long owner, string? id = null)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT id,name,groupName,host,port,username,authType,secretReference,passphraseSecretReference,
                defaultCwd,defaultShell,pinnedFingerprint,description,tags,createdAtMs,updatedAtMs,
                lastProbedAt,lastProbeStatus,lastOsSummary FROM ssh_profiles
            WHERE owner=$owner AND ($id IS NULL OR id=$id) ORDER BY updatedAtMs DESC,id DESC
            """;
        cmd.Parameters.AddWithValue("$owner", owner);
        cmd.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
        using var row = cmd.ExecuteReader();
        var list = new List<Profile>();
        while (row.Read())
        {
            var version = row.GetInt64(15);
            list.Add(new(row.GetInt64(0).ToString(), row.GetString(1), row.GetString(2), row.GetString(3),
                row.GetInt32(4), row.GetString(5), row.GetString(6), row.GetString(7), row[8] as string,
                row[9] as string, row[10] as string, row[11] as string, row[12] as string,
                JsonSerializer.Deserialize(row.GetString(13), TerminalJson.Default.StringArray)!, version, version,
                DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(14)), DateTimeOffset.FromUnixTimeMilliseconds(version),
                row.IsDBNull(16) ? null : DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(16)),
                row[17] as string, row[18] as string));
        }
        return list.ToArray();
    }

    /// <summary>
    /// 加载单个档案
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <returns>主机档案</returns>
    internal Profile Get(long owner, string id) =>
        List(owner, id).SingleOrDefault() ?? throw new Fault(404, "host_not_found");

    /// <summary>
    /// 新建或按版本更新档案, 地址改变时撤销原有信任
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">已有档案标识</param>
    /// <param name="input">表单数据</param>
    /// <returns>保存后的档案</returns>
    internal Profile Save(long owner, string? id, ProfileInput input)
    {
        var old = id == null ? null : Get(owner, id);
        var port = input.Port ?? 22;
        var reference = input.SecretReference ?? old?.SecretReference ?? "";
        var host = input.Host?.Trim();
        var user = input.Username?.Trim();
        var same = old?.Host == host && old?.Port == port;
        var pin = input.PinnedFingerprint ?? (same ? old?.PinnedFingerprint : null);
        var tags = input.Tags ?? (input.GroupName is { Length: > 0 } group ? [group] : []);
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 128 || input.Name.Any(char.IsControl) ||
            string.IsNullOrEmpty(host) || host.Length > 253 || host.StartsWith('-') ||
            host.Any(c => !char.IsAsciiLetterOrDigit(c) && !"._-:".Contains(c)) ||
            string.IsNullOrEmpty(user) || user.StartsWith('-') || user.Length > 128 ||
            user.Any(c => !char.IsAsciiLetterOrDigit(c) && !"_.$-".Contains(c)) ||
            port is < 1 or > 65535 || input.AuthType is not ("private-key" or "password") ||
            tags.Length > 16 || tags.Any(t => string.IsNullOrWhiteSpace(t) || t.Length > 128 || t.Any(char.IsControl)) ||
            input.Description?.Length > 500 || !ValidReference(reference) || !ValidReference(input.PassphraseSecretReference) ||
            pin is { Length: > 0 } && (!pin.StartsWith("SHA256:", StringComparison.Ordinal) || pin.Length > 96))
        {
            throw new ArgumentException();
        }
        Sessions.ValidatePaths(input.DefaultCwd, input.DefaultShell);
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = id == null ? """
            INSERT INTO ssh_profiles(owner,name,groupName,host,port,username,authType,secretReference,
              passphraseSecretReference,defaultCwd,defaultShell,pinnedFingerprint,description,tags,createdAtMs,updatedAtMs)
            VALUES($owner,$name,$group,$host,$port,$user,$auth,$ref,$pass,$cwd,$shell,$pin,$desc,$tags,$now,$now)
            RETURNING id
            """ : """
            UPDATE ssh_profiles SET name=$name,groupName=$group,host=$host,port=$port,username=$user,authType=$auth,
              secretReference=$ref,passphraseSecretReference=$pass,defaultCwd=$cwd,defaultShell=$shell,
              pinnedFingerprint=$pin,description=$desc,tags=$tags,updatedAtMs=max(updatedAtMs+1,$now),
              lastProbedAt=NULL,lastProbeStatus=NULL,lastOsSummary=NULL
            WHERE owner=$owner AND id=$id AND updatedAtMs=$version RETURNING id
            """;
        if (old != null)
        {
            cmd.Parameters.AddWithValue("$id", old.Id);
            cmd.Parameters.AddWithValue("$version", input.Version ?? old.Version);
        }
        cmd.Parameters.AddWithValue("$owner", owner);
        cmd.Parameters.AddWithValue("$name", input.Name.Trim());
        cmd.Parameters.AddWithValue("$group", tags.FirstOrDefault() ?? "");
        cmd.Parameters.AddWithValue("$host", host);
        cmd.Parameters.AddWithValue("$port", port);
        cmd.Parameters.AddWithValue("$user", user);
        cmd.Parameters.AddWithValue("$auth", input.AuthType);
        cmd.Parameters.AddWithValue("$ref", reference);
        cmd.Parameters.AddWithValue("$pass", (object?)input.PassphraseSecretReference ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$cwd", (object?)input.DefaultCwd ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$shell", (object?)input.DefaultShell ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pin", string.IsNullOrEmpty(pin) ? DBNull.Value : pin);
        cmd.Parameters.AddWithValue("$desc", (object?)input.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$tags", JsonSerializer.Serialize(tags, TerminalJson.Default.StringArray));
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var saved = cmd.ExecuteScalar()?.ToString() ?? throw new Fault(409, "remote_host_version_conflict");
        return Get(owner, saved);
    }

    /// <summary>
    /// 排除明文私钥及非法引用
    /// </summary>
    /// <param name="value">引用路径</param>
    /// <returns>引用有效标志</returns>
    private static bool ValidReference(string? value) => string.IsNullOrEmpty(value) ||
        value.Length <= 512 && !value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) &&
        !value.Contains("-----BEGIN") && !value.Split('/').Any(v => v is "." or "..");

    /// <summary>
    /// 保存探测信息, 仅绑定用户确认且复核一致的密钥
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="host">档案快照</param>
    /// <param name="pin">已确认指纹</param>
    /// <param name="status">探测结果</param>
    /// <param name="banner">服务标识</param>
    internal void Observe(long owner, Profile host, string? pin, string status, string? banner)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            UPDATE ssh_profiles SET lastProbedAt=$now,lastProbeStatus=$status,lastOsSummary=coalesce($banner,lastOsSummary),
              pinnedFingerprint=coalesce($pin,pinnedFingerprint),
              updatedAtMs=CASE WHEN $pin IS NULL THEN updatedAtMs ELSE max(updatedAtMs+1,$now) END
            WHERE owner=$owner AND id=$id AND updatedAtMs=$version
            """;
        cmd.Parameters.AddWithValue("$owner", owner);
        cmd.Parameters.AddWithValue("$id", host.Id);
        cmd.Parameters.AddWithValue("$version", host.Version);
        cmd.Parameters.AddWithValue("$pin", (object?)pin ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$status", status);
        cmd.Parameters.AddWithValue("$banner", (object?)banner ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (cmd.ExecuteNonQuery() != 1)
        {
            throw new Fault(409, "remote_host_version_conflict");
        }
    }

    /// <summary>
    /// 删除指定版本的私有档案
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <param name="version">预期版本</param>
    /// <returns>删除结果</returns>
    internal DeleteResult Delete(long owner, string id, long? version)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM ssh_profiles WHERE owner=$owner AND id=$id AND updatedAtMs=$version";
        cmd.Parameters.AddWithValue("$owner", owner);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$version", version ?? Get(owner, id).Version);
        if (cmd.ExecuteNonQuery() != 1)
        {
            throw new Fault(409, "remote_host_version_conflict");
        }
        return new(true);
    }
}
