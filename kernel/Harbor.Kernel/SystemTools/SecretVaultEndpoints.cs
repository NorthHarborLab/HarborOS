using Harbor.HostBridge;
using Harbor.HostBridge.Tpm2;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.SystemTools;
using Harbor.Sqlite;

namespace Harbor.Kernel.Core;

/// <summary>
/// 管理密钥元数据与单次解密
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
        routes.MapGet("/system/app-tasks", invoke(api => api.WithAccess(null, () => api.ListAppTasks())));
        routes.MapPost("/system/app-tasks/{taskId}/cancel", invoke(api => api.WithAccess(null, () => api.RequestAppTaskCancel())));
    }

    /// <summary>
    /// 内核密钥服务
    /// </summary>
    private SecretVaultService Vault => context.RequestServices.GetRequiredService<SecretVaultService>();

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
    /// 返回宿主机硬件 TPM 2.0 就绪状态、厂商与固件版本
    /// </summary>
    /// <returns>TPM 2.0 JSON 响应</returns>
    private async Task<IResult> TpmStatus()
    {
        var status = await QueryTpmStatusAsync();
        return Results.Json(status, HostBridgeJsonContext.Default.HostTpmStatusPayload);
    }

    /// <summary>
    /// 读取密钥列表
    /// </summary>
    /// <returns>不含信封的元数据</returns>
    private async Task<IResult> Secrets()
    {
        var items = await Vault.Database.QueryListAsync("""
            SELECT id,secret_key,name,category,description,allowed_apps_csv,created_at_ms,updated_at_ms
            FROM secret_records ORDER BY updated_at_ms DESC,id DESC
            """, r => new SecretRecordDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.GetString(5).Split(',', StringSplitOptions.RemoveEmptyEntries), r.GetInt64(6), r.GetInt64(7)), cancellationToken: Ct);
        return Results.Json(new SecretList(items.ToArray()), KernelJsonContext.Default.SecretList);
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
            input.AllowedAppIds == null || input.AllowedAppIds.Any(a => string.IsNullOrWhiteSpace(a) || a.Contains(',')) ||
            (create && (string.IsNullOrWhiteSpace(input.SecretKey) || string.IsNullOrEmpty(input.Plaintext))))
        {
            return Error();
        }

        var now = Now;
        var id = AuditTarget = create ? NewId() : TargetId;
        var name = input.SecretKey!;
        var created = now;
        if (!create)
        {
            var old = await tx.QuerySingleOrDefaultAsync("SELECT secret_key,created_at_ms FROM secret_records WHERE id=$id",
                r => new { Key = r.GetString(0), Created = r.GetInt64(1) }, p => p.AddWithValue("$id", id), Ct);
            if (old == null)
            {
                return Error(404, "not_found");
            }

            name = old.Key;
            created = old.Created;
        }

        await tx.ExecuteAsync(create ? """
            INSERT INTO secret_records(id,secret_key,name,category,description,ciphertext,allowed_apps_csv,created_by,created_at_ms,updated_at_ms)
            VALUES($id,$key,$name,$category,$description,$data,$apps,$actor,$now,$now)
            """ : """
            UPDATE secret_records SET name=$name,category=$category,description=$description,
                ciphertext=coalesce($data,ciphertext),allowed_apps_csv=$apps,updated_at_ms=$now WHERE id=$id
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$key", name);
            p.AddWithValue("$actor", User.Profile.Id);
            p.AddWithValue("$name", input.Name);
            p.AddWithValue("$category", input.Category);
            p.AddWithValue("$description", input.Description);
            p.AddWithValue("$data", string.IsNullOrEmpty(input.Plaintext) ? DBNull.Value : Vault.Encrypt(name, input.Plaintext));
            p.AddWithValue("$apps", string.Join(',', input.AllowedAppIds));
            p.AddWithValue("$now", now);
        }, Ct);
        return Results.Json(new SecretRecordDto(id, name, input.Name, input.Category, input.Description,
            input.AllowedAppIds, created, now), KernelJsonContext.Default.SecretRecordDto, statusCode: create ? 201 : 200);
    }, Ct);

    /// <summary>
    /// 单次解密密钥
    /// </summary>
    /// <returns>明文响应</returns>
    private async Task<IResult> Reveal() => await Vault.Resolve(null, TargetId, null, Ct) is { } record
        ? Results.Json(record, KernelJsonContext.Default.SecretRevealDto) : Error(404, "not_found");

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
        var row = await tx.QuerySingleOrDefaultAsync(
            "SELECT secret_key,name,category,description,allowed_apps_csv,created_at_ms FROM secret_records WHERE id=$id",
            r => new
            {
                Key = r.GetString(0),
                Name = r.GetString(1),
                Category = r.GetString(2),
                Description = r.GetString(3),
                Apps = r.GetString(4).Split(',', StringSplitOptions.RemoveEmptyEntries),
                Created = r.GetInt64(5),
            },
            p => p.AddWithValue("$id", id), Ct);
        if (row is null)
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
            new SecretRecordDto(id, row.Key, row.Name, row.Category, row.Description, merged, row.Created, now),
            KernelJsonContext.Default.SecretRecordDto);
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
            FROM sdk_app_tasks ORDER BY updated_at_ms DESC LIMIT 100
            """, r => new Harbor.AppSdk.HarborSdkTaskItem(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetNullableDouble(4),
                r.GetNullableString(5),
                r.GetBoolean(6),
                r.GetBoolean(7),
                r.GetInt64(8)), cancellationToken: Ct);
        return Results.Json(new Harbor.AppSdk.HarborSdkTaskListResponse(items), Harbor.AppSdk.HarborAppSdkJsonContext.Default.HarborSdkTaskListResponse);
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
            "UPDATE sdk_app_tasks SET cancel_requested=1,updated_at_ms=$now WHERE task_id=$id AND cancellable=1",
            p =>
            {
                p.AddWithValue("$id", taskId);
                p.AddWithValue("$now", Now);
            }, Ct);
        return rows == 0 ? Error(404, "not_found") : Results.NoContent();
    }

    /// <summary>
    /// 删除密钥记录
    /// </summary>
    /// <returns>操作结果</returns>
    private Task<IResult> DeleteSecret() => DeleteRecord(Vault.Database, "DELETE FROM secret_records WHERE id=$id");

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
