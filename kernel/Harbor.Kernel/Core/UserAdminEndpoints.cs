using Harbor.Crypto;
using Harbor.Kernel.Contracts;
using Harbor.Sqlite;

namespace Harbor.Kernel.Core;

/// <summary>
/// 管理系统账号与软件授权
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册账号管理接口
    /// </summary>
    /// <param name="routes">接口组</param>
    /// <param name="invoke">请求处理器工厂</param>
    private static void MapUsers(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/users", invoke(api => api.Users()));
        routes.MapPost("/system/users", invoke(async api => await api.Audited(
            await api.Create(await api.Read(KernelJsonContext.Default.CreateUserRequest)), "user.created")));
        routes.MapPut("/system/users/{id}", invoke(async api => await api.Audited(
            await api.Update(await api.Read(KernelJsonContext.Default.UpdateUserRequest)), "user.updated")));
        routes.MapPost("/system/users/{id}/reset-password", invoke(async api => await api.Audited(
            await api.Reset(await api.Read(KernelJsonContext.Default.ResetPasswordRequest)), "user.reset-password")));
    }

    /// <summary>
    /// 读取规范化路由账号标识
    /// </summary>
    private string TargetId => SnowflakeId.TryParse(context.Request.RouteValues["id"] as string, out var id)
        ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>
    /// 获取系统用户与可授权软件
    /// </summary>
    /// <returns>管理列表</returns>
    private async Task<IResult> Users()
    {
        if (await Authenticate(null, true) is { } failure)
        {
            return failure;
        }

        var users = await db.QueryListAsync(ProfileSql + "ORDER BY a.id", row => MapAccount(row).Profile, cancellationToken: Ct);
        var apps = (await Catalog()).Where(i => !i.AlwaysAllowed)
            .Select(i => new AssignableAppOptionDto(i.Id, i.Name, i.Category, i.Icon)).ToArray();
        return Results.Json(new AdminUsersResponse(users.ToArray(), apps), KernelJsonContext.Default.AdminUsersResponse);
    }

    /// <summary>
    /// 插入账号及偏好
    /// </summary>
    /// <param name="tx">写事务</param>
    /// <param name="input">账号参数</param>
    /// <param name="locale">首选语言</param>
    /// <param name="zone">时区标识</param>
    /// <returns>新账号编号</returns>
    private async Task<long> InsertUser(SqliteWriteSession tx, CreateUserRequest input, string locale, string zone)
    {
        var id = SnowflakeId.NewId();
        await tx.ExecuteAsync("""
            INSERT INTO accounts(id,username,display_name,password_hash,linux_uid,is_admin,allow_sudo,
                                 created_at_ms,updated_at_ms,preferred_locale,time_zone_id)
            VALUES($id,$username,$name,$hash,$uid,$admin,$sudo,$now,$now,$locale,$zone)
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$username", input.Username);
            p.AddWithValue("$name", input.DisplayName);
            p.AddWithValue("$hash", PasswordHasher.HashPassword(input.Password));
            p.AddWithValue("$uid", (object?)input.LinuxUid ?? DBNull.Value);
            p.AddWithValue("$admin", input.IsAdmin);
            p.AddWithValue("$sudo", input.AllowSudo);
            p.AddWithValue("$now", Now);
            p.AddWithValue("$locale", locale);
            p.AddWithValue("$zone", zone);
        }, Ct);
        return id;
    }

    /// <summary>
    /// 校验软件标识是否可授权
    /// </summary>
    /// <param name="ids">请求的软件标识</param>
    /// <returns>是否全部有效</returns>
    private async Task<bool> ValidGrants(string[] ids)
    {
        if (ids == null)
        {
            return false;
        }

        var available = (await Catalog()).Where(i => !i.AlwaysAllowed).Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        return ids.All(available.Contains);
    }

    /// <summary>
    /// 创建系统账号和授权
    /// </summary>
    /// <param name="input">新账号参数</param>
    /// <returns>新建账号</returns>
    private Task<IResult> Create(CreateUserRequest input) => Write(async tx =>
    {
        var settings = await ReadSettings(tx);
        if (input.Password == null || input.Password.Length < settings.PasswordMinLength ||
            !ValidUser(input.Username, input.DisplayName, input.Password) || !await ValidGrants(input.GrantedAppIds))
        {
            return Error();
        }

        if (await tx.QueryScalarInt64Async("SELECT COUNT(*) FROM accounts WHERE username=$name",
            p => p.AddWithValue("$name", input.Username), Ct) > 0)
        {
            return Error(409, "user_duplicate_username");
        }

        var id = await InsertUser(tx, input, settings.DefaultLocale, settings.DefaultTimeZoneId);
        AuditTarget = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return await ReplaceGrants(tx, id.ToString(System.Globalization.CultureInfo.InvariantCulture), input.GrantedAppIds, 201);
    }, admin: true);

    /// <summary>
    /// 替换授权并查询最终状态
    /// </summary>
    /// <param name="tx">写事务</param>
    /// <param name="id">账号编号</param>
    /// <param name="ids">软件标识</param>
    /// <param name="status">响应状态码</param>
    /// <returns>账号详情</returns>
    private async Task<IResult> ReplaceGrants(SqliteWriteSession tx, string id, string[] ids, int status)
    {
        await tx.ExecuteAsync("DELETE FROM user_app_grants WHERE account_id=$id", p => p.AddWithValue("$id", id), Ct);
        foreach (var app in ids.Distinct(StringComparer.Ordinal))
        {
            await tx.ExecuteAsync("""
                INSERT INTO user_app_grants(account_id,app_id,granted_by,granted_at_ms) VALUES($id,$app,$by,$now)
                """, p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$app", app);
                p.AddWithValue("$by", User.Profile.Id);
                p.AddWithValue("$now", Now);
            }, Ct);
        }

        var account = await tx.QuerySingleOrDefaultAsync(ProfileSql + "WHERE a.id=$id", MapAccount,
            p => p.AddWithValue("$id", id), Ct);
        return Results.Json(account!.Profile, KernelJsonContext.Default.AdminUserItemDto, statusCode: status);
    }

    /// <summary>
    /// 保护最后一名管理员并更新账号和授权
    /// </summary>
    /// <param name="input">更新参数</param>
    /// <returns>最新账号</returns>
    private Task<IResult> Update(UpdateUserRequest input) => Write(async tx =>
    {
        var id = TargetId;
        if (await tx.QueryScalarInt64Async("SELECT COUNT(*) FROM accounts WHERE id=$id", p => p.AddWithValue("$id", id), Ct) == 0)
        {
            return Error(404, "not_found");
        }

        if ((!input.IsAdmin || input.Status == "disabled") && await tx.QueryScalarInt64Async(
            "SELECT COUNT(*) FROM accounts WHERE is_admin=1 AND status='active' AND id<>$id",
            p => p.AddWithValue("$id", id), Ct) == 0)
        {
            return Error(409, "user_last_admin_protected");
        }

        if (string.IsNullOrWhiteSpace(input.DisplayName) || input.Status is not ("active" or "disabled") ||
            !await ValidGrants(input.GrantedAppIds))
        {
            return Error();
        }

        await tx.ExecuteAsync("""
            UPDATE accounts SET display_name=$name,linux_uid=$uid,is_admin=$admin,allow_sudo=$sudo,
                status=$status,updated_at_ms=$now WHERE id=$id;
            UPDATE sessions SET sudo_until_ms=NULL,
                revoked_at_ms=CASE WHEN $status='disabled' THEN $now ELSE NULL END
                WHERE account_id=$id AND revoked_at_ms IS NULL AND ($sudo=0 OR $status='disabled');
            """, p =>
        {
            p.AddWithValue("$name", input.DisplayName);
            p.AddWithValue("$uid", (object?)input.LinuxUid ?? DBNull.Value);
            p.AddWithValue("$admin", input.IsAdmin);
            p.AddWithValue("$sudo", input.AllowSudo);
            p.AddWithValue("$status", input.Status);
            p.AddWithValue("$now", Now);
            p.AddWithValue("$id", id);
        }, Ct);
        return await ReplaceGrants(tx, id, input.GrantedAppIds, 200);
    }, admin: true);

    /// <summary>
    /// 重置密码并注销所有会话
    /// </summary>
    /// <param name="input">新密码参数</param>
    /// <returns>重置结果</returns>
    private Task<IResult> Reset(ResetPasswordRequest input) =>
        Write(tx => ChangePassword(tx, TargetId, input.NewPassword, 0), admin: true);

    /// <summary>
    /// 修改凭据并撤销指定范围的会话
    /// </summary>
    /// <param name="tx">写事务</param>
    /// <param name="id">账号编号</param>
    /// <param name="password">新密码</param>
    /// <param name="keep">保留的会话编号</param>
    /// <returns>修改结果</returns>
    private async Task<IResult> ChangePassword(SqliteWriteSession tx, string id, string password, long keep)
    {
        if (password == null || password.Length < (await ReadSettings(tx)).PasswordMinLength)
        {
            return Error();
        }

        var changed = await tx.ExecuteAsync("UPDATE accounts SET password_hash=$hash,updated_at_ms=$now WHERE id=$id", p =>
        {
            p.AddWithValue("$hash", PasswordHasher.HashPassword(password));
            p.AddWithValue("$now", Now);
            p.AddWithValue("$id", id);
        }, Ct);
        if (changed == 0)
        {
            return Error(404, "not_found");
        }

        await tx.ExecuteAsync("""
            UPDATE sessions SET revoked_at_ms=$now WHERE account_id=$id AND id<>$keep AND revoked_at_ms IS NULL
            """, p =>
        {
            p.AddWithValue("$now", Now);
            p.AddWithValue("$keep", keep);
            p.AddWithValue("$id", id);
        }, Ct);
        return Results.NoContent();
    }
}
