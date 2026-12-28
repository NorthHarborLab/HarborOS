using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Harbor.Agent.Server;

/// <summary>
/// 在应用私库隔离每个前台账号的只读任务及回执
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 按账号和请求号管理可中止的前台 SDK 操作
    /// </summary>
    private static readonly ConcurrentDictionary<(string, string), CancellationTokenSource> ActiveRequests = new();

    /// <summary>
    /// 返回唯一的小写请求号格式
    /// </summary>
    /// <param name="value">调用方生成的随机请求号</param>
    /// <returns>规范化的请求号</returns>
    private static string RequestId(string value) =>
        Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty ? id.ToString("N") : throw new ArgumentException();

    /// <summary>
    /// 每次交付前重新确认工作区仍属于当前账号, 失权时不返回历史摘要
    /// </summary>
    /// <param name="id">工作区标识</param>
    /// <param name="token">本次复核的取消信号</param>
    /// <returns>当前授权下的工作区, 无授权时为空</returns>
    private async Task<HarborSdkSharedWorkspace?> ReceiptWorkspaceAsync(string id, CancellationToken token)
    {
        var workspaces = await sdk.ListSharedWorkspacesAsync(token);
        return workspaces.Items.FirstOrDefault(w => w.Id == id && w.OwnerAccountId == owner);
    }

    /// <summary>
    /// 首次提交和同号重放按同一终态映射错误, 查询回执仍可读取固定原因
    /// </summary>
    /// <param name="reason">已持久化的失败原因</param>
    /// <returns>不包含路径, 票据和原始查询的响应错误</returns>
    private static HarborSdkException ReceiptFailure(string reason) => reason switch
    {
        "denied" => new(403, "access_denied", "Access denied"),
        "not_found" => new(404, "not_found", "Item not found"),
        "invalid_request" => new(400, "invalid_request", "Check request parameters"),
        "timeout" => new(504, "timeout", "Request timed out"),
        "server_restarted" => new(409, "state_changed", "Check the request receipt"),
        _ => new(503, "unavailable", "Request unavailable")
    };

    /// <summary>
    /// 按白名单交付任务回执, 过期或失权后不再保留短期引用与状态摘要
    /// </summary>
    /// <param name="record">账号下的任务快照</param>
    /// <param name="submission">是否为首次提交或同号重放</param>
    /// <param name="workspaceVerified">本次执行是否在提交终态前刚复核过工作区</param>
    /// <returns>当前账号可见的回执字段</returns>
    private async Task<JsonObject> PublicReceiptAsync(JsonObject record, bool submission, bool workspaceVerified = false)
    {
        if (submission && record.Str("status") == "failed")
        {
            throw ReceiptFailure(record.Str("reason"));
        }

        var visible = new JsonObject();
        foreach (var name in new[] { "id", "tool", "status", "createdAt", "finishedAt", "reason", "expiresAtMs" })
        {
            if (record[name] is { } value)
            {
                visible[name] = value.DeepClone();
            }
        }
        if (record.Str("status") != "succeeded")
        {
            return visible;
        }

        var expiry = record["expiresAtMs"]?.GetValue<long>() ?? 0;
        var media = record.Str("tool") == "media.search";
        var result = media ? "reference" : "summary";
        var allowed = media || workspaceVerified;
        if (!allowed && expiry > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() &&
            record["workspace"] is JsonValue id && record["workspaceCreated"] is JsonValue created)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                var workspace = await ReceiptWorkspaceAsync(id.GetValue<string>(), timeout.Token);
                allowed = workspace != null && workspace.CreatedAtMs == created.GetValue<long>();
            }
            catch (HarborSdkException ex) when (ex.StatusCode is 401 or 403 or 404)
            {
                allowed = false;
            }
        }
        var expired = expiry <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!expired && allowed && record[result] is { } data)
        {
            visible[result] = data.DeepClone();
        }
        else
        {
            if (record[result] != null)
            {
                db.DiscardOperationResult(owner, record.Need("id"));
            }
            if (submission)
            {
                throw expired ? new HarborSdkException(409, "state_changed", "Result expired") : ReceiptFailure("denied");
            }
        }
        return visible;
    }

    /// <summary>
    /// 读取终态或原子取消尚在运行的任务, 已终止任务不再改变
    /// </summary>
    /// <param name="id">客户端请求号</param>
    /// <param name="cancel">是否请求取消</param>
    /// <returns>当前账号的回执</returns>
    internal Task<JsonObject> ReceiptAsync(string id, bool cancel)
    {
        id = RequestId(id);
        var record = cancel ? CompleteRequest(id, "cancelled", "user_cancelled", null) : Get("operation", id);
        if (cancel && record.Str("status") == "cancelled" && ActiveRequests.TryGetValue((owner, id), out var handle))
        {
            try
            {
                handle.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 任务已退出并释放了句柄, 数据库终态不受影响
            }
        }

        return PublicReceiptAsync(record, false);
    }

    /// <summary>
    /// 只允许首个终态写入, 迟到的回调不得覆盖已取消的记录
    /// </summary>
    /// <param name="id">请求号</param>
    /// <param name="status">终态</param>
    /// <param name="reason">固定失败原因</param>
    /// <param name="result">可选的脱敏结果</param>
    /// <returns>事务确定的唯一终态</returns>
    private JsonObject CompleteRequest(string id, string status, string? reason, JsonObject? result) => db.Atomic(() =>
    {
        var row = Get("operation", id);
        if (row.Str("status") != "running")
        {
            return row;
        }

        row["status"] = status;
        row["finishedAt"] = Now;
        if (reason != null)
        {
            row["reason"] = reason;
        }

        if (result != null)
        {
            foreach (var field in result)
            {
                row[field.Key] = field.Value?.DeepClone();
            }
        }

        return db.Save(owner, "operation", id, row);
    });

    /// <summary>
    /// 固定请求参数并按账号去重, 断线后不再申请第二张票
    /// </summary>
    /// <param name="tool">服务端路由固定的操作名</param>
    /// <param name="input">显式用户输入和请求号</param>
    /// <returns>唯一回执</returns>
    internal async Task<JsonObject> ExecuteRequest(string tool, JsonObject input)
    {
        var id = RequestId(input.Need("requestId"));
        input["requestId"] = id;
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Encode(
            new JsonObject(input.OrderBy(k => k.Key, StringComparer.Ordinal)
                .Select(k => KeyValuePair.Create(k.Key, k.Value?.DeepClone())))))));
        var existing = db.Atomic(() =>
        {
            if (db.Find(owner, "operation", id) is { } row)
            {
                if (row.Str("tool") != tool || row.Str("digest") != digest)
                {
                    throw new HarborSdkException(409, "state_changed", "Request changed");
                }

                return row;
            }

            db.Save(owner, "operation", id, new JsonObject
            {
                ["id"] = id, ["tool"] = tool, ["digest"] = digest, ["status"] = "running", ["createdAt"] = Now
            });
            return null;
        });
        if (existing != null)
        {
            return await PublicReceiptAsync(existing, true);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        ActiveRequests[(owner, id)] = timeout;
        JsonObject terminal;
        try
        {
            if (Get("operation", id).Str("status") != "running")
            {
                return await ReceiptAsync(id, false);
            }

            var result = tool == "media.search"
                ? await SearchPhotosAsync(input, id, timeout.Token)
                : await InspectWorkspace(tool, input, timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            terminal = CompleteRequest(id, "succeeded", null, result);
        }
        catch (OperationCanceledException)
        {
            terminal = CompleteRequest(id, ct.IsCancellationRequested ? "cancelled" : "failed",
                ct.IsCancellationRequested ? "disconnected" : "timeout", null);
        }
        catch (Exception ex)
        {
            var reason = ex switch
            {
                HarborSdkException { StatusCode: 401 or 403 } or UnauthorizedAccessException => "denied",
                HarborSdkException { StatusCode: 404 } or KeyNotFoundException => "not_found",
                HarborSdkException { StatusCode: 400 } or ArgumentException => "invalid_request",
                _ => "unavailable"
            };
            terminal = CompleteRequest(id, "failed", reason, null);
        }
        finally
        {
            ActiveRequests.TryRemove((owner, id), out _);
        }
        return await PublicReceiptAsync(terminal, true, workspaceVerified: tool != "media.search");
    }

    /// <summary>
    /// 仅检查本账号工作区中的文件位置或会话状态, 不读取文件和会话内容
    /// </summary>
    /// <param name="tool">受支持的只读操作</param>
    /// <param name="input">待核对的工作区和目标</param>
    /// <param name="token">可取消的超时令牌</param>
    /// <returns>限时有效的状态摘要</returns>
    private async Task<JsonObject> InspectWorkspace(string tool, JsonObject input, CancellationToken token)
    {
        if (input.Count != 3)
        {
            throw new ArgumentException();
        }

        var workspace = input.Need("workspaceId");
        var grant = await ReceiptWorkspaceAsync(workspace, token) ?? throw new KeyNotFoundException();

        string summary;
        if (tool == "file.locate")
        {
            var path = Relative(input.Need("relativePath"));
            var tree = await sdk.GetSharedWorkspaceTreeAsync(workspace, Path.GetDirectoryName(path) ?? "", false, token);
            var item = tree.Items.FirstOrDefault(f => f.RelativePath == path) ?? throw new KeyNotFoundException();
            summary = item.IsDirectory ? "directory" : "file";
        }
        else
        {
            var session = Get("session", input.Need("sessionId"));
            if (session.Str("workspaceId") != workspace)
            {
                throw new KeyNotFoundException();
            }

            summary = session.Need("status");
        }

        var current = await ReceiptWorkspaceAsync(workspace, token);
        if (current == null || current.CreatedAtMs != grant.CreatedAtMs)
        {
            throw new UnauthorizedAccessException();
        }
        return new JsonObject
        {
            ["workspace"] = grant.Id, ["workspaceCreated"] = grant.CreatedAtMs,
            ["summary"] = summary, ["expiresAtMs"] = DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeMilliseconds()
        };
    }
}
