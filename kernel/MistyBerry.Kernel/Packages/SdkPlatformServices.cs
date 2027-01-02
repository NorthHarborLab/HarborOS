using MistyBerry.AppSdk;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Sqlite;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 提供授权文件操作增强, 密钥列表与写入, 审计上报, 任务中心联动, :83 预览票据与 AI 引擎发现端点
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 在授权目录内执行创建目录, 重命名或删除操作
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>操作响应</returns>
    private async Task<IResult> GrantMutateAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var grant = fileGrants.Resolve(ctx.Request.RouteValues["token"]!.ToString()!, identity.AppId);
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        if (grant is null || !grant.Writable || !grant.IsDirectory ||
            (caller is not null && (caller.AccountId.ToString(CultureInfo.InvariantCulture) != grant.AccountId ||
                (caller.LinuxUid is not null && caller.LinuxUid != grant.LinuxUid))))
        {
            return Error(ctx, 403, "path_forbidden");
        }

        var op = ctx.Request.Path.Value!.Split('/')[^1];
        if (op == "mkdir")
        {
            var input = await Input(ctx, Sdk.MistyBerrySdkFileGrantMkdirRequest).ConfigureAwait(false);
            var (full, _) = ResolveWorkspaceChild(grant.TargetPath, input.Path, allowEmpty: false);
            var parent = Path.GetDirectoryName(full)!;
            var name = Path.GetFileName(full);
            await GrantedOp(new MistyBerry.HostBridge.HostFileOperationRequest
            {
                HomeDirectory = grant.Home,
                Path = parent,
                Name = name,
                Operation = MistyBerry.HostBridge.HostFileOperationKind.CreateDirectory,
            }, ct).ConfigureAwait(false);
            return Results.NoContent();
        }

        if (op == "rename")
        {
            var input = await Input(ctx, Sdk.MistyBerrySdkFileGrantRenameRequest).ConfigureAwait(false);
            var (full, _) = ResolveWorkspaceChild(grant.TargetPath, input.Path, allowEmpty: false);
            if (string.IsNullOrWhiteSpace(input.NewName) || input.NewName.IndexOfAny(['/', '\\', '\0']) >= 0)
            {
                return Error(ctx, 400, "invalid_request");
            }

            await GrantedOp(new MistyBerry.HostBridge.HostFileOperationRequest
            {
                HomeDirectory = grant.Home,
                Path = full,
                Name = input.NewName.Trim(),
                Operation = MistyBerry.HostBridge.HostFileOperationKind.Rename,
            }, ct).ConfigureAwait(false);
            return Results.NoContent();
        }

        var rel = ctx.Request.Query["path"].ToString();
        var (delFull, _) = ResolveWorkspaceChild(grant.TargetPath, rel, allowEmpty: false);
        await GrantedOp(new MistyBerry.HostBridge.HostFileOperationRequest
        {
            HomeDirectory = grant.Home,
            Path = delFull,
            Operation = MistyBerry.HostBridge.HostFileOperationKind.Delete,
        }, ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// 判断目标路径是否指向 MistyBerry 内核或个人索引受保护数据库
    /// </summary>
    /// <param name="targetPath">规范化目标路径</param>
    /// <returns>命中受保护系统库时返回 true</returns>
    private bool IsProtectedSystemDatabase(string targetPath)
    {
        var full = Path.GetFullPath(targetPath);
        var dataRoot = Path.GetFullPath(options.DataDirectory).TrimEnd(Path.DirectorySeparatorChar);
        if (string.Equals(full, dataRoot, StringComparison.Ordinal) ||
            full.StartsWith(dataRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return true;
        }

        var normalized = full.Replace('\\', '/');
        if (normalized.EndsWith("-wal", StringComparison.OrdinalIgnoreCase) ||
            normalized.EndsWith("-shm", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^4];
        }

        return normalized.EndsWith("/.mistyberry/local-file-index.db", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 在通过 file-grants.realpath 能力与受保护库校验后返回授权文件真实路径
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>真实路径响应</returns>
    private async Task<IResult> GrantResolvePathAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var grant = fileGrants.Resolve(ctx.Request.RouteValues["token"]!.ToString()!, identity.AppId);
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        if (grant is null || (caller is not null && (caller.AccountId.ToString(CultureInfo.InvariantCulture) != grant.AccountId ||
            (caller.LinuxUid is not null && caller.LinuxUid != grant.LinuxUid))) || IsProtectedSystemDatabase(grant.TargetPath))
        {
            return Error(ctx, 403, "path_forbidden");
        }

        await auditStore.RecordAsync("sdk", "file_grant.realpath", $"app:{identity.AppId}", caller?.AccountId,
            grant.TargetPath, "success", grant.Writable ? "rw" : "ro", "unix", ct: ctx.RequestAborted).ConfigureAwait(false);
        return Results.Json(
            new MistyBerrySdkFileGrantResolvedPath(grant.TargetPath, grant.IsDirectory, grant.Writable),
            Sdk.MistyBerrySdkFileGrantResolvedPath);
    }

    /// <summary>
    /// 在发送轮询响应与每条实时事件前重新核验凭据和账号访问范围
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <param name="app">应用标识</param>
    /// <param name="account">查询时绑定的账号</param>
    /// <returns>当前是否仍有访问权</returns>
    private Task<bool> CanReadEventsAsync(HttpContext ctx, string app, long account) =>
        CanUseScopedSdkAsync(ctx, app, account, "events.bus");

    /// <summary>
    /// 复核应用能力, 账号状态和本次请求的身份, 失效委托不可降为应用级任务
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <param name="app">调用方应用</param>
    /// <param name="account">已核实的账号或应用级零值</param>
    /// <param name="capability">目标能力</param>
    /// <returns>是否允许访问指定账号的资源</returns>
    private Task<bool> CanUseScopedSdkAsync(HttpContext ctx, string app, long account, string capability)
    {
        var headers = ctx.Request.Headers;
        var caller = supervisor.ResolveCaller(app, headers);
        if ((caller?.AccountId ?? 0) != account || caller is null &&
            (headers.ContainsKey(MistyBerryAppHost.HeaderTraceId) || headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken)))
        {
            return Task.FromResult(false);
        }
        return coreDb.QuerySingleOrDefaultAsync("""
            SELECT 1 FROM app_capability_grants c JOIN installed_apps i ON c.app_id=i.app_id
            WHERE i.enabled=1 AND i.app_id=$app AND c.capability=$cap AND
                ($account=0 OR EXISTS(SELECT 1 FROM accounts a WHERE a.id=$account AND a.status='active'
                AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=$app))))
            """, row => row.GetBoolean(0), p =>
        {
            p.AddWithValue("$cap", capability);
            p.AddWithValue("$app", app);
            p.AddWithValue("$account", account);
        }, ctx.RequestAborted);
    }

    /// <summary>
    /// 基于实时通道推送以 SSE 方式零轮询订阅事件总线新消息 (先订阅后回放避免事件漏读)
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>SSE 事件流</returns>
    private async Task<IResult> EventsStreamAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        _ = identity;
        var ct = ctx.RequestAborted;
        var topic = ctx.Request.Query["topic"].ToString();
        long.TryParse(ctx.Request.Query["afterId"], out var cursor);
        ctx.Response.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();

        if (!await ValidEventCursorAsync(ctx, cursor))
        {
            return Error(ctx, 410, "event_cursor_expired");
        }
        var streamAccountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (!await CanReadEventsAsync(ctx, identity.AppId, streamAccountId))
        {
            return Error(ctx, 403, "capability_denied");
        }
        using var subscription = bus.Subscribe(topic);
        await ctx.Response.StartAsync(ct).ConfigureAwait(false);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!await ValidEventCursorAsync(ctx, cursor))
                {
                    break;
                }
                var replay = await bus.PollAsync(topic, cursor, 512, ct, streamAccountId > 0 ? streamAccountId : 0L).ConfigureAwait(false);
                if (replay.Items.Count == 0)
                {
                    // 通道仅用于唤醒, 按持久化游标回放以避免并发乱序或通道溢出丢失事件
                    if (!await subscription.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
                    {
                        break;
                    }

                    while (subscription.Reader.TryRead(out _))
                    {
                    }

                    continue;
                }

                foreach (var evt in replay.Items)
                {
                    if (!await CanReadEventsAsync(ctx, identity.AppId, streamAccountId))
                    {
                        return Results.Empty;
                    }
                    cursor = Math.Max(cursor, evt.Id);
                    var line = "data: " + JsonSerializer.Serialize(evt, KernelJsonContext.Default.MistyBerrySdkEvent) + "\n\n";
                    await ctx.Response.WriteAsync(line, ct).ConfigureAwait(false);
                }

                await ctx.Response.Body.FlushAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }

        return Results.Empty;
    }

    /// <summary>
    /// 列出当前应用获准借用的密钥脱敏元数据列表 (绝不包含明文)
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>密钥元数据集合</returns>
    private async Task<IResult> ListSecretsAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        if (string.Equals(identity.AppId, "host-terminal", StringComparison.Ordinal))
        {
            var caller = supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers);
            var personalScope = caller is { AccountId: > 0 }
                ? "account:" + caller.AccountId.ToString(CultureInfo.InvariantCulture)
                : null;
            var en = string.Equals(Core.KernelLocalizer.Locale(ctx), "en-US", StringComparison.Ordinal);
            var rows = await secretVault.Database.QueryListAsync(
                personalScope is not null
                    ? """
                      SELECT owner_scope,secret_key,name,category,description,updated_at_ms
                      FROM secret_records
                      WHERE owner_scope='service' OR owner_scope=$personal
                      ORDER BY updated_at_ms DESC,secret_key ASC
                      """
                    : """
                      SELECT owner_scope,secret_key,name,category,description,updated_at_ms
                      FROM secret_records
                      WHERE owner_scope='service'
                      ORDER BY updated_at_ms DESC,secret_key ASC
                      """,
                r =>
                {
                    var scope = r.GetString(0);
                    var key = r.GetString(1);
                    var rawName = r.GetString(2);
                    var display = string.IsNullOrWhiteSpace(rawName) ? key : rawName;
                    var isPersonal = !string.Equals(scope, "service", StringComparison.OrdinalIgnoreCase);
                    var reference = isPersonal ? $"personal:{key}" : key;
                    var label = isPersonal
                        ? (en ? $"Personal · {display}" : $"个人 · {display}")
                        : (en ? $"Service · {display}" : $"服务 · {display}");
                    return new MistyBerrySdkSecretMetadata(reference, label, r.GetString(3), r.GetString(4), r.GetInt64(5));
                },
                personalScope is not null ? p => p.AddWithValue("$personal", personalScope) : null,
                ctx.RequestAborted).ConfigureAwait(false);
            return Results.Json(new MistyBerrySdkSecretListResponse(rows), Sdk.MistyBerrySdkSecretListResponse);
        }

        var activeCaller = supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers);
        var activePersonalScope = activeCaller is { AccountId: > 0 }
            ? "account:" + activeCaller.AccountId.ToString(CultureInfo.InvariantCulture)
            : null;
        var enLocale = string.Equals(Core.KernelLocalizer.Locale(ctx), "en-US", StringComparison.Ordinal);

        var all = await secretVault.Database.QueryListAsync(
            activePersonalScope is not null
                ? """
                  SELECT owner_scope,secret_key,name,category,description,allowed_apps_csv,updated_at_ms
                  FROM secret_records
                  WHERE owner_scope='service' OR owner_scope=$personal
                  ORDER BY updated_at_ms DESC,secret_key ASC
                  """
                : """
                  SELECT owner_scope,secret_key,name,category,description,allowed_apps_csv,updated_at_ms
                  FROM secret_records
                  WHERE owner_scope='service'
                  ORDER BY updated_at_ms DESC,secret_key ASC
                  """,
            r => new
            {
                Scope = r.GetString(0),
                Key = r.GetString(1),
                Name = r.GetString(2),
                Category = r.GetString(3),
                Desc = r.GetString(4),
                Apps = r.GetString(5).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                Updated = r.GetInt64(6),
            },
            activePersonalScope is not null ? p => p.AddWithValue("$personal", activePersonalScope) : null,
            ctx.RequestAborted).ConfigureAwait(false);

        var visible = all
            .Where(row => row.Apps.Contains(identity.AppId, StringComparer.Ordinal) || row.Apps.Contains("*", StringComparer.Ordinal))
            .Select(row =>
            {
                var isPersonal = !string.Equals(row.Scope, "service", StringComparison.OrdinalIgnoreCase);
                var secretRef = isPersonal ? $"personal:{row.Key}" : row.Key;
                var baseName = string.IsNullOrWhiteSpace(row.Name) ? row.Key : row.Name;
                var displayName = isPersonal
                    ? (enLocale ? $"Personal · {baseName}" : $"个人 · {baseName}")
                    : row.Name;
                return new MistyBerrySdkSecretMetadata(secretRef, displayName, row.Category, row.Desc, row.Updated);
            })
            .ToArray();
        return Results.Json(new MistyBerrySdkSecretListResponse(visible), Sdk.MistyBerrySdkSecretListResponse);
    }

    /// <summary>
    /// 写入或更新归属当前应用权限范围内的加密密钥记录
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>保存后的脱敏密钥元数据</returns>
    private async Task<IResult> PutSecretAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var key = ctx.Request.RouteValues["secretKey"]?.ToString()?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || key.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('.' or '_' or '-' or ':')))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkSecretPutRequest).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrEmpty(input.Plaintext))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var ct = ctx.RequestAborted;
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var existing = await secretVault.Database.QuerySingleOrDefaultAsync(
            "SELECT id,allowed_apps_csv FROM secret_records WHERE owner_scope='service' AND secret_key=$key",
            r => (Id: r.GetString(0), Apps: r.GetString(1)),
            p => p.AddWithValue("$key", key), ct).ConfigureAwait(false);

        if (existing.Id is not null)
        {
            var apps = existing.Apps.Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (!apps.Contains(identity.AppId, StringComparer.Ordinal) && !apps.Contains("*", StringComparer.Ordinal))
            {
                return Error(ctx, 403, "capability_denied");
            }

            await secretVault.Database.ExecuteWriteAsync("""
                UPDATE secret_records SET name=$name,category=$cat,description=$desc,ciphertext=$data,updated_at_ms=$now
                WHERE id=$id
                """, p =>
            {
                p.AddWithValue("$id", existing.Id);
                p.AddWithValue("$name", input.Name.Trim());
                p.AddWithValue("$cat", input.Category.Trim());
                p.AddWithValue("$desc", input.Description.Trim());
                p.AddWithValue("$data", secretVault.Encrypt(key, input.Plaintext));
                p.AddWithValue("$now", now);
            }, ct).ConfigureAwait(false);
        }
        else
        {
            var newId = SnowflakeId.NewId();
            await secretVault.Database.ExecuteWriteAsync("""
                INSERT INTO secret_records(id,owner_scope,secret_key,name,category,description,ciphertext,allowed_apps_csv,version,created_by,created_at_ms,updated_at_ms)
                VALUES($id,'service',$key,$name,$cat,$desc,$data,$apps,1,$actor,$now,$now)
                """, p =>
            {
                p.AddWithValue("$id", newId);
                p.AddWithValue("$key", key);
                p.AddWithValue("$name", input.Name.Trim());
                p.AddWithValue("$cat", input.Category.Trim());
                p.AddWithValue("$desc", input.Description.Trim());
                p.AddWithValue("$data", secretVault.Encrypt(key, input.Plaintext));
                p.AddWithValue("$apps", identity.AppId);
                p.AddWithValue("$actor", caller?.AccountId ?? 0);
                p.AddWithValue("$now", now);
            }, ct).ConfigureAwait(false);
        }

        return Results.Json(
            new MistyBerrySdkSecretMetadata(key, input.Name.Trim(), input.Category.Trim(), input.Description.Trim(), now),
            Sdk.MistyBerrySdkSecretMetadata);
    }

    /// <summary>
    /// 写入结构化安全审计事件 (强制绑定真实调用应用来源)
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>写入结果</returns>
    private async Task<IResult> WriteAuditAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var input = await Input(ctx, Sdk.MistyBerrySdkAuditWriteRequest).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(input.Category) || string.IsNullOrWhiteSpace(input.Action) || string.IsNullOrWhiteSpace(input.Target))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var outcome = input.Outcome is "success" or "failed" or "denied" ? input.Outcome : "success";
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        var actorName = caller is not null ? $"{caller.Username} ({identity.AppId})" : $"app:{identity.AppId}";
        await auditStore.RecordAsync(
            input.Category.Trim(),
            input.Action.Trim(),
            actorName,
            caller?.AccountId,
            input.Target.Trim(),
            outcome,
            input.Detail.Length > 2000 ? input.Detail[..2000] : input.Detail,
            "unix",
            ct: ctx.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// 查询当前应用上报的全部后台任务与用户取消请求状态
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>任务列表响应</returns>
    private async Task<IResult> ListTasksAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var account = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (!await CanUseScopedSdkAsync(ctx, identity.AppId, account, "tasks.write"))
        {
            return Error(ctx, 403, "access_denied");
        }

        var items = await opsDb.QueryListAsync("""
            SELECT task_id,app_id,title,status,progress,message,cancellable,cancel_requested,updated_at_ms
            FROM sdk_app_tasks WHERE app_id=$app AND account_id=$account ORDER BY updated_at_ms DESC LIMIT 100
            """, r => new MistyBerrySdkTaskItem(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetNullableDouble(4),
                r.GetNullableString(5),
                r.GetBoolean(6),
                r.GetBoolean(7),
                r.GetInt64(8)),
            p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$app", identity.AppId);
            }, ctx.RequestAborted).ConfigureAwait(false);
        return Results.Json(new MistyBerrySdkTaskListResponse(items), Sdk.MistyBerrySdkTaskListResponse);
    }

    /// <summary>
    /// 创建或更新当前应用在系统任务中心的进度条目
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>更新后的任务快照</returns>
    private async Task<IResult> UpsertTaskAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var account = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (!await CanUseScopedSdkAsync(ctx, identity.AppId, account, "tasks.write"))
        {
            return Error(ctx, 403, "access_denied");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkTaskUpsertRequest).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(input.TaskId) || string.IsNullOrWhiteSpace(input.Title) ||
            input.Status is not ("running" or "completed" or "failed" or "cancelled"))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var raw = input.TaskId.Trim();
        var taskKey = raw.StartsWith(identity.AppId + ":", StringComparison.Ordinal) ? raw : $"{identity.AppId}:{raw}";
        var changed = await opsDb.ExecuteWriteAsync("""
            INSERT INTO sdk_app_tasks(task_id,app_id,account_id,title,status,progress,message,cancellable,cancel_requested,created_at_ms,updated_at_ms)
            VALUES($id,$app,$account,$title,$status,$progress,$msg,$cancel,0,$now,$now)
            ON CONFLICT(account_id,task_id) DO UPDATE SET title=$title,status=$status,progress=$progress,message=$msg,cancellable=$cancel,updated_at_ms=$now
            WHERE app_id=$app AND (status='running' OR ($account=0 AND $status='running'))
            """, p =>
        {
            p.AddWithValue("$id", taskKey);
            p.AddWithValue("$app", identity.AppId);
            p.AddWithValue("$account", account);
            p.AddWithValue("$title", input.Title.Trim());
            p.AddWithValue("$status", input.Status);
            p.AddWithValue("$progress", input.Progress.HasValue ? Math.Clamp(input.Progress.Value, 0, 100) : DBNull.Value);
            p.AddWithValue("$msg", (object?)input.Message ?? DBNull.Value);
            p.AddWithValue("$cancel", input.Cancellable ? 1 : 0);
            p.AddWithValue("$now", now);
        }, ctx.RequestAborted).ConfigureAwait(false);

        if (changed == 1 && input.Status == "completed" && account > 0)
        {
            var reference = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(taskKey)));
            await bus.PublishInternalAsync("kernel", "os.tasks.completed",
                $$"""{"id":"{{reference}}","version":1}""", account, ctx.RequestAborted);
        }
        var row = await opsDb.QuerySingleOrDefaultAsync("""
            SELECT task_id,app_id,title,status,progress,message,cancellable,cancel_requested,updated_at_ms
            FROM sdk_app_tasks WHERE task_id=$id AND app_id=$app AND account_id=$account
            """, r => new MistyBerrySdkTaskItem(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetNullableDouble(4),
                r.GetNullableString(5),
                r.GetBoolean(6),
                r.GetBoolean(7),
                r.GetInt64(8)),
            p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$id", taskKey);
                p.AddWithValue("$app", identity.AppId);
            }, ctx.RequestAborted).ConfigureAwait(false);
        return row is null ? Error(ctx, 404, "task_not_found") : Results.Json(row, Sdk.MistyBerrySdkTaskItem);
    }

    /// <summary>
    /// 移除当前应用的任务记录
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>删除响应</returns>
    private async Task<IResult> DeleteTaskAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var account = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (!await CanUseScopedSdkAsync(ctx, identity.AppId, account, "tasks.write"))
        {
            return Error(ctx, 403, "access_denied");
        }

        var raw = ctx.Request.RouteValues["taskId"]?.ToString() ?? string.Empty;
        var fullId = raw.StartsWith(identity.AppId + ":", StringComparison.Ordinal) ? raw : $"{identity.AppId}:{raw}";
        await opsDb.ExecuteWriteAsync("DELETE FROM sdk_app_tasks WHERE task_id=$id AND app_id=$app AND account_id=$account", p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$id", fullId);
            p.AddWithValue("$app", identity.AppId);
        }, ctx.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// 为目标本机监听端口签发 60 秒单次 :83 预览票据
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>预览票据响应</returns>
    private async Task<IResult> IssuePreviewTicketAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        _ = identity;
        var input = await Input(ctx, Sdk.MistyBerrySdkPreviewTicketRequest).ConfigureAwait(false);
        if (input.Port < 1024 || input.Port > 65535 ||
            input.Port == options.ShellPort ||
            input.Port == options.PackagePort ||
            input.Port == options.DevPreviewPort)
        {
            return Error(ctx, 400, "invalid_request");
        }

        var redirect = string.IsNullOrWhiteSpace(input.RedirectPath) ? "/" : input.RedirectPath.Trim();
        if (!redirect.StartsWith('/') || redirect.StartsWith("//", StringComparison.Ordinal))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var previewOrigin = ResolvePreviewOrigin(input.ForwardedHost, input.ForwardedProto, options, ctx);
        if (previewOrigin is null)
        {
            return Error(ctx, 400, "preview_host_required");
        }

        var ticket = ticketStore.IssueTicket(
            KernelApplication.DevPreviewTicketPurpose,
            $"port={input.Port.ToString(CultureInfo.InvariantCulture)}",
            TimeSpan.FromSeconds(60));
        var bootstrapUrl = $"{previewOrigin}/_mistyberry/preview/bootstrap?ticket={Uri.EscapeDataString(ticket)}&redirect={Uri.EscapeDataString(redirect)}";
        return Results.Json(
            new MistyBerrySdkPreviewTicketResponse(input.Port, ticket, previewOrigin, bootstrapUrl, 60),
            Sdk.MistyBerrySdkPreviewTicketResponse);
    }

    /// <summary>
    /// 解析 :83 开发预览源地址 (支持 IPv6 方括号, 协议感知, 拒绝在缺失有效主机时盲目回退 127.0.0.1)
    /// </summary>
    /// <param name="forwardedHost">请求体传入的转发主机或完整源文本</param>
    /// <param name="forwardedProto">可选显式协议名 (http 或 https)</param>
    /// <param name="kernelOptions">内核端口与显式公开源配置</param>
    /// <param name="ctx">可选 HTTP 上下文用于读取代理转发头</param>
    /// <returns>不含末尾斜杠的规范预览源地址或无法解析时的空值</returns>
    internal static string? ResolvePreviewOrigin(
        string? forwardedHost,
        string? forwardedProto,
        KernelOptions kernelOptions,
        HttpContext? ctx = null)
    {
        if (!string.IsNullOrWhiteSpace(kernelOptions.PublicDevPreviewOrigin))
        {
            return kernelOptions.PublicDevPreviewOrigin.Trim().TrimEnd('/');
        }

        var rawHost = FirstForwardedValue(forwardedHost)
            ?? FirstForwardedValue(ctx?.Request.Headers["X-Forwarded-Host"].ToString())
            ?? FirstForwardedValue(ctx?.Request.Headers.Origin.ToString());

        if (string.IsNullOrWhiteSpace(rawHost) && ctx is not null && ctx.Request.Host.HasValue)
        {
            var reqHost = ctx.Request.Host.Value;
            if (!string.Equals(ctx.Request.Host.Host, "mistyberry-kernel-sdk.local", StringComparison.OrdinalIgnoreCase))
            {
                rawHost = reqHost;
            }
        }

        if (string.IsNullOrWhiteSpace(rawHost))
        {
            return null;
        }

        var explicitProto = NormalizeScheme(FirstForwardedValue(forwardedProto))
            ?? NormalizeScheme(FirstForwardedValue(ctx?.Request.Headers["X-Forwarded-Proto"].ToString()));
        string? hostOnly = null;
        string? uriScheme = null;

        if (rawHost.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(rawHost, UriKind.Absolute, out var parsedUri) ||
                (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrWhiteSpace(parsedUri.Host) || parsedUri.UserInfo.Length != 0 ||
                parsedUri.AbsolutePath != "/" || parsedUri.Query.Length != 0 || parsedUri.Fragment.Length != 0)
            {
                return null;
            }

            uriScheme = parsedUri.Scheme.ToLowerInvariant();
            hostOnly = FormatHostComponent(parsedUri.Host);
        }
        else if (rawHost.StartsWith('['))
        {
            var closeIdx = rawHost.IndexOf(']');
            if (closeIdx <= 1)
            {
                return null;
            }

            var ipv6Candidate = rawHost[1..closeIdx];
            if (!IPAddress.TryParse(ipv6Candidate, out var parsedIpv6) || parsedIpv6.AddressFamily != AddressFamily.InterNetworkV6)
            {
                return null;
            }

            var suffix = rawHost[(closeIdx + 1)..];
            if (suffix.Length > 0 && (!suffix.StartsWith(':') || !int.TryParse(suffix[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var p) || p is < 1 or > 65535))
            {
                return null;
            }

            hostOnly = $"[{parsedIpv6}]";
        }
        else if (IPAddress.TryParse(rawHost, out var bareIp))
        {
            hostOnly = bareIp.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{bareIp}]" : bareIp.ToString();
        }
        else
        {
            var colonCount = rawHost.Count(ch => ch == ':');
            if (colonCount > 1)
            {
                return null;
            }

            var candidate = rawHost;
            if (colonCount == 1)
            {
                var idx = rawHost.IndexOf(':');
                var portPart = rawHost[(idx + 1)..];
                if (!int.TryParse(portPart, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedPort) || parsedPort is < 1 or > 65535)
                {
                    return null;
                }

                candidate = rawHost[..idx];
            }

            if (Uri.CheckHostName(candidate) == UriHostNameType.Unknown ||
                candidate.Any(ch => char.IsWhiteSpace(ch) || char.IsControl(ch) || ch is '/' or '\\' or '@' or '?' or '#'))
            {
                return null;
            }

            hostOnly = FormatHostComponent(candidate);
        }

        if (string.IsNullOrWhiteSpace(hostOnly) ||
            string.Equals(hostOnly, "mistyberry-kernel-sdk.local", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var scheme = explicitProto
            ?? uriScheme
            ?? (ctx is not null && string.Equals(ctx.Request.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? "https" : "http");
        var port = kernelOptions.DevPreviewPort;
        var isDefaultPort = (scheme == "http" && port == 80) || (scheme == "https" && port == 443);
        return isDefaultPort ? $"{scheme}://{hostOnly}" : $"{scheme}://{hostOnly}:{port}";
    }

    /// <summary>
    /// 提取可能包含逗号分隔的转发头首段有效值
    /// </summary>
    /// <param name="raw">原始头值</param>
    /// <returns>去除空白的首段文本或空值</returns>
    private static string? FirstForwardedValue(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var first = raw.Split(',', 2)[0].Trim();
        return first.Length == 0 ? null : first;
    }

    /// <summary>
    /// 规范化受支持的 HTTP/HTTPS 协议名称
    /// </summary>
    /// <param name="scheme">原始协议文本</param>
    /// <returns>规范化小写协议名或空值</returns>
    private static string? NormalizeScheme(string? scheme)
    {
        if (string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase))
        {
            return "http";
        }

        if (string.Equals(scheme, "https", StringComparison.OrdinalIgnoreCase))
        {
            return "https";
        }

        return null;
    }

    /// <summary>
    /// 将主机名或 IP 地址规范化为合法的 URI 主机段 (IPv6 自动附加方括号)
    /// </summary>
    /// <param name="host">原始主机字符串</param>
    /// <returns>规范化主机段</returns>
    private static string FormatHostComponent(string host)
    {
        var trimmed = host.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
        {
            var inner = trimmed[1..^1];
            if (IPAddress.TryParse(inner, out var ip6) && ip6.AddressFamily == AddressFamily.InterNetworkV6)
            {
                return $"[{ip6}]";
            }
        }

        if (IPAddress.TryParse(trimmed, out var ip))
        {
            return ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString();
        }

        return trimmed;
    }

    /// <summary>
    /// 提取管理员明确配置的模型输入类型, 不泄露上游协议元数据
    /// </summary>
    /// <param name="metadata">模型配置</param>
    /// <returns>可公开的输入类型</returns>
    private static string[] ModelInputs(string? metadata)
    {
        if (!string.IsNullOrWhiteSpace(metadata))
        {
            try
            {
                using var document = JsonDocument.Parse(metadata);
                if (document.RootElement.ValueKind == JsonValueKind.Object &&
                    document.RootElement.TryGetProperty("capabilities", out var capabilities) && capabilities.ValueKind == JsonValueKind.String &&
                    capabilities.GetString()!.Split(',', StringSplitOptions.TrimEntries).Contains("Vision", StringComparer.OrdinalIgnoreCase))
                {
                    return ["text", "image"];
                }
            }
            catch (JsonException)
            {
                // 元数据无效时不授予额外的输入能力
            }
        }
        return ["text"];
    }

    /// <summary>
    /// 列出系统 AI 底座当前启用的逻辑模型列表
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>逻辑模型清单</returns>
    private async Task<IResult> ListAiModelsAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        _ = identity;
        var items = await aiDb.QueryListAsync("""
            SELECT m.logical_name,m.upstream_model,p.name,p.protocol,m.is_default,m.input_price_per_1m,m.output_price_per_1m,m.metadata_json
            FROM ai_models m JOIN ai_providers p ON p.id=m.provider_id
            WHERE m.enabled=1 AND p.enabled=1
            ORDER BY m.is_default DESC,m.logical_name ASC
            """, r => new MistyBerrySdkAiModelInfo(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetBoolean(4),
                r.GetString(5),
                r.GetString(6), ModelInputs(r.GetNullableString(7))), cancellationToken: ctx.RequestAborted).ConfigureAwait(false);
        return Results.Json(new MistyBerrySdkAiModelListResponse(items), Sdk.MistyBerrySdkAiModelListResponse);
    }

    /// <summary>
    /// 探测本机可用的 AI CLI 引擎 与 OS Custom AI 状态
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>AI 引擎目录</returns>
    private async Task<IResult> ListAiCliEnginesAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        var refresh = string.Equals(ctx.Request.Query["refresh"], "true", StringComparison.OrdinalIgnoreCase);
        var modelCount = await aiDb.QueryScalarInt64Async(
            "SELECT count(*) FROM ai_models m JOIN ai_providers p ON p.id=m.provider_id WHERE m.enabled=1 AND p.enabled=1",
            cancellationToken: ct).ConfigureAwait(false);

        var items = new List<MistyBerrySdkAiCliEngineInfo>();
        if (aiCli is not null)
        {
            var probe = await aiCli.ProbeEnginesAsync(caller?.AccountId ?? 0, caller?.LinuxUid, caller?.SudoActive == true, refresh, ct).ConfigureAwait(false);
            foreach (var entry in probe.Engines)
            {
                items.Add(new MistyBerrySdkAiCliEngineInfo(
                    entry.Engine,
                    entry.DisplayName,
                    entry.Enabled && entry.Available,
                    entry.ExecutablePath,
                    entry.Version,
                    !entry.Enabled ? "已在 AI 设置中停用" : !entry.Available ? $"未在宿主机找到 {entry.Engine} 可执行文件" : null,
                    entry.Enabled,
                    entry.ConfiguredExecutablePath,
                    entry.SupportedModes,
                    entry.SupportedEfforts));
            }
        }
        else
        {
            items.Add(ProbeCliEngine("codex", "Codex CLI", "codex", ct));
            items.Add(ProbeCliEngine("agy", "Antigravity CLI", "agy", ct));
        }

        items.Add(new MistyBerrySdkAiCliEngineInfo(
            "custom",
            "MistyBerry AI",
            modelCount > 0,
            null,
            "v1",
            modelCount > 0 ? $"已启用 {modelCount} 个系统逻辑模型" : "请先在 AI 设置中启用至少一个模型",
            Enabled: true,
            SupportedModes: ["plan", "accept-edits"],
            SupportedEfforts: []));
        return Results.Json(new MistyBerrySdkAiCliEngineListResponse(items), Sdk.MistyBerrySdkAiCliEngineListResponse);
    }

    /// <summary>
    /// 发现指定 CLI 引擎的模型, 执行模式, 技能命令与订阅额度
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>完整引擎目录</returns>
    private async Task<IResult> DiscoverAiCliEngineAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        if (aiCli is null)
        {
            return Error(ctx, 503, "sdk_failed");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkAiCliDiscoverRequest).ConfigureAwait(false);
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        var catalog = await aiCli.DiscoverEngineAsync(
            caller?.AccountId ?? 0,
            caller?.LinuxUid,
            caller?.SudoActive == true,
            input.Engine,
            input.WorkingDirectory,
            input.Refresh,
            ctx.RequestAborted).ConfigureAwait(false);
        var mapped = new MistyBerrySdkAiCliCatalogResponse(
            catalog.Engine,
            catalog.Protocol,
            catalog.AccountType,
            catalog.LoginRequired,
            catalog.Models.Select(m => new MistyBerrySdkAiCliModelOption(
                m.Id, m.DisplayName, m.Description, m.IsDefault, m.Efforts, m.DefaultEffort, m.InputModalities, m.ServiceTiers)).ToArray(),
            catalog.Modes,
            catalog.Commands.Select(c => new MistyBerrySdkAiCliCommand(c.Name, c.Description, c.InputHint, c.Scope)).ToArray(),
            catalog.Quotas.Select(q => new MistyBerrySdkAiCliQuotaWindow(q.Label, q.RemainingPercent, q.ResetsAt)).ToArray(),
            catalog.CapturedAt,
            catalog.FromCache,
            catalog.Warnings, catalog.SessionOperations);
        return Results.Json(mapped, Sdk.MistyBerrySdkAiCliCatalogResponse);
    }

    /// <summary>
    /// 通过本机 CLI 执行只读单轮纯文本生成并按分级预算策略门控与落库
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>生成的纯文本结果或前置校验错误</returns>
    private async Task<IResult> CompleteAiCliTextAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        if (aiCli is null)
        {
            return Error(ctx, 503, "sdk_failed");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkAiCliCompleteRequest).ConfigureAwait(false);
        var ct = ctx.RequestAborted;
        var caller = supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers);
        if (caller is not { AccountId: > 0 })
        {
            return Error(ctx, 403, "ai_budget_required");
        }

        var hasDelegatedHeader = ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken);
        var billingTask = hasDelegatedHeader ? supervisor.BillingTask(identity.AppId, ctx.Request.Headers) : null;
        if (hasDelegatedHeader && billingTask is null)
        {
            return Error(ctx, 403, "ai_budget_required");
        }

        var engine = (input.Engine ?? string.Empty).Trim().ToLowerInvariant();
        if (engine is not (MistyBerry.Kernel.SystemTools.AiCliService.EngineAgy or MistyBerry.Kernel.SystemTools.AiCliService.EngineCodex) ||
            string.IsNullOrWhiteSpace(input.Prompt) ||
            input.Prompt.Length > 64000)
        {
            return Error(ctx, 400, "invalid_request");
        }

        var model = string.IsNullOrWhiteSpace(input.Model) ? "default" : input.Model.Trim();
        var scene = string.IsNullOrWhiteSpace(input.Scene) ? $"app:{identity.AppId}" : input.Scene.Trim();
        var rate = await aiDb.QueryScalarStringAsync("""
            SELECT ceiling_usd FROM ai_cli_reservations
            WHERE engine=$engine AND (model=$model OR model='default')
            ORDER BY CASE WHEN model=$model THEN 0 ELSE 1 END
            LIMIT 1
            """, p =>
        {
            p.AddWithValue("$engine", engine);
            p.AddWithValue("$model", model);
        }, ct).ConfigureAwait(false);
        var hasCeiling = decimal.TryParse(rate, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var ceiling) && ceiling > 0;
        if (hasDelegatedHeader && !hasCeiling)
        {
            return Error(ctx, 403, "ai_budget_required");
        }

        AiCharge? charge = hasCeiling
            ? new AiCharge(
                $"{engine}:{model}",
                model,
                "cli",
                0,
                "0",
                "0",
                billingTask,
                FixedMaximum: ceiling)
            : null;
        var gate = await EvaluateAndEnterAiBudgetAsync(identity.AppId, caller.AccountId, ct, charge).ConfigureAwait(false);
        if (!gate.Allowed)
        {
            var status = gate.ErrorCode == "ai_budget_required" ? 403 : 429;
            return Error(ctx, status, gate.ErrorCode ?? "ai_budget_exceeded");
        }

        try
        {
            var (text, completedAt) = await aiCli.CompleteTextAsync(
                caller.AccountId,
                caller.LinuxUid,
                false,
                engine,
                model,
                input.Prompt,
                gate.InvocationId,
                () => MarkDispatchedAsync(gate, ct),
                null,
                ct,
                scene).ConfigureAwait(false);
            return Results.Json(
                new MistyBerrySdkAiCliCompleteResponse(engine, model, text, completedAt),
                Sdk.MistyBerrySdkAiCliCompleteResponse);
        }
        catch (ArgumentException)
        {
            return Error(ctx, 400, "invalid_request");
        }
        catch (FileNotFoundException)
        {
            return Error(ctx, 503, "ai_cli_unavailable");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("is disabled", StringComparison.OrdinalIgnoreCase))
        {
            return Error(ctx, 503, "ai_cli_disabled");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Error(ctx, 504, "ai_cli_timeout");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or MistyBerry.HostBridge.HostBridgeException)
        {
            return Error(ctx, 502, "ai_cli_failed");
        }
        finally
        {
            await FinishAiBudgetAsync(gate).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 经内核统一托管通道流式执行一轮本机 CLI 会话并按分级预算策略门控与落库
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>流式 SSE 响应或前置校验错误</returns>
    private async Task<IResult> StreamAiCliTurnAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        if (aiCli is null)
        {
            return Error(ctx, 503, "sdk_failed");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkAiCliTurnRequest).ConfigureAwait(false);
        var ct = ctx.RequestAborted;
        var caller = supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers);
        if (caller is not { AccountId: > 0 })
        {
            return Error(ctx, 403, "ai_budget_required");
        }

        var hasDelegatedHeader = ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken);
        var billingTask = hasDelegatedHeader
            ? supervisor.BillingTask(identity.AppId, ctx.Request.Headers)
            : !string.IsNullOrWhiteSpace(input.TaskId)
                ? $"task:{identity.AppId}:{input.TaskId.Trim()}"
                : null;
        if (hasDelegatedHeader && billingTask is null)
        {
            return Error(ctx, 403, "ai_budget_required");
        }

        if (SystemTools.AiCliService.WorkspaceOnly(input.Engine?.Trim().ToLowerInvariant()) &&
            (hasDelegatedHeader || billingTask is not null || !await HasCapabilityAsync(identity.AppId, "workspaces.rw", ct)))
        {
            return Error(ctx, 403, "capability_denied");
        }
        var prepared = await aiCli.PrepareTurnAsync(
            caller.AccountId,
            caller.LinuxUid,
            sudoActive: false,
            input,
            ct).ConfigureAwait(false);
        if (!prepared.Ok)
        {
            return Error(ctx, prepared.ErrorStatus, prepared.ErrorCode ?? "invalid_request");
        }

        string? resolvedWorkspaceRoot = null;
        if (prepared.ExecutionMode == "workspace")
        {
            if (string.IsNullOrWhiteSpace(input.WorkspaceId))
            {
                return Error(ctx, 400, "workspace_required");
            }

            if (!await HasCapabilityAsync(identity.AppId, "workspaces.read", ct).ConfigureAwait(false))
            {
                return Error(ctx, 403, "capability_denied");
            }

            if (prepared.Mode != "plan" && !await HasCapabilityAsync(identity.AppId, "workspaces.rw", ct).ConfigureAwait(false))
            {
                return Error(ctx, 403, "capability_denied");
            }

            MistyBerrySdkSharedWorkspace? workspace;
            try
            {
                workspace = await ResolveWorkspaceAsync(input.WorkspaceId.Trim(), ctx, identity).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                return Error(ctx, 403, "workspace_forbidden");
            }

            if (workspace is null)
            {
                return Error(ctx, 404, "workspace_not_found");
            }

            resolvedWorkspaceRoot = workspace.RootPath;
        }

        if (input.Images is { Count: > 0 } images && (prepared.ExecutionMode != "workspace" || hasDelegatedHeader ||
            !MistyBerrySdkAiImage.Valid(images)))
        {
            return Error(ctx, 400, "invalid_image_input");
        }
        SystemTools.AiCliService.ControlKey? control = null;
        if (input.ControlId is { } controlId)
        {
            if (hasDelegatedHeader || billingTask is not null || !SystemTools.AiCliService.IsEngine(prepared.Engine) ||
                resolvedWorkspaceRoot is null || !Guid.TryParseExact(controlId, "N", out _))
            {
                return Error(ctx, 403, "capability_denied");
            }
            control = new(identity.AppId, caller.AccountId, input.WorkspaceId!.Trim(), resolvedWorkspaceRoot, controlId);
        }

        string? cleanroomMcpTicket = null;
        var mcpBinding = McpBinding(ctx, identity);
        if (prepared.ExecutionMode == "cleanroom" && !string.IsNullOrWhiteSpace(input.McpSignedTicket))
        {
            cleanroomMcpTicket = input.McpSignedTicket.Trim();
            var inspect = await mcpTickets.InspectTicketAsync(cleanroomMcpTicket, identity.AppId, ct, mcpBinding).ConfigureAwait(false);
            if (!inspect.Allowed)
            {
                return Error(ctx, 403, inspect.ErrorCode ?? "ticket_invalid");
            }
        }

        var rate = await aiDb.QueryScalarStringAsync("""
            SELECT ceiling_usd FROM ai_cli_reservations
            WHERE engine=$engine AND (model=$model OR model='default')
            ORDER BY CASE WHEN model=$model THEN 0 ELSE 1 END
            LIMIT 1
            """, p =>
        {
            p.AddWithValue("$engine", prepared.Engine);
            p.AddWithValue("$model", prepared.Model);
        }, ct).ConfigureAwait(false);
        var hasCeiling = decimal.TryParse(rate, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var ceiling) && ceiling > 0;
        var isDelegatedTask = hasDelegatedHeader || billingTask is not null;
        if (isDelegatedTask && !hasCeiling)
        {
            return Error(ctx, 403, "ai_budget_required");
        }

        AiCharge? charge = hasCeiling
            ? new AiCharge(
                $"{prepared.Engine}:{prepared.Model}",
                prepared.Model,
                "cli",
                0,
                "0",
                "0",
                billingTask,
                FixedMaximum: ceiling)
            : null;
        var gate = await EvaluateAndEnterAiBudgetAsync(identity.AppId, caller.AccountId, ct, charge).ConfigureAwait(false);
        if (!gate.Allowed)
        {
            var status = gate.ErrorCode == "ai_budget_required" ? 403 : 429;
            return Error(ctx, status, gate.ErrorCode ?? "ai_budget_exceeded");
        }

        ctx.Response.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
        await ctx.Response.WriteAsync(": started\n\n", ct).ConfigureAwait(false);
        await ctx.Response.Body.FlushAsync(ct).ConfigureAwait(false);

        var sw = Stopwatch.StartNew();
        var recordStatus = "success";
        string? recordError = null;
        MistyBerry.Kernel.SystemTools.AiCliTurnSummary? summary = null;
        var scene = string.IsNullOrWhiteSpace(input.Scene) ? $"app:{identity.AppId}" : input.Scene.Trim();

        Func<string, CancellationToken, Task<MistyBerry.Kernel.SystemTools.AiCliCleanroomMcpSession?>>? cleanroomMcpFactory = null;
        if (cleanroomMcpTicket is not null)
        {
            var dispatch = new McpDispatch(
                mcpBinding,
                (tool, scope, token) => AuthorizeMcpAsync(ctx, identity, caller.AccountId, tool, scope, token),
                (call, token) => DispatchMcpAsync(ctx, identity, call, token),
                (call, execute, token) => McpProxyWriteAsync(ctx, identity, call, execute, token),
                McpTicketManager.ComputeSubdelegatedBinding(identity.AppId, identity.Version, caller.AccountId));
            cleanroomMcpFactory = (sockDir, token) => Task.FromResult<MistyBerry.Kernel.SystemTools.AiCliCleanroomMcpSession?>(
                MistyBerry.Kernel.SystemTools.AiCliCleanroomMcpSession.Start(
                    sockDir,
                    input.McpServerName,
                    (rpcReq, rpcCt) => mcpGateway.HandleRpcAsync(
                        rpcReq,
                        cleanroomMcpTicket,
                        identity.AppId,
                        BuildHostPulseAsync,
                        options.WorkspaceDirectory,
                        rpcCt,
                        dispatch,
                        caller.AccountId),
                    async checkCt =>
                    {
                        var check = await mcpTickets.InspectTicketAsync(cleanroomMcpTicket, identity.AppId, checkCt, mcpBinding).ConfigureAwait(false);
                        return (check.Allowed, check.ErrorCode);
                    },
                    token));
        }

        MistyBerrySdkAiCliTurnEvent? terminal = null;
        try
        {
            summary = await aiCli.StreamTurnAsync(
                prepared,
                input,
                resolvedWorkspaceRoot,
                gate.InvocationId,
                () => MarkDispatchedAsync(gate, ct),
                async (evt, token) =>
                {
                    if (evt.Done)
                    {
                        terminal = evt;
                        return;
                    }
                    await ctx.Response.WriteAsync(
                        "data: " + JsonSerializer.Serialize(evt, KernelJsonContext.Default.MistyBerrySdkAiCliTurnEvent) + "\n\n",
                        token).ConfigureAwait(false);
                    await ctx.Response.Body.FlushAsync(token).ConfigureAwait(false);
                },
                ct,
                cleanroomMcpFactory, control).ConfigureAwait(false);
            return Results.Empty;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            recordStatus = "failed";
            recordError = "cancelled";
            return Results.Empty;
        }
        catch (Exception ex)
        {
            recordStatus = "failed";
            recordError = AiFailureCode(ex, ct.IsCancellationRequested);
            logger.LogWarning("AI CLI failed for {AppId} with {Engine}: {FailureCode} after {DurationMs} ms",
                identity.AppId, prepared.Engine, recordError, sw.ElapsedMilliseconds);
            terminal = new MistyBerrySdkAiCliTurnEvent("error", Content: ex is TimeoutException ? "timeout" : "cli_failed", Done: true);
            return Results.Empty;
        }
        finally
        {
            if (gate.InvocationId is null)
            {
                try
                {
                    await aiCli.RecordInvocationAsync(
                        caller.AccountId,
                        scene,
                        prepared.Engine,
                        prepared.Model,
                        summary?.PromptTokens ?? Math.Max(1, input.Prompt.Length / 4),
                        summary?.CompletionTokens ?? 0,
                        summary?.DurationMs ?? sw.ElapsedMilliseconds,
                        recordStatus,
                        recordError,
                        CancellationToken.None, terminal?.CostDecimal).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    terminal = new MistyBerrySdkAiCliTurnEvent("error", Content: "ledger_unavailable", Done: true);
                }
            }

            await FinishAiBudgetAsync(gate, recordError, sw.ElapsedMilliseconds).ConfigureAwait(false);
            if (terminal is not null && !ct.IsCancellationRequested)
            {
                try
                {
                    await ctx.Response.WriteAsync(
                        "data: " + JsonSerializer.Serialize(terminal, KernelJsonContext.Default.MistyBerrySdkAiCliTurnEvent) + "\n\n", ct);
                    await ctx.Response.Body.FlushAsync(ct);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
                {
                }
            }
        }
    }

    /// <summary>
    /// 查询账号级 CLI 扩展清单
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>扩展列表</returns>
    private async Task<IResult> ListAiCliExtensionsAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        if (aiCli is null)
        {
            return Error(ctx, 503, "sdk_failed");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkAiCliExtensionsRequest).ConfigureAwait(false);
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        if (caller is not { AccountId: > 0 } || ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
            (input.Kind == "mcp" && !await HasCapabilityAsync(identity.AppId, "mcp.invoke", ctx.RequestAborted)))
        {
            return Error(ctx, 403, "capability_denied");
        }
        var result = await aiCli.ListExtensionsAsync(
            caller.AccountId,
            caller.LinuxUid,
            caller.SudoActive == true,
            input.Engine,
            input.Kind,
            input.WorkingDirectory,
            ctx.RequestAborted).ConfigureAwait(false);
        var mapped = new MistyBerrySdkAiCliExtensionsResponse(
            result.Engine,
            result.Kind,
            result.Items.Select(item => new MistyBerrySdkAiCliExtensionItem(
                item.Name,
                item.Transport,
                item.Enabled,
                item.Manageable,
                item.Lifecycle,
                item.Hook is null
                    ? null
                    : new MistyBerrySdkAiCliHookInfo(
                        item.Hook.EventName,
                        item.Hook.HandlerType,
                        item.Hook.Source,
                        item.Hook.TrustStatus,
                        item.Hook.Managed,
                        item.Hook.DisplayOrder))).ToArray());
        return Results.Json(mapped, Sdk.MistyBerrySdkAiCliExtensionsResponse);
    }

    /// <summary>
    /// 通过两阶段确认切换账号级 CLI 扩展启停状态
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>确认码或完成状态</returns>
    private async Task<IResult> ChangeAiCliExtensionAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        if (aiCli is null)
        {
            return Error(ctx, 503, "sdk_failed");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkAiCliExtensionChangeRequest).ConfigureAwait(false);
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        if (caller is not { AccountId: > 0 } || ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
            (input.Kind == "mcp" && !await HasCapabilityAsync(identity.AppId, "mcp.invoke", ctx.RequestAborted)))
        {
            return Error(ctx, 403, "capability_denied");
        }
        var result = await aiCli.ChangeExtensionAsync(
            caller.AccountId,
            caller.LinuxUid,
            caller.SudoActive == true,
            input.Engine,
            input.Kind,
            new MistyBerry.Kernel.Contracts.AiCliExtensionChangeRequest(input.Name, input.Enabled, input.ReviewId),
            ctx.RequestAborted).ConfigureAwait(false);
        return Results.Json(
            new MistyBerrySdkAiCliExtensionChangeResponse(result.Engine, result.Kind, result.Name, result.Enabled, result.ReviewId),
            Sdk.MistyBerrySdkAiCliExtensionChangeResponse);
    }

    /// <summary>
    /// 将应用运行的 CLI 轮次上报至系统 AI 账本
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>无内容响应</returns>
    private async Task<IResult> RecordAiCliInvocationAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        if (aiCli is null)
        {
            return Error(ctx, 503, "sdk_failed");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkAiCliInvocationRecordRequest).ConfigureAwait(false);
        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        await aiCli.RecordInvocationAsync(
            accountId,
            string.IsNullOrWhiteSpace(input.Scene) ? identity.AppId : input.Scene,
            input.Engine,
            input.Model,
            input.PromptTokens,
            input.CompletionTokens,
            input.DurationMs,
            input.Status,
            input.ErrorMessage,
            ctx.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// 在常见可执行路径中探测 CLI 引擎位置与版本号
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="displayName">展示名称</param>
    /// <param name="binaryName">可执行文件名</param>
    /// <param name="ct">取消信号</param>
    /// <returns>探测到的引擎信息</returns>
    private static MistyBerrySdkAiCliEngineInfo ProbeCliEngine(string engine, string displayName, string binaryName, CancellationToken ct)
    {
        var searchDirs = new[]
        {
            "/usr/local/bin",
            "/usr/bin",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/bin"),
        };
        var envPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var candidates = envPath.Split(':', StringSplitOptions.RemoveEmptyEntries).Concat(searchDirs).Distinct(StringComparer.Ordinal);
        foreach (var dir in candidates)
        {
            var full = Path.Combine(dir, binaryName);
            if (!File.Exists(full))
            {
                continue;
            }

            string? version = null;
            try
            {
                var psi = new ProcessStartInfo(full)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    ArgumentList = { "--version" },
                };
                using var proc = Process.Start(psi);
                if (proc is not null && proc.WaitForExit(1500))
                {
                    version = proc.StandardOutput.ReadToEnd().Trim();
                    if (string.IsNullOrEmpty(version))
                    {
                        version = proc.StandardError.ReadToEnd().Trim();
                    }

                    if (version.Length > 80)
                    {
                        version = version[..80];
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
            }

            _ = ct;
            return new MistyBerrySdkAiCliEngineInfo(engine, displayName, true, full, version, null);
        }

        return new MistyBerrySdkAiCliEngineInfo(engine, displayName, false, null, null, $"未在宿主机找到 {binaryName} 可执行文件");
    }
}
