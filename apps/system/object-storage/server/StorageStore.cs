using System.Text.Json;
using MistyBerry.AppSdk;
using Microsoft.Data.Sqlite;

namespace MistyBerry.Storage.Server;

/// <summary>
/// 按请求打开私有数据库, 在短事务内处理配置和授权
/// </summary>
internal sealed class StorageStore : IDisposable
{
    /// <summary>
    /// 当前数据库连接
    /// </summary>
    private readonly SqliteConnection db;

    /// <summary>
    /// 内核认证的调用者
    /// </summary>
    private readonly MistyBerryCallerIdentity caller;

    /// <summary>
    /// 本地桶根目录
    /// </summary>
    internal string Root { get; }

    /// <summary>
    /// 建立独立连接
    /// </summary>
    /// <param name="directory">应用私有目录</param>
    /// <param name="identity">已认证身份</param>
    internal StorageStore(string directory, MistyBerryCallerIdentity identity)
    {
        Root = Path.Combine(directory, "local-buckets");
        caller = identity;
        db = (SqliteConnection)SqliteFactory.Instance.CreateConnection();
        db.ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "object-storage.db"),
            ForeignKeys = true,
            Pooling = false
        }.ConnectionString;
        db.Open();
    }

    /// <summary>
    /// 关闭请求连接
    /// </summary>
    public void Dispose() => db.Dispose();

    /// <summary>
    /// 创建参数化命令
    /// </summary>
    /// <param name="sql">查询文本</param>
    /// <param name="values">命名参数</param>
    /// <returns>可执行命令</returns>
    private SqliteCommand Command(string sql, params (string Name, object? Value)[] values)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        foreach (var (name, value) in values)
        {
            cmd.Parameters.AddWithValue("$" + name, value ?? DBNull.Value);
        }
        return cmd;
    }

    /// <summary>
    /// 当前配置事务
    /// </summary>
    private SqliteTransaction? transaction;

    /// <summary>
    /// 提交配置变更或回滚全部操作
    /// </summary>
    /// <typeparam name="T">返回类型</typeparam>
    /// <param name="change">变更函数</param>
    /// <returns>提交结果</returns>
    private T Write<T>(Func<T> change)
    {
        using (var tx = db.BeginTransaction())
        {
            transaction = tx;
            try
            {
                var result = change();
                tx.Commit();
                return result;
            }
            finally
            {
                transaction = null;
            }
        }
    }

    /// <summary>
    /// 执行参数化更新
    /// </summary>
    /// <param name="sql">命令文本</param>
    /// <param name="values">参数</param>
    /// <returns>变更行数</returns>
    private int Execute(string sql, params (string Name, object? Value)[] values)
    {
        using (var cmd = Command(sql, values))
        {
            return cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// 读取配置集合
    /// </summary>
    /// <typeparam name="T">记录类型</typeparam>
    /// <param name="sql">查询语句</param>
    /// <param name="map">行映射</param>
    /// <param name="values">参数</param>
    /// <returns>记录集合</returns>
    private T[] Query<T>(string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] values)
    {
        using (var cmd = Command(sql, values))
        {
            using (var reader = cmd.ExecuteReader())
            {
                var rows = new List<T>();
                while (reader.Read())
                {
                    rows.Add(map(reader));
                }
                return rows.ToArray();
            }
        }
    }

    /// <summary>
    /// 初始化私有表和默认挂载
    /// </summary>
    /// <param name="directory">数据目录</param>
    internal static void Initialize(string directory)
    {
        Directory.CreateDirectory(directory);
        using (var store = new StorageStore(directory, new MistyBerryCallerIdentity(0, "", null, false, false, "")))
        {
            Paths.DirectoryRoot(store.Root);
            Paths.DirectoryRoot(Paths.Resolve(store.Root, "local-oss"));
            store.Execute("""
                PRAGMA journal_mode=WAL;
                CREATE TABLE IF NOT EXISTS storage_providers(
                    id TEXT PRIMARY KEY, key TEXT NOT NULL UNIQUE, name TEXT NOT NULL UNIQUE, kind TEXT NOT NULL,
                    endpoint TEXT, region TEXT, bucket TEXT, rootPath TEXT, forcePathStyle INTEGER NOT NULL,
                    accessMode TEXT NOT NULL, secretReference TEXT, enabled INTEGER NOT NULL, version INTEGER NOT NULL,
                    createdAtMs INTEGER NOT NULL, updatedAtMs INTEGER NOT NULL, owner INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS storage_buckets(
                    id TEXT PRIMARY KEY, key TEXT NOT NULL UNIQUE, name TEXT NOT NULL, description TEXT,
                    profileName TEXT NOT NULL, providerId TEXT NOT NULL REFERENCES storage_providers(id),
                    provider TEXT NOT NULL, maxFileBytes INTEGER NOT NULL, defaultGrantSeconds INTEGER NOT NULL,
                    maximumGrantSeconds INTEGER NOT NULL, defaultAccess TEXT NOT NULL, allowBackupTarget INTEGER NOT NULL,
                    enabled INTEGER NOT NULL, version INTEGER NOT NULL, createdAtMs INTEGER NOT NULL,
                    updatedAtMs INTEGER NOT NULL, owner INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS bucket_permissions(
                    bucketId TEXT NOT NULL REFERENCES storage_buckets(id) ON DELETE CASCADE,
                    accountId INTEGER NOT NULL, accessLevel TEXT NOT NULL, allowDelete INTEGER NOT NULL,
                    updatedAtMs INTEGER NOT NULL, PRIMARY KEY(bucketId,accountId));
                CREATE TABLE IF NOT EXISTS storage_accounts(accountId INTEGER PRIMARY KEY, username TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS storage_maintenance_policy(id INTEGER PRIMARY KEY CHECK(id=1), content TEXT NOT NULL);
                """);
            store.Write(() =>
            {
                var now = DateTimeOffset.UtcNow;
                var initial = new Policy(false, "interval", 1800, null, "UTC", "1", now);
                store.Execute("""
                    INSERT OR IGNORE INTO storage_maintenance_policy VALUES(1,$policy);
                    INSERT INTO storage_providers
                    SELECT 'local-oss','local-oss','local-oss','local',NULL,NULL,NULL,$root,1,'private',NULL,1,1,$now,$now,0
                    WHERE NOT EXISTS(SELECT 1 FROM storage_providers);
                    INSERT INTO storage_buckets
                    SELECT 'local-oss','local-oss','local-oss',NULL,name,id,kind,268435456,300,3600,'private',0,1,1,$now,$now,0
                    FROM storage_providers WHERE id='local-oss' AND kind='local'
                    AND NOT EXISTS(SELECT 1 FROM storage_buckets);
                    """, ("policy", JsonSerializer.Serialize(initial, StorageJson.Default.Policy)),
                    ("root", store.Root), ("now", now.ToUnixTimeMilliseconds()));
                return true;
            });
        }
    }

    /// <summary>
    /// 记录由网关认证的账号并首次认领默认桶
    /// </summary>
    internal void Register()
    {
        if (Query("""
            SELECT username FROM storage_accounts WHERE accountId=$id
            AND NOT EXISTS (SELECT 1 FROM storage_buckets WHERE id='local-oss' AND owner=0)
            AND NOT EXISTS (SELECT 1 FROM storage_providers WHERE id='local-oss' AND owner=0)
            """, r => r.GetString(0), ("id", caller.AccountId)).FirstOrDefault() == caller.Username)
        {
            return;
        }
        Write(() =>
        {
            Execute("""
                INSERT INTO storage_accounts VALUES($id,$name) ON CONFLICT(accountId) DO UPDATE SET username=$name;
                UPDATE storage_providers SET owner=$id WHERE owner=0;
                """, ("id", caller.AccountId), ("name", caller.Username));
            if (Execute("UPDATE storage_buckets SET owner=$id WHERE owner=0", ("id", caller.AccountId)) > 0)
            {
                Grant("local-oss", new Rule(caller.AccountId, "read-write", true));
            }
            return true;
        });
    }

    /// <summary>
    /// 获取已知账号及仅存在于规则中的账号
    /// </summary>
    /// <returns>账号选项</returns>
    internal Account[] Accounts() => Query("""
        SELECT accountId,username FROM storage_accounts UNION
        SELECT accountId,CAST(accountId AS TEXT) FROM bucket_permissions
        WHERE accountId NOT IN (SELECT accountId FROM storage_accounts) ORDER BY 2
        """, r => new Account(r.GetInt64(0), r.GetString(1), r.GetString(1)));

    /// <summary>
    /// 校验管理身份和可选并发版本
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="actual">当前版本</param>
    /// <param name="expected">预期版本</param>
    private void Manage(long owner, long actual, long? expected = null)
    {
        if (caller.AccountId != owner && !caller.IsAdmin)
        {
            throw new UnauthorizedAccessException();
        }
        if (expected.HasValue && actual != expected)
        {
            throw new StorageError(409, "version_conflict");
        }
    }

    /// <summary>
    /// 获取供应商配置
    /// </summary>
    /// <param name="id">可选标识</param>
    /// <returns>供应商列表</returns>
    internal Provider[] Providers(string? id = null) => Query("""
        SELECT id,key,name,kind,endpoint,region,bucket,rootPath,forcePathStyle,accessMode,secretReference,
            enabled,version,createdAtMs,updatedAtMs,owner FROM storage_providers
        WHERE $id IS NULL OR id=$id ORDER BY createdAtMs,id
        """, r => new Provider(r.GetString(2), r.GetString(3), r.GetString(1), r[4] as string, r[5] as string,
            r[6] as string, r[7] as string, r.GetBoolean(8), r.GetString(9), r[10] as string, r.GetBoolean(11),
            r.GetInt64(12), r.GetString(0), r.GetInt64(13), r.GetInt64(14), r.GetInt64(15)), ("id", id));

    /// <summary>
    /// 获取指定供应商
    /// </summary>
    /// <param name="id">标识</param>
    /// <returns>供应商配置</returns>
    internal Provider GetProvider(string id) => Providers(id).SingleOrDefault() ?? throw new StorageError(404, "provider_missing");

    /// <summary>
    /// 创建或替换供应商并同步逻辑桶档案
    /// </summary>
    /// <param name="id">编辑标识</param>
    /// <param name="input">表单值</param>
    /// <returns>最新配置</returns>
    internal Provider SaveProvider(string? id, Provider input) => Write(() =>
    {
        var old = id == null ? null : GetProvider(id);
        if (old != null)
        {
            Manage(old.Owner, old.Version, input.Version);
        }
        var key = old?.Key ?? input.Key;
        var local = input.Kind == "local";
        var reference = local ? null : input.SecretReference?.Trim() ?? old?.SecretReference;
        if (string.IsNullOrWhiteSpace(key) || key.Length is < 2 or > 100 ||
            key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) ||
            string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 120 ||
            input.Kind is not ("local" or "s3-compatible" or "cloudflare-r2" or "alibaba-oss") ||
            input.AccessMode is not ("private" or "public-read" or "public-read-write"))
        {
            throw new ArgumentException();
        }
        var root = local ? Root : Paths.Check(input.RootPath?.Trim('/') ?? "", true);
        if (!local)
        {
            S3Client.Endpoint(input);
            ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        }
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        id ??= Guid.NewGuid().ToString("N");
        Execute("""
            INSERT INTO storage_providers VALUES($id,$key,$name,$kind,$endpoint,$region,$bucket,$root,
                $style,$mode,$secret,$enabled,1,$now,$now,$owner)
            ON CONFLICT(id) DO UPDATE SET name=$name,kind=$kind,endpoint=$endpoint,region=$region,bucket=$bucket,
                rootPath=$root,forcePathStyle=$style,accessMode=$mode,secretReference=$secret,enabled=$enabled,
                version=version+1,updatedAtMs=$now;
            UPDATE storage_buckets SET profileName=$name,provider=$kind,version=version+1,updatedAtMs=$now
                WHERE providerId=$id AND (profileName<>$name OR provider<>$kind);
            """, ("id", id), ("key", key), ("name", input.Name.Trim()), ("kind", input.Kind),
            ("endpoint", local ? null : input.Endpoint?.Trim()), ("region", local ? null : input.Region),
            ("bucket", local ? null : input.Bucket), ("root", root), ("style", local || input.ForcePathStyle),
            ("mode", local ? "private" : input.AccessMode), ("secret", reference), ("enabled", input.Enabled),
            ("now", now), ("owner", caller.AccountId));
        return GetProvider(id);
    });

    /// <summary>
    /// 删除未绑定的供应商
    /// </summary>
    /// <param name="id">标识</param>
    /// <param name="version">预期版本</param>
    /// <returns>删除结果</returns>
    internal Deleted DeleteProvider(string id, long? version) => Write(() =>
    {
        var item = GetProvider(id);
        Manage(item.Owner, item.Version, version);
        return new Deleted(Execute("DELETE FROM storage_providers WHERE id=$id", ("id", id)));
    });

    /// <summary>
    /// 结合显式权限与默认策略读取桶
    /// </summary>
    /// <param name="id">桶标识</param>
    /// <param name="key">桶代码</param>
    /// <returns>桶配置与有效授权</returns>
    internal Bucket[] Buckets(string? id = null, string? key = null) => Query("""
        SELECT b.id,b.key,b.name,b.description,b.profileName,b.providerId,b.provider,b.maxFileBytes,
            b.defaultGrantSeconds,b.maximumGrantSeconds,b.defaultAccess,b.allowBackupTarget,b.enabled,
            b.version,b.createdAtMs,b.updatedAtMs,b.owner,
            (SELECT count(*) FROM bucket_permissions WHERE bucketId=b.id),
            coalesce(a.accessLevel,CASE WHEN b.defaultAccess='all-users-read' THEN 'read' ELSE 'none' END),
            coalesce(a.allowDelete,0),p.enabled
        FROM storage_buckets b JOIN storage_providers p ON p.id=b.providerId
        LEFT JOIN bucket_permissions a ON a.bucketId=b.id AND a.accountId=$account
        WHERE ($id IS NULL OR b.id=$id) AND ($key IS NULL OR b.key=$key) ORDER BY b.createdAtMs,b.id
        """, r =>
        {
            var access = caller.IsAdmin ? new Access("read-write", true) : new Access(r.GetString(18), r.GetBoolean(19));
            if (!r.GetBoolean(12) || !r.GetBoolean(20))
            {
                access = new Access("none", false);
            }
            return new Bucket(r.GetString(2), r.GetString(1), r[3] as string, r.GetString(4), r.GetString(5),
                r.GetString(6), r.GetInt64(7), r.GetInt32(8), r.GetInt32(9), r.GetString(10), r.GetBoolean(11),
                r.GetBoolean(12), r.GetInt64(13), r.GetString(0), r.GetInt64(14), r.GetInt64(15), r.GetInt32(17),
                r.GetInt64(16), access);
        }, ("account", caller.AccountId), ("id", id), ("key", key));

    /// <summary>
    /// 筛选管理或服务发现可见的桶
    /// </summary>
    /// <param name="admin">是否包含本人管理的已停用桶</param>
    /// <returns>可见配置</returns>
    internal IEnumerable<Bucket> Visible(bool admin) => Buckets().Where(b =>
        b.AccessLevel != "none" || (admin && (caller.IsAdmin || b.Owner == caller.AccountId)));

    /// <summary>
    /// 校验桶管理权
    /// </summary>
    /// <param name="id">桶标识</param>
    /// <param name="version">预期版本</param>
    /// <returns>桶配置</returns>
    private Bucket ManagedBucket(string id, long? version = null)
    {
        var bucket = Buckets(id).SingleOrDefault() ?? throw new StorageError(404, "bucket_missing");
        Manage(bucket.Owner, bucket.Version, version);
        return bucket;
    }

    /// <summary>
    /// 创建或更新逻辑桶
    /// </summary>
    /// <param name="id">编辑标识</param>
    /// <param name="input">表单值</param>
    /// <returns>最新配置</returns>
    internal Bucket SaveBucket(string? id, Bucket input) => Write(() =>
    {
        var old = id == null ? null : ManagedBucket(id, input.Version);
        var key = old?.Key ?? input.Key;
        if (string.IsNullOrWhiteSpace(key) || key.Length is < 2 or > 80 || key[0] == '-' ||
            key.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-') ||
            string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 120 || input.Description?.Length > 300 ||
            input.MaxFileBytes is < 1 or > 5368709120L || input.DefaultGrantSeconds < 1 ||
            input.DefaultGrantSeconds > input.MaximumGrantSeconds || input.MaximumGrantSeconds > 86400 ||
            input.DefaultAccess is not ("private" or "all-users-read"))
        {
            throw new ArgumentException();
        }
        var providers = Providers();
        var provider = !string.IsNullOrEmpty(input.ProviderId) ? GetProvider(input.ProviderId) :
            providers.FirstOrDefault(p => p.Name == input.ProfileName) ??
            providers.FirstOrDefault(p => p.Key == input.ProfileName || p.Id == input.ProfileName) ??
            throw new StorageError(404, "provider_missing");
        if (!provider.Enabled && old?.ProviderId != provider.Id)
        {
            throw new StorageError(409, "provider_disabled");
        }
        id ??= Guid.NewGuid().ToString("N");
        Execute("""
            INSERT INTO storage_buckets VALUES($id,$key,$name,$description,$profile,$providerId,$provider,$limit,
                $grant,$maximum,$access,$backup,$enabled,1,$now,$now,$owner)
            ON CONFLICT(id) DO UPDATE SET name=$name,description=$description,profileName=$profile,providerId=$providerId,
                provider=$provider,maxFileBytes=$limit,defaultGrantSeconds=$grant,maximumGrantSeconds=$maximum,
                defaultAccess=$access,allowBackupTarget=$backup,enabled=$enabled,version=version+1,updatedAtMs=$now
            """, ("id", id), ("key", key), ("name", input.Name.Trim()), ("description", input.Description),
            ("profile", provider.Name), ("providerId", provider.Id), ("provider", provider.Kind),
            ("limit", input.MaxFileBytes), ("grant", input.DefaultGrantSeconds), ("maximum", input.MaximumGrantSeconds),
            ("access", input.DefaultAccess), ("backup", input.AllowBackupTarget), ("enabled", input.Enabled),
            ("now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ("owner", caller.AccountId));
        if (old == null)
        {
            Grant(id, new Rule(caller.AccountId, "read-write", true));
        }
        return ManagedBucket(id);
    });

    /// <summary>
    /// 移除挂载配置及其授权
    /// </summary>
    /// <param name="id">标识</param>
    /// <param name="version">预期版本</param>
    /// <returns>删除结果</returns>
    internal Deleted DeleteBucket(string id, long? version) => Write(() =>
    {
        var bucket = ManagedBucket(id, version);
        var path = Paths.Resolve(Root, bucket.Key);
        if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
        {
            throw new StorageError(409, "not_empty");
        }
        return new Deleted(Execute("DELETE FROM storage_buckets WHERE id=$id", ("id", id)));
    });

    /// <summary>
    /// 持久化单条授权
    /// </summary>
    /// <param name="id">桶标识</param>
    /// <param name="rule">账号授权</param>
    private void Grant(string id, Rule rule)
    {
        if (rule is null || rule.AccountId <= 0 || rule.AccessLevel is not ("none" or "read" or "write" or "read-write"))
        {
            throw new ArgumentException();
        }
        Execute("INSERT INTO bucket_permissions VALUES($id,$account,$level,$delete,$now)",
            ("id", id), ("account", rule.AccountId), ("level", rule.AccessLevel),
            ("delete", rule.AccessLevel == "read-write" && rule.AllowDelete), ("now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    /// <summary>
    /// 读取授权明细
    /// </summary>
    /// <param name="id">桶标识</param>
    /// <returns>权限清单</returns>
    internal Permissions GetPermissions(string id)
    {
        var bucket = ManagedBucket(id);
        var rules = Query("""
            SELECT p.accountId,p.accessLevel,p.allowDelete,coalesce(a.username,CAST(p.accountId AS TEXT)),p.updatedAtMs
            FROM bucket_permissions p LEFT JOIN storage_accounts a ON a.accountId=p.accountId
            WHERE p.bucketId=$id ORDER BY p.accountId
            """, r => new Rule(r.GetInt64(0), r.GetString(1), r.GetBoolean(2), r.GetString(3),
                r.GetString(3), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(4))), ("id", id));
        return new Permissions(bucket.DefaultAccess, rules, bucket.Version, id, bucket.Key, bucket.Name);
    }

    /// <summary>
    /// 原子替换默认策略与授权清单
    /// </summary>
    /// <param name="id">桶标识</param>
    /// <param name="input">权限表单</param>
    /// <returns>最新权限</returns>
    internal Permissions SavePermissions(string id, Permissions input) => Write(() =>
    {
        ManagedBucket(id, input.Version);
        if (input.DefaultAccess is not ("private" or "all-users-read") || input.Rules == null)
        {
            throw new ArgumentException();
        }
        Execute("""
            UPDATE storage_buckets SET defaultAccess=$access,version=version+1,updatedAtMs=$now WHERE id=$id;
            DELETE FROM bucket_permissions WHERE bucketId=$id;
            """, ("id", id), ("access", input.DefaultAccess), ("now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        foreach (var rule in input.Rules)
        {
            Grant(id, rule);
        }
        return GetPermissions(id);
    });

    /// <summary>
    /// 读取单例清理策略
    /// </summary>
    /// <returns>当前策略</returns>
    internal Policy GetPolicy() => Query("SELECT content FROM storage_maintenance_policy",
        r => JsonSerializer.Deserialize(r.GetString(0), StorageJson.Default.Policy)!).Single();

    /// <summary>
    /// 按修订号更新清理策略
    /// </summary>
    /// <param name="input">清理参数</param>
    /// <returns>已提交的策略</returns>
    internal Policy SavePolicy(Policy input) => Write(() =>
    {
        var current = GetPolicy();
        if (input.Revision != null && input.Revision != current.Revision)
        {
            throw new StorageError(409, "version_conflict");
        }
        if (input.ScheduleKind is not ("interval" or "cron") ||
            (input.ScheduleKind == "interval" && input.IntervalSeconds is < 60 or > 31536000) ||
            (input.ScheduleKind == "cron" && input.CronExpression?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length is not (6 or 7)) ||
            !TimeZoneInfo.TryFindSystemTimeZoneById(input.TimeZoneId, out _))
        {
            throw new ArgumentException();
        }
        var policy = input with { Revision = Guid.NewGuid().ToString("N"), UpdatedAtUtc = DateTimeOffset.UtcNow };
        Execute("UPDATE storage_maintenance_policy SET content=$json",
            ("json", JsonSerializer.Serialize(policy, StorageJson.Default.Policy)));
        return policy;
    });
}
