using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MistyBerry.Crypto;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 处理认证和个人安全设置
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册认证接口
    /// </summary>
    /// <param name="routes">接口组</param>
    /// <param name="invoke">请求处理器工厂</param>
    private static void MapAuth(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/auth/bootstrap-status", invoke(api => api.Status()));
        routes.MapPost("/auth/bootstrap", invoke(async api => await api.Audited(
            await api.Bootstrap(await api.Read(KernelJsonContext.Default.BootstrapRequest)), "user.bootstrap")));
        routes.MapPost("/auth/login", invoke(async api =>
        {
            var input = await api.Read(KernelJsonContext.Default.LoginRequest);
            return await api.Audited(await api.Login(input), "auth.login", input.Username);
        }));
        routes.MapPost("/auth/logout", invoke(api => api.Logout()));
        routes.MapGet("/auth/me", invoke(api => api.Me()));
        routes.MapPut("/auth/preferences", invoke(async api => await api.Preferences(await api.Read(KernelJsonContext.Default.PreferencesRequest))));
        routes.MapPost("/auth/password", invoke(async api => await api.Audited(
            await api.Password(await api.Read(KernelJsonContext.Default.PasswordRequest)), "user.password")));
        routes.MapPost("/auth/sudo", invoke(async api => await api.Audited(
            await api.Sudo(await api.Read(KernelJsonContext.Default.SudoRequest)), "auth.sudo")));
        routes.MapDelete("/auth/sudo", invoke(api => api.RevokeSudo()));
        routes.MapGet("/auth/profile", invoke(api => api.WithAccess(null, api.Profile)));
        routes.MapPut("/auth/profile", invoke(async api => await api.SaveProfile(await api.Read(KernelJsonContext.Default.UpdateProfileRequest))));
        routes.MapPost("/auth/telegram-binding/start", invoke(api => api.WithAccess(null, api.StartTelegramBinding)));
        routes.MapPost("/auth/telegram-binding/verify", invoke(api => api.WithAccess(null, api.VerifyTelegramBinding, "profile.telegram-bound")));
        routes.MapDelete("/auth/telegram-binding", invoke(api => api.WithAccess(null, api.UnbindTelegram, "profile.telegram-unbound")));
        routes.MapGet("/auth/avatar", invoke(api => api.WithAccess(null, api.Avatar)));
        routes.MapPut("/auth/avatar", invoke(api => api.WithAccess(null, api.UploadAvatar)));
        routes.MapDelete("/auth/avatar", invoke(api => api.SaveAvatar(null)));
        routes.MapGet("/auth/sessions", invoke(api => api.WithAccess(null, api.Sessions)));
        routes.MapDelete("/auth/sessions/{sessionId}", invoke(api => api.RevokeSession()));
        routes.MapPost("/auth/totp/setup", invoke(api => api.Setup()));
        routes.MapPost("/auth/totp/enable", invoke(async api => await api.Enable(await api.Read(KernelJsonContext.Default.TotpEnableRequest))));
        routes.MapPost("/auth/totp/disable", invoke(async api => await api.Disable(await api.Read(KernelJsonContext.Default.TotpDisableRequest))));
    }

    /// <summary>
    /// 检查系统是否已初始化
    /// </summary>
    /// <returns>初始化状态</returns>
    private async Task<IResult> Status()
    {
        if (options.AutoSyncLinuxUsersOnStartup == true &&
            hostBridge.IsSocketPresent &&
            await db.QueryScalarInt64Async("SELECT COUNT(*) FROM accounts WHERE linux_uid IS NOT NULL", cancellationToken: Ct) == 0)
        {
            await LinuxAccountSynchronizer.SyncAllAsync(db, hostBridge, null, Ct);
        }

        return Results.Json(new BootstrapStatusResponse(await db.QueryScalarInt64Async(
            "SELECT EXISTS(SELECT 1 FROM accounts)", cancellationToken: Ct) != 0),
            KernelJsonContext.Default.BootstrapStatusResponse);
    }

    /// <summary>
    /// 校验登录名和初始凭据
    /// </summary>
    /// <param name="username">登录名</param>
    /// <param name="displayName">显示名</param>
    /// <param name="password">密码</param>
    /// <returns>是否有效</returns>
    private static bool ValidUser(string username, string displayName, string password) =>
        username is { Length: >= 2 and <= 32 } &&
        username.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-') &&
        !string.IsNullOrWhiteSpace(displayName) && password is { Length: >= 8 };

    /// <summary>
    /// 校验界面语言和时区
    /// </summary>
    /// <param name="locale">首选语言</param>
    /// <param name="zone">时区标识</param>
    /// <returns>是否有效</returns>
    private static bool ValidLocale(string locale, string zone) =>
        locale is "zh-CN" or "en-US" && !string.IsNullOrWhiteSpace(zone) &&
        TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _);

    /// <summary>
    /// 原子创建首位管理员和登录会话
    /// </summary>
    /// <param name="input">初始化参数</param>
    /// <returns>身份响应</returns>
    private Task<IResult> Bootstrap(BootstrapRequest input) =>
        db.ExecuteInWriteTransactionAsync(async (tx, _) =>
        {
            if (await tx.QueryScalarInt64Async("SELECT COUNT(*) FROM accounts", cancellationToken: Ct) != 0)
            {
                return Error(409, "auth_already_bootstrapped");
            }

            var locale = input.PreferredLocale ?? "zh-CN";
            var zone = input.TimeZoneId ?? "Asia/Shanghai";
            if (!ValidUser(input.Username, input.DisplayName, input.Password) || !ValidLocale(locale, zone))
            {
                return Error();
            }

            var id = await InsertUser(tx, new(input.Username, input.DisplayName, input.Password, null, true, true, []), locale, zone);
            return await Issue(tx, id);
        }, Ct);

    /// <summary>
    /// 查询无会话的账号信息
    /// </summary>
    private const string ProfileSql = AccountSql + " LEFT JOIN sessions s ON 0 ";

    /// <summary>
    /// 按账号类型通过宿主机 PAM 或本地摘要验证登录口令
    /// </summary>
    /// <param name="account">目标账号</param>
    /// <param name="password">明文口令</param>
    /// <returns>验证是否通过与可选错误码</returns>
    private async Task<(bool Ok, string? ErrorCode)> VerifyAccountPasswordAsync(Account account, string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length > 4096)
        {
            return (false, "auth_invalid_credentials");
        }

        if (account.Profile.LinuxUid is { } linuxUid)
        {
            if (options.AutoSyncLinuxUsersOnStartup == true && hostBridge.IsSocketPresent)
            {
                var payload = JsonSerializer.Serialize(
                    new HostLinuxPasswordPayload(account.Profile.Username, password),
                    HostBridgeJsonContext.Default.HostLinuxPasswordPayload);
                var result = await hostBridge.InvokeAsync(
                    "host.pam.auth",
                    payload,
                    HostBridgeJsonContext.Default.HostOperationResult,
                    Ct);
                return (result.Success, result.ErrorCode);
            }

            if (options.AutoSyncLinuxUsersOnStartup == true &&
                LinuxPeerCredentials.GetCurrentEffectiveUid() == linuxUid &&
                LinuxPamInterop.IsSupported())
            {
                var local = LinuxPamInterop.Authenticate(account.Profile.Username, password);
                return (local.Success, local.ErrorCode);
            }

            if (!string.IsNullOrEmpty(account.PasswordHash))
            {
                return (PasswordHasher.VerifyPassword(password, account.PasswordHash), null);
            }

            return (false, "host_agent_required");
        }

        return (PasswordHasher.VerifyPassword(password, account.PasswordHash), null);
    }

    /// <summary>
    /// 验证密码及已启用的动态口令后签发会话
    /// </summary>
    /// <param name="input">登录凭据</param>
    /// <returns>登录结果</returns>
    private async Task<IResult> Login(LoginRequest input)
    {
        if (options.AutoSyncLinuxUsersOnStartup == true && hostBridge.IsSocketPresent)
        {
            await LinuxAccountSynchronizer.SyncSingleForLoginAsync(db, hostBridge, input.Username, Ct);
        }

        return await db.ExecuteInWriteTransactionAsync(async (tx, _) =>
        {
            var account = await tx.QuerySingleOrDefaultAsync(ProfileSql + "WHERE a.username=$name",
                MapAccount, p => p.AddWithValue("$name", input.Username ?? ""), Ct);
            if (account == null)
            {
                return Error(401, "auth_invalid_credentials");
            }

            var (ok, errCode) = await VerifyAccountPasswordAsync(account, input.Password);
            if (!ok)
            {
                return errCode == "host_agent_required"
                    ? Error(503, "host_agent_required")
                    : Error(401, "auth_invalid_credentials");
            }

            User = account;
            context.Items["preferred_locale"] = User.Profile.PreferredLocale;
            if (User.Profile.Status != "active")
            {
                return Error(403, "auth_account_disabled");
            }

            if (User.Profile.TotpEnabled && CheckCode(input.TotpCode) is { } failure)
            {
                return failure;
            }

            return await Issue(tx, SnowflakeId.Parse(User.Profile.Id));
        }, Ct);
    }

    /// <summary>
    /// 插入令牌摘要并设置浏览器凭据
    /// </summary>
    /// <param name="tx">写事务</param>
    /// <param name="id">账号编号</param>
    /// <returns>登录后的身份</returns>
    private async Task<IResult> Issue(SqliteWriteSession tx, long id)
    {
        var token = Base64UrlCodec.Encode(RandomNumberGenerator.GetBytes(32));
        var ttl = TimeSpan.FromHours((await ReadSettings(tx)).SessionDurationHours);
        var now = Now;
        await tx.ExecuteAsync("""
            INSERT INTO sessions(id, account_id, token_hash, user_agent, client_ip, expires_at_ms, created_at_ms)
            VALUES($sid,$id,$hash,$agent,$ip,$expires,$now)
            """, p =>
        {
            p.AddWithValue("$sid", SnowflakeId.NewId());
            p.AddWithValue("$id", id);
            p.AddWithValue("$hash", Hash(token));
            p.AddWithValue("$agent", context.Request.Headers.UserAgent.ToString());
            p.AddWithValue("$ip", context.Connection.RemoteIpAddress?.ToString() ?? "");
            p.AddWithValue("$expires", now + (long)ttl.TotalMilliseconds);
            p.AddWithValue("$now", now);
        }, Ct);
        var result = await Identity(tx, Hash(token));
        context.Response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = context.Request.IsHttps, Path = "/", MaxAge = ttl
        });
        return result;
    }

    /// <summary>
    /// 撤销当前会话并移除浏览器凭据
    /// </summary>
    /// <returns>空响应</returns>
    private async Task<IResult> Logout()
    {
        await db.ExecuteWriteAsync("UPDATE sessions SET revoked_at_ms=$now WHERE token_hash=$hash AND revoked_at_ms IS NULL",
            p =>
            {
                p.AddWithValue("$now", Now);
                p.AddWithValue("$hash", TokenHash());
            }, Ct);
        context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/", Secure = context.Request.IsHttps });
        return Results.NoContent();
    }

    /// <summary>
    /// 读取当前有效会话
    /// </summary>
    /// <returns>身份或错误</returns>
    private async Task<IResult> Me() => await Authenticate(null, false) ?? await Identity();

    /// <summary>
    /// 读取事务内最新身份并合并可用应用
    /// </summary>
    /// <param name="tx">可选写事务</param>
    /// <param name="hash">新签发的令牌摘要</param>
    /// <returns>身份信息</returns>
    private async Task<IResult> Identity(SqliteWriteSession? tx = null, string? hash = null)
    {
        if (tx != null)
        {
            User = (await tx.QuerySingleOrDefaultAsync(SessionSql, MapAccount, p =>
            {
                p.AddWithValue("$hash", hash ?? TokenHash());
                p.AddWithValue("$now", Now);
            }, Ct))!;
        }

        var a = User.Profile;
        var active = (a.AllowSudo || a.IsAdmin || a.LinuxUid == 0) && User.Until > Now;
        var items = await Catalog();
        return Results.Json(new AuthMeResponse(a.Id, a.Username, a.DisplayName, a.LinuxUid, a.IsAdmin,
            a.AllowSudo || a.IsAdmin || a.LinuxUid == 0, active, active ? User.Until : null, a.TotpEnabled,
            a.PreferredLocale, a.TimeZoneId, items.Select(i => i.Id).ToArray(),
            a.LinuxGid, a.HomeDirectory, a.LoginShell, a.LinuxGroups, hostBridge.IsSocketPresent, (await ReadSettings(tx)).MaxSessions),
            KernelJsonContext.Default.AuthMeResponse);
    }

    /// <summary>
    /// 保存个人显示和区域设置
    /// </summary>
    /// <param name="input">偏好参数</param>
    /// <returns>更新后的身份</returns>
    private Task<IResult> Preferences(PreferencesRequest input) => Write(async tx =>
    {
        if (string.IsNullOrWhiteSpace(input.DisplayName) || !ValidLocale(input.PreferredLocale, input.TimeZoneId))
        {
            return Error();
        }

        await tx.ExecuteAsync("""
            UPDATE accounts SET display_name=$name,preferred_locale=$locale,time_zone_id=$zone,updated_at_ms=$now WHERE id=$id
            """, p =>
        {
            p.AddWithValue("$name", input.DisplayName);
            p.AddWithValue("$locale", input.PreferredLocale);
            p.AddWithValue("$zone", input.TimeZoneId);
            p.AddWithValue("$now", Now);
            p.AddWithValue("$id", User.Profile.Id);
        }, Ct);
        return await Identity(tx);
    });

    /// <summary>
    /// 修改密码并撤销其他会话
    /// </summary>
    /// <param name="input">新旧密码</param>
    /// <returns>修改结果</returns>
    private Task<IResult> Password(PasswordRequest input) => Write(async tx =>
    {
        if (User.Profile.LinuxUid is not null && string.IsNullOrEmpty(User.PasswordHash))
        {
            if (!hostBridge.IsSocketPresent)
            {
                return Error(503, "host_agent_required");
            }

            if (string.IsNullOrEmpty(input.NewPassword) || input.NewPassword.Length < (await ReadSettings(tx)).PasswordMinLength)
            {
                return Error();
            }

            var payload = JsonSerializer.Serialize(
                new HostLinuxPasswordPayload(User.Profile.Username, input.CurrentPassword, input.NewPassword),
                HostBridgeJsonContext.Default.HostLinuxPasswordPayload);
            var changed = await hostBridge.InvokeAsync(
                "host.pam.chauthtok",
                payload,
                HostBridgeJsonContext.Default.HostOperationResult,
                Ct);
            if (!changed.Success)
            {
                return changed.ErrorCode == "pam_auth_failed"
                    ? Error(401, "auth_invalid_credentials")
                    : Error(400, changed.ErrorCode ?? "validation_failed");
            }

            await tx.ExecuteAsync("""
                UPDATE sessions SET revoked_at_ms=$now WHERE account_id=$id AND id<>$keep AND revoked_at_ms IS NULL
                """, p =>
            {
                p.AddWithValue("$now", Now);
                p.AddWithValue("$keep", User.Session);
                p.AddWithValue("$id", User.Profile.Id);
            }, Ct);
            return Results.NoContent();
        }

        if (!PasswordHasher.VerifyPassword(input.CurrentPassword, User.PasswordHash))
        {
            return Error(401, "auth_invalid_credentials");
        }

        return await ChangePassword(tx, User.Profile.Id, input.NewPassword, User.Session);
    });

    /// <summary>
    /// 对当前会话进行十五分钟提权
    /// </summary>
    /// <param name="input">提权凭据</param>
    /// <returns>更新后的身份</returns>
    private Task<IResult> Sudo(SudoRequest input) => Write(async tx =>
    {
        if (!User.Profile.AllowSudo && !User.Profile.IsAdmin && User.Profile.LinuxUid != 0)
        {
            return Error(403, "sudo_not_permitted");
        }

        var (ok, errCode) = await VerifyAccountPasswordAsync(User, input.Password);
        if (!ok)
        {
            return errCode == "host_agent_required"
                ? Error(503, "host_agent_required")
                : Error(401, "auth_invalid_credentials");
        }

        if (User.Profile.TotpEnabled && CheckCode(input.TotpCode) is { } failure)
        {
            return failure;
        }

        var settings = await ReadSettings(tx);
        if (settings.RequireMfaForSudo && !User.Profile.TotpEnabled)
        {
            return Error(403, "mfa_totp_required");
        }

        await tx.ExecuteAsync("UPDATE sessions SET sudo_until_ms=$until WHERE id=$sid", p =>
        {
            p.AddWithValue("$until", Now + settings.SudoElevationTtlMinutes * 60_000L);
            p.AddWithValue("$sid", User.Session);
        }, Ct);
        return await Identity(tx);
    });

    /// <summary>
    /// 生成账号绑定的附加认证数据
    /// </summary>
    private byte[] TotpAad => Encoding.UTF8.GetBytes("totp:" + User.Profile.Id);

    /// <summary>
    /// 校验动态口令
    /// </summary>
    /// <param name="code">六位口令</param>
    /// <returns>失败响应或空值</returns>
    private IResult? CheckCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Error(401, "mfa_totp_required");
        }

        if (User.Secret != null)
        {
            var secret = AesGcmEnvelope.Decrypt(keys.Totp, User.Secret, TotpAad);
            try
            {
                if (TotpVerifier.VerifyCode(Encoding.ASCII.GetString(secret), code, DateTimeOffset.UtcNow))
                {
                    return null;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(secret);
            }
        }

        return Error(401, "mfa_totp_invalid");
    }

    /// <summary>
    /// 生成待确认密钥并保留已启用因子
    /// </summary>
    /// <returns>绑定参数</returns>
    private Task<IResult> Setup() => Write(async tx =>
    {
        if (User.Profile.TotpEnabled)
        {
            return Error(409, "mfa_totp_enabled");
        }

        var secret = TotpVerifier.GenerateSecretBase32();
        var envelope = AesGcmEnvelope.Encrypt(keys.Totp, Encoding.ASCII.GetBytes(secret), TotpAad);
        await tx.ExecuteAsync("""
            INSERT INTO totp_factors(account_id,secret_ciphertext,enabled,updated_at_ms) VALUES($id,$secret,0,$now)
            ON CONFLICT(account_id) DO UPDATE SET secret_ciphertext=$secret,updated_at_ms=$now
            """, p =>
        {
            p.AddWithValue("$id", User.Profile.Id);
            p.AddWithValue("$secret", envelope);
            p.AddWithValue("$now", Now);
        }, Ct);
        var uri = $"otpauth://totp/MistyBerry:{Uri.EscapeDataString(User.Profile.Username)}?secret={secret}&issuer=MistyBerry";
        return Results.Json(new TotpSetupResponse(secret, uri), KernelJsonContext.Default.TotpSetupResponse);
    });

    /// <summary>
    /// 确认并启用动态口令
    /// </summary>
    /// <param name="input">绑定验证码</param>
    /// <returns>最新身份</returns>
    private Task<IResult> Enable(TotpEnableRequest input) => Write(async tx =>
    {
        if (CheckCode(input.Code) is { } failure)
        {
            return failure;
        }

        await tx.ExecuteAsync("UPDATE totp_factors SET enabled=1,updated_at_ms=$now WHERE account_id=$id", p =>
        {
            p.AddWithValue("$now", Now);
            p.AddWithValue("$id", User.Profile.Id);
        }, Ct);
        return await Identity(tx);
    });

    /// <summary>
    /// 核验密码并删除动态口令
    /// </summary>
    /// <param name="input">账号密码</param>
    /// <returns>最新身份</returns>
    private Task<IResult> Disable(TotpDisableRequest input) => Write(async tx =>
    {
        var (ok, errCode) = await VerifyAccountPasswordAsync(User, input.Password);
        if (!ok)
        {
            return errCode == "host_agent_required"
                ? Error(503, "host_agent_required")
                : Error(401, "auth_invalid_credentials");
        }

        await tx.ExecuteAsync("DELETE FROM totp_factors WHERE account_id=$id", p => p.AddWithValue("$id", User.Profile.Id), Ct);
        return await Identity(tx);
    });

    /// <summary>
    /// 撤销当前会话的提权
    /// </summary>
    /// <returns>操作结果</returns>
    private Task<IResult> RevokeSudo() => Write(async tx =>
    {
        await tx.ExecuteAsync("UPDATE sessions SET sudo_until_ms=NULL WHERE id=$id",
            p => p.AddWithValue("$id", User.Session), Ct);
        return Results.NoContent();
    });

    /// <summary>
    /// 读取当前账号资料
    /// </summary>
    /// <returns>个人资料响应</returns>
    private async Task<IResult> Profile()
    {
        var account = User.Profile;
        var profile = await db.QuerySingleOrDefaultAsync("""
            SELECT email,phone,birthday,notification_policy_json,avatar_bytes IS NOT NULL,avatar_mime,updated_at_ms,
                telegram_chat_id,telegram_username,telegram_display_name,telegram_bound_at_ms
            FROM account_profiles WHERE account_id=$id
            """, r => new ProfileResponse(
                account,
                account.DisplayName,
                r.GetNullableString(0),
                r.GetNullableString(1),
                r.GetNullableString(2),
                r.GetNullableString(3),
                r.GetBoolean(4),
                r.GetNullableString(5),
                r.GetInt64(6),
                !string.IsNullOrWhiteSpace(r.GetNullableString(7)),
                r.GetNullableString(8),
                r.GetNullableString(9),
                r.GetNullableInt64(10)),
            p => p.AddWithValue("$id", account.Id), Ct);
        return Results.Json(profile ?? new ProfileResponse(account, account.DisplayName, null, null, null, null, false, null, null),
            KernelJsonContext.Default.ProfileResponse);
    }

    /// <summary>
    /// 生成一次性 Telegram 私聊绑定口令与深链
    /// </summary>
    /// <returns>绑定挑战信息</returns>
    private async Task<IResult> StartTelegramBinding()
    {
        var telegram = context.RequestServices.GetRequiredService<MistyBerry.Kernel.SystemTools.TelegramNotificationService>();
        string botUsername;
        string botDisplayName;
        try
        {
            (botUsername, botDisplayName) = await telegram.GetBotProfileAsync(Ct);
        }
        catch (MistyBerry.Kernel.SystemTools.TelegramOperationException ex)
        {
            return Error(ex.StatusCode, ex.Code);
        }

        var now = Now;
        var expiresAt = now + (long)TimeSpan.FromMinutes(10).TotalMilliseconds;
        var code = "HB-" + RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 10);
        await db.ExecuteWriteAsync("""
            INSERT INTO account_profiles(account_id,telegram_pending_code,telegram_pending_created_at_ms,telegram_pending_expires_at_ms,updated_at_ms)
            VALUES($id,$code,$created,$expires,$now)
            ON CONFLICT(account_id) DO UPDATE SET
                telegram_pending_code=$code,
                telegram_pending_created_at_ms=$created,
                telegram_pending_expires_at_ms=$expires,
                updated_at_ms=$now
            """, p =>
        {
            p.AddWithValue("$id", User.Profile.Id);
            p.AddWithValue("$code", code);
            p.AddWithValue("$created", now);
            p.AddWithValue("$expires", expiresAt);
            p.AddWithValue("$now", now);
        }, Ct);

        context.Response.Headers.CacheControl = "no-store";
        var dto = new TelegramBindingChallengeDto(
            botUsername,
            botDisplayName,
            code,
            $"/start {code}",
            $"https://t.me/{botUsername}?start={Uri.EscapeDataString(code)}",
            DateTimeOffset.FromUnixTimeMilliseconds(expiresAt).ToString("O"));
        return Results.Json(dto, KernelJsonContext.Default.TelegramBindingChallengeDto);
    }

    /// <summary>
    /// 在机器人最近私聊中核验一次性绑定口令并持久化绑定身份
    /// </summary>
    /// <returns>绑定核验结果</returns>
    private async Task<IResult> VerifyTelegramBinding()
    {
        var pending = await db.QuerySingleOrDefaultAsync("""
            SELECT telegram_pending_code,telegram_pending_created_at_ms,telegram_pending_expires_at_ms
            FROM account_profiles WHERE account_id=$id
            """, r => (Code: r.GetNullableString(0), CreatedAt: r.GetNullableInt64(1), ExpiresAt: r.GetNullableInt64(2)),
            p => p.AddWithValue("$id", User.Profile.Id), Ct);
        if (string.IsNullOrWhiteSpace(pending.Code) || pending.CreatedAt is not { } createdAt ||
            pending.ExpiresAt is not { } expiresAt || expiresAt <= Now)
        {
            return Error(409, "telegram-binding-expired");
        }

        var telegram = context.RequestServices.GetRequiredService<MistyBerry.Kernel.SystemTools.TelegramNotificationService>();
        (bool Matched, string? ChatId, string? Username, string? DisplayName) match;
        try
        {
            match = await telegram.MatchBindingAsync(
                pending.Code,
                createdAt,
                $"{User.Profile.DisplayName} (@{User.Profile.Username})",
                Ct);
        }
        catch (MistyBerry.Kernel.SystemTools.TelegramOperationException ex)
        {
            return Error(ex.StatusCode, ex.Code);
        }

        if (!match.Matched)
        {
            return Results.Json(
                new TelegramBindingVerifyDto(false, null, null, null),
                KernelJsonContext.Default.TelegramBindingVerifyDto);
        }

        if (string.IsNullOrWhiteSpace(match.ChatId))
        {
            return Error(503, "notification_telegram_unavailable");
        }

        var boundAt = Now;
        var saved = await db.ExecuteWriteAsync("""
            UPDATE account_profiles SET
                telegram_chat_id=$chat,
                telegram_username=$user,
                telegram_display_name=$display,
                telegram_bound_at_ms=$boundAt,
                telegram_pending_code=NULL,
                telegram_pending_created_at_ms=NULL,
                telegram_pending_expires_at_ms=NULL,
                updated_at_ms=$boundAt
            WHERE account_id=$id AND telegram_pending_code=$code AND telegram_pending_created_at_ms=$created AND telegram_pending_expires_at_ms>$boundAt
            """, p =>
        {
            p.AddWithValue("$chat", match.ChatId);
            p.AddWithValue("$user", (object?)match.Username ?? DBNull.Value);
            p.AddWithValue("$display", (object?)match.DisplayName ?? DBNull.Value);
            p.AddWithValue("$boundAt", boundAt);
            p.AddWithValue("$id", User.Profile.Id);
            p.AddWithValue("$code", pending.Code);
            p.AddWithValue("$created", createdAt);
        }, Ct);
        if (saved == 0)
        {
            return Error(409, "telegram-binding-expired");
        }

        AuditTarget = User.Profile.Id;
        return Results.Json(
            new TelegramBindingVerifyDto(true, match.Username, match.DisplayName, DateTimeOffset.FromUnixTimeMilliseconds(boundAt).ToString("O")),
            KernelJsonContext.Default.TelegramBindingVerifyDto);
    }

    /// <summary>
    /// 解除当前账号的 Telegram 绑定与待核验口令
    /// </summary>
    /// <returns>无内容响应</returns>
    private async Task<IResult> UnbindTelegram()
    {
        AuditTarget = User.Profile.Id;
        await db.ExecuteWriteAsync("""
            UPDATE account_profiles SET
                telegram_chat_id=NULL,
                telegram_username=NULL,
                telegram_display_name=NULL,
                telegram_bound_at_ms=NULL,
                telegram_pending_code=NULL,
                telegram_pending_created_at_ms=NULL,
                telegram_pending_expires_at_ms=NULL,
                updated_at_ms=$now
            WHERE account_id=$id
            """, p =>
        {
            p.AddWithValue("$id", User.Profile.Id);
            p.AddWithValue("$now", Now);
        }, Ct);
        return Results.NoContent();
    }

    /// <summary>
    /// 同时保存显示名与扩展资料
    /// </summary>
    /// <param name="input">资料请求</param>
    /// <returns>保存结果</returns>
    private Task<IResult> SaveProfile(UpdateProfileRequest input) => Write(async tx =>
    {
        if (string.IsNullOrWhiteSpace(input.DisplayName) || input.DisplayName.Length > 128 ||
            input.Email is { Length: > 254 } || input.Phone is { Length: > 64 } ||
            input.NotificationPolicyJson is { Length: > 16384 } ||
            (!string.IsNullOrEmpty(input.Birthday) && !DateOnly.TryParseExact(input.Birthday, "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)))
        {
            return Error();
        }

        if (input.NotificationPolicyJson is { } policy)
        {
            using var document = JsonDocument.Parse(policy);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Error();
            }
        }

        await tx.ExecuteAsync("""
            UPDATE accounts SET display_name=$name,updated_at_ms=$now WHERE id=$id;
            INSERT INTO account_profiles(account_id,email,phone,birthday,notification_policy_json,updated_at_ms)
            VALUES($id,$email,$phone,$birthday,$policy,$now)
            ON CONFLICT(account_id) DO UPDATE SET email=$email,phone=$phone,birthday=$birthday,
                notification_policy_json=$policy,updated_at_ms=$now
            """, p =>
        {
            p.AddWithValue("$id", User.Profile.Id);
            p.AddWithValue("$name", input.DisplayName.Trim());
            p.AddWithValue("$email", (object?)input.Email ?? DBNull.Value);
            p.AddWithValue("$phone", (object?)input.Phone ?? DBNull.Value);
            p.AddWithValue("$birthday", (object?)input.Birthday ?? DBNull.Value);
            p.AddWithValue("$policy", (object?)input.NotificationPolicyJson ?? DBNull.Value);
            p.AddWithValue("$now", Now);
        }, Ct);
        return Results.NoContent();
    });

    /// <summary>
    /// 读取当前账号的头像
    /// </summary>
    /// <returns>图片或未找到响应</returns>
    private async Task<IResult> Avatar()
    {
        var image = await db.QuerySingleOrDefaultAsync("""
            SELECT avatar_bytes,avatar_mime FROM account_profiles WHERE account_id=$id AND avatar_bytes IS NOT NULL
            """, r => (Bytes: r.GetBytes(0), Mime: r.GetString(1)), p => p.AddWithValue("$id", User.Profile.Id), Ct);
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return image.Bytes == null ? Error(404, "not_found") : Results.Bytes(image.Bytes, image.Mime);
    }

    /// <summary>
    /// 在解码前限制头像请求体的大小
    /// </summary>
    /// <returns>上传结果</returns>
    private async Task<IResult> UploadAvatar()
    {
        var limit = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false })
        {
            limit.MaxRequestBodySize = 3 * 1024 * 1024;
        }

        return await SaveAvatar(await Read(KernelJsonContext.Default.UploadAvatarRequest));
    }

    /// <summary>
    /// 验证并替换或清空当前头像
    /// </summary>
    /// <param name="input">头像数据或空值</param>
    /// <returns>操作结果</returns>
    private Task<IResult> SaveAvatar(UploadAvatarRequest? input) => Write(async tx =>
    {
        byte[]? bytes = null;
        if (input != null)
        {
            if (input.ContentBase64 is not { Length: > 0 and <= 2796204 } || input.Mime is not ("image/png" or "image/jpeg"))
            {
                return Error();
            }

            try
            {
                bytes = Convert.FromBase64String(input.ContentBase64);
            }
            catch (FormatException)
            {
                return Error();
            }

            byte[] header = input.Mime == "image/png" ? [137, 80, 78, 71, 13, 10, 26, 10] : [255, 216, 255];
            if (bytes.Length > 2 * 1024 * 1024 || !bytes.AsSpan().StartsWith(header) ||
                (input.Mime == "image/png" ? bytes.Length < 45 || !bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8) :
                    bytes.Length < 4 || bytes[^2] != 255 || bytes[^1] != 217))
            {
                return Error();
            }
        }

        await tx.ExecuteAsync("""
            INSERT INTO account_profiles(account_id,avatar_mime,avatar_bytes,updated_at_ms) VALUES($id,$mime,$bytes,$now)
            ON CONFLICT(account_id) DO UPDATE SET avatar_mime=$mime,avatar_bytes=$bytes,updated_at_ms=$now
            """, p =>
        {
            p.AddWithValue("$id", User.Profile.Id);
            p.AddWithValue("$mime", (object?)input?.Mime ?? DBNull.Value);
            p.AddWithValue("$bytes", (object?)bytes ?? DBNull.Value);
            p.AddWithValue("$now", Now);
        }, Ct);
        return Results.NoContent();
    });

    /// <summary>
    /// 列出当前账号未过期且未撤销的会话
    /// </summary>
    /// <returns>有效会话列表</returns>
    private async Task<IResult> Sessions()
    {
        var sessions = await db.QueryListAsync("""
            SELECT id,user_agent,client_ip,created_at_ms,expires_at_ms,sudo_until_ms FROM sessions
            WHERE account_id=$id AND revoked_at_ms IS NULL AND expires_at_ms>$now ORDER BY created_at_ms DESC
            """, r => new SessionDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                r.GetNullableInt64(5), r.GetInt64(0) == User.Session), p =>
        {
            p.AddWithValue("$id", User.Profile.Id);
            p.AddWithValue("$now", Now);
        }, Ct);
        return Results.Json(sessions.ToArray(), KernelJsonContext.Default.SessionDtoArray);
    }

    /// <summary>
    /// 仅撤销本人持有的会话
    /// </summary>
    /// <returns>撤销结果</returns>
    private Task<IResult> RevokeSession() => Write(async tx =>
    {
        if (!SnowflakeId.TryParse(context.Request.RouteValues["sessionId"] as string, out var id))
        {
            return Error();
        }

        var changed = await tx.ExecuteAsync("""
            UPDATE sessions SET revoked_at_ms=$now,sudo_until_ms=NULL
            WHERE account_id=$account AND id=$id AND revoked_at_ms IS NULL
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$account", User.Profile.Id);
            p.AddWithValue("$now", Now);
        }, Ct);
        if (id == User.Session)
        {
            context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/", Secure = context.Request.IsHttps });
        }

        return changed == 0 ? Error(404, "not_found") : Results.NoContent();
    });
}
