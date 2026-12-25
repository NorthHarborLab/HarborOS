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
        routes.MapGet("/system/secrets", invoke(api =>
            api.WithAccess("secret-vault", () => api.Secrets())));
        routes.MapPost("/system/secrets", invoke(api =>
            api.WithAccess("secret-vault", async () => await api.SaveSecret(await api.Read(KernelJsonContext.Default.SecretInput)), "secret.created")));
        routes.MapPut("/system/secrets/{id}", invoke(api =>
            api.WithAccess("secret-vault", async () => await api.SaveSecret(await api.Read(KernelJsonContext.Default.SecretInput)), "secret.updated")));
        routes.MapPost("/system/secrets/{id}/reveal", invoke(api =>
            api.WithAccess("secret-vault", () => api.Reveal(), "secret.revealed")));
        routes.MapDelete("/system/secrets/{id}", invoke(api =>
            api.WithAccess("secret-vault", () => api.DeleteSecret(), "secret.deleted")));
    }

    /// <summary>
    /// 内核密钥服务
    /// </summary>
    private SecretVaultService Vault => context.RequestServices.GetRequiredService<SecretVaultService>();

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
