using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 管理通知渠道, 级别投递策略和个人收件箱
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册通知接口
    /// </summary>
    /// <param name="routes">路由组</param>
    /// <param name="invoke">请求处理器</param>
    private static void MapNotifications(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/notifications/channels", invoke(api =>
            api.WithAccess("notification-channels", () => api.Channels())));
        routes.MapPost("/system/notifications/channels", invoke(api =>
            api.WithAccess("notification-channels", async () => await api.SaveChannel(await api.Read(KernelJsonContext.Default.ChannelInput)), "notification.created")));
        routes.MapPut("/system/notifications/channels/{id}", invoke(api =>
            api.WithAccess("notification-channels", async () => await api.SaveChannel(await api.Read(KernelJsonContext.Default.ChannelInput)), "notification.updated")));
        routes.MapPost("/system/notifications/channels/{id}/test", invoke(api =>
            api.WithAccess("notification-channels", async () => await api.TestSingleChannel(await api.Read(KernelJsonContext.Default.NotificationChannelTestInput)), "notification.test")));
        routes.MapDelete("/system/notifications/channels/{id}", invoke(api =>
            api.WithAccess("notification-channels", () => api.DeleteChannel(), "notification.deleted")));
        routes.MapGet("/system/notifications/level-policies", invoke(api =>
            api.WithAccess("notification-channels", () => api.LevelPolicies())));
        routes.MapPut("/system/notifications/level-policies/{level}", invoke(api =>
            api.WithAccess("notification-channels", async () => await api.SaveLevelPolicy(await api.Read(KernelJsonContext.Default.NotificationLevelPolicyInput)), "notification.policy.updated")));
        routes.MapGet("/system/notifications/recipients", invoke(api =>
            api.WithAccess("notification-channels", () => api.RecipientOptions())));
        routes.MapPost("/system/notifications/test", invoke(api =>
            api.WithAccess("notification-channels", async () => await api.TestNotification(await api.Read(KernelJsonContext.Default.NotificationInput)), "notification.test")));
        routes.MapGet("/desktop/inbox", invoke(api =>
            api.WithAccess(null, () => api.Inbox())));
        routes.MapPost("/desktop/inbox/{id}/read", invoke(api =>
            api.WithAccess(null, () => api.MarkRead(false), "inbox.read")));
        routes.MapPost("/desktop/inbox/read-all", invoke(api =>
            api.WithAccess(null, () => api.MarkRead(true), "inbox.read-all")));
        routes.MapPost("/desktop/inbox/clear", invoke(api =>
            api.WithAccess(null, async () => await api.ClearInbox(await api.Read(KernelJsonContext.Default.ClearInboxRequest)), "inbox.clear")));
    }

    /// <summary>
    /// 保存通知渠道配置与收件箱记录的运维数据库
    /// </summary>
    private SqliteDatabase Ops => context.RequestServices.GetRequiredKeyedService<SqliteDatabase>("Ops");

    /// <summary>
    /// 内核外部请求客户端
    /// </summary>
    private HttpClient Client => context.RequestServices.GetRequiredService<HttpClient>();

    /// <summary>
    /// 外部通知与 Telegram 绑定服务
    /// </summary>
    private TelegramNotificationService TelegramService => context.RequestServices.GetRequiredService<TelegramNotificationService>();

    /// <summary>
    /// 规范化通知渠道类型值
    /// </summary>
    /// <param name="rawKind">原始类型文本</param>
    /// <returns>规范化类型</returns>
    private static string NormalizeChannelKind(string rawKind) => rawKind.Trim().ToLowerInvariant() switch
    {
        "smtp" => "email",
        "email" => "email",
        "telegram" => "telegram",
        "webhook" => "webhook",
        _ => string.Empty,
    };

    /// <summary>
    /// 将渠道读取行映射为响应 DTO
    /// </summary>
    /// <param name="r">查询行</param>
    /// <returns>通知渠道 DTO</returns>
    private static NotificationChannelDto MapChannelRow(SqliteRow r) => new(
        r.GetString(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.GetNullableString(4),
        r.GetString(5),
        r.GetBoolean(6),
        r.GetInt64(7),
        r.GetNullableString(8),
        r.GetNullableString(9));

    /// <summary>
    /// 读取通知配置
    /// </summary>
    /// <returns>渠道集合</returns>
    private Task<List<NotificationChannelDto>> LoadChannels() => Ops.QueryListAsync("""
        SELECT id,name,kind,endpoint_or_target,secret_key_ref,min_severity,enabled,updated_at_ms,code,settings_json
        FROM notification_channels ORDER BY id DESC
        """, MapChannelRow, cancellationToken: Ct);

    /// <summary>
    /// 按数值 ID 或稳定代码定位渠道记录
    /// </summary>
    /// <param name="idOrCode">路由标识或渠道代码</param>
    /// <returns>匹配的渠道记录或空值</returns>
    private Task<NotificationChannelDto?> FindChannelAsync(string idOrCode) => Ops.QuerySingleOrDefaultAsync("""
        SELECT id,name,kind,endpoint_or_target,secret_key_ref,min_severity,enabled,updated_at_ms,code,settings_json
        FROM notification_channels
        WHERE id=$num OR code=$code OR (kind=$smtp AND $code='email')
        LIMIT 1
        """, MapChannelRow, p =>
    {
        p.AddWithValue("$num", long.TryParse(idOrCode, CultureInfo.InvariantCulture, out var parsed) ? parsed : -1L);
        p.AddWithValue("$code", idOrCode.Trim().ToLowerInvariant());
        p.AddWithValue("$smtp", "smtp");
    }, Ct);

    /// <summary>
    /// 查询可用的通知投递渠道
    /// </summary>
    /// <returns>配置响应</returns>
    private async Task<IResult> Channels() =>
        Results.Json(new ChannelList((await LoadChannels()).ToArray()), KernelJsonContext.Default.ChannelList);

    /// <summary>
    /// 计算通知级别
    /// </summary>
    /// <param name="severity">级别名</param>
    /// <returns>级别顺序</returns>
    private static int Severity(string severity) => TelegramNotificationService.SeverityRank(severity);

    /// <summary>
    /// 新建或更新通知渠道的持久化配置
    /// </summary>
    /// <param name="input">渠道参数</param>
    /// <returns>渠道响应</returns>
    private async Task<IResult> SaveChannel(ChannelInput input)
    {
        var kind = NormalizeChannelKind(input.Kind);
        var endpoint = input.EndpointOrTarget?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrEmpty(kind) || Severity(input.MinSeverity) < 0 ||
            (kind == "webhook" && (input.Enabled || endpoint.Length > 0) && !WebUrl(endpoint)))
        {
            return Error();
        }

        if (input.SettingsJson is { Length: > 0 } rawSettings)
        {
            try
            {
                using var doc = JsonDocument.Parse(rawSettings);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Error();
                }
            }
            catch (JsonException)
            {
                return Error();
            }
        }

        var create = HttpMethods.IsPost(context.Request.Method);
        var now = Now;
        var code = string.IsNullOrWhiteSpace(input.Code) ? kind : input.Code.Trim().ToLowerInvariant();
        var settingsJson = string.IsNullOrWhiteSpace(input.SettingsJson) ? "{}" : input.SettingsJson;
        string id;
        if (create)
        {
            id = AuditTarget = NewId();
            await Ops.ExecuteWriteAsync("""
                INSERT INTO notification_channels(id,code,name,kind,endpoint_or_target,secret_key_ref,min_severity,enabled,settings_json,created_at_ms,updated_at_ms)
                VALUES($id,$code,$name,$kind,$target,$key,$min,$enabled,$settings,$now,$now)
                """, p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$code", code);
                p.AddWithValue("$name", input.Name.Trim());
                p.AddWithValue("$kind", kind);
                p.AddWithValue("$target", endpoint);
                p.AddWithValue("$key", (object?)input.SecretKeyRef ?? DBNull.Value);
                p.AddWithValue("$min", input.MinSeverity);
                p.AddWithValue("$enabled", input.Enabled);
                p.AddWithValue("$settings", settingsJson);
                p.AddWithValue("$now", now);
            }, Ct);
        }
        else
        {
            var rawRouteId = (context.Request.RouteValues["id"] as string ?? string.Empty).Trim();
            var existing = await FindChannelAsync(rawRouteId);
            if (existing is null)
            {
                return Error(404, "not_found");
            }

            id = AuditTarget = existing.Id;
            code = existing.Code ?? code;
            var changed = await Ops.ExecuteWriteAsync("""
                UPDATE notification_channels SET code=$code,name=$name,kind=$kind,endpoint_or_target=$target,
                    secret_key_ref=$key,min_severity=$min,enabled=$enabled,settings_json=$settings,updated_at_ms=$now
                WHERE id=$id
                """, p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$code", code);
                p.AddWithValue("$name", input.Name.Trim());
                p.AddWithValue("$kind", kind);
                p.AddWithValue("$target", endpoint);
                p.AddWithValue("$key", (object?)input.SecretKeyRef ?? DBNull.Value);
                p.AddWithValue("$min", input.MinSeverity);
                p.AddWithValue("$enabled", input.Enabled);
                p.AddWithValue("$settings", settingsJson);
                p.AddWithValue("$now", now);
            }, Ct);
            if (changed == 0)
            {
                return Error(404, "not_found");
            }
        }

        return Results.Json(
            new NotificationChannelDto(id, input.Name.Trim(), kind, endpoint, input.SecretKeyRef,
                input.MinSeverity, input.Enabled, now, code, settingsJson),
            KernelJsonContext.Default.NotificationChannelDto,
            statusCode: create ? 201 : 200);
    }

    /// <summary>
    /// 测试单个通知渠道的连通性或干跑校验
    /// </summary>
    /// <param name="input">测试目标和模式</param>
    /// <returns>测试结果 DTO</returns>
    private async Task<IResult> TestSingleChannel(NotificationChannelTestInput input)
    {
        var rawRouteId = (context.Request.RouteValues["id"] as string ?? string.Empty).Trim();
        var channel = await FindChannelAsync(rawRouteId);
        if (channel is null)
        {
            return Error(404, "not_found");
        }

        AuditTarget = channel.Code ?? channel.Id;
        var result = await TelegramService.TestChannelAsync(channel, input, Ct);
        return Results.Json(result, KernelJsonContext.Default.NotificationChannelTestResultDto);
    }

    /// <summary>
    /// 读取系统级通知级别投递策略
    /// </summary>
    /// <returns>级别策略数组</returns>
    private async Task<IResult> LevelPolicies()
    {
        var rows = await Ops.QueryListAsync("""
            SELECT level,name,is_enabled,target_account_ids_json,updated_at_ms
            FROM notification_level_policies
            ORDER BY CASE level WHEN 'info' THEN 1 WHEN 'warning' THEN 2 WHEN 'critical' THEN 3 ELSE 9 END
            """, r => new NotificationLevelPolicyDto(
                r.GetString(0),
                r.GetString(1),
                r.GetBoolean(2),
                ParseAccountIdArray(r.GetString(3)),
                r.GetInt64(4)), cancellationToken: Ct);
        return Results.Json(rows.ToArray(), KernelJsonContext.Default.NotificationLevelPolicyDtoArray);
    }

    /// <summary>
    /// 更新指定级别的通知投递目标账号策略
    /// </summary>
    /// <param name="input">策略更新请求</param>
    /// <returns>更新后的策略</returns>
    private async Task<IResult> SaveLevelPolicy(NotificationLevelPolicyInput input)
    {
        var level = (context.Request.RouteValues["level"] as string ?? string.Empty).Trim().ToLowerInvariant();
        if (Severity(level) < 0 || input.TargetAccountIds is null)
        {
            return Error();
        }

        var normalized = new List<string>();
        foreach (var rawId in input.TargetAccountIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            if (!SnowflakeId.TryParse(rawId.Trim(), out _))
            {
                return Error();
            }

            var value = rawId.Trim();
            if (!normalized.Contains(value, StringComparer.Ordinal))
            {
                normalized.Add(value);
            }
        }

        var arr = new JsonArray();
        foreach (var value in normalized)
        {
            arr.Add((JsonNode)JsonValue.Create(value));
        }

        var now = Now;
        var json = arr.ToJsonString();
        AuditTarget = level;
        var changed = await Ops.ExecuteWriteAsync("""
            UPDATE notification_level_policies
            SET is_enabled=$enabled,target_account_ids_json=$targets,updated_at_ms=$now
            WHERE level=$level
            """, p =>
        {
            p.AddWithValue("$level", level);
            p.AddWithValue("$enabled", input.IsEnabled);
            p.AddWithValue("$targets", json);
            p.AddWithValue("$now", now);
        }, Ct);
        if (changed == 0)
        {
            return Error(404, "not_found");
        }

        var name = level switch
        {
            "info" => "普通通知",
            "warning" => "重要警告",
            _ => "紧急告警",
        };
        return Results.Json(
            new NotificationLevelPolicyDto(level, name, input.IsEnabled, normalized.ToArray(), now),
            KernelJsonContext.Default.NotificationLevelPolicyDto);
    }

    /// <summary>
    /// 读取可选的站内通知目标账号摘要 (含 Telegram 绑定标签)
    /// </summary>
    /// <returns>候选账号列表</returns>
    private async Task<IResult> RecipientOptions()
    {
        var items = await db.QueryListAsync("""
            SELECT a.id,a.username,a.display_name,p.email,p.phone,p.telegram_chat_id,p.telegram_username,p.telegram_display_name
            FROM accounts a LEFT JOIN account_profiles p ON a.id=p.account_id
            WHERE a.status='active'
            ORDER BY a.id ASC
            """, r =>
        {
            var chatId = r.GetNullableString(5);
            var tgUser = r.GetNullableString(6);
            var tgName = r.GetNullableString(7);
            var hasTg = !string.IsNullOrWhiteSpace(chatId);
            var label = !hasTg
                ? null
                : !string.IsNullOrWhiteSpace(tgUser) && !string.IsNullOrWhiteSpace(tgName) && tgName != tgUser
                    ? $"{tgName} (@{tgUser})"
                    : !string.IsNullOrWhiteSpace(tgUser) ? $"@{tgUser}" : tgName;
            return new NotificationRecipientOptionDto(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                !string.IsNullOrWhiteSpace(r.GetNullableString(3)),
                hasTg,
                label,
                !string.IsNullOrWhiteSpace(r.GetNullableString(4)));
        }, cancellationToken: Ct);
        return Results.Json(items.ToArray(), KernelJsonContext.Default.NotificationRecipientOptionDtoArray);
    }

    /// <summary>
    /// 将 JSON 数组文本解析为账号 ID 字符串数组
    /// </summary>
    /// <param name="json">JSON 数组文本</param>
    /// <returns>字符串数组</returns>
    private static string[] ParseAccountIdArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var list = new List<string>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                {
                    list.Add(item.GetString()!);
                }
                else if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var id))
                {
                    list.Add(id.ToString(CultureInfo.InvariantCulture));
                }
            }

            return list.ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// 删除通知渠道
    /// </summary>
    /// <returns>删除响应</returns>
    private async Task<IResult> DeleteChannel()
    {
        var rawRouteId = (context.Request.RouteValues["id"] as string ?? string.Empty).Trim();
        var existing = await FindChannelAsync(rawRouteId);
        if (existing is null)
        {
            return Error(404, "not_found");
        }

        AuditTarget = existing.Id;
        var removed = await Ops.ExecuteWriteAsync(
            "DELETE FROM notification_channels WHERE id=$id",
            p => p.AddWithValue("$id", existing.Id),
            Ct);
        return removed == 0 ? Error(404, "not_found") : Results.NoContent();
    }

    /// <summary>
    /// 先落库再尝试外发
    /// </summary>
    /// <param name="input">测试内容</param>
    /// <returns>站内消息</returns>
    private async Task<IResult> TestNotification(NotificationInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Title) || input.Body == null || Severity(input.Severity) < 0)
        {
            return Error();
        }

        var message = new InboxMessageDto(NewId(), input.Severity, "notification-channels", input.Title, input.Body, false, Now);
        AuditTarget = message.Id;
        await Ops.ExecuteWriteAsync("""
            INSERT INTO inbox_messages(id,account_id,severity,source,title,body,created_at_ms)
            VALUES($id,$account,$severity,$source,$title,$body,$now)
            """, p =>
        {
            p.AddWithValue("$id", message.Id);
            p.AddWithValue("$account", User.Profile.Id);
            p.AddWithValue("$severity", message.Severity);
            p.AddWithValue("$source", message.Source);
            p.AddWithValue("$title", message.Title);
            p.AddWithValue("$body", message.Body);
            p.AddWithValue("$now", message.CreatedAtMs);
        }, Ct);

        await TelegramService.DispatchExternalAsync(
            SnowflakeId.Parse(User.Profile.Id),
            message.Severity,
            message.Source,
            message.Title,
            message.Body,
            Ct);
        ResolveRealtimeHub()?.NotifyInboxChanged(SnowflakeId.Parse(User.Profile.Id), "notification.created", message);
        return Results.Json(message, KernelJsonContext.Default.InboxMessageDto);
    }

    /// <summary>
    /// 在同一查询快照汇总未读数和最近消息
    /// </summary>
    /// <returns>个人收件箱</returns>
    private async Task<IResult> Inbox()
    {
        var unread = 0;
        var items = await Ops.QueryListAsync("""
            WITH visible AS (
              SELECT m.*, (m.is_read OR r.message_id IS NOT NULL) AS seen
              FROM inbox_messages m LEFT JOIN inbox_receipts r ON m.id=r.message_id AND r.account_id=$account
              WHERE m.account_id IS NULL OR m.account_id=$account
            )
            SELECT id,severity,source,title,body,seen,created_at_ms,sum(1-seen) OVER()
            FROM visible ORDER BY created_at_ms DESC,id DESC LIMIT 50
            """, r =>
        {
            unread = r.GetInt32(7);
            return new InboxMessageDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetBoolean(5), r.GetInt64(6));
        }, p => p.AddWithValue("$account", User.Profile.Id), Ct);
        return Results.Json(new InboxPage(items.ToArray(), unread), KernelJsonContext.Default.InboxPage);
    }

    /// <summary>
    /// 更新私信状态并为全局消息保存个人回执
    /// </summary>
    /// <param name="all">是否全部已读</param>
    /// <returns>操作响应</returns>
    private async Task<IResult> MarkRead(bool all)
    {
        await Ops.ExecuteWriteAsync("""
            UPDATE inbox_messages SET is_read=1 WHERE account_id=$account AND ($all OR id=$id);
            INSERT OR IGNORE INTO inbox_receipts(message_id,account_id)
                SELECT id,$account FROM inbox_messages WHERE account_id IS NULL AND ($all OR id=$id)
            """, p =>
        {
            p.AddWithValue("$account", User.Profile.Id);
            p.AddWithValue("$all", all);
            p.AddWithValue("$id", TargetId);
        }, Ct);
        ResolveRealtimeHub()?.NotifyInboxChanged(SnowflakeId.Parse(User.Profile.Id), "notifications.read");
        return Results.NoContent();
    }

    /// <summary>
    /// 清理当前账号的个人站内信并将共享公告标记为已读
    /// </summary>
    /// <param name="input">清理范围请求</param>
    /// <returns>清理后的收件箱摘要</returns>
    private async Task<IResult> ClearInbox(ClearInboxRequest input)
    {
        if (input.Scope is not ("read" or "all"))
        {
            return Error();
        }

        var all = input.Scope == "all";
        await Ops.ExecuteWriteAsync("""
            DELETE FROM inbox_messages WHERE account_id=$account AND ($all OR is_read=1);
            INSERT OR IGNORE INTO inbox_receipts(message_id,account_id)
                SELECT id,$account FROM inbox_messages WHERE account_id IS NULL AND ($all OR is_read=1)
            """, p =>
        {
            p.AddWithValue("$account", User.Profile.Id);
            p.AddWithValue("$all", all);
        }, Ct);
        ResolveRealtimeHub()?.NotifyInboxChanged(SnowflakeId.Parse(User.Profile.Id), "notifications.read");
        return await Inbox();
    }
}
