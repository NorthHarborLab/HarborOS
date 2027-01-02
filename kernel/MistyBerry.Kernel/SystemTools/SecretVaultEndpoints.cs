using MistyBerry.HostBridge;
using MistyBerry.HostBridge.Tpm2;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 管理密钥元数据, 分区隔离, 文件夹目录与单次解密
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册密钥库接口
    /// </summary>
    /// <param name="routes">路由组</param>
    /// <param name="invoke">请求处理器</param>
    private static void MapSecrets(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/tpm/status", invoke(api =>
            api.WithAccess(null, () => api.TpmStatus())));
        routes.MapGet("/system/secrets", invoke(api =>
            api.WithAccess("secret-vault", () => api.Secrets())));
        routes.MapPost("/system/secrets", invoke(api =>
            api.WithAccess("secret-vault", async () => await api.SaveSecret(await api.Read(KernelJsonContext.Default.SecretInput)), "secret.created")));
        routes.MapPut("/system/secrets/{id}", invoke(api =>
            api.WithAccess("secret-vault", async () => await api.SaveSecret(await api.Read(KernelJsonContext.Default.SecretInput)), "secret.updated")));
        routes.MapPost("/system/secrets/{id}/reveal", invoke(api =>
            api.WithAccess("secret-vault", () => api.Reveal(), "secret.revealed")));
        routes.MapPost("/system/secrets/{id}/grant-app", invoke(api =>
            api.WithAccess("secret-vault", async () => await api.GrantSecretToApp(await api.Read(KernelJsonContext.Default.SecretGrantAppInput)), "secret.granted")));
        routes.MapDelete("/system/secrets/{id}", invoke(api =>
            api.WithAccess("secret-vault", () => api.DeleteSecret(), "secret.deleted")));
        routes.MapPost("/system/secrets/folders", invoke(api =>
            api.WithAccess("secret-vault", async () => await api.CreateSecretFolder(await api.Read(KernelJsonContext.Default.SecretFolderCreateInput)), "secret.folder.created")));
        routes.MapPut("/system/secrets/folders", invoke(api =>
            api.WithAccess("secret-vault", async () => await api.RenameSecretFolder(await api.Read(KernelJsonContext.Default.SecretFolderRenameInput)), "secret.folder.renamed")));
        routes.MapDelete("/system/secrets/folders", invoke(api =>
            api.WithAccess("secret-vault", () => api.DeleteSecretFolder(), "secret.folder.deleted")));
        routes.MapGet("/system/app-tasks", invoke(api => api.WithAccess(null, () => api.ListAppTasks())));
        routes.MapPost("/system/app-tasks/{taskId}/cancel", invoke(api => api.WithAccess(null, () => api.RequestAppTaskCancel())));
    }

    /// <summary>
    /// 内核密钥服务
    /// </summary>
    private SecretVaultService Vault => context.RequestServices.GetRequiredService<SecretVaultService>();

    /// <summary>
    /// 计算当前账号个人密钥分区键
    /// </summary>
    private string PersonalSecretScope => "account:" + User.Profile.Id;

    /// <summary>
    /// 解析请求指定的逻辑密钥分区
    /// </summary>
    /// <param name="requestedScope">请求传入的分区参数</param>
    /// <returns>存储分区键, 无效时返回空值</returns>
    private string? ResolveSecretOwnerScope(string? requestedScope)
    {
        if (string.IsNullOrWhiteSpace(requestedScope) || string.Equals(requestedScope, "service", StringComparison.OrdinalIgnoreCase))
        {
            return "service";
        }

        if (string.Equals(requestedScope, "personal", StringComparison.OrdinalIgnoreCase))
        {
            return PersonalSecretScope;
        }

        return null;
    }

    /// <summary>
    /// 判断当前登录用户是否有权访问指定存储分区
    /// </summary>
    /// <param name="ownerScope">记录所属分区</param>
    /// <returns>允许访问时返回 true</returns>
    private bool CanAccessSecretScope(string ownerScope) =>
        string.Equals(ownerScope, "service", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(ownerScope, PersonalSecretScope, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 转换存储分区键为公开分区名
    /// </summary>
    /// <param name="ownerScope">存储分区键</param>
    /// <returns>service 或 personal</returns>
    private static string ToPublicSecretScope(string ownerScope) =>
        string.Equals(ownerScope, "service", StringComparison.OrdinalIgnoreCase) ? "service" : "personal";

    /// <summary>
    /// 规范化并校验密钥或文件夹相对路径
    /// </summary>
    /// <param name="raw">原始路径文本</param>
    /// <returns>合法路径或空值</returns>
    private static string? NormalizeSecretPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > 512 || trimmed.StartsWith('/') || trimmed.EndsWith('/') ||
            trimmed.Contains('\\') || trimmed.Contains('\0'))
        {
            return null;
        }

        var segments = trimmed.Split('/');
        foreach (var segment in segments)
        {
            if (string.IsNullOrWhiteSpace(segment) || segment is "." or "..")
            {
                return null;
            }
        }

        return string.Join('/', segments.Select(static s => s.Trim()));
    }

    /// <summary>
    /// 映射密钥数据库记录行到响应 DTO
    /// </summary>
    /// <param name="r">查询结果行</param>
    /// <returns>密钥元数据</returns>
    private static SecretRecordDto MapSecretRow(SqliteRow r) => new(
        r.GetString(0),
        r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.GetString(5),
        r.GetString(6).Split(',', StringSplitOptions.RemoveEmptyEntries),
        r.GetInt64(8),
        r.GetInt64(9),
        ToPublicSecretScope(r.GetString(1)),
        (int)r.GetInt64(7),
        r.GetNullableInt64(10));

    /// <summary>
    /// 查询宿主机特权代理探测到的硬件 TPM 2.0 状态
    /// </summary>
    /// <returns>TPM 2.0 状态快照响应</returns>
    internal async Task<HostTpmStatusPayload> QueryTpmStatusAsync()
    {
        if (!hostBridge.IsSocketPresent)
        {
            return new HostTpmStatusPayload(false, "/dev/tpmrm0", Error: "HostAgent socket unavailable");
        }

        try
        {
            return await hostBridge.InvokeAsync(
                "host.tpm.status",
                "{}",
                HostBridgeJsonContext.Default.HostTpmStatusPayload,
                Ct);
        }
        catch (Exception ex) when (ex is IOException or HostBridgeException or TimeoutException)
        {
            return new HostTpmStatusPayload(false, "/dev/tpmrm0", Error: ex.Message);
        }
    }

    /// <summary>
    /// 返回宿主机硬件 TPM 2.0 就绪状态, 厂商与固件版本
    /// </summary>
    /// <returns>TPM 2.0 JSON 响应</returns>
    private async Task<IResult> TpmStatus()
    {
        var status = await QueryTpmStatusAsync();
        return Results.Json(status, HostBridgeJsonContext.Default.HostTpmStatusPayload);
    }

    /// <summary>
    /// 读取指定分区的密钥列表与文件夹列表
    /// </summary>
    /// <returns>不含信封的元数据</returns>
    private async Task<IResult> Secrets()
    {
        var requestedScope = context.Request.Query["scope"].ToString();
        if (string.Equals(requestedScope, "all", StringComparison.OrdinalIgnoreCase))
        {
            var allItems = await Vault.Database.QueryListAsync("""
                SELECT id,owner_scope,secret_key,name,category,description,allowed_apps_csv,version,created_at_ms,updated_at_ms,expires_at_ms
                FROM secret_records
                WHERE owner_scope='service' OR owner_scope=$personal
                ORDER BY updated_at_ms DESC,id DESC
                """, MapSecretRow, p => p.AddWithValue("$personal", PersonalSecretScope), Ct);
            return Results.Json(new SecretList(allItems.ToArray()), KernelJsonContext.Default.SecretList);
        }

        var ownerScope = ResolveSecretOwnerScope(requestedScope);
        if (ownerScope is null)
        {
            return Error(400, "invalid_scope");
        }

        var items = await Vault.Database.QueryListAsync("""
            SELECT id,owner_scope,secret_key,name,category,description,allowed_apps_csv,version,created_at_ms,updated_at_ms,expires_at_ms
            FROM secret_records
            WHERE owner_scope=$scope
            ORDER BY updated_at_ms DESC,id DESC
            """, MapSecretRow, p => p.AddWithValue("$scope", ownerScope), Ct);
        var folders = await Vault.Database.QueryListAsync("""
            SELECT folder_path FROM secret_folders
            WHERE owner_scope=$scope
            ORDER BY folder_path ASC
            """, r => r.GetString(0), p => p.AddWithValue("$scope", ownerScope), Ct);
        return Results.Json(new SecretList(items.ToArray(), folders.ToArray()), KernelJsonContext.Default.SecretList);
    }

    /// <summary>
    /// 创建或更新密钥
    /// </summary>
    /// <param name="input">写入数据</param>
    /// <returns>元数据响应</returns>
    private Task<IResult> SaveSecret(SecretInput input) => Vault.Database.ExecuteInWriteTransactionAsync<IResult>(async (tx, _) =>
    {
        var create = HttpMethods.IsPost(context.Request.Method);
        if (string.IsNullOrWhiteSpace(input.Name) || input.Category == null || input.Description == null ||
            input.AllowedAppIds == null || input.AllowedAppIds.Any(a => string.IsNullOrWhiteSpace(a) || a.Contains(',')))
        {
            return Error();
        }

        var now = Now;
        var id = AuditTarget = create ? NewId() : TargetId;
        var ownerScope = ResolveSecretOwnerScope(input.Scope);
        if (create && ownerScope is null)
        {
            return Error(400, "invalid_scope");
        }

        string name;
        string targetScope;
        long created;
        int version;
        long? expiresAtMs = input.ExpiresAtMs;
        string? plaintextToEncrypt = input.Plaintext;

        if (create)
        {
            var normalizedKey = NormalizeSecretPath(input.SecretKey);
            if (normalizedKey is null)
            {
                return Error();
            }

            if (input.Generate)
            {
                if (!SecretMaterialGenerator.TryGenerate(
                    input.Category,
                    input.Hosts,
                    input.Days,
                    DateTimeOffset.FromUnixTimeMilliseconds(now),
                    out var generatedPlaintext,
                    out var generatedExpiry,
                    out var errorCode))
                {
                    return Error(400, errorCode);
                }

                plaintextToEncrypt = generatedPlaintext;
                if (generatedExpiry.HasValue)
                {
                    expiresAtMs = generatedExpiry;
                }
            }
            else if (string.IsNullOrEmpty(plaintextToEncrypt))
            {
                return Error();
            }

            name = normalizedKey;
            targetScope = ownerScope!;
            created = now;
            version = 1;

            var exists = await tx.QueryScalarInt64Async(
                "SELECT COUNT(*) FROM secret_records WHERE owner_scope=$scope AND secret_key=$key",
                p =>
                {
                    p.AddWithValue("$scope", targetScope);
                    p.AddWithValue("$key", name);
                }, Ct);
            if (exists > 0)
            {
                return Error(409, "secret_exists");
            }
        }
        else
        {
            var old = await tx.QuerySingleOrDefaultAsync("""
                SELECT owner_scope,secret_key,created_at_ms,version,expires_at_ms
                FROM secret_records WHERE id=$id
                """, r => new
            {
                Scope = r.GetString(0),
                Key = r.GetString(1),
                Created = r.GetInt64(2),
                Version = (int)r.GetInt64(3),
                ExpiresAtMs = r.GetNullableInt64(4),
            }, p => p.AddWithValue("$id", id), Ct);
            if (old == null || !CanAccessSecretScope(old.Scope))
            {
                return Error(404, "not_found");
            }

            if (input.ExpectedVersion.HasValue && input.ExpectedVersion.Value != old.Version)
            {
                return Error(409, "secret_version_conflict");
            }

            targetScope = old.Scope;
            name = old.Key;
            created = old.Created;
            version = old.Version + 1;
            if (!input.ExpiresAtMs.HasValue)
            {
                expiresAtMs = old.ExpiresAtMs;
            }
        }

        await tx.ExecuteAsync(create ? """
            INSERT INTO secret_records(
                id,owner_scope,secret_key,name,category,description,ciphertext,allowed_apps_csv,version,expires_at_ms,created_by,created_at_ms,updated_at_ms)
            VALUES($id,$scope,$key,$name,$category,$description,$data,$apps,$version,$expires,$actor,$now,$now)
            """ : """
            UPDATE secret_records
            SET name=$name,category=$category,description=$description,
                ciphertext=coalesce($data,ciphertext),allowed_apps_csv=$apps,
                version=$version,expires_at_ms=$expires,updated_at_ms=$now
            WHERE id=$id
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$scope", targetScope);
            p.AddWithValue("$key", name);
            p.AddWithValue("$actor", User.Profile.Id);
            p.AddWithValue("$name", input.Name);
            p.AddWithValue("$category", input.Category);
            p.AddWithValue("$description", input.Description);
            p.AddWithValue("$data", string.IsNullOrEmpty(plaintextToEncrypt) ? DBNull.Value : Vault.Encrypt(targetScope, name, plaintextToEncrypt));
            p.AddWithValue("$apps", string.Join(',', input.AllowedAppIds));
            p.AddWithValue("$version", version);
            p.AddWithValue("$expires", (object?)expiresAtMs ?? DBNull.Value);
            p.AddWithValue("$now", now);
        }, Ct);
        return Results.Json(
            new SecretRecordDto(id, name, input.Name, input.Category, input.Description,
                input.AllowedAppIds, created, now, ToPublicSecretScope(targetScope), version, expiresAtMs),
            KernelJsonContext.Default.SecretRecordDto,
            statusCode: create ? 201 : 200);
    }, Ct);

    /// <summary>
    /// 单次解密密钥并校验所属分区访问权限
    /// </summary>
    /// <returns>明文响应</returns>
    private async Task<IResult> Reveal()
    {
        var scope = await Vault.Database.QuerySingleOrDefaultAsync(
            "SELECT owner_scope FROM secret_records WHERE id=$id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", TargetId), Ct);
        if (scope is null || !CanAccessSecretScope(scope))
        {
            return Error(404, "not_found");
        }

        return await Vault.Resolve(null, TargetId, null, Ct, scope) is { } record
            ? Results.Json(record, KernelJsonContext.Default.SecretRevealDto)
            : Error(404, "not_found");
    }

    /// <summary>
    /// 授权指定应用借用某条密钥引用 (不返回明文)
    /// </summary>
    /// <param name="input">目标应用标识</param>
    /// <returns>更新后的密钥元数据</returns>
    private Task<IResult> GrantSecretToApp(SecretGrantAppInput input) => Vault.Database.ExecuteInWriteTransactionAsync<IResult>(async (tx, _) =>
    {
        if (string.IsNullOrWhiteSpace(input.AppId) || input.AppId.Contains(','))
        {
            return Error();
        }

        var id = AuditTarget = TargetId;
        var row = await tx.QuerySingleOrDefaultAsync("""
            SELECT owner_scope,secret_key,name,category,description,allowed_apps_csv,created_at_ms,version,expires_at_ms
            FROM secret_records WHERE id=$id
            """, r => new
        {
            Scope = r.GetString(0),
            Key = r.GetString(1),
            Name = r.GetString(2),
            Category = r.GetString(3),
            Description = r.GetString(4),
            Apps = r.GetString(5).Split(',', StringSplitOptions.RemoveEmptyEntries),
            Created = r.GetInt64(6),
            Version = (int)r.GetInt64(7),
            ExpiresAtMs = r.GetNullableInt64(8),
        }, p => p.AddWithValue("$id", id), Ct);
        if (row is null || !CanAccessSecretScope(row.Scope))
        {
            return Error(404, "not_found");
        }

        var merged = row.Apps.Append(input.AppId.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        var now = Now;
        await tx.ExecuteAsync(
            "UPDATE secret_records SET allowed_apps_csv=$apps,updated_at_ms=$now WHERE id=$id",
            p =>
            {
                p.AddWithValue("$apps", string.Join(',', merged));
                p.AddWithValue("$now", now);
                p.AddWithValue("$id", id);
            }, Ct);
        return Results.Json(
            new SecretRecordDto(id, row.Key, row.Name, row.Category, row.Description, merged, row.Created, now,
                ToPublicSecretScope(row.Scope), row.Version, row.ExpiresAtMs),
            KernelJsonContext.Default.SecretRecordDto);
    }, Ct);

    /// <summary>
    /// 在指定密钥分区中创建持久化空文件夹
    /// </summary>
    /// <param name="input">创建文件夹参数</param>
    /// <returns>受影响计数</returns>
    private Task<IResult> CreateSecretFolder(SecretFolderCreateInput input) =>
        Vault.Database.ExecuteInWriteTransactionAsync<IResult>(async (tx, _) =>
        {
            var ownerScope = ResolveSecretOwnerScope(input.Scope);
            var folderPath = NormalizeSecretPath(input.Path);
            if (ownerScope is null || folderPath is null)
            {
                return Error(400, ownerScope is null ? "invalid_scope" : "invalid_directory");
            }

            AuditTarget = folderPath;
            var exists = await tx.QueryScalarInt64Async(
                "SELECT COUNT(*) FROM secret_folders WHERE owner_scope=$scope AND folder_path=$path",
                p =>
                {
                    p.AddWithValue("$scope", ownerScope);
                    p.AddWithValue("$path", folderPath);
                }, Ct);
            if (exists > 0)
            {
                return Error(409, "folder_exists");
            }

            var now = Now;
            await tx.ExecuteAsync("""
                INSERT INTO secret_folders(id,owner_scope,folder_path,created_at_ms,updated_at_ms)
                VALUES($id,$scope,$path,$now,$now)
                """, p =>
            {
                p.AddWithValue("$id", NewId());
                p.AddWithValue("$scope", ownerScope);
                p.AddWithValue("$path", folderPath);
                p.AddWithValue("$now", now);
            }, Ct);
            return Results.Json(new SecretFolderMutationResult(1), KernelJsonContext.Default.SecretFolderMutationResult, statusCode: 201);
        }, Ct);

    /// <summary>
    /// 重命名指定密钥分区中的文件夹并重加密受影响的子密钥记录
    /// </summary>
    /// <param name="input">重命名参数</param>
    /// <returns>受影响计数</returns>
    private Task<IResult> RenameSecretFolder(SecretFolderRenameInput input) =>
        Vault.Database.ExecuteInWriteTransactionAsync<IResult>(async (tx, _) =>
        {
            var ownerScope = ResolveSecretOwnerScope(input.Scope);
            var source = NormalizeSecretPath(input.Path);
            var cleanName = NormalizeSecretPath(input.Name);
            if (ownerScope is null || source is null || cleanName is null || cleanName.Contains('/'))
            {
                return Error(400, ownerScope is null ? "invalid_scope" : "invalid_directory");
            }

            var parentSlash = source.LastIndexOf('/');
            var target = parentSlash >= 0 ? source[..(parentSlash + 1)] + cleanName : cleanName;
            AuditTarget = source + " -> " + target;

            var allFolders = await tx.QueryListAsync(
                "SELECT id,folder_path FROM secret_folders WHERE owner_scope=$scope",
                r => (Id: r.GetString(0), Path: r.GetString(1)),
                p => p.AddWithValue("$scope", ownerScope), Ct);
            var allRecords = await tx.QueryListAsync(
                "SELECT id,secret_key,ciphertext FROM secret_records WHERE owner_scope=$scope",
                r => (Id: r.GetString(0), Key: r.GetString(1), Cipher: r.GetBytes(2)),
                p => p.AddWithValue("$scope", ownerScope), Ct);

            var matchingFolders = allFolders
                .Where(f => string.Equals(f.Path, source, StringComparison.OrdinalIgnoreCase) ||
                            f.Path.StartsWith(source + "/", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var matchingRecords = allRecords
                .Where(r => r.Key.StartsWith(source + "/", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (matchingFolders.Length == 0 && matchingRecords.Length == 0)
            {
                return Error(404, "not_found");
            }

            var targetExists = allFolders.Any(f =>
                                   string.Equals(f.Path, target, StringComparison.OrdinalIgnoreCase) ||
                                   f.Path.StartsWith(target + "/", StringComparison.OrdinalIgnoreCase)) ||
                               allRecords.Any(r =>
                                   r.Key.StartsWith(target + "/", StringComparison.OrdinalIgnoreCase));
            if (targetExists && !string.Equals(source, target, StringComparison.Ordinal))
            {
                return Error(409, "folder_exists");
            }

            var now = Now;
            foreach (var folder in matchingFolders)
            {
                var nextPath = target + folder.Path[source.Length..];
                await tx.ExecuteAsync(
                    "UPDATE secret_folders SET folder_path=$next,updated_at_ms=$now WHERE id=$id",
                    p =>
                    {
                        p.AddWithValue("$next", nextPath);
                        p.AddWithValue("$now", now);
                        p.AddWithValue("$id", folder.Id);
                    }, Ct);
            }

            foreach (var record in matchingRecords)
            {
                var plaintext = Vault.Decrypt(ownerScope, record.Key, record.Cipher);
                var nextKey = target + record.Key[source.Length..];
                var nextName = nextKey[(nextKey.LastIndexOf('/') + 1)..];
                var nextCipher = Vault.Encrypt(ownerScope, nextKey, plaintext);
                await tx.ExecuteAsync(
                    "UPDATE secret_records SET secret_key=$key,name=$name,ciphertext=$cipher,updated_at_ms=$now WHERE id=$id",
                    p =>
                    {
                        p.AddWithValue("$key", nextKey);
                        p.AddWithValue("$name", nextName);
                        p.AddWithValue("$cipher", nextCipher);
                        p.AddWithValue("$now", now);
                        p.AddWithValue("$id", record.Id);
                    }, Ct);
            }

            return Results.Json(
                new SecretFolderMutationResult(matchingFolders.Length + matchingRecords.Length),
                KernelJsonContext.Default.SecretFolderMutationResult);
        }, Ct);

    /// <summary>
    /// 删除指定密钥分区中的空文件夹
    /// </summary>
    /// <returns>受影响计数</returns>
    private Task<IResult> DeleteSecretFolder() =>
        Vault.Database.ExecuteInWriteTransactionAsync<IResult>(async (tx, _) =>
        {
            var ownerScope = ResolveSecretOwnerScope(context.Request.Query["scope"].ToString());
            var source = NormalizeSecretPath(context.Request.Query["path"].ToString());
            if (ownerScope is null || source is null)
            {
                return Error(400, ownerScope is null ? "invalid_scope" : "invalid_directory");
            }

            AuditTarget = source;
            var allFolders = await tx.QueryListAsync(
                "SELECT id,folder_path FROM secret_folders WHERE owner_scope=$scope",
                r => (Id: r.GetString(0), Path: r.GetString(1)),
                p => p.AddWithValue("$scope", ownerScope), Ct);
            var exactFolder = allFolders.FirstOrDefault(f => string.Equals(f.Path, source, StringComparison.OrdinalIgnoreCase));
            var hasSubFolders = allFolders.Any(f => f.Path.StartsWith(source + "/", StringComparison.OrdinalIgnoreCase));
            var allKeys = await tx.QueryListAsync(
                "SELECT secret_key FROM secret_records WHERE owner_scope=$scope",
                r => r.GetString(0),
                p => p.AddWithValue("$scope", ownerScope), Ct);
            var hasSubKeys = allKeys.Any(k => k.StartsWith(source + "/", StringComparison.OrdinalIgnoreCase));

            if (hasSubFolders || hasSubKeys)
            {
                return Error(409, "folder_not_empty");
            }

            if (exactFolder.Id is null)
            {
                return Error(404, "not_found");
            }

            await tx.ExecuteAsync("DELETE FROM secret_folders WHERE id=$id", p => p.AddWithValue("$id", exactFolder.Id), Ct);
            return Results.Json(new SecretFolderMutationResult(1), KernelJsonContext.Default.SecretFolderMutationResult);
        }, Ct);

    /// <summary>
    /// 列出全部已上报的应用后台任务供桌面任务中心展示
    /// </summary>
    /// <returns>任务列表响应</returns>
    private async Task<IResult> ListAppTasks()
    {
        var ops = context.RequestServices.GetRequiredKeyedService<SqliteDatabase>("Ops");
        var items = await ops.QueryListAsync("""
            SELECT task_id,app_id,title,status,progress,message,cancellable,cancel_requested,updated_at_ms
            FROM sdk_app_tasks WHERE account_id=$account ORDER BY updated_at_ms DESC LIMIT 100
            """, r => new MistyBerry.AppSdk.MistyBerrySdkTaskItem(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetNullableDouble(4),
                r.GetNullableString(5),
                r.GetBoolean(6),
                r.GetBoolean(7),
                r.GetInt64(8)), p => p.AddWithValue("$account", SnowflakeId.Parse(User.Profile.Id)), Ct);
        return Results.Json(new MistyBerry.AppSdk.MistyBerrySdkTaskListResponse(items), MistyBerry.AppSdk.MistyBerryAppSdkJsonContext.Default.MistyBerrySdkTaskListResponse);
    }

    /// <summary>
    /// 为指定应用后台任务标记用户取消请求
    /// </summary>
    /// <returns>操作结果</returns>
    private async Task<IResult> RequestAppTaskCancel()
    {
        var taskId = context.Request.RouteValues["taskId"]?.ToString() ?? string.Empty;
        var ops = context.RequestServices.GetRequiredKeyedService<SqliteDatabase>("Ops");
        var rows = await ops.ExecuteWriteAsync(
            "UPDATE sdk_app_tasks SET cancel_requested=1,updated_at_ms=$now WHERE task_id=$id AND account_id=$account AND status='running' AND cancellable=1",
            p =>
            {
                p.AddWithValue("$account", SnowflakeId.Parse(User.Profile.Id));
                p.AddWithValue("$id", taskId);
                p.AddWithValue("$now", Now);
            }, Ct);
        return rows == 0 ? Error(404, "not_found") : Results.NoContent();
    }

    /// <summary>
    /// 删除当前用户可访问分区内的密钥记录
    /// </summary>
    /// <returns>操作结果</returns>
    private async Task<IResult> DeleteSecret()
    {
        var scope = await Vault.Database.QuerySingleOrDefaultAsync(
            "SELECT owner_scope FROM secret_records WHERE id=$id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", TargetId), Ct);
        if (scope is null || !CanAccessSecretScope(scope))
        {
            return Error(404, "not_found");
        }

        return await DeleteRecord(Vault.Database, "DELETE FROM secret_records WHERE id=$id");
    }

    /// <summary>
    /// 按路由标识删除记录
    /// </summary>
    /// <param name="database">所属数据库</param>
    /// <param name="sql">固定删除语句</param>
    /// <returns>删除结果</returns>
    private async Task<IResult> DeleteRecord(SqliteDatabase database, string sql) =>
        await database.ExecuteWriteAsync(sql, p => p.AddWithValue("$id", TargetId), Ct) == 0
            ? Error(404, "not_found") : Results.NoContent();
}
