using System.Diagnostics;
using MistyBerry.AppSdk;
using MistyBerry.DataStudio.Drivers;

namespace MistyBerry.DataStudio;

/// <summary>
/// 协调连接档案, 授权凭据和写操作审计
/// </summary>
/// <param name="store">私有连接库</param>
/// <param name="sdk">系统能力客户端接口</param>
internal sealed class Studio(ProfileStore store, IMistyBerryKernelSdkClient sdk)
{
    /// <summary>
    /// 选择关系型驱动
    /// </summary>
    /// <param name="settings">连接参数</param>
    /// <returns>对应驱动</returns>
    internal static IDataStudioDriver Driver(DataStudioConnectionSettings settings) => settings.Engine switch
    {
        "sqlite" => new SqliteDataStudioDriver(),
        "mysql" => new MySqlDataStudioDriver(),
        "postgres" => new PostgresDataStudioDriver(),
        _ => throw new DataStudioException(400, "db_not_relational", "请选择关系型数据库")
    };

    /// <summary>
    /// 校验系统令牌并解析当前有效的单文件授权
    /// </summary>
    /// <param name="token">文件授权令牌</param>
    /// <param name="ct">取消信号</param>
    /// <returns>系统校验过的文件路径与权限</returns>
    private async Task<MistyBerrySdkFileGrantResolvedPath> GrantAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096 || token.IndexOfAny(['/', '\\', '\0', '\r', '\n']) >= 0 ||
            token is "." or "..")
        {
            throw new DataStudioException(400, "grant_required", "请通过系统文件选择器授权文件");
        }
        var grant = await sdk.ResolveFileGrantPathAsync(token, ct);
        if (grant.IsDirectory || !Path.IsPathFullyQualified(grant.Path))
        {
            throw new DataStudioException(403, "grant_invalid", "请选择单个文件");
        }
        return grant;
    }

    /// <summary>
    /// 只读取已授权的 SQL 脚本, 不自动执行
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="ct">取消信号</param>
    /// <returns>编辑器初始内容</returns>
    internal async Task<ScriptContent> ScriptAsync(string token, CancellationToken ct)
    {
        var grant = await GrantAsync(token, ct);
        var file = new FileInfo(grant.Path);
        if (!file.Extension.Equals(".sql", StringComparison.OrdinalIgnoreCase) || file.LinkTarget != null || file.Length > 1048576)
        {
            throw new DataStudioException(400, "script_invalid", "请选择 1 MiB 以内的 SQL 文件");
        }
        return new(await File.ReadAllTextAsync(file.FullName, ct));
    }

    /// <summary>
    /// 检查授权数据库并将系统写权限合并到文件元数据中
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="ct">取消信号</param>
    /// <returns>文件元数据</returns>
    private async Task<DataStudioSqliteFileInfo> FileAsync(string? token, CancellationToken ct)
    {
        var grant = await GrantAsync(token, ct);
        var file = SqliteFileProbe.Inspect(grant.Path);
        return file with { WritableByProcess = grant.CanWrite && file.WritableByProcess };
    }

    /// <summary>
    /// 预览授权文件, 仅将令牌与显示名称发回前端
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="token">授权令牌</param>
    /// <param name="ct">取消信号</param>
    /// <returns>文件及对象信息</returns>
    internal async Task<Inspection> InspectAsync(long owner, string token, CancellationToken ct)
    {
        var file = await FileAsync(token, ct);
        var existing = store.List(owner).FirstOrDefault(p => p.SqliteFilePath == token);
        var objects = await new SqliteDataStudioDriver().ListObjectsAsync(
            new("sqlite", null, null, null, null, null, file.FilePath, null, null, true), null, ct);
        return new(token, file.FileName, file.SizeBytes, file.WritableByProcess, existing?.Id, objects.Items);
    }

    /// <summary>
    /// 验证档案并将新密码转交系统密钥库, 本地只保存引用
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">已有档案标识</param>
    /// <param name="input">更新内容</param>
    /// <param name="ct">取消信号</param>
    /// <returns>保存后的档案</returns>
    internal async Task<Profile> SaveAsync(long owner, string? id, ProfileInput input, CancellationToken ct)
    {
        var old = id == null ? null : store.Get(owner, id);
        if (old != null && old.Version != input.Version)
        {
            throw new DataStudioException(409, "db_conflict", "档案已变更, 请刷新后重试");
        }
        var engine = DataStudioEngines.Normalize(input.Engine);
        var local = engine == "sqlite";
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 100 || input.Name.Any(char.IsControl) ||
            (!local && (Uri.CheckHostName(input.Host) == UriHostNameType.Unknown || input.Port is < 1 or > 65535 ||
                input.RedisDatabase is < 0 or > 63 || input.SslMode is not (null or "disable" or "prefer" or "require" or "verify-ca" or "verify-full"))))
        {
            throw new DataStudioException(400, "db_invalid", "请检查名称, 主机地址, 端口和连接参数");
        }
        var secretKey = local || string.IsNullOrWhiteSpace(input.PasswordSecretReference)
            ? null
            : input.PasswordSecretReference.Trim();
        if (local)
        {
            var file = await FileAsync(input.SqliteFilePath, ct);
            if (!input.ReadOnly && !file.WritableByProcess)
            {
                throw new DataStudioException(403, "sqlite_file_readonly", "系统未授权写入该文件");
            }
        }
        else if (!string.IsNullOrEmpty(input.Password))
        {
            var secretPayload = new MistyBerrySdkSecretPutRequest(input.Name.Trim(), input.Password, "database");
            if (!string.IsNullOrWhiteSpace(old?.PasswordSecretReference) &&
                old.PasswordSecretReference.StartsWith("mistyberry-db-", StringComparison.Ordinal))
            {
                try
                {
                    secretKey = old.PasswordSecretReference;
                    await sdk.PutSecretAsync(secretKey, secretPayload, ct);
                }
                catch (MistyBerrySdkException ex) when (ex.StatusCode == 403)
                {
                    secretKey = $"mistyberry-db-{Guid.NewGuid():N}";
                    await sdk.PutSecretAsync(secretKey, secretPayload, ct);
                }
            }
            else
            {
                secretKey = $"mistyberry-db-{Guid.NewGuid():N}";
                await sdk.PutSecretAsync(secretKey, secretPayload, ct);
            }
        }

        ValidateSecretReference(secretKey);
        var groupName = string.IsNullOrWhiteSpace(input.GroupName) ? null : input.GroupName.Trim();
        if (groupName != null && (groupName.Length > 64 || groupName.Any(char.IsControl)))
        {
            throw new DataStudioException(400, "db_group_invalid", "连接分组名称长度不能超过 64 个字符且不能包含控制字符");
        }
        var envColor = string.IsNullOrWhiteSpace(input.EnvColor) ? null : input.EnvColor.Trim().ToLowerInvariant();
        if (envColor is not (null or "none" or "dev" or "staging" or "prod"))
        {
            throw new DataStudioException(400, "db_env_color_invalid", "环境警示色仅支持 none, dev, staging 或 prod");
        }
        var now = DateTimeOffset.UtcNow;
        var profile = new Profile(id ?? Guid.NewGuid().ToString("N"), input.Name.Trim(), engine,
            local ? null : input.Host, local ? null : input.Port ?? (engine == "redis" ? 6379 : engine == "mysql" ? 3306 : 5432),
            local || engine == "redis" ? null : input.Database, local ? null : input.Username, secretKey,
            local ? input.SqliteFilePath : null, engine == "redis" ? input.RedisDatabase ?? 0 : null,
            local ? null : input.SslMode ?? "prefer", input.ReadOnly, (old?.Version ?? 0) + 1, old?.CreatedAt ?? now, now,
            groupName, envColor);
        store.Change(owner, profile.Id, profile.Version - 1, profile);
        if (old != null)
        {
            RelationalConnectionPool.InvalidateProfile(old);
            RelationalConnectionPool.InvalidateProfile(profile);
        }
        return profile;
    }

    /// <summary>
    /// 删除指定账号名下的连接档案并清理关联的物理连接池缓存
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <param name="version">可选乐观锁版本</param>
    /// <returns>删除处理结果</returns>
    internal DeleteResult Delete(long owner, string id, int? version)
    {
        var old = store.Get(owner, id);
        store.Change(owner, id, version ?? old.Version, null);
        RelationalConnectionPool.InvalidateProfile(old);
        return new DeleteResult(true);
    }

    /// <summary>
    /// 校验密钥引用格式合法且支持服务密钥, 个人密钥前缀与目录分组路径
    /// </summary>
    /// <param name="secretKey">可选密钥引用文本</param>
    private static void ValidateSecretReference(string? secretKey)
    {
        if (secretKey is null)
        {
            return;
        }

        if (secretKey.Length == 0 ||
            secretKey.Length > 512 ||
            secretKey is "." or ".." ||
            secretKey.Contains('\\', StringComparison.Ordinal) ||
            secretKey.Any(char.IsControl))
        {
            throw new DataStudioException(400, "secret_invalid", "密钥引用无效");
        }

        var rawPath = secretKey.StartsWith("personal:", StringComparison.Ordinal)
            ? secretKey["personal:".Length..]
            : secretKey.StartsWith("service:", StringComparison.Ordinal)
                ? secretKey["service:".Length..]
                : secretKey;

        if (string.IsNullOrWhiteSpace(rawPath) || rawPath.StartsWith('/') || rawPath.EndsWith('/'))
        {
            throw new DataStudioException(400, "secret_invalid", "密钥引用无效");
        }

        foreach (var segment in rawPath.Split('/'))
        {
            if (string.IsNullOrWhiteSpace(segment) || segment is "." or "..")
            {
                throw new DataStudioException(400, "secret_invalid", "密钥引用无效");
            }
        }
    }

    /// <summary>
    /// 每次操作重新解析密钥和授权, 临时文件强制只读
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <param name="token">临时文件令牌</param>
    /// <param name="ct">取消信号</param>
    /// <returns>仅本次操作使用的连接参数</returns>
    internal async Task<DataStudioConnectionSettings> ResolveAsync(long owner, string? id, string? token, CancellationToken ct)
    {
        var p = id == null ? null : store.Get(owner, id);
        if (p == null || p.Engine == "sqlite")
        {
            var file = await FileAsync(p == null ? token : p.SqliteFilePath, ct);
            return new("sqlite", null, null, null, null, null, file.FilePath, null, null,
                p == null || p.ReadOnly || !file.WritableByProcess);
        }

        string? password = null;
        if (!string.IsNullOrWhiteSpace(p.PasswordSecretReference))
        {
            try
            {
                password = (await sdk.GetSecretAsync(p.PasswordSecretReference, ct)).Plaintext;
            }
            catch (MistyBerrySdkException ex) when (ex.StatusCode is 403 or 404)
            {
                throw new DataStudioException(
                    400,
                    "secret_not_accessible",
                    "无法读取所选密钥，请确认已在密钥管理中将该密钥授权给 MistyBerry DB，或直接重新输入密码",
                    ex);
            }
        }

        return new(p.Engine, p.Host, p.Port, p.Database, p.Username, password, null, p.RedisDatabase, p.SslMode, p.ReadOnly);
    }

    /// <summary>
    /// 每次操作重新解析密钥和授权, 支持按需覆盖网络数据库名称且临时文件强制只读
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <param name="token">临时文件令牌</param>
    /// <param name="databaseOverride">可选覆盖的目标数据库名称</param>
    /// <param name="ct">取消信号</param>
    /// <returns>仅本次操作使用的连接参数</returns>
    internal async Task<DataStudioConnectionSettings> ResolveAsync(
        long owner,
        string? id,
        string? token,
        string? databaseOverride,
        CancellationToken ct)
    {
        var settings = await ResolveAsync(owner, id, token, ct);
        if (!string.IsNullOrWhiteSpace(databaseOverride) && settings.Engine is "postgres" or "mysql")
        {
            var cleanDatabase = databaseOverride.Trim();
            if (cleanDatabase.Contains('\0', StringComparison.Ordinal) || cleanDatabase.Any(char.IsControl))
            {
                throw new DataStudioException(400, "db_identifier_invalid", "目标数据库名称包含非法控制字符");
            }
            return settings with { Database = cleanDatabase };
        }
        return settings;
    }

    /// <summary>
    /// 校验只读锁与二次确认, 在执行前记录写入授权审计以供各数据修改特性统一复用
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识或空值</param>
    /// <param name="settings">连接参数</param>
    /// <param name="confirmed">用户确认标志</param>
    /// <param name="action">固定操作分类</param>
    /// <param name="ct">取消信号</param>
    /// <returns>授权检查和审计写入任务</returns>
    internal async Task AuthorizeWriteAsync(
        long owner,
        string? id,
        DataStudioConnectionSettings settings,
        bool confirmed,
        string action,
        CancellationToken ct)
    {
        if (settings.ReadOnly)
        {
            throw new DataStudioException(403, "db_connection_readonly", "当前连接为只读模式");
        }
        if (!confirmed)
        {
            throw new DataStudioException(428, "db_write_confirmation_required", "该操作将更改数据或结构, 请确认后继续");
        }
        var targetId = string.IsNullOrWhiteSpace(id) ? "sqlite-grant" : id;
        await sdk.WriteAuditAsync(new("mistyberry-db", action, targetId, "success", $"account={owner} engine={settings.Engine}"), ct);
    }

    /// <summary>
    /// 校验只读锁与二次确认, 在执行前记录写入授权以避免审计失败后误重试
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <param name="settings">连接参数</param>
    /// <param name="confirmed">用户确认标志</param>
    /// <param name="action">固定操作分类</param>
    /// <param name="ct">取消信号</param>
    /// <returns>授权检查和审计写入任务</returns>
    private Task AuthorizeAsync(long owner, string id, DataStudioConnectionSettings settings,
        bool confirmed, string action, CancellationToken ct) =>
        AuthorizeWriteAsync(owner, id, settings, confirmed, action, ct);

    /// <summary>
    /// 对完整批次分级并为读取操作开启引擎只读限制
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="input">查询请求</param>
    /// <param name="ct">取消信号</param>
    /// <returns>结果集与统计</returns>
    internal async Task<DataStudioExecutionResult> ExecuteAsync(long owner, SqlInput input, CancellationToken ct)
    {
        var level = SqlStatementClassifier.Classify(input.Sql);
        var settings = await ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, ct);
        var driver = Driver(settings);
        if (level != SqlStatementClassifier.Read)
        {
            await AuthorizeAsync(owner, input.ConnectionId!, settings, input.ConfirmWrite, $"sql.{level}.authorize", ct);
        }
        else
        {
            settings = settings with { ReadOnly = true };
        }
        return await driver.ExecuteAsync(settings, new(input.Sql, input.MaxRows, input.TimeoutSeconds), ct);
    }

    /// <summary>
    /// 为通过校验的 Redis 操作创建独立客户端
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <param name="action">写入动作或空值</param>
    /// <param name="confirmed">确认标记</param>
    /// <param name="ct">取消信号</param>
    /// <returns>已验证的客户端</returns>
    internal async Task<AotRedisClient> RedisAsync(long owner, string id, string? action, bool confirmed, CancellationToken ct)
    {
        var settings = await ResolveAsync(owner, id, null, ct);
        if (settings.Engine != "redis")
        {
            throw new DataStudioException(400, "redis_required", "请选择 Redis 连接");
        }
        if (action != null)
        {
            await AuthorizeAsync(owner, id, settings, confirmed, action, ct);
        }
        return await AotRedisClient.ConnectAsync(settings, ct);
    }

    /// <summary>
    /// 探测已保存连接
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <param name="ct">取消信号</param>
    /// <returns>连通性与版本</returns>
    internal async Task<DataStudioTestResult> TestAsync(long owner, string id, CancellationToken ct)
    {
        var settings = await ResolveAsync(owner, id, null, ct);
        if (settings.Engine != "redis")
        {
            return await Driver(settings).TestAsync(settings, ct);
        }
        var timer = Stopwatch.StartNew();
        try
        {
            using (var client = await AotRedisClient.ConnectAsync(settings, ct))
            {
                var ok = await client.ExecuteAsync("PING") is "PONG";
                var version = await new RedisOperations(client).VersionAsync();
                return new(ok, "redis", version, timer.ElapsedMilliseconds, settings.ReadOnly, ok ? "PONG" : "PING failed");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(false, "redis", null, timer.ElapsedMilliseconds, settings.ReadOnly, "Redis 连接失败");
        }
    }
}
