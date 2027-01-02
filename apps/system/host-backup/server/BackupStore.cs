using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MistyBerry.Backup.Server;

/// <summary>
/// 私有备份目录与方案索引, 每次操作使用独立连接
/// </summary>
internal sealed class BackupStore
{
    /// <summary>
    /// 私有数据库路径
    /// </summary>
    private readonly string database;

    /// <summary>
    /// 初始化备份表与计划表
    /// </summary>
    /// <param name="directory">应用私有路径</param>
    internal BackupStore(string directory)
    {
        database = Path.Combine(directory, "host-backup.db");
        using var db = Open(database);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS backup_records(
                id TEXT PRIMARY KEY, name TEXT NOT NULL, fileName TEXT UNIQUE NOT NULL,
                sizeBytes INTEGER NOT NULL, sha256Hex TEXT NOT NULL, includeDatabases INTEGER NOT NULL,
                includedDatabasesJson TEXT NOT NULL, includedPathsJson TEXT NOT NULL,
                entryCount INTEGER NOT NULL, encryptionMode TEXT NOT NULL, customPassphrase INTEGER NOT NULL,
                destinationKind TEXT NOT NULL, createdBy TEXT NOT NULL, createdAtMs INTEGER NOT NULL,
                verified INTEGER NOT NULL, excludePatternsJson TEXT NOT NULL, planId TEXT, triggerKind TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS backup_plans(
                id TEXT PRIMARY KEY, name TEXT NOT NULL, enabled INTEGER NOT NULL, scheduleKind TEXT NOT NULL,
                intervalSeconds INTEGER NOT NULL, cronExpression TEXT, timeZoneId TEXT NOT NULL,
                includeDatabases INTEGER NOT NULL, extraPathsJson TEXT NOT NULL, excludePatternsJson TEXT NOT NULL,
                encryptionMode TEXT NOT NULL, destinationKind TEXT NOT NULL, retentionCount INTEGER,
                lastRunAtMs INTEGER, lastStatus TEXT NOT NULL, updatedAtMs INTEGER NOT NULL, planJson TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 通过提供程序工厂连接私有索引或只读快照源
    /// </summary>
    /// <param name="path">数据库路径</param>
    /// <param name="readOnly">只读模式</param>
    /// <returns>已打开的独立连接</returns>
    internal static SqliteConnection Open(string path, bool readOnly = false)
    {
        var options = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 5
        };
        var db = (SqliteConnection)SqliteFactory.Instance.CreateConnection();
        db.ConnectionString = options.ConnectionString;
        try
        {
            db.Open();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 保存已通过自检的归档
    /// </summary>
    /// <param name="item">备份记录</param>
    /// <param name="includeDatabases">是否请求数据库快照</param>
    internal void Insert(BackupItem item, bool includeDatabases)
    {
        using var db = Open(database);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO backup_records(
                id,name,fileName,sizeBytes,sha256Hex,includeDatabases,includedDatabasesJson,includedPathsJson,
                entryCount,encryptionMode,customPassphrase,destinationKind,createdBy,createdAtMs,verified,
                excludePatternsJson,planId,triggerKind)
            VALUES($id,$name,$file,$size,$hash,$include,$databases,$paths,$count,$mode,$custom,
                $destination,$user,$time,1,$excludes,$plan,$trigger)
            """;
        cmd.Parameters.AddWithValue("$id", item.Id);
        cmd.Parameters.AddWithValue("$name", item.Name);
        cmd.Parameters.AddWithValue("$file", item.FileName);
        cmd.Parameters.AddWithValue("$size", item.SizeBytes);
        cmd.Parameters.AddWithValue("$hash", item.Sha256);
        cmd.Parameters.AddWithValue("$include", includeDatabases);
        cmd.Parameters.AddWithValue("$databases", JsonSerializer.Serialize(item.IncludedDatabases, BackupJson.Default.StringArray));
        cmd.Parameters.AddWithValue("$paths", JsonSerializer.Serialize(item.IncludedPaths, BackupJson.Default.StringArray));
        cmd.Parameters.AddWithValue("$count", item.EntryCount);
        cmd.Parameters.AddWithValue("$mode", item.EncryptionMode);
        cmd.Parameters.AddWithValue("$custom", item.EncryptionMode == "password");
        cmd.Parameters.AddWithValue("$destination", item.DestinationKind);
        cmd.Parameters.AddWithValue("$user", item.CreatedBy);
        cmd.Parameters.AddWithValue("$time", item.CreatedAt.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$excludes", JsonSerializer.Serialize(item.ExcludePatterns, BackupJson.Default.StringArray));
        cmd.Parameters.AddWithValue("$plan", (object?)item.PlanId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$trigger", item.TriggerKind);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 按创建时间倒序读取备份
    /// </summary>
    /// <param name="id">可选备份标识</param>
    /// <returns>匹配的归档记录</returns>
    internal BackupItem[] Items(string? id = null)
    {
        using var db = Open(database);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT id,name,fileName,sizeBytes,sha256Hex,includedDatabasesJson,includedPathsJson,entryCount,
                verified,createdAtMs,createdBy,encryptionMode,destinationKind,excludePatternsJson,planId,triggerKind
            FROM backup_records WHERE $id IS NULL OR id=$id ORDER BY createdAtMs DESC,rowid DESC
            """;
        cmd.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
        using var reader = cmd.ExecuteReader();
        var items = new List<BackupItem>();
        while (reader.Read())
        {
            items.Add(new BackupItem(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.GetInt64(3), reader.GetString(4),
                JsonSerializer.Deserialize(reader.GetString(5), BackupJson.Default.StringArray)!,
                JsonSerializer.Deserialize(reader.GetString(6), BackupJson.Default.StringArray)!,
                reader.GetInt32(7), reader.GetBoolean(8), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(9)),
                reader.GetString(10), reader.GetString(11), reader.GetString(12),
                JsonSerializer.Deserialize(reader.GetString(13), BackupJson.Default.StringArray)!,
                reader.IsDBNull(14) ? null : reader.GetString(14), reader.GetString(15)));
        }
        return items.ToArray();
    }

    /// <summary>
    /// 查找单个备份
    /// </summary>
    /// <param name="id">备份标识</param>
    /// <returns>已保存的备份</returns>
    internal BackupItem Item(string id) => Items(id).SingleOrDefault() ?? throw new KeyNotFoundException();

    /// <summary>
    /// 更新最近一次完整性检查状态
    /// </summary>
    /// <param name="result">校验结果</param>
    internal void MarkVerified(Verification result)
    {
        using var db = Open(database);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE backup_records SET verified=$valid WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", result.Id);
        cmd.Parameters.AddWithValue("$valid", result.Valid);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 按更新时间倒序读取完整的方案配置
    /// </summary>
    /// <param name="id">可选方案标识</param>
    /// <returns>匹配的方案</returns>
    internal Plan[] Plans(string? id = null)
    {
        using var db = Open(database);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT planJson FROM backup_plans WHERE $id IS NULL OR id=$id ORDER BY updatedAtMs DESC";
        cmd.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
        using var reader = cmd.ExecuteReader();
        var plans = new List<Plan>();
        while (reader.Read())
        {
            plans.Add(JsonSerializer.Deserialize(reader.GetString(0), BackupJson.Default.Plan)!);
        }
        return plans.ToArray();
    }

    /// <summary>
    /// 读取指定方案
    /// </summary>
    /// <param name="id">方案标识</param>
    /// <returns>方案详情</returns>
    internal Plan GetPlan(string id) => Plans(id).SingleOrDefault() ?? throw new KeyNotFoundException();

    /// <summary>
    /// 原子写入方案正文及调度索引
    /// </summary>
    /// <param name="plan">服务端规范化的方案</param>
    internal void Save(Plan plan)
    {
        using var db = Open(database);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO backup_plans(
                id,name,enabled,scheduleKind,intervalSeconds,cronExpression,timeZoneId,includeDatabases,
                extraPathsJson,excludePatternsJson,encryptionMode,destinationKind,retentionCount,
                lastRunAtMs,lastStatus,updatedAtMs,planJson)
            VALUES($id,$name,$enabled,$kind,$seconds,$cron,$zone,$include,
                json_extract($plan,'$.customPaths'),json_extract($plan,'$.excludePatterns'),
                $mode,$destination,$keep,$last,$status,$updated,$plan)
            """;
        cmd.Parameters.AddWithValue("$id", plan.Id);
        cmd.Parameters.AddWithValue("$name", plan.Name);
        cmd.Parameters.AddWithValue("$enabled", plan.Enabled);
        cmd.Parameters.AddWithValue("$kind", plan.ScheduleKind);
        cmd.Parameters.AddWithValue("$seconds", plan.IntervalSeconds ?? plan.IntervalMinutes * 60);
        cmd.Parameters.AddWithValue("$cron", (object?)plan.CronExpression ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$zone", plan.TimeZoneId);
        cmd.Parameters.AddWithValue("$include", plan.IncludeDatabases);
        cmd.Parameters.AddWithValue("$mode", plan.EncryptionMode);
        cmd.Parameters.AddWithValue("$destination", plan.DestinationKind);
        cmd.Parameters.AddWithValue("$keep", (object?)plan.RetentionKeepLatest ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$last", (object?)plan.LastTriggeredAt?.ToUnixTimeMilliseconds() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$status", plan.LastStatus);
        cmd.Parameters.AddWithValue("$updated", plan.UpdatedAt.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$plan", JsonSerializer.Serialize(plan, BackupJson.Default.Plan));
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 删除指定方案或备份索引
    /// </summary>
    /// <param name="id">对象标识</param>
    /// <param name="plan">是否删除方案</param>
    /// <returns>删除结果</returns>
    internal Deletion Delete(string id, bool plan)
    {
        using var db = Open(database);
        using var cmd = db.CreateCommand();
        cmd.CommandText = plan ? "DELETE FROM backup_plans WHERE id=$id" : "DELETE FROM backup_records WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        if (cmd.ExecuteNonQuery() != 1)
        {
            throw new KeyNotFoundException();
        }
        return new Deletion(true, id);
    }
}
