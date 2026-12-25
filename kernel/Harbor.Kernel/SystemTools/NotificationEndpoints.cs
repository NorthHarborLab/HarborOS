using Harbor.Kernel.Contracts;
using Harbor.Sqlite;

namespace Harbor.Kernel.Core;

/// <summary>
/// 管理通知渠道和个人收件箱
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
        routes.MapDelete("/system/notifications/channels/{id}", invoke(api =>
            api.WithAccess("notification-channels", () => api.DeleteChannel(), "notification.deleted")));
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
    /// 运维库
    /// </summary>
    private SqliteDatabase Ops => context.RequestServices.GetRequiredKeyedService<SqliteDatabase>("Ops");

    /// <summary>
    /// 内核外部请求客户端
    /// </summary>
    private HttpClient Client => context.RequestServices.GetRequiredService<HttpClient>();

    /// <summary>
    /// 读取通知配置
    /// </summary>
    /// <returns>渠道集合</returns>
    private Task<List<NotificationChannelDto>> LoadChannels() => Ops.QueryListAsync("""
        SELECT id,name,kind,endpoint_or_target,secret_key_ref,min_severity,enabled,updated_at_ms
        FROM notification_channels ORDER BY id DESC
        """, r => new NotificationChannelDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
            r.GetNullableString(4), r.GetString(5), r.GetBoolean(6), r.GetInt64(7)), cancellationToken: Ct);

    /// <summary>
    /// 列出渠道
    /// </summary>
    /// <returns>配置响应</returns>
    private async Task<IResult> Channels() =>
        Results.Json(new ChannelList((await LoadChannels()).ToArray()), KernelJsonContext.Default.ChannelList);

    /// <summary>
    /// 计算通知级别
    /// </summary>
    /// <param name="severity">级别名</param>
    /// <returns>级别顺序</returns>
    private static int Severity(string severity) => severity switch
    {
        "info" => 0, "warning" => 1, "critical" => 2, _ => -1
    };

    /// <summary>
    /// 保存渠道
    /// </summary>
    /// <param name="input">渠道参数</param>
    /// <returns>渠道响应</returns>
    private async Task<IResult> SaveChannel(ChannelInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrWhiteSpace(input.EndpointOrTarget) ||
            input.Kind is not ("webhook" or "telegram" or "smtp") || Severity(input.MinSeverity) < 0 ||
            (input.Kind == "webhook" && !WebUrl(input.EndpointOrTarget)))
        {
            return Error();
        }

        var create = HttpMethods.IsPost(context.Request.Method);
        var id = AuditTarget = create ? NewId() : TargetId;
        var now = Now;
        var changed = await Ops.ExecuteWriteAsync(create ? """
            INSERT INTO notification_channels(id,name,kind,endpoint_or_target,secret_key_ref,min_severity,enabled,created_at_ms,updated_at_ms)
            VALUES($id,$name,$kind,$target,$key,$min,$enabled,$now,$now)
            """ : """
            UPDATE notification_channels SET name=$name,kind=$kind,endpoint_or_target=$target,secret_key_ref=$key,
                min_severity=$min,enabled=$enabled,updated_at_ms=$now WHERE id=$id
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$name", input.Name);
            p.AddWithValue("$kind", input.Kind);
            p.AddWithValue("$target", input.EndpointOrTarget);
            p.AddWithValue("$key", (object?)input.SecretKeyRef ?? DBNull.Value);
            p.AddWithValue("$min", input.MinSeverity);
            p.AddWithValue("$enabled", input.Enabled);
            p.AddWithValue("$now", now);
        }, Ct);
        return changed == 0 ? Error(404, "not_found") :
            Results.Json(new NotificationChannelDto(id, input.Name, input.Kind, input.EndpointOrTarget, input.SecretKeyRef,
                input.MinSeverity, input.Enabled, now), KernelJsonContext.Default.NotificationChannelDto, statusCode: create ? 201 : 200);
    }

    /// <summary>
    /// 删除通知渠道
    /// </summary>
    /// <returns>删除响应</returns>
    private Task<IResult> DeleteChannel() => DeleteRecord(Ops, "DELETE FROM notification_channels WHERE id=$id");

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

        var channels = await LoadChannels();
        await Task.WhenAll(channels.Where(c => c.Enabled && c.Kind == "webhook" &&
            Severity(c.MinSeverity) <= Severity(input.Severity)).Select(c => Deliver(c, message)));
        return Results.Json(message, KernelJsonContext.Default.InboxMessageDto);
    }

    /// <summary>
    /// 限时投递测试消息
    /// </summary>
    /// <param name="channel">目标渠道</param>
    /// <param name="message">待投递消息</param>
    /// <returns>投递任务</returns>
    private async Task Deliver(NotificationChannelDto channel, InboxMessageDto message)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using var response = await Client.PostAsJsonAsync(channel.EndpointOrTarget, message,
                KernelJsonContext.Default.InboxMessageDto, timeout.Token);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            await Audit.RecordAsync("notification", "notification.delivery", User.Profile.Username,
                SnowflakeId.Parse(User.Profile.Id), channel.Id, "failed", message.Id, context.Connection.RemoteIpAddress?.ToString() ?? "");
        }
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
        return await Inbox();
    }
}
