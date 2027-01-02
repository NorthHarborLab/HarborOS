using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace MistyBerry.Board.Server;

/// <summary>
/// 表示到期且尚未投递的单条任务提醒内部扫描记录
/// </summary>
/// <param name="TaskId">任务标识</param>
/// <param name="AccountId">所属账号标识</param>
/// <param name="WorkspaceId">所属工作空间标识</param>
/// <param name="WorkspaceName">所属工作空间名称</param>
/// <param name="Title">任务标题</param>
/// <param name="Priority">任务优先级</param>
/// <param name="DueAtMs">可选截止时间毫秒数</param>
internal sealed record FiredReminderRecord(
    string TaskId,
    long AccountId,
    string WorkspaceId,
    string WorkspaceName,
    string Title,
    string Priority,
    long? DueAtMs);

/// <summary>
/// 提供面向内核静态 MCP 网关的工作空间语义评分匹配, 快照检视, 任务检索, 幂等回执写操作及常驻提醒扫描
/// </summary>
internal sealed partial class BoardStore
{
    /// <summary>
    /// 按关键词在名称, 标签, 关联路径与语义描述上的匹配权重对账号工作空间评分排序
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="isEnglish">是否首选英文</param>
    /// <param name="request">匹配查询请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含默认空间标识与高分候选列表的响应</returns>
    public async Task<McpWorkspaceMatchResponse> MatchWorkspacesForMcpAsync(
        long accountId,
        bool isEnglish,
        McpWorkspaceMatchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureDefaultWorkspaceAsync(accountId, isEnglish, cancellationToken).ConfigureAwait(false);

        var includeArchived = request.IncludeArchived ?? false;
        var limit = Math.Clamp(request.Limit ?? 10, 1, 20);
        var allWorkspaces = await QueryWorkspaceDtosAsync(accountId, cancellationToken).ConfigureAwait(false);
        var defaultId = allWorkspaces.FirstOrDefault(static w => w.IsDefault)?.Id ?? allWorkspaces[0].Id;

        var allSections = await _db.QueryListAsync(
            """
            SELECT workspace_id, id, name, bound_status
            FROM board_sections
            WHERE account_id = $account
            ORDER BY sort_order ASC, created_at_ms ASC;
            """,
            static r => (
                WorkspaceId: r.GetString(0),
                Brief: new McpSectionBriefDto(r.GetString(1), r.GetString(2), r.GetNullableString(3))),
            p => p.AddWithValue("$account", accountId),
            cancellationToken).ConfigureAwait(false);

        var sectionsByWs = allSections
            .GroupBy(static s => s.WorkspaceId, StringComparer.Ordinal)
            .ToDictionary(
                static g => g.Key,
                static g => g.Select(static x => x.Brief).ToArray(),
                StringComparer.Ordinal);

        var candidates = allWorkspaces
            .Where(w => includeArchived || string.Equals(w.Status, "active", StringComparison.Ordinal))
            .ToArray();

        var rawQuery = (request.Query ?? string.Empty).Trim();
        var tokens = TokenizeSearchQuery(rawQuery);
        var recencyOrderedIds = candidates
            .OrderByDescending(static w => w.UpdatedAtMs)
            .Select(static w => w.Id)
            .ToArray();

        var scored = new List<McpWorkspaceMatchItemDto>(candidates.Length);
        foreach (var ws in candidates)
        {
            var recencyRank = Array.IndexOf(recencyOrderedIds, ws.Id);
            var recencyBoost = recencyRank switch
            {
                0 => 3,
                1 => 2,
                2 => 1,
                _ => 0,
            };

            int score;
            string reason;
            if (tokens.Length == 0)
            {
                score = (ws.IsDefault ? 15 : 10) + recencyBoost;
                reason = ws.IsDefault ? "default_inbox" : "recent_workspace";
            }
            else
            {
                var nameHits = 0;
                var tagHits = 0;
                var pathHits = 0;
                var descHits = 0;
                var exactName = string.Equals(ws.Name, rawQuery, StringComparison.OrdinalIgnoreCase);

                foreach (var token in tokens)
                {
                    if (ws.Name.Contains(token, StringComparison.OrdinalIgnoreCase))
                    {
                        nameHits++;
                    }

                    if (ws.Tags.Any(t => t.Contains(token, StringComparison.OrdinalIgnoreCase)))
                    {
                        tagHits++;
                    }

                    if ((!string.IsNullOrEmpty(ws.LinkedPath) && ws.LinkedPath.Contains(token, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(ws.LinkedUrl) && ws.LinkedUrl.Contains(token, StringComparison.OrdinalIgnoreCase)))
                    {
                        pathHits++;
                    }

                    if (ws.Description.Contains(token, StringComparison.OrdinalIgnoreCase))
                    {
                        descHits++;
                    }
                }

                var keywordScore = (exactName ? 12 : 0) + (nameHits * 10) + (tagHits * 8) + (pathHits * 6) + (descHits * 5);
                if (keywordScore == 0 && !ws.IsDefault)
                {
                    continue;
                }

                var reasons = new List<string>(4);
                if (nameHits > 0)
                {
                    reasons.Add("name");
                }

                if (tagHits > 0)
                {
                    reasons.Add("tags");
                }

                if (pathHits > 0)
                {
                    reasons.Add("linkedPath");
                }

                if (descHits > 0)
                {
                    reasons.Add("description");
                }

                if (keywordScore > 0)
                {
                    score = keywordScore + recencyBoost + (ws.IsDefault ? 2 : 0);
                    reason = "matched:" + string.Join(",", reasons);
                }
                else
                {
                    score = 1 + recencyBoost;
                    reason = "fallback:default_workspace";
                }
            }

            scored.Add(new McpWorkspaceMatchItemDto(
                ws.Id,
                ws.Name,
                ws.Description,
                ws.Status,
                ws.IsDefault,
                ws.Tags,
                ws.LinkedPath,
                ws.LinkedUrl,
                score,
                reason,
                ws.ActiveTaskCount,
                sectionsByWs.GetValueOrDefault(ws.Id) ?? [],
                ws.UpdatedAtMs));
        }

        var finalMatches = scored
            .OrderByDescending(static m => m.Score)
            .ThenByDescending(static m => m.IsDefault)
            .ThenByDescending(static m => m.UpdatedAtMs)
            .Take(limit)
            .ToArray();

        return new McpWorkspaceMatchResponse(defaultId, finalMatches);
    }

    /// <summary>
    /// 读取指定工作空间的泳道计数, 各状态分布, 便签, 连线与近期至多 50 条任务供 MCP 检视
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">目标工作空间标识 (支持 default)</param>
    /// <param name="isEnglish">是否首选英文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>受控 MCP 工作空间检视摘要</returns>
    public async Task<McpWorkspaceInspectResponse> InspectWorkspaceForMcpAsync(
        long accountId,
        string workspaceId,
        bool isEnglish,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await GetWorkspaceSnapshotAsync(accountId, workspaceId, isEnglish, cancellationToken)
            .ConfigureAwait(false);

        var sections = snapshot.Sections
            .Select(static s => new McpInspectSectionDto(s.Id, s.Name, s.BoundStatus, s.Color, s.TaskCount))
            .ToArray();

        var todo = 0;
        var inProgress = 0;
        var blocked = 0;
        var done = 0;
        var cancelled = 0;
        foreach (var task in snapshot.Tasks)
        {
            switch (task.Status)
            {
                case "todo":
                    todo++;
                    break;
                case "in_progress":
                    inProgress++;
                    break;
                case "blocked":
                    blocked++;
                    break;
                case "done":
                    done++;
                    break;
                case "cancelled":
                    cancelled++;
                    break;
            }
        }

        var counts = new McpStatusCountsDto
        {
            Todo = todo,
            InProgress = inProgress,
            Blocked = blocked,
            Done = done,
            Cancelled = cancelled,
        };

        var notes = snapshot.Notes
            .OrderByDescending(static n => n.UpdatedAtMs)
            .Take(30)
            .Select(static n => new McpNoteBriefDto(n.Id, n.Text, n.UpdatedAtMs))
            .ToArray();

        var recentTasks = snapshot.Tasks
            .OrderByDescending(static t => t.UpdatedAtMs)
            .Take(50)
            .Select(ToMcpTaskItem)
            .ToArray();

        var edges = snapshot.Edges
            .Take(100)
            .Select(static e => new McpEdgeBriefDto(e.Id, e.FromTaskId, e.ToTaskId, e.Kind))
            .ToArray();

        return new McpWorkspaceInspectResponse(snapshot.Workspace, sections, counts, notes, recentTasks, edges);
    }

    /// <summary>
    /// 按工作空间, 关键词, 状态或优先级检索当前账号的白板任务及图片时间元数据摘要
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="isEnglish">是否首选英文</param>
    /// <param name="request">检索过滤条件</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>命中任务总数与当前分页任务列表</returns>
    public async Task<McpTaskSearchResponse> SearchTasksForMcpAsync(
        long accountId,
        bool isEnglish,
        McpTaskSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureDefaultWorkspaceAsync(accountId, isEnglish, cancellationToken).ConfigureAwait(false);

        string? filterWorkspaceId = null;
        if (!string.IsNullOrWhiteSpace(request.WorkspaceId))
        {
            filterWorkspaceId = await ResolveWorkspaceIdAsync(accountId, request.WorkspaceId, cancellationToken)
                .ConfigureAwait(false);
        }

        var filterStatus = !string.IsNullOrWhiteSpace(request.Status) ? NormalizeTaskStatus(request.Status) : null;
        var filterPriority = !string.IsNullOrWhiteSpace(request.Priority) ? NormalizeTaskPriority(request.Priority) : null;
        var limit = Math.Clamp(request.Limit ?? 25, 1, 50);
        var tokens = TokenizeSearchQuery(request.Query);

        var rows = await _db.QueryListAsync(
            """
            SELECT id, account_id, workspace_id, section_id, title, description, status, priority, tags_json, checklist_json,
                   x, y, width, height, color, start_at_ms, due_at_ms, remind_at_ms, reminder_fired_at_ms, estimated_minutes,
                   completed_at_ms, linked_path, linked_url, created_by, updated_by, revision, created_at_ms, updated_at_ms, sort_order
            FROM board_tasks
            WHERE account_id = $account
              AND ($ws IS NULL OR workspace_id = $ws)
              AND ($status IS NULL OR status = $status)
              AND ($prio IS NULL OR priority = $prio)
            ORDER BY updated_at_ms DESC;
            """,
            MapTaskRow,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", (object?)filterWorkspaceId ?? DBNull.Value);
                p.AddWithValue("$status", (object?)filterStatus ?? DBNull.Value);
                p.AddWithValue("$prio", (object?)filterPriority ?? DBNull.Value);
            },
            cancellationToken).ConfigureAwait(false);

        var (sectionsByWorkspace, sectionsById) = await QueryAccountSectionMapsAsync(accountId, cancellationToken)
            .ConfigureAwait(false);
        var imagesByTask = await QueryImagesByAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        var matched = new List<McpTaskItemDto>();
        foreach (var row in rows)
        {
            var wsSections = sectionsByWorkspace.GetValueOrDefault(row.WorkspaceId) ?? [];
            var owningSection = ResolveTaskSection(row, wsSections, sectionsById);
            var fullDto = ToTaskDto(row, owningSection, imagesByTask.GetValueOrDefault(row.Id) ?? []);
            if (tokens.Length > 0 && !TaskMatchesTokens(fullDto, tokens))
            {
                continue;
            }

            matched.Add(ToMcpTaskItem(fullDto));
        }

        return new McpTaskSearchResponse(matched.Count, matched.Take(limit).ToArray());
    }

    /// <summary>
    /// 按 (account_id, operation_id) 幂等创建带默认状态泳道的个人白板工作空间并持久化操作回执
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="isEnglish">是否首选英文</param>
    /// <param name="request">MCP 创建工作空间请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>幂等创建工作空间响应</returns>
    public async Task<McpCreateWorkspaceResponse> CreateWorkspaceForMcpAsync(
        long accountId,
        bool isEnglish,
        McpCreateWorkspaceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var operationId = NormalizeEntityId(request.OperationId, "operationId");
        var callerAppId = NormalizeCallerAppId(request.CallerAppId);
        var actor = "mcp:" + callerAppId;
        var digest = ComputeOperationDigest("workspaces.create", request.Name, request.Description, request.TagsCsv, request.LinkedPath, request.LinkedUrl);

        var replay = await TryGetMcpReceiptAsync(
            accountId,
            operationId,
            "workspaces.create",
            digest,
            BoardJsonContext.Default.McpCreateWorkspaceResponse,
            cancellationToken).ConfigureAwait(false);
        if (replay is not null)
        {
            return replay with { Created = false };
        }

        var snapshot = await CreateWorkspaceAsync(
            accountId,
            actor,
            isEnglish,
            new CreateWorkspaceRequest(
                request.Name,
                request.Description,
                ParseCsvTags(request.TagsCsv),
                request.LinkedPath,
                request.LinkedUrl,
                CreateDefaultSwimlanes: true),
            cancellationToken).ConfigureAwait(false);

        var response = new McpCreateWorkspaceResponse(operationId, true, snapshot.Workspace, snapshot.Sections);
        await SaveMcpReceiptAsync(
            accountId,
            operationId,
            callerAppId,
            "workspaces.create",
            digest,
            response,
            BoardJsonContext.Default.McpCreateWorkspaceResponse,
            cancellationToken).ConfigureAwait(false);
        return response;
    }

    /// <summary>
    /// 按 (account_id, operation_id) 幂等创建白板任务卡片, 自动排布至匹配状态泳道并可选建立前置依赖连线
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="isEnglish">是否首选英文</param>
    /// <param name="request">MCP 创建任务请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>幂等创建任务响应</returns>
    public async Task<McpCreateTaskResponse> CreateTaskForMcpAsync(
        long accountId,
        bool isEnglish,
        McpCreateTaskRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var operationId = NormalizeEntityId(request.OperationId, "operationId");
        var callerAppId = NormalizeCallerAppId(request.CallerAppId);
        var actor = "mcp:" + callerAppId;
        var digest = request.TargetIndex.HasValue || request.SortOrder.HasValue
            ? ComputeOperationDigest(
                "tasks.create",
                request.WorkspaceId,
                request.Title,
                request.Description,
                request.SectionId,
                request.Status,
                request.Priority,
                request.TagsCsv,
                request.ChecklistLines,
                request.StartAtMs?.ToString(),
                request.DueAtMs?.ToString(),
                request.RemindAtMs?.ToString(),
                request.EstimatedMinutes?.ToString(),
                request.DependsOnTaskId,
                request.LinkedPath,
                request.LinkedUrl,
                request.TargetIndex?.ToString(),
                request.SortOrder?.ToString())
            : ComputeOperationDigest(
                "tasks.create",
                request.WorkspaceId,
                request.Title,
                request.Description,
                request.SectionId,
                request.Status,
                request.Priority,
                request.TagsCsv,
                request.ChecklistLines,
                request.StartAtMs?.ToString(),
                request.DueAtMs?.ToString(),
                request.RemindAtMs?.ToString(),
                request.EstimatedMinutes?.ToString(),
                request.DependsOnTaskId,
                request.LinkedPath,
                request.LinkedUrl);

        var replay = await TryGetMcpReceiptAsync(
            accountId,
            operationId,
            "tasks.create",
            digest,
            BoardJsonContext.Default.McpCreateTaskResponse,
            cancellationToken).ConfigureAwait(false);
        if (replay is not null)
        {
            return replay with { Created = false };
        }

        await EnsureDefaultWorkspaceAsync(accountId, isEnglish, cancellationToken).ConfigureAwait(false);
        var resolvedWsId = await ResolveWorkspaceIdAsync(accountId, request.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(request.DependsOnTaskId))
        {
            var depId = NormalizeEntityId(request.DependsOnTaskId, "dependsOnTaskId");
            var depExists = await _db.QueryScalarInt64Async(
                "SELECT count(*) FROM board_tasks WHERE id = $id AND workspace_id = $ws AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", depId);
                    p.AddWithValue("$ws", resolvedWsId);
                    p.AddWithValue("$account", accountId);
                },
                cancellationToken).ConfigureAwait(false);
            if (depExists == 0)
            {
                throw TaskNotFound();
            }
        }

        var created = await CreateTaskAsync(
            accountId,
            resolvedWsId,
            actor,
            new CreateTaskRequest(
                request.Title,
                request.Description,
                request.SectionId,
                request.Status,
                request.Priority,
                ParseCsvTags(request.TagsCsv),
                ParseChecklistLines(request.ChecklistLines),
                request.StartAtMs,
                request.DueAtMs,
                request.RemindAtMs,
                request.EstimatedMinutes,
                LinkedPath: request.LinkedPath,
                LinkedUrl: request.LinkedUrl,
                TargetIndex: request.TargetIndex,
                SortOrder: request.SortOrder),
            cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(request.DependsOnTaskId))
        {
            var depId = NormalizeEntityId(request.DependsOnTaskId, "dependsOnTaskId");
            _ = await CreateEdgeAsync(
                accountId,
                resolvedWsId,
                actor,
                new CreateEdgeRequest(depId, created.Task.Id, "depends_on"),
                cancellationToken).ConfigureAwait(false);
        }

        var response = new McpCreateTaskResponse(operationId, true, ToMcpTaskItem(created.Task));
        await SaveMcpReceiptAsync(
            accountId,
            operationId,
            callerAppId,
            "tasks.create",
            digest,
            response,
            BoardJsonContext.Default.McpCreateTaskResponse,
            cancellationToken).ConfigureAwait(false);
        return response;
    }

    /// <summary>
    /// 按 (account_id, operation_id) 与乐观锁版本号幂等更新白板任务并联动迁移状态泳道
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="taskId">目标任务标识</param>
    /// <param name="request">MCP 更新任务请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>幂等更新任务响应</returns>
    public async Task<McpUpdateTaskResponse> UpdateTaskForMcpAsync(
        long accountId,
        string taskId,
        McpUpdateTaskRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var trimmedTaskId = NormalizeEntityId(taskId, "taskId");
        var operationId = NormalizeEntityId(request.OperationId, "operationId");
        var callerAppId = NormalizeCallerAppId(request.CallerAppId);
        var actor = "mcp:" + callerAppId;
        var digest = request.TargetIndex.HasValue || request.SortOrder.HasValue
            ? ComputeOperationDigest(
                "tasks.update",
                trimmedTaskId,
                request.ExpectedRevision.ToString(),
                request.Title,
                request.Description,
                request.SectionId,
                request.Status,
                request.Priority,
                request.TagsCsv,
                request.ChecklistLines,
                request.StartAtMs?.ToString(),
                request.DueAtMs?.ToString(),
                request.RemindAtMs?.ToString(),
                request.EstimatedMinutes?.ToString(),
                request.TargetIndex?.ToString(),
                request.SortOrder?.ToString())
            : ComputeOperationDigest(
                "tasks.update",
                trimmedTaskId,
                request.ExpectedRevision.ToString(),
                request.Title,
                request.Description,
                request.SectionId,
                request.Status,
                request.Priority,
                request.TagsCsv,
                request.ChecklistLines,
                request.StartAtMs?.ToString(),
                request.DueAtMs?.ToString(),
                request.RemindAtMs?.ToString(),
                request.EstimatedMinutes?.ToString());

        var replay = await TryGetMcpReceiptAsync(
            accountId,
            operationId,
            "tasks.update",
            digest,
            BoardJsonContext.Default.McpUpdateTaskResponse,
            cancellationToken).ConfigureAwait(false);
        if (replay is not null)
        {
            return replay;
        }

        var updated = await UpdateTaskAsync(
            accountId,
            trimmedTaskId,
            actor,
            new UpdateTaskRequest(
                ExpectedRevision: request.ExpectedRevision,
                Title: request.Title,
                Description: request.Description,
                SectionId: request.SectionId,
                UpdateSectionId: request.SectionId is not null,
                Status: request.Status,
                Priority: request.Priority,
                Tags: request.TagsCsv is not null ? ParseCsvTags(request.TagsCsv) : null,
                Checklist: request.ChecklistLines is not null ? ParseChecklistLines(request.ChecklistLines) : null,
                StartAtMs: request.StartAtMs,
                UpdateStartAt: request.StartAtMs.HasValue,
                DueAtMs: request.DueAtMs,
                UpdateDueAt: request.DueAtMs.HasValue,
                RemindAtMs: request.RemindAtMs,
                UpdateRemindAt: request.RemindAtMs.HasValue,
                EstimatedMinutes: request.EstimatedMinutes,
                UpdateEstimatedMinutes: request.EstimatedMinutes.HasValue,
                TargetIndex: request.TargetIndex,
                SortOrder: request.SortOrder),
            cancellationToken).ConfigureAwait(false);

        var response = new McpUpdateTaskResponse(operationId, true, ToMcpTaskItem(updated.Task));
        await SaveMcpReceiptAsync(
            accountId,
            operationId,
            callerAppId,
            "tasks.update",
            digest,
            response,
            BoardJsonContext.Default.McpUpdateTaskResponse,
            cancellationToken).ConfigureAwait(false);
        return response;
    }

    /// <summary>
    /// 按 (account_id, operation_id) 幂等添加或解除同一工作空间内的任务依赖或关联连线
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="isEnglish">是否首选英文</param>
    /// <param name="request">MCP 连线变更请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>幂等连线变更响应</returns>
    public async Task<McpEdgeMutationResponse> MutateEdgeForMcpAsync(
        long accountId,
        bool isEnglish,
        McpEdgeMutationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var operationId = NormalizeEntityId(request.OperationId, "operationId");
        var callerAppId = NormalizeCallerAppId(request.CallerAppId);
        var actor = "mcp:" + callerAppId;
        var action = string.IsNullOrWhiteSpace(request.Action)
            ? "add"
            : request.Action.Trim().ToLowerInvariant();
        if (action is not ("add" or "remove"))
        {
            throw new BoardApiException(
                StatusCodes.Status400BadRequest,
                "invalid_edge_action",
                "连线操作仅支持 add 或 remove",
                "Edge action must be add or remove");
        }

        var kind = NormalizeEdgeKind(request.Kind);
        var fromId = NormalizeEntityId(request.FromTaskId, "fromTaskId");
        var toId = NormalizeEntityId(request.ToTaskId, "toTaskId");
        var digest = ComputeOperationDigest("edges.mutate", request.WorkspaceId, fromId, toId, kind, action);

        var replay = await TryGetMcpReceiptAsync(
            accountId,
            operationId,
            "edges.mutate",
            digest,
            BoardJsonContext.Default.McpEdgeMutationResponse,
            cancellationToken).ConfigureAwait(false);
        if (replay is not null)
        {
            return replay;
        }

        await EnsureDefaultWorkspaceAsync(accountId, isEnglish, cancellationToken).ConfigureAwait(false);
        var resolvedWs = await ResolveWorkspaceIdAsync(accountId, request.WorkspaceId, cancellationToken)
            .ConfigureAwait(false);
        var now = NowMs();

        McpEdgeMutationResponse response;
        if (string.Equals(action, "add", StringComparison.Ordinal))
        {
            var edge = await CreateEdgeAsync(
                accountId,
                resolvedWs,
                actor,
                new CreateEdgeRequest(fromId, toId, kind),
                cancellationToken).ConfigureAwait(false);
            response = new McpEdgeMutationResponse(operationId, "add", edge.Id, resolvedWs, fromId, toId, kind, edge.UpdatedAtMs);
        }
        else
        {
            var removedId = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
            {
                var existingEdgeId = await tx.QueryScalarStringAsync(
                    """
                    SELECT id FROM board_edges
                    WHERE account_id = $account AND workspace_id = $ws AND from_task_id = $fromId AND to_task_id = $toId AND kind = $kind;
                    """,
                    p =>
                    {
                        p.AddWithValue("$account", accountId);
                        p.AddWithValue("$ws", resolvedWs);
                        p.AddWithValue("$fromId", fromId);
                        p.AddWithValue("$toId", toId);
                        p.AddWithValue("$kind", kind);
                    },
                    ct).ConfigureAwait(false);

                if (existingEdgeId is not null)
                {
                    await tx.ExecuteAsync(
                        "DELETE FROM board_edges WHERE id = $id AND account_id = $account;",
                        p =>
                        {
                            p.AddWithValue("$id", existingEdgeId);
                            p.AddWithValue("$account", accountId);
                        },
                        ct).ConfigureAwait(false);
                    await TouchWorkspaceInTxAsync(tx, accountId, resolvedWs, now, ct).ConfigureAwait(false);
                }

                return existingEdgeId;
            }, cancellationToken).ConfigureAwait(false);

            if (removedId is not null)
            {
                Broadcast(accountId, resolvedWs, "edge", removedId, "deleted", now);
            }

            response = new McpEdgeMutationResponse(operationId, "remove", removedId ?? string.Empty, resolvedWs, fromId, toId, kind, now);
        }

        await SaveMcpReceiptAsync(
            accountId,
            operationId,
            callerAppId,
            "edges.mutate",
            digest,
            response,
            BoardJsonContext.Default.McpEdgeMutationResponse,
            cancellationToken).ConfigureAwait(false);
        return response;
    }

    /// <summary>
    /// 扫描全部账号下到期未触发且未完成取消的任务提醒, 原子标记已触发时间戳并推送 SSE 更新
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>本次扫描中实际认领触发的提醒记录列表</returns>
    public async Task<IReadOnlyList<FiredReminderRecord>> ClaimDueRemindersAsync(
        CancellationToken cancellationToken = default)
    {
        var now = NowMs();
        var candidates = await _db.QueryListAsync(
            """
            SELECT t.id, t.account_id, t.workspace_id, w.name, t.title, t.priority, t.due_at_ms
            FROM board_tasks t
            JOIN board_workspaces w ON w.id = t.workspace_id AND w.account_id = t.account_id
            WHERE t.remind_at_ms IS NOT NULL
              AND t.remind_at_ms <= $now
              AND t.reminder_fired_at_ms IS NULL
              AND t.status NOT IN ('done', 'cancelled')
            ORDER BY t.remind_at_ms ASC
            LIMIT 32;
            """,
            static r => new FiredReminderRecord(
                r.GetString(0),
                r.GetInt64(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetNullableInt64(6)),
            p => p.AddWithValue("$now", now),
            cancellationToken).ConfigureAwait(false);

        if (candidates.Count == 0)
        {
            return [];
        }

        var claimed = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var fired = new List<FiredReminderRecord>(candidates.Count);
            foreach (var item in candidates)
            {
                var rows = await tx.ExecuteAsync(
                    """
                    UPDATE board_tasks
                    SET reminder_fired_at_ms = $now,
                        revision = revision + 1,
                        updated_at_ms = $now
                    WHERE id = $id
                      AND account_id = $account
                      AND reminder_fired_at_ms IS NULL
                      AND status NOT IN ('done', 'cancelled');
                    """,
                    p =>
                    {
                        p.AddWithValue("$now", now);
                        p.AddWithValue("$id", item.TaskId);
                        p.AddWithValue("$account", item.AccountId);
                    },
                    ct).ConfigureAwait(false);
                if (rows == 1)
                {
                    fired.Add(item);
                }
            }

            return fired;
        }, cancellationToken).ConfigureAwait(false);

        foreach (var item in claimed)
        {
            Broadcast(item.AccountId, item.WorkspaceId, "task", item.TaskId, "reminder_fired", now);
        }

        return claimed;
    }

    /// <summary>
    /// 按账号与操作编号查询幂等回执, 若操作编号已存在但参数摘要不同则抛出 409 冲突
    /// </summary>
    /// <typeparam name="TResponse">响应契约类型</typeparam>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="operationId">幂等操作标识</param>
    /// <param name="expectedAction">期望的工具动作名</param>
    /// <param name="expectedDigest">当前请求参数 SHA-256 摘要</param>
    /// <param name="typeInfo">源生成 JSON 类型元数据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>命中既有回执时返回反序列化结果, 未命中返回空值</returns>
    private async Task<TResponse?> TryGetMcpReceiptAsync<TResponse>(
        long accountId,
        string operationId,
        string expectedAction,
        string expectedDigest,
        JsonTypeInfo<TResponse> typeInfo,
        CancellationToken cancellationToken)
        where TResponse : class
    {
        var row = await _db.QuerySingleOrDefaultAsync(
            """
            SELECT tool_action, request_digest, response_json
            FROM mcp_operation_receipts
            WHERE account_id = $account AND operation_id = $op;
            """,
            static r => (Action: r.GetString(0), Digest: r.GetString(1), Json: r.GetString(2)),
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$op", operationId);
            },
            cancellationToken).ConfigureAwait(false);

        if (row.Action is null)
        {
            return null;
        }

        if (!string.Equals(row.Action, expectedAction, StringComparison.Ordinal) ||
            !string.Equals(row.Digest, expectedDigest, StringComparison.Ordinal))
        {
            throw new BoardApiException(
                StatusCodes.Status409Conflict,
                "operation_conflict",
                "同一幂等 operationId 不能用于不同操作或不同请求参数",
                "Idempotent operationId cannot be reused with different action or parameters");
        }

        return JsonSerializer.Deserialize(row.Json, typeInfo);
    }

    /// <summary>
    /// 持久化 MCP 写操作的幂等回执快照以便网络重试时安全重放
    /// </summary>
    /// <typeparam name="TResponse">响应契约类型</typeparam>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="operationId">幂等操作标识</param>
    /// <param name="callerAppId">调用方应用标识</param>
    /// <param name="toolAction">工具动作名</param>
    /// <param name="requestDigest">请求参数摘要</param>
    /// <param name="response">待保存的响应对象</param>
    /// <param name="typeInfo">源生成 JSON 类型元数据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>保存完成任务</returns>
    private Task SaveMcpReceiptAsync<TResponse>(
        long accountId,
        string operationId,
        string callerAppId,
        string toolAction,
        string requestDigest,
        TResponse response,
        JsonTypeInfo<TResponse> typeInfo,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(response, typeInfo);
        var now = NowMs();
        return _db.ExecuteWriteAsync(
            """
            INSERT INTO mcp_operation_receipts (
                account_id, operation_id, caller_app_id, tool_action, request_digest, response_json, created_at_ms
            ) VALUES (
                $account, $op, $app, $action, $digest, $json, $now
            )
            ON CONFLICT(account_id, operation_id) DO NOTHING;
            """,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$op", operationId);
                p.AddWithValue("$app", callerAppId);
                p.AddWithValue("$action", toolAction);
                p.AddWithValue("$digest", requestDigest);
                p.AddWithValue("$json", json);
                p.AddWithValue("$now", now);
            },
            cancellationToken);
    }

    /// <summary>
    /// 将完整任务 DTO 投影为面向受控 MCP 输出的精简任务摘要对象
    /// </summary>
    /// <param name="task">完整任务 DTO</param>
    /// <returns>MCP 任务摘要 DTO</returns>
    private static McpTaskItemDto ToMcpTaskItem(BoardTaskDto task) =>
        new(
            task.Id,
            task.WorkspaceId,
            task.SectionId,
            task.SortOrder,
            task.Title,
            task.Description,
            task.Status,
            task.Priority,
            task.Tags,
            task.ChecklistCount,
            task.ChecklistDoneCount,
            task.ImageCount,
            task.Images.Select(static img => new McpTaskImageBriefDto(
                img.Id,
                img.FileName,
                img.MimeType,
                img.SizeBytes,
                img.Caption)).ToArray(),
            task.StartAtMs,
            task.DueAtMs,
            task.RemindAtMs,
            task.EstimatedMinutes,
            task.CompletedAtMs,
            task.LinkedPath,
            task.LinkedUrl,
            task.CreatedBy,
            task.UpdatedBy,
            task.Revision,
            task.UpdatedAtMs);

    /// <summary>
    /// 将检索查询词拆分为去重词元列表并保留整词匹配能力
    /// </summary>
    /// <param name="rawQuery">原始查询文本</param>
    /// <returns>非空词元数组</returns>
    private static string[] TokenizeSearchQuery(string? rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return [];
        }

        var trimmed = rawQuery.Trim();
        var parts = trimmed
            .Split([' ', '\t', '\r', '\n', ',', ';', '/', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();

        if (parts.Count > 1 && !parts.Contains(trimmed, StringComparer.OrdinalIgnoreCase) && trimmed.Length <= 64)
        {
            parts.Insert(0, trimmed);
        }

        return parts.ToArray();
    }

    /// <summary>
    /// 判断任务标题, 描述, 标签, 检查项或关联上下文是否命中查询词元交集
    /// </summary>
    /// <param name="task">待检查任务</param>
    /// <param name="tokens">查询词元数组</param>
    /// <returns>命中时返回 true</returns>
    private static bool TaskMatchesTokens(BoardTaskDto task, string[] tokens)
    {
        // 若存在单条首项为含空格完整短语而后续为拆分词元, 按拆分词元全部命中或完整短语命中判定
        var atomicTokens = tokens.Length > 1 && tokens[0].Contains(' ', StringComparison.Ordinal)
            ? tokens[1..]
            : tokens;

        foreach (var token in atomicTokens)
        {
            var matched =
                task.Title.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                task.Description.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                task.Tags.Any(t => t.Contains(token, StringComparison.OrdinalIgnoreCase)) ||
                task.Checklist.Any(c => c.Text.Contains(token, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(task.LinkedPath) && task.LinkedPath.Contains(token, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(task.LinkedUrl) && task.LinkedUrl.Contains(token, StringComparison.OrdinalIgnoreCase));
            if (!matched)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 将逗号分隔的标签字符串解析为标签数组
    /// </summary>
    /// <param name="tagsCsv">逗号分隔标签输入</param>
    /// <returns>去重清洗后的标签数组</returns>
    private static string[] ParseCsvTags(string? tagsCsv)
    {
        if (string.IsNullOrWhiteSpace(tagsCsv))
        {
            return [];
        }

        return NormalizeTags(tagsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// 将按换行分隔的检查项文本解析为结构化检查项输入数组 (识别 Markdown 复选前缀)
    /// </summary>
    /// <param name="checklistLines">换行分隔的检查项多行文本</param>
    /// <returns>检查项输入数组</returns>
    private static ChecklistItemInputDto[] ParseChecklistLines(string? checklistLines)
    {
        if (string.IsNullOrWhiteSpace(checklistLines))
        {
            return [];
        }

        var lines = checklistLines.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var list = new List<ChecklistItemInputDto>();
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var done = false;
            if (line.StartsWith("- [x]", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("* [x]", StringComparison.OrdinalIgnoreCase))
            {
                done = true;
                line = line[5..].Trim();
            }
            else if (line.StartsWith("- [ ]", StringComparison.Ordinal) ||
                     line.StartsWith("* [ ]", StringComparison.Ordinal))
            {
                line = line[5..].Trim();
            }
            else if (line.StartsWith("[x]", StringComparison.OrdinalIgnoreCase))
            {
                done = true;
                line = line[3..].Trim();
            }
            else if (line.StartsWith("[ ]", StringComparison.Ordinal))
            {
                line = line[3..].Trim();
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) ||
                     line.StartsWith("* ", StringComparison.Ordinal))
            {
                line = line[2..].Trim();
            }

            if (line.Length > 0)
            {
                list.Add(new ChecklistItemInputDto(Text: line, Done: done));
            }
        }

        return list.ToArray();
    }

    /// <summary>
    /// 清洗并校验 MCP 调用方应用标识令牌
    /// </summary>
    /// <param name="rawCallerAppId">传入的调用应用 ID</param>
    /// <returns>安全应用标识</returns>
    private static string NormalizeCallerAppId(string? rawCallerAppId)
    {
        var trimmed = (rawCallerAppId ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return "kernel-mcp";
        }

        if (trimmed.Length > 64 || !trimmed.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new BoardApiException(
                StatusCodes.Status400BadRequest,
                "invalid_caller_app_id",
                "调用应用标识格式无效",
                "Invalid callerAppId format");
        }

        return trimmed;
    }

    /// <summary>
    /// 按字段顺序计算幂等操作参数的 SHA-256 小写十六进制摘要
    /// </summary>
    /// <param name="parts">参与摘要计算的字段序列</param>
    /// <returns>64 位小写十六进制 SHA-256 摘要</returns>
    private static string ComputeOperationDigest(params string?[] parts)
    {
        var sb = new StringBuilder();
        foreach (var part in parts)
        {
            if (part is null)
            {
                sb.Append("<null>\x1f");
            }
            else
            {
                sb.Append(part.Length).Append(':').Append(part).Append('\x1f');
            }
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
}
