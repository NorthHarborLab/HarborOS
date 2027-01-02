using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 绑定经静态 MCP 网关鉴权后的个人白板受控调用元数据, 阻断通用跨应用服务代理直接绕过票据
/// </summary>
/// <param name="Account">经核验的正整数归属账号标识</param>
/// <param name="Method">允许转发的 HTTP 方法</param>
/// <param name="SubPath">允许转发的 board-mcp 服务相对子路径</param>
internal sealed record BoardMcpDispatchBinding(long Account, string Method, string SubPath);

/// <summary>
/// 经内核服务总线向 MistyBerry Board 个人白板分发受控工作空间与任务 MCP 工具调用并执行严格白名单投影
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 提供个人白板受控任务服务的独立软件包固定标识
    /// </summary>
    private const string BoardProviderAppId = "mistyberry-board";

    /// <summary>
    /// MistyBerry Board 清单声明的跨应用受控任务服务标识
    /// </summary>
    private const string BoardMcpServiceId = "board-mcp";

    /// <summary>
    /// 调用个人白板跨应用受控任务服务所需的显式能力名称
    /// </summary>
    private const string BoardMcpCapability = "service.mistyberry-board.board-mcp";

    /// <summary>
    /// 个人白板 MCP 响应原始字节与投影后 UTF-8 字节的最大硬上限 (256 KiB)
    /// </summary>
    private const int MaxBoardMcpResponseBytes = 262144;

    /// <summary>
    /// 顶层响应对象允许向调用方透传的已知安全字段集合
    /// </summary>
    private static readonly HashSet<string> AllowedBoardTopLevelFields = new(StringComparer.Ordinal)
    {
        "defaultWorkspaceId",
        "matches",
        "workspace",
        "sections",
        "statusCounts",
        "notes",
        "recentTasks",
        "edges",
        "total",
        "tasks",
        "operationId",
        "created",
        "updated",
        "task",
        "action",
        "edgeId",
        "workspaceId",
        "fromTaskId",
        "toTaskId",
        "kind",
        "updatedAtMs",
    };

    /// <summary>
    /// 嵌套工作空间, 状态泳道, 统计计数, 便签, 任务卡片, 清单项, 图片摘要与连线对象允许保留的安全子字段集合
    /// </summary>
    private static readonly HashSet<string> AllowedBoardNestedFields = new(StringComparer.Ordinal)
    {
        "workspaceId",
        "sectionId",
        "taskId",
        "noteId",
        "edgeId",
        "imageId",
        "itemId",
        "id",
        "name",
        "title",
        "description",
        "text",
        "status",
        "boundStatus",
        "priority",
        "color",
        "isDefault",
        "tags",
        "linkedPath",
        "linkedUrl",
        "score",
        "matchReason",
        "activeTaskCount",
        "taskCount",
        "todoCount",
        "inProgressCount",
        "blockedCount",
        "doneCount",
        "cancelledCount",
        "overdueCount",
        "todo",
        "in_progress",
        "inProgress",
        "blocked",
        "done",
        "cancelled",
        "total",
        "overdue",
        "sections",
        "checklist",
        "checklistCount",
        "checklistDoneCount",
        "images",
        "imageCount",
        "fileName",
        "mimeType",
        "sizeBytes",
        "width",
        "height",
        "caption",
        "startAtMs",
        "dueAtMs",
        "remindAtMs",
        "reminderFiredAtMs",
        "estimatedMinutes",
        "completedAtMs",
        "x",
        "y",
        "sortOrder",
        "fromTaskId",
        "toTaskId",
        "kind",
        "label",
        "createdBy",
        "updatedBy",
        "revision",
        "createdAtMs",
        "updatedAtMs",
    };

    /// <summary>
    /// 限制上游白板服务响应缓冲字节数以防超长载荷撑爆内核内存, 超出硬上限时仅记录溢出标记
    /// </summary>
    private sealed class BoundedBoardReplyStream : Stream
    {
        /// <summary>
        /// 承载合法范围内上游响应字节的内部可扩展内存流
        /// </summary>
        private readonly MemoryStream inner = new(capacity: 16384);

        /// <summary>
        /// 允许写入的最大字节数上限
        /// </summary>
        private readonly int maxBytes;

        /// <summary>
        /// 是否已检测到上游写入字节超出最大上限
        /// </summary>
        public bool Overflowed { get; private set; }

        /// <summary>
        /// 已成功缓冲的响应字节长度
        /// </summary>
        public long BufferedLength => inner.Length;

        /// <summary>
        /// 指示当前流不支持读取
        /// </summary>
        public override bool CanRead => false;

        /// <summary>
        /// 指示当前流不支持定位
        /// </summary>
        public override bool CanSeek => false;

        /// <summary>
        /// 指示当前流支持受限写入
        /// </summary>
        public override bool CanWrite => true;

        /// <summary>
        /// 返回当前已缓冲字节数
        /// </summary>
        public override long Length => inner.Length;

        /// <summary>
        /// 读取当前写入偏移, 不支持外部定位修改
        /// </summary>
        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        /// <summary>
        /// 使用指定字节上限初始化有界响应接收流
        /// </summary>
        /// <param name="maxBytes">最大允许缓冲字节数</param>
        public BoundedBoardReplyStream(int maxBytes)
        {
            this.maxBytes = maxBytes;
        }

        /// <summary>
        /// 导出已缓冲的完整响应字节副本
        /// </summary>
        /// <returns>字节数组</returns>
        public byte[] ToArray() => inner.ToArray();

        /// <summary>
        /// 刷新内部缓冲流
        /// </summary>
        public override void Flush() => inner.Flush();

        /// <summary>
        /// 禁止从此只写缓冲流直接读取
        /// </summary>
        /// <param name="buffer">目标缓冲区</param>
        /// <param name="offset">起始偏移</param>
        /// <param name="count">读取长度</param>
        /// <returns>始终抛出不支持异常</returns>
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        /// <summary>
        /// 禁止随机定位
        /// </summary>
        /// <param name="offset">偏移量</param>
        /// <param name="origin">参考起点</param>
        /// <returns>始终抛出不支持异常</returns>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <summary>
        /// 禁止外部直接修改流长度
        /// </summary>
        /// <param name="value">目标长度</param>
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <summary>
        /// 在字节上限内写入响应分片, 超出上限后设置溢出标记并丢弃后续字节
        /// </summary>
        /// <param name="buffer">源字节数组</param>
        /// <param name="offset">起始偏移</param>
        /// <param name="count">字节数量</param>
        public override void Write(byte[] buffer, int offset, int count)
        {
            Write(buffer.AsSpan(offset, count));
        }

        /// <summary>
        /// 在字节上限内写入只读字节跨度, 超出上限后设置溢出标记并丢弃后续字节
        /// </summary>
        /// <param name="buffer">源字节跨度</param>
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (Overflowed)
            {
                return;
            }

            if (inner.Length + buffer.Length > maxBytes)
            {
                Overflowed = true;
                return;
            }

            inner.Write(buffer);
        }

        /// <summary>
        /// 异步写入响应分片并执行相同的字节上限保护
        /// </summary>
        /// <param name="buffer">源字节内存</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>写入完成任务</returns>
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Write(buffer.Span);
            return ValueTask.CompletedTask;
        }

        /// <summary>
        /// 释放内部内存流资源
        /// </summary>
        /// <param name="disposing">是否释放托管资源</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 校验并分发个人白板全部七项静态只读与幂等写入 MCP 工具调用, 严禁任何硬删除入口
    /// </summary>
    /// <param name="ctx">当前 SDK 请求上下文</param>
    /// <param name="identity">经实例令牌认证的调用应用身份</param>
    /// <param name="call">已完成单次票据签名与参数摘要校验的工具调用对象</param>
    /// <param name="ct">异步取消令牌</param>
    /// <returns>经白名单投影且不超过 256 KiB 的 JSON 响应文本</returns>
    private async Task<string> McpBoardAsync(
        HttpContext ctx,
        MistyBerrySdkContextResponse identity,
        McpToolCall call,
        CancellationToken ct)
    {
        var caller = supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers);
        var isDelegated = ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken);
        var isReadTool = call.Name is "board.workspaces.match" or "board.workspaces.inspect" or "board.tasks.search";

        if (call.Account <= 0 ||
            caller is null ||
            caller.AccountId != call.Account ||
            (isDelegated && !isReadTool) ||
            supervisor.DevSessions.ContainsKey(BoardProviderAppId) ||
            supervisor.DevSessions.ContainsKey(identity.AppId) ||
            !await CanDispatchBoardMcpAsync(call.Account, identity.AppId, ct).ConfigureAwait(false))
        {
            throw new UnauthorizedAccessException();
        }

        if (isDelegated &&
            await FindActiveBackgroundDelegationAsync(identity.AppId, call.Account, ct).ConfigureAwait(false) is null)
        {
            throw new UnauthorizedAccessException();
        }

        string method;
        string subPath;
        byte[]? payloadBytes = null;

        switch (call.Name)
        {
            case "board.workspaces.match":
            {
                var bodyObj = new JsonObject();
                if (call.Arguments["query"] is JsonNode queryNode)
                {
                    bodyObj["query"] = NormalizeBoardSingleLineText(queryNode.GetValue<string>(), 200, "query");
                }

                if (call.Arguments["includeArchived"] is JsonNode archivedNode)
                {
                    var includeArchived = ReadBoardInteger(archivedNode, 0, 1, "includeArchived");
                    bodyObj["includeArchived"] = (int)includeArchived;
                }

                if (call.Arguments["limit"] is JsonNode limitNode)
                {
                    var limit = ReadBoardInteger(limitNode, 1, 20, "limit");
                    bodyObj["limit"] = (int)limit;
                }

                method = "POST";
                subPath = "workspaces/match";
                payloadBytes = Encoding.UTF8.GetBytes(bodyObj.ToJsonString());
                break;
            }
            case "board.workspaces.inspect":
            {
                var workspaceId = NormalizeBoardSafeId(call.Arguments["workspaceId"]?.GetValue<string>(), 64, "workspaceId");
                method = "GET";
                subPath = $"workspaces/{workspaceId}";
                break;
            }
            case "board.tasks.search":
            {
                var bodyObj = new JsonObject();
                if (call.Arguments["workspaceId"] is JsonNode wsNode)
                {
                    bodyObj["workspaceId"] = NormalizeBoardSafeId(wsNode.GetValue<string>(), 64, "workspaceId");
                }

                if (call.Arguments["query"] is JsonNode queryNode)
                {
                    bodyObj["query"] = NormalizeBoardSingleLineText(queryNode.GetValue<string>(), 200, "query");
                }

                if (call.Arguments["status"] is JsonNode statusNode)
                {
                    bodyObj["status"] = NormalizeBoardTaskStatus(statusNode.GetValue<string>());
                }

                if (call.Arguments["priority"] is JsonNode priorityNode)
                {
                    bodyObj["priority"] = NormalizeBoardTaskPriority(priorityNode.GetValue<string>());
                }

                if (call.Arguments["limit"] is JsonNode limitNode)
                {
                    var limit = ReadBoardInteger(limitNode, 1, 50, "limit");
                    bodyObj["limit"] = (int)limit;
                }

                method = "POST";
                subPath = "tasks/search";
                payloadBytes = Encoding.UTF8.GetBytes(bodyObj.ToJsonString());
                break;
            }
            case "board.workspaces.create":
            {
                var operationId = NormalizeBoardOperationId(call.Arguments["operationId"]?.GetValue<string>());
                var name = NormalizeBoardSingleLineText(call.Arguments["name"]?.GetValue<string>(), 80, "name");
                var bodyObj = new JsonObject
                {
                    ["operationId"] = operationId,
                    ["callerAppId"] = identity.AppId,
                    ["batchId"] = call.BatchId,
                    ["name"] = name,
                };
                if (call.Arguments["description"] is JsonNode descNode)
                {
                    bodyObj["description"] = NormalizeBoardMultilineText(descNode.GetValue<string>(), 1000, "description");
                }

                if (call.Arguments["tagsCsv"] is JsonNode tagsNode)
                {
                    bodyObj["tagsCsv"] = NormalizeBoardSingleLineText(tagsNode.GetValue<string>(), 240, "tagsCsv");
                }

                if (call.Arguments["linkedPath"] is JsonNode pathNode)
                {
                    bodyObj["linkedPath"] = NormalizeBoardSingleLineText(pathNode.GetValue<string>(), 512, "linkedPath");
                }

                if (call.Arguments["linkedUrl"] is JsonNode urlNode)
                {
                    bodyObj["linkedUrl"] = NormalizeBoardLinkedUrl(urlNode.GetValue<string>());
                }

                method = "POST";
                subPath = "workspaces";
                payloadBytes = Encoding.UTF8.GetBytes(bodyObj.ToJsonString());
                break;
            }
            case "board.tasks.create":
            {
                var operationId = NormalizeBoardOperationId(call.Arguments["operationId"]?.GetValue<string>());
                var workspaceId = NormalizeBoardSafeId(call.Arguments["workspaceId"]?.GetValue<string>(), 64, "workspaceId");
                var title = NormalizeBoardSingleLineText(call.Arguments["title"]?.GetValue<string>(), 200, "title");
                var bodyObj = new JsonObject
                {
                    ["operationId"] = operationId,
                    ["callerAppId"] = identity.AppId,
                    ["batchId"] = call.BatchId,
                    ["workspaceId"] = workspaceId,
                    ["title"] = title,
                };
                AppendOptionalBoardTaskFields(call.Arguments, bodyObj, minEstimatedMinutes: 1);
                if (call.Arguments["dependsOnTaskId"] is JsonNode depNode)
                {
                    bodyObj["dependsOnTaskId"] = NormalizeBoardSafeId(depNode.GetValue<string>(), 64, "dependsOnTaskId");
                }

                if (call.Arguments["linkedPath"] is JsonNode pathNode)
                {
                    bodyObj["linkedPath"] = NormalizeBoardSingleLineText(pathNode.GetValue<string>(), 512, "linkedPath");
                }

                if (call.Arguments["linkedUrl"] is JsonNode urlNode)
                {
                    bodyObj["linkedUrl"] = NormalizeBoardLinkedUrl(urlNode.GetValue<string>());
                }

                method = "POST";
                subPath = "tasks";
                payloadBytes = Encoding.UTF8.GetBytes(bodyObj.ToJsonString());
                break;
            }
            case "board.tasks.update":
            {
                var operationId = NormalizeBoardOperationId(call.Arguments["operationId"]?.GetValue<string>());
                var taskId = NormalizeBoardSafeId(call.Arguments["taskId"]?.GetValue<string>(), 64, "taskId");
                var expectedRevision = ReadBoardInteger(call.Arguments["expectedRevision"], 1, long.MaxValue, "expectedRevision");
                var bodyObj = new JsonObject
                {
                    ["operationId"] = operationId,
                    ["callerAppId"] = identity.AppId,
                    ["batchId"] = call.BatchId,
                    ["expectedRevision"] = expectedRevision,
                };
                if (call.Arguments["title"] is JsonNode titleNode)
                {
                    bodyObj["title"] = NormalizeBoardSingleLineText(titleNode.GetValue<string>(), 200, "title");
                }

                AppendOptionalBoardTaskFields(call.Arguments, bodyObj, minEstimatedMinutes: 0);
                method = "POST";
                subPath = $"tasks/{taskId}/update";
                payloadBytes = Encoding.UTF8.GetBytes(bodyObj.ToJsonString());
                break;
            }
            case "board.tasks.link":
            {
                var operationId = NormalizeBoardOperationId(call.Arguments["operationId"]?.GetValue<string>());
                var workspaceId = NormalizeBoardSafeId(call.Arguments["workspaceId"]?.GetValue<string>(), 64, "workspaceId");
                var fromTaskId = NormalizeBoardSafeId(call.Arguments["fromTaskId"]?.GetValue<string>(), 64, "fromTaskId");
                var toTaskId = NormalizeBoardSafeId(call.Arguments["toTaskId"]?.GetValue<string>(), 64, "toTaskId");
                if (string.Equals(fromTaskId, toTaskId, StringComparison.Ordinal))
                {
                    throw new ArgumentException("fromTaskId and toTaskId must be distinct.");
                }

                var kind = call.Arguments["kind"]?.GetValue<string>()?.Trim() ?? string.Empty;
                if (kind is not ("depends_on" or "relates_to"))
                {
                    throw new ArgumentException("Invalid board task link kind.");
                }

                var action = "add";
                if (call.Arguments["action"] is JsonNode actionNode)
                {
                    action = actionNode.GetValue<string>().Trim();
                    if (action is not ("add" or "remove"))
                    {
                        throw new ArgumentException("Invalid board task link action.");
                    }
                }

                var bodyObj = new JsonObject
                {
                    ["operationId"] = operationId,
                    ["callerAppId"] = identity.AppId,
                    ["batchId"] = call.BatchId,
                    ["workspaceId"] = workspaceId,
                    ["fromTaskId"] = fromTaskId,
                    ["toTaskId"] = toTaskId,
                    ["kind"] = kind,
                    ["action"] = action,
                };
                method = "POST";
                subPath = "edges";
                payloadBytes = Encoding.UTF8.GetBytes(bodyObj.ToJsonString());
                break;
            }
            default:
                throw new UnauthorizedAccessException();
        }

        using var reqStream = payloadBytes is null ? Stream.Null : new MemoryStream(payloadBytes, writable: false);
        using var reply = new BoundedBoardReplyStream(MaxBoardMcpResponseBytes);
        var proxy = new DefaultHttpContext
        {
            RequestServices = ctx.RequestServices,
            RequestAborted = ct,
        };
        proxy.Features.Set(new BoardMcpDispatchBinding(call.Account, method, subPath));
        proxy.Request.Method = method;
        proxy.Request.Body = reqStream;
        if (payloadBytes is not null)
        {
            proxy.Request.ContentType = "application/json";
            proxy.Request.ContentLength = payloadBytes.Length;
        }

        if (ctx.Request.Headers.TryGetValue(MistyBerryAppHost.HeaderTraceId, out var trace))
        {
            proxy.Request.Headers[MistyBerryAppHost.HeaderTraceId] = trace;
        }

        if (ctx.Request.Headers.TryGetValue(MistyBerryAppHost.HeaderDelegatedTaskToken, out var delegated))
        {
            proxy.Request.Headers[MistyBerryAppHost.HeaderDelegatedTaskToken] = delegated;
        }

        if (ctx.Request.Headers.AcceptLanguage.Count > 0)
        {
            proxy.Request.Headers.AcceptLanguage = ctx.Request.Headers.AcceptLanguage;
        }

        proxy.Request.RouteValues["targetAppId"] = BoardProviderAppId;
        proxy.Request.RouteValues["serviceId"] = BoardMcpServiceId;
        proxy.Request.RouteValues["subPath"] = subPath;
        proxy.Response.Body = reply;

        var proxyResult = await ProxyAppServiceAsync(proxy, identity).ConfigureAwait(false);
        if (proxyResult is IStatusCodeHttpResult { StatusCode: { } earlyStatus })
        {
            proxy.Response.StatusCode = earlyStatus;
        }

        if (supervisor.DevSessions.ContainsKey(BoardProviderAppId) ||
            supervisor.DevSessions.ContainsKey(identity.AppId) ||
            !await CanDispatchBoardMcpAsync(call.Account, identity.AppId, ct).ConfigureAwait(false))
        {
            throw new UnauthorizedAccessException();
        }

        if (isDelegated &&
            await FindActiveBackgroundDelegationAsync(identity.AppId, call.Account, ct).ConfigureAwait(false) is null)
        {
            throw new UnauthorizedAccessException();
        }

        if (proxy.Response.StatusCode is not (200 or 201))
        {
            throw proxy.Response.StatusCode switch
            {
                401 or 403 => new UnauthorizedAccessException(),
                404 => new KeyNotFoundException("MistyBerry Board target resource was not found."),
                400 or 409 => new ArgumentException("MistyBerry Board MCP service rejected the request."),
                502 or 503 or 504 => new HttpRequestException("MistyBerry Board MCP service is unavailable."),
                _ => new InvalidOperationException("MistyBerry Board MCP service failed."),
            };
        }

        if (reply.Overflowed || reply.BufferedLength <= 0 || reply.BufferedLength > MaxBoardMcpResponseBytes)
        {
            throw new InvalidDataException("MistyBerry Board MCP response size is invalid.");
        }

        JsonObject responseObj;
        try
        {
            responseObj = JsonNode.Parse(reply.ToArray()) as JsonObject
                ?? throw new InvalidDataException("MistyBerry Board MCP response must be a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("MistyBerry Board MCP response is not valid JSON.", ex);
        }

        var projected = ProjectBoardMcpResponse(responseObj);
        var projectedText = projected.ToJsonString();
        if (Encoding.UTF8.GetByteCount(projectedText) > MaxBoardMcpResponseBytes)
        {
            throw new InvalidDataException("Projected MistyBerry Board MCP response exceeds 256 KiB.");
        }

        return projectedText;
    }

    /// <summary>
    /// 填充白板任务创建与更新共用的可选描述, 泳道, 状态, 优先级, 标签, 清单与时间字段
    /// </summary>
    /// <param name="args">已通过目录校验的调用参数</param>
    /// <param name="target">待转发的请求 JSON 对象</param>
    /// <param name="minEstimatedMinutes">预计分钟数允许的最小值</param>
    private static void AppendOptionalBoardTaskFields(JsonObject args, JsonObject target, long minEstimatedMinutes)
    {
        if (args["description"] is JsonNode descNode)
        {
            target["description"] = NormalizeBoardMultilineText(descNode.GetValue<string>(), 6000, "description");
        }

        if (args["sectionId"] is JsonNode sectionNode)
        {
            target["sectionId"] = NormalizeBoardSafeId(sectionNode.GetValue<string>(), 64, "sectionId");
        }

        if (args["status"] is JsonNode statusNode)
        {
            target["status"] = NormalizeBoardTaskStatus(statusNode.GetValue<string>());
        }

        if (args["priority"] is JsonNode priorityNode)
        {
            target["priority"] = NormalizeBoardTaskPriority(priorityNode.GetValue<string>());
        }

        if (args["tagsCsv"] is JsonNode tagsNode)
        {
            target["tagsCsv"] = NormalizeBoardSingleLineText(tagsNode.GetValue<string>(), 240, "tagsCsv");
        }

        if (args["checklistLines"] is JsonNode checklistNode)
        {
            target["checklistLines"] = NormalizeBoardMultilineText(checklistNode.GetValue<string>(), 4000, "checklistLines");
        }

        if (args["startAtMs"] is JsonNode startNode)
        {
            target["startAtMs"] = ReadBoardInteger(startNode, 0, long.MaxValue, "startAtMs");
        }

        if (args["dueAtMs"] is JsonNode dueNode)
        {
            target["dueAtMs"] = ReadBoardInteger(dueNode, 0, long.MaxValue, "dueAtMs");
        }

        if (args["remindAtMs"] is JsonNode remindNode)
        {
            target["remindAtMs"] = ReadBoardInteger(remindNode, 0, long.MaxValue, "remindAtMs");
        }

        if (args["estimatedMinutes"] is JsonNode estNode)
        {
            var minutes = ReadBoardInteger(estNode, minEstimatedMinutes, 100000, "estimatedMinutes");
            target["estimatedMinutes"] = (int)minutes;
        }
    }

    /// <summary>
    /// 对个人白板服务返回的顶层 JSON 对象执行严格字段白名单投影并裁剪未知属性
    /// </summary>
    /// <param name="response">上游服务返回的原始 JSON 对象</param>
    /// <returns>仅包含已知安全字段与有界子节点的 JSON 对象</returns>
    internal static JsonObject ProjectBoardMcpResponse(JsonObject response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var projected = new JsonObject();
        foreach (var pair in response)
        {
            if (!AllowedBoardTopLevelFields.Contains(pair.Key))
            {
                continue;
            }

            if (TryProjectBoardNode(pair.Value, depth: 1, maxArrayItems: 256, out var sanitized))
            {
                projected[pair.Key] = sanitized;
            }
        }

        return projected;
    }

    /// <summary>
    /// 递归按白名单与嵌套深度上限净化白板响应子节点, 过滤未知私有属性与超长数组
    /// </summary>
    /// <param name="node">待投影的原始子节点</param>
    /// <param name="depth">当前递归深度</param>
    /// <param name="maxArrayItems">当前层数组允许保留的最大元素数</param>
    /// <param name="projected">净化后的安全节点</param>
    /// <returns>节点类型合法且可保留时返回 true</returns>
    private static bool TryProjectBoardNode(JsonNode? node, int depth, int maxArrayItems, out JsonNode? projected)
    {
        if (node is null)
        {
            projected = null;
            return true;
        }

        if (depth > 5)
        {
            projected = null;
            return false;
        }

        if (node is JsonValue scalar)
        {
            projected = scalar.DeepClone();
            return true;
        }

        if (node is JsonArray arr)
        {
            var cleanArray = new JsonArray();
            var limit = Math.Min(arr.Count, maxArrayItems);
            for (var i = 0; i < limit; i++)
            {
                if (TryProjectBoardNode(arr[i], depth + 1, maxArrayItems: 128, out var cleanItem))
                {
                    cleanArray.Add(cleanItem);
                }
            }

            projected = cleanArray;
            return true;
        }

        if (node is JsonObject obj)
        {
            var cleanObj = new JsonObject();
            foreach (var pair in obj)
            {
                if (!AllowedBoardNestedFields.Contains(pair.Key))
                {
                    continue;
                }

                if (TryProjectBoardNode(pair.Value, depth + 1, maxArrayItems: 128, out var cleanChild))
                {
                    cleanObj[pair.Key] = cleanChild;
                }
            }

            projected = cleanObj;
            return true;
        }

        projected = null;
        return false;
    }

    /// <summary>
    /// 校验 32 位小写十六进制幂等操作号
    /// </summary>
    /// <param name="raw">原始操作号文本</param>
    /// <returns>合法的 32 位小写十六进制操作号</returns>
    private static string NormalizeBoardOperationId(string? raw)
    {
        var opId = raw?.Trim() ?? string.Empty;
        if (opId.Length != 32 || !opId.All(char.IsAsciiHexDigitLower))
        {
            throw new ArgumentException("Invalid operationId.");
        }

        return opId;
    }

    /// <summary>
    /// 校验白板工作空间, 泳道与任务编号仅含安全 ASCII 字母, 数字, 连字符或下划线以防路径穿越
    /// </summary>
    /// <param name="raw">原始标识符文本</param>
    /// <param name="maxLength">允许的最大字符长度</param>
    /// <param name="fieldName">参数字段名</param>
    /// <returns>去除两端空白后的安全标识符</returns>
    private static string NormalizeBoardSafeId(string? raw, int maxLength, string fieldName)
    {
        var id = raw?.Trim() ?? string.Empty;
        if (id.Length == 0 ||
            id.Length > maxLength ||
            id.Any(static ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_')))
        {
            throw new ArgumentException($"Invalid {fieldName}.");
        }

        return id;
    }

    /// <summary>
    /// 校验单行文本参数非空, 无控制字符且不超过最大长度
    /// </summary>
    /// <param name="raw">原始文本</param>
    /// <param name="maxLength">最大字符长度</param>
    /// <param name="fieldName">参数字段名</param>
    /// <returns>去除首尾空白后的单行文本</returns>
    private static string NormalizeBoardSingleLineText(string? raw, int maxLength, string fieldName)
    {
        var trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > maxLength || trimmed.Any(char.IsControl))
        {
            throw new ArgumentException($"Invalid {fieldName}.");
        }

        return trimmed;
    }

    /// <summary>
    /// 校验多行 Markdown 描述或清单行文本不含空字节, 不全为空白且不超过最大长度
    /// </summary>
    /// <param name="raw">原始多行文本</param>
    /// <param name="maxLength">最大字符长度</param>
    /// <param name="fieldName">参数字段名</param>
    /// <returns>校验通过的多行文本</returns>
    private static string NormalizeBoardMultilineText(string? raw, int maxLength, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > maxLength || raw.Contains('\0'))
        {
            throw new ArgumentException($"Invalid {fieldName}.");
        }

        return raw;
    }

    /// <summary>
    /// 校验白板任务状态枚举取值属于五个受控状态之一
    /// </summary>
    /// <param name="raw">原始状态文本</param>
    /// <returns>规范化后的任务状态字符串</returns>
    private static string NormalizeBoardTaskStatus(string? raw)
    {
        var status = raw?.Trim() ?? string.Empty;
        if (status is not ("todo" or "in_progress" or "blocked" or "done" or "cancelled"))
        {
            throw new ArgumentException("Invalid board task status.");
        }

        return status;
    }

    /// <summary>
    /// 校验白板任务优先级枚举取值属于四个受控等级之一
    /// </summary>
    /// <param name="raw">原始优先级文本</param>
    /// <returns>规范化后的任务优先级字符串</returns>
    private static string NormalizeBoardTaskPriority(string? raw)
    {
        var priority = raw?.Trim() ?? string.Empty;
        if (priority is not ("low" or "medium" or "high" or "urgent"))
        {
            throw new ArgumentException("Invalid board task priority.");
        }

        return priority;
    }

    /// <summary>
    /// 校验白板关联外部链接为不含用户凭据的绝对 HTTP 或 HTTPS URI
    /// </summary>
    /// <param name="raw">原始链接文本</param>
    /// <returns>校验通过的绝对 HTTP/HTTPS 链接字符串</returns>
    private static string NormalizeBoardLinkedUrl(string? raw)
    {
        var trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 ||
            trimmed.Length > 1024 ||
            trimmed.Any(char.IsControl) ||
            !Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed) ||
            parsed.Scheme is not ("http" or "https") ||
            parsed.UserInfo.Length > 0 ||
            string.IsNullOrWhiteSpace(parsed.Host))
        {
            throw new ArgumentException("Invalid linkedUrl.");
        }

        return trimmed;
    }

    /// <summary>
    /// 从 JSON 节点读取整数参数并核验取值区间, 拒绝字符串隐式转换
    /// </summary>
    /// <param name="node">待解析的 JSON 节点</param>
    /// <param name="min">闭区间最小值</param>
    /// <param name="max">闭区间最大值</param>
    /// <param name="fieldName">参数字段名</param>
    /// <returns>区间内的 64 位整数值</returns>
    private static long ReadBoardInteger(JsonNode? node, long min, long max, string fieldName)
    {
        if (node?.GetValueKind() != JsonValueKind.Number ||
            !long.TryParse(node.ToJsonString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ||
            value < min ||
            value > max)
        {
            throw new ArgumentException($"Invalid {fieldName}.");
        }

        return value;
    }

    /// <summary>
    /// 实时复核归属账号活跃状态, 调用方与 mistyberry-board 双端启用状态及用户访问权与能力授权
    /// </summary>
    /// <param name="accountId">调用归属账号编号</param>
    /// <param name="callerAppId">调用应用标识</param>
    /// <param name="ct">异步取消令牌</param>
    /// <returns>全部授权均有效时返回 true</returns>
    private async Task<bool> CanDispatchBoardMcpAsync(long accountId, string callerAppId, CancellationToken ct)
    {
        var expectedCount = string.Equals(callerAppId, BoardProviderAppId, StringComparison.Ordinal) ? 1L : 2L;
        return await coreDb.QueryScalarInt64Async("""
            SELECT count(*)
            FROM installed_apps i
            JOIN accounts a ON a.id = $account AND a.status = 'active'
            JOIN app_capability_grants g ON g.app_id = $app AND g.capability = $cap
            WHERE i.app_id IN ($app, $provider)
              AND i.enabled = 1
              AND EXISTS(SELECT 1 FROM app_capability_grants WHERE app_id = $app AND capability = 'mcp.invoke')
              AND EXISTS(SELECT 1 FROM app_capability_grants WHERE app_id = $app AND capability = 'mcp.tickets')
              AND (a.is_admin = 1 OR EXISTS(
                  SELECT 1 FROM user_app_grants u WHERE u.account_id = a.id AND u.app_id = i.app_id));
            """,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$app", callerAppId);
                p.AddWithValue("$provider", BoardProviderAppId);
                p.AddWithValue("$cap", BoardMcpCapability);
            },
            ct).ConfigureAwait(false) == expectedCount;
    }
}
