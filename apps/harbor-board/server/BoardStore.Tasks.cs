using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MistyBerry.Sqlite;

namespace MistyBerry.Board.Server;

/// <summary>
/// 管理白板任务卡片, 泳道状态双向联动自动排布, 图片二进制附件, 便签, 依赖防环连线与桌面小组件汇总
/// </summary>
internal sealed partial class BoardStore
{
    /// <summary>
    /// 默认任务卡片像素宽度 (与 320px 泳道左右各 16px 内边距精确对齐)
    /// </summary>
    private const double DefaultTaskWidth = 288;

    /// <summary>
    /// 默认任务卡片像素高度 (与 16px 垂直间距共同构成 156px 步进)
    /// </summary>
    private const double DefaultTaskHeight = 140;

    /// <summary>
    /// 归一化任务卡片宽度的最小像素下限
    /// </summary>
    private const double MinNormalizedTaskWidth = 220;

    /// <summary>
    /// 泳道标题区预留顶部像素偏移
    /// </summary>
    private const double SwimlaneHeaderOffset = 56;

    /// <summary>
    /// 泳道左右水平锁定内边距像素值
    /// </summary>
    private const double SwimlanePaddingX = 16;

    /// <summary>
    /// 泳道内相邻任务卡片垂直步进像素值
    /// </summary>
    private const double SwimlaneCardStrideY = 156;

    /// <summary>
    /// 泳道底部安全留白像素值
    /// </summary>
    private const double SwimlaneBottomPadding = 24;

    /// <summary>
    /// 创建严格归属泳道的白板任务卡片并执行状态双向联动, 完成时间维护及垂直排序序号分配
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">目标工作空间标识</param>
    /// <param name="actor">创建来源标记</param>
    /// <param name="request">创建任务请求体</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含新建任务, 可选扩容泳道及目标泳道重排任务列表的变更响应</returns>
    public async Task<TaskMutationResponse> CreateTaskAsync(
        long accountId,
        string workspaceId,
        string actor,
        CreateTaskRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var trimmedWs = NormalizeEntityId(workspaceId, "workspaceId");
        var title = ValidateRequiredText(request.Title, 200, "invalid_task_title", "任务标题长度须在 1 到 200 个字符之间", "Task title must be between 1 and 200 characters");
        var description = NormalizeMultilineText(request.Description, 10000);
        var priority = request.Priority is not null ? NormalizeTaskPriority(request.Priority) : "medium";
        var tags = NormalizeTags(request.Tags);
        var checklist = NormalizeChecklist(request.Checklist);
        var startAtMs = NormalizeOptionalTimestamp(request.StartAtMs, "startAtMs");
        var dueAtMs = NormalizeOptionalTimestamp(request.DueAtMs, "dueAtMs");
        var remindAtMs = NormalizeOptionalTimestamp(request.RemindAtMs, "remindAtMs");
        var estimatedMinutes = NormalizeOptionalEstimatedMinutes(request.EstimatedMinutes);
        var height = ClampDimension(request.Height ?? DefaultTaskHeight, 96, 1200);
        var color = NormalizeColorToken(request.Color, "neutral");
        var linkedPath = NormalizeOptionalPath(request.LinkedPath);
        var linkedUrl = NormalizeOptionalHttpUrl(request.LinkedUrl);

        if (request.X.HasValue)
        {
            _ = RoundCoord(request.X.Value);
        }

        if (request.Y.HasValue)
        {
            _ = RoundCoord(request.Y.Value);
        }

        var tagsJson = JsonSerializer.Serialize(tags, BoardJsonContext.Default.StringArray);
        var checklistJson = JsonSerializer.Serialize(checklist, BoardJsonContext.Default.ChecklistItemDtoArray);
        var taskId = NewPrefixedId("tsk_");
        var now = NowMs();

        var result = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            _ = await QueryWorkspaceRowInTxAsync(tx, accountId, trimmedWs, ct).ConfigureAwait(false)
                ?? throw WorkspaceNotFound();

            var sections = await QuerySectionsInTxAsync(tx, accountId, trimmedWs, ct).ConfigureAwait(false);
            if (sections.Count == 0 && string.IsNullOrWhiteSpace(request.SectionId))
            {
                sections.Add(await EnsureFallbackSwimlaneInTxAsync(tx, accountId, trimmedWs, now, ct).ConfigureAwait(false));
            }

            StoredSectionRow targetSection;
            string effectiveStatus;

            if (!string.IsNullOrWhiteSpace(request.SectionId))
            {
                var reqSecId = NormalizeEntityId(request.SectionId, "sectionId");
                targetSection = sections.FirstOrDefault(s => string.Equals(s.Id, reqSecId, StringComparison.Ordinal))
                                ?? throw SectionNotFound();
                // 规则 A: 放入绑定状态的泳道时自动将任务状态同步为泳道状态
                effectiveStatus = targetSection.BoundStatus is not null
                    ? targetSection.BoundStatus
                    : (request.Status is not null ? NormalizeTaskStatus(request.Status) : "todo");
            }
            else
            {
                effectiveStatus = request.Status is not null ? NormalizeTaskStatus(request.Status) : "todo";
                // 规则 B: 未显式指定泳道时自动归入匹配该状态的泳道, 无匹配状态时归入工作空间首条泳道
                targetSection = sections.FirstOrDefault(s => string.Equals(s.BoundStatus, effectiveStatus, StringComparison.Ordinal))
                                ?? sections[0];
            }

            var existingTasks = await QueryTasksInTxAsync(tx, accountId, trimmedWs, ct).ConfigureAwait(false);
            var laneSiblings = existingTasks
                .Where(t => string.Equals(t.SectionId, targetSection.Id, StringComparison.Ordinal))
                .OrderBy(static t => t.SortOrder)
                .ThenBy(static t => t.CreatedAtMs)
                .ThenBy(static t => t.Id, StringComparer.Ordinal)
                .ToList();

            var requestedIndex = request.TargetIndex ?? request.SortOrder;
            var insertIndex = requestedIndex.HasValue
                ? Math.Clamp(requestedIndex.Value, 0, laneSiblings.Count)
                : laneSiblings.Count;

            var x = ComputeNormalizedTaskX(targetSection);
            var y = ComputeNormalizedTaskY(targetSection, insertIndex);
            var width = ComputeNormalizedTaskWidth(targetSection);
            var maxBottomY = y + height;

            for (var i = 0; i < laneSiblings.Count; i++)
            {
                var sibling = laneSiblings[i];
                var siblingSort = i < insertIndex ? i : i + 1;
                var siblingY = ComputeNormalizedTaskY(targetSection, siblingSort);
                if (sibling.SortOrder != siblingSort || sibling.X != x || sibling.Y != siblingY || sibling.Width != width)
                {
                    await UpdateSiblingTaskSlotInTxAsync(tx, accountId, sibling.Id, siblingSort, x, siblingY, width, ct)
                        .ConfigureAwait(false);
                }

                var siblingBottom = siblingY + sibling.Height;
                if (siblingBottom > maxBottomY)
                {
                    maxBottomY = siblingBottom;
                }
            }

            long? completedAtMs = string.Equals(effectiveStatus, "done", StringComparison.Ordinal) ? now : null;
            var targetSectionId = targetSection.Id;

            await tx.ExecuteAsync(
                """
                INSERT INTO board_tasks (
                    id, account_id, workspace_id, section_id, title, description, status, priority,
                    tags_json, checklist_json, x, y, width, height, sort_order, color,
                    start_at_ms, due_at_ms, remind_at_ms, reminder_fired_at_ms, estimated_minutes, completed_at_ms,
                    linked_path, linked_url, created_by, updated_by, revision, created_at_ms, updated_at_ms
                ) VALUES (
                    $id, $account, $ws, $sec, $title, $desc, $status, $prio,
                    $tags, $checks, $x, $y, $w, $h, $sort, $color,
                    $start, $due, $remind, NULL, $est, $doneAt,
                    $path, $url, $actor, $actor, 1, $now, $now
                );
                """,
                p =>
                {
                    p.AddWithValue("$id", taskId);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$ws", trimmedWs);
                    p.AddWithValue("$sec", targetSectionId);
                    p.AddWithValue("$title", title);
                    p.AddWithValue("$desc", description);
                    p.AddWithValue("$status", effectiveStatus);
                    p.AddWithValue("$prio", priority);
                    p.AddWithValue("$tags", tagsJson);
                    p.AddWithValue("$checks", checklistJson);
                    p.AddWithValue("$x", x);
                    p.AddWithValue("$y", y);
                    p.AddWithValue("$w", width);
                    p.AddWithValue("$h", height);
                    p.AddWithValue("$sort", insertIndex);
                    p.AddWithValue("$color", color);
                    p.AddWithValue("$start", (object?)startAtMs ?? DBNull.Value);
                    p.AddWithValue("$due", (object?)dueAtMs ?? DBNull.Value);
                    p.AddWithValue("$remind", (object?)remindAtMs ?? DBNull.Value);
                    p.AddWithValue("$est", (object?)estimatedMinutes ?? DBNull.Value);
                    p.AddWithValue("$doneAt", (object?)completedAtMs ?? DBNull.Value);
                    p.AddWithValue("$path", (object?)linkedPath ?? DBNull.Value);
                    p.AddWithValue("$url", (object?)linkedUrl ?? DBNull.Value);
                    p.AddWithValue("$actor", actor);
                    p.AddWithValue("$now", now);
                },
                ct).ConfigureAwait(false);

            var updatedSectionDto = await ExpandSectionForBottomInTxAsync(
                    tx,
                    accountId,
                    targetSection,
                    maxBottomY,
                    laneSiblings.Count + 1,
                    now,
                    ct)
                .ConfigureAwait(false);

            await TouchWorkspaceInTxAsync(tx, accountId, trimmedWs, now, ct).ConfigureAwait(false);

            var doneChecks = checklist.Count(static c => c.Done);
            var dto = new BoardTaskDto(
                taskId,
                taskId,
                trimmedWs,
                targetSectionId,
                title,
                description,
                effectiveStatus,
                priority,
                tags,
                checklist,
                checklist.Length,
                doneChecks,
                [],
                0,
                x,
                y,
                width,
                height,
                insertIndex,
                color,
                startAtMs,
                dueAtMs,
                remindAtMs,
                null,
                estimatedMinutes,
                completedAtMs,
                linkedPath,
                linkedUrl,
                actor,
                actor,
                1,
                now,
                now);

            var imagesByTask = laneSiblings.Count > 0
                ? await QueryImagesByWorkspaceInTxAsync(tx, accountId, trimmedWs, ct).ConfigureAwait(false)
                : new Dictionary<string, TaskImageDto[]>(StringComparer.Ordinal);

            var reordered = new BoardTaskDto[laneSiblings.Count + 1];
            for (var i = 0; i < laneSiblings.Count; i++)
            {
                var siblingSort = i < insertIndex ? i : i + 1;
                var updatedSiblingRow = laneSiblings[i] with
                {
                    SortOrder = siblingSort,
                    X = x,
                    Y = ComputeNormalizedTaskY(targetSection, siblingSort),
                    Width = width,
                };
                reordered[siblingSort] = ToTaskDto(
                    updatedSiblingRow,
                    targetSection,
                    imagesByTask.GetValueOrDefault(updatedSiblingRow.Id) ?? []);
            }

            reordered[insertIndex] = dto;
            return new TaskMutationResponse(dto, updatedSectionDto, reordered);
        }, cancellationToken).ConfigureAwait(false);

        Broadcast(accountId, trimmedWs, "task", taskId, "created", now);
        return result;
    }

    /// <summary>
    /// 基于乐观锁版本号更新任务内容, 时间元数据, 泳道内垂直排序重排及跨泳道状态双向联动
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="taskId">目标任务标识</param>
    /// <param name="actor">更新来源标记</param>
    /// <param name="request">更新任务请求体</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含更新后任务, 可选扩容泳道及受影响泳道全部重排任务的响应</returns>
    public async Task<TaskMutationResponse> UpdateTaskAsync(
        long accountId,
        string taskId,
        string actor,
        UpdateTaskRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var trimmedId = NormalizeEntityId(taskId, "taskId");
        var now = NowMs();

        if (request.X.HasValue)
        {
            _ = RoundCoord(request.X.Value);
        }

        if (request.Y.HasValue)
        {
            _ = RoundCoord(request.Y.Value);
        }

        var result = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var existing = await QuerySingleTaskInTxAsync(tx, accountId, trimmedId, ct).ConfigureAwait(false)
                           ?? throw TaskNotFound();
            if (existing.Revision != request.ExpectedRevision)
            {
                throw RevisionConflict();
            }

            var sections = await QuerySectionsInTxAsync(tx, accountId, existing.WorkspaceId, ct).ConfigureAwait(false);
            if (sections.Count == 0 && string.IsNullOrWhiteSpace(request.SectionId))
            {
                sections.Add(await EnsureFallbackSwimlaneInTxAsync(tx, accountId, existing.WorkspaceId, now, ct).ConfigureAwait(false));
            }

            var sectionsById = sections.ToDictionary(static s => s.Id, StringComparer.Ordinal);
            var allTasks = await QueryTasksInTxAsync(tx, accountId, existing.WorkspaceId, ct).ConfigureAwait(false);

            var newTitle = request.Title is not null
                ? ValidateRequiredText(request.Title, 200, "invalid_task_title", "任务标题长度须在 1 到 200 个字符之间", "Task title must be between 1 and 200 characters")
                : existing.Title;
            var newDesc = request.Description is not null
                ? NormalizeMultilineText(request.Description, 10000)
                : existing.Description;
            var newPriority = request.Priority is not null
                ? NormalizeTaskPriority(request.Priority)
                : existing.Priority;
            var newTags = request.Tags is not null
                ? NormalizeTags(request.Tags)
                : ParseTagsJson(existing.TagsJson);
            var newChecklist = request.Checklist is not null
                ? NormalizeChecklist(request.Checklist)
                : ParseChecklistJson(existing.ChecklistJson);

            var newHeight = ClampDimension(request.Height ?? existing.Height, 96, 1200);
            var newColor = request.Color is not null ? NormalizeColorToken(request.Color, existing.Color) : existing.Color;

            var newStartAt = request.UpdateStartAt == true || request.StartAtMs.HasValue
                ? NormalizeOptionalTimestamp(request.StartAtMs, "startAtMs")
                : existing.StartAtMs;
            var newDueAt = request.UpdateDueAt == true || request.DueAtMs.HasValue
                ? NormalizeOptionalTimestamp(request.DueAtMs, "dueAtMs")
                : existing.DueAtMs;
            var newRemindAt = request.UpdateRemindAt == true || request.RemindAtMs.HasValue
                ? NormalizeOptionalTimestamp(request.RemindAtMs, "remindAtMs")
                : existing.RemindAtMs;
            var newEstimated = request.UpdateEstimatedMinutes == true || request.EstimatedMinutes.HasValue
                ? NormalizeOptionalEstimatedMinutes(request.EstimatedMinutes)
                : existing.EstimatedMinutes;
            var newLinkedPath = request.UpdateLinkedContext == true || request.LinkedPath is not null
                ? NormalizeOptionalPath(request.LinkedPath)
                : existing.LinkedPath;
            var newLinkedUrl = request.UpdateLinkedContext == true || request.LinkedUrl is not null
                ? NormalizeOptionalHttpUrl(request.LinkedUrl)
                : existing.LinkedUrl;

            // 提醒时间清空或调整到未来时间点时重置已触发标记
            long? newReminderFiredAt;
            if (!newRemindAt.HasValue)
            {
                newReminderFiredAt = null;
            }
            else if (newRemindAt.Value > now &&
                     (newRemindAt != existing.RemindAtMs || request.UpdateRemindAt == true))
            {
                newReminderFiredAt = null;
            }
            else
            {
                newReminderFiredAt = existing.ReminderFiredAtMs;
            }

            var currentSection = existing.SectionId is not null
                ? sectionsById.GetValueOrDefault(existing.SectionId)
                : null;
            var explicitSectionClear = request.UpdateSectionId == true && string.IsNullOrWhiteSpace(request.SectionId);
            var requestedSectionId = !string.IsNullOrWhiteSpace(request.SectionId)
                ? NormalizeEntityId(request.SectionId, "sectionId")
                : null;
            var sectionChangedByCaller = requestedSectionId is not null &&
                                         !string.Equals(requestedSectionId, currentSection?.Id, StringComparison.Ordinal);
            var requestedStatus = request.Status is not null ? NormalizeTaskStatus(request.Status) : null;
            var statusChangedByCaller = requestedStatus is not null &&
                                        !string.Equals(requestedStatus, existing.Status, StringComparison.Ordinal);

            StoredSectionRow targetSection;
            string effectiveStatus;

            if (sectionChangedByCaller)
            {
                targetSection = sectionsById.GetValueOrDefault(requestedSectionId!) ?? throw SectionNotFound();
                // 规则 A: 拖入或指派至状态绑定泳道时自动切换为该泳道对应状态
                effectiveStatus = targetSection.BoundStatus ?? requestedStatus ?? existing.Status;
            }
            else if (requestedSectionId is not null && !statusChangedByCaller)
            {
                targetSection = sectionsById.GetValueOrDefault(requestedSectionId) ?? throw SectionNotFound();
                effectiveStatus = targetSection.BoundStatus ?? requestedStatus ?? existing.Status;
            }
            else if (statusChangedByCaller)
            {
                effectiveStatus = requestedStatus!;
                if (currentSection is not null &&
                    string.Equals(currentSection.BoundStatus, effectiveStatus, StringComparison.Ordinal))
                {
                    targetSection = currentSection;
                }
                else
                {
                    // 规则 B: 状态变更且当前泳道不匹配时自动迁移至绑定新状态的泳道, 无匹配状态泳道时留在原泳道
                    var matchingSwimlane = sections.FirstOrDefault(
                        s => string.Equals(s.BoundStatus, effectiveStatus, StringComparison.Ordinal));
                    targetSection = matchingSwimlane ?? currentSection ?? sections[0];
                }
            }
            else if (explicitSectionClear)
            {
                // 严禁将任务清空脱离泳道: 保持当前泳道或吸附至匹配状态的泳道
                effectiveStatus = requestedStatus ?? existing.Status;
                targetSection = currentSection
                                ?? sections.FirstOrDefault(s => string.Equals(s.BoundStatus, effectiveStatus, StringComparison.Ordinal))
                                ?? sections[0];
            }
            else
            {
                effectiveStatus = requestedStatus ?? existing.Status;
                targetSection = currentSection
                                ?? sections.FirstOrDefault(s => string.Equals(s.BoundStatus, effectiveStatus, StringComparison.Ordinal))
                                ?? sections[0];
            }

            var isCrossSectionMove = currentSection is null ||
                                     !string.Equals(currentSection.Id, targetSection.Id, StringComparison.Ordinal);

            var destAllBefore = allTasks
                .Where(t => string.Equals(t.SectionId, targetSection.Id, StringComparison.Ordinal))
                .OrderBy(static t => t.SortOrder)
                .ThenBy(static t => t.CreatedAtMs)
                .ThenBy(static t => t.Id, StringComparer.Ordinal)
                .ToList();
            var destSiblings = destAllBefore
                .Where(t => !string.Equals(t.Id, trimmedId, StringComparison.Ordinal))
                .ToList();

            var requestedIndex = request.TargetIndex ?? request.SortOrder;
            int finalIndex;
            if (requestedIndex.HasValue)
            {
                finalIndex = Math.Clamp(requestedIndex.Value, 0, destSiblings.Count);
            }
            else if (isCrossSectionMove)
            {
                finalIndex = destSiblings.Count;
            }
            else
            {
                var currentRelativeIndex = destAllBefore.FindIndex(t => string.Equals(t.Id, trimmedId, StringComparison.Ordinal));
                finalIndex = currentRelativeIndex >= 0
                    ? Math.Clamp(currentRelativeIndex, 0, destSiblings.Count)
                    : destSiblings.Count;
            }

            var newX = ComputeNormalizedTaskX(targetSection);
            var newY = ComputeNormalizedTaskY(targetSection, finalIndex);
            var newWidth = ComputeNormalizedTaskWidth(targetSection);
            var maxDestBottomY = newY + newHeight;

            // 被动挤压或上移兄弟卡片时仅更新 sort_order 与归一化坐标, 严禁递增兄弟卡片 revision
            for (var i = 0; i < destSiblings.Count; i++)
            {
                var sibling = destSiblings[i];
                var siblingSort = i < finalIndex ? i : i + 1;
                var siblingY = ComputeNormalizedTaskY(targetSection, siblingSort);
                if (sibling.SortOrder != siblingSort || sibling.X != newX || sibling.Y != siblingY || sibling.Width != newWidth)
                {
                    await UpdateSiblingTaskSlotInTxAsync(tx, accountId, sibling.Id, siblingSort, newX, siblingY, newWidth, ct)
                        .ConfigureAwait(false);
                }

                var siblingBottom = siblingY + sibling.Height;
                if (siblingBottom > maxDestBottomY)
                {
                    maxDestBottomY = siblingBottom;
                }
            }

            List<StoredTaskRow>? compactedSourceSiblings = null;
            if (isCrossSectionMove && currentSection is not null)
            {
                var sourceSiblings = allTasks
                    .Where(t => !string.Equals(t.Id, trimmedId, StringComparison.Ordinal) &&
                                string.Equals(t.SectionId, currentSection.Id, StringComparison.Ordinal))
                    .OrderBy(static t => t.SortOrder)
                    .ThenBy(static t => t.CreatedAtMs)
                    .ThenBy(static t => t.Id, StringComparer.Ordinal)
                    .ToList();

                compactedSourceSiblings = new List<StoredTaskRow>(sourceSiblings.Count);
                var sourceX = ComputeNormalizedTaskX(currentSection);
                var sourceWidth = ComputeNormalizedTaskWidth(currentSection);
                for (var i = 0; i < sourceSiblings.Count; i++)
                {
                    var srcSibling = sourceSiblings[i];
                    var srcY = ComputeNormalizedTaskY(currentSection, i);
                    if (srcSibling.SortOrder != i || srcSibling.X != sourceX || srcSibling.Y != srcY || srcSibling.Width != sourceWidth)
                    {
                        await UpdateSiblingTaskSlotInTxAsync(tx, accountId, srcSibling.Id, i, sourceX, srcY, sourceWidth, ct)
                            .ConfigureAwait(false);
                    }

                    compactedSourceSiblings.Add(srcSibling with
                    {
                        SortOrder = i,
                        X = sourceX,
                        Y = srcY,
                        Width = sourceWidth,
                    });
                }
            }

            // 规则 C: 进入 done 设置完成时间, 离开 done 清空完成时间
            long? newCompletedAtMs = string.Equals(effectiveStatus, "done", StringComparison.Ordinal)
                ? (string.Equals(existing.Status, "done", StringComparison.Ordinal) ? (existing.CompletedAtMs ?? now) : now)
                : null;

            var newSectionId = targetSection.Id;
            var newTagsJson = JsonSerializer.Serialize(newTags, BoardJsonContext.Default.StringArray);
            var newChecklistJson = JsonSerializer.Serialize(newChecklist, BoardJsonContext.Default.ChecklistItemDtoArray);
            var newRevision = existing.Revision + 1;

            await tx.ExecuteAsync(
                """
                UPDATE board_tasks
                SET section_id = $sec,
                    title = $title,
                    description = $desc,
                    status = $status,
                    priority = $prio,
                    tags_json = $tags,
                    checklist_json = $checks,
                    x = $x,
                    y = $y,
                    width = $w,
                    height = $h,
                    sort_order = $sort,
                    color = $color,
                    start_at_ms = $start,
                    due_at_ms = $due,
                    remind_at_ms = $remind,
                    reminder_fired_at_ms = $fired,
                    estimated_minutes = $est,
                    completed_at_ms = $doneAt,
                    linked_path = $path,
                    linked_url = $url,
                    updated_by = $actor,
                    revision = $rev,
                    updated_at_ms = $now
                WHERE id = $id AND account_id = $account;
                """,
                p =>
                {
                    p.AddWithValue("$sec", newSectionId);
                    p.AddWithValue("$title", newTitle);
                    p.AddWithValue("$desc", newDesc);
                    p.AddWithValue("$status", effectiveStatus);
                    p.AddWithValue("$prio", newPriority);
                    p.AddWithValue("$tags", newTagsJson);
                    p.AddWithValue("$checks", newChecklistJson);
                    p.AddWithValue("$x", newX);
                    p.AddWithValue("$y", newY);
                    p.AddWithValue("$w", newWidth);
                    p.AddWithValue("$h", newHeight);
                    p.AddWithValue("$sort", finalIndex);
                    p.AddWithValue("$color", newColor);
                    p.AddWithValue("$start", (object?)newStartAt ?? DBNull.Value);
                    p.AddWithValue("$due", (object?)newDueAt ?? DBNull.Value);
                    p.AddWithValue("$remind", (object?)newRemindAt ?? DBNull.Value);
                    p.AddWithValue("$fired", (object?)newReminderFiredAt ?? DBNull.Value);
                    p.AddWithValue("$est", (object?)newEstimated ?? DBNull.Value);
                    p.AddWithValue("$doneAt", (object?)newCompletedAtMs ?? DBNull.Value);
                    p.AddWithValue("$path", (object?)newLinkedPath ?? DBNull.Value);
                    p.AddWithValue("$url", (object?)newLinkedUrl ?? DBNull.Value);
                    p.AddWithValue("$actor", actor);
                    p.AddWithValue("$rev", newRevision);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false);

            var updatedSectionDto = await ExpandSectionForBottomInTxAsync(
                    tx,
                    accountId,
                    targetSection,
                    maxDestBottomY,
                    destSiblings.Count + 1,
                    now,
                    ct)
                .ConfigureAwait(false);

            await TouchWorkspaceInTxAsync(tx, accountId, existing.WorkspaceId, now, ct).ConfigureAwait(false);

            var imagesByTask = await QueryImagesByWorkspaceInTxAsync(tx, accountId, existing.WorkspaceId, ct)
                .ConfigureAwait(false);
            var images = imagesByTask.GetValueOrDefault(trimmedId) ?? [];
            var dto = new BoardTaskDto(
                trimmedId,
                trimmedId,
                existing.WorkspaceId,
                newSectionId,
                newTitle,
                newDesc,
                effectiveStatus,
                newPriority,
                newTags,
                newChecklist,
                newChecklist.Length,
                newChecklist.Count(static c => c.Done),
                images,
                images.Length,
                newX,
                newY,
                newWidth,
                newHeight,
                finalIndex,
                newColor,
                newStartAt,
                newDueAt,
                newRemindAt,
                newReminderFiredAt,
                newEstimated,
                newCompletedAtMs,
                newLinkedPath,
                newLinkedUrl,
                existing.CreatedBy,
                actor,
                newRevision,
                existing.CreatedAtMs,
                now);

            var destReordered = new BoardTaskDto[destSiblings.Count + 1];
            for (var i = 0; i < destSiblings.Count; i++)
            {
                var siblingSort = i < finalIndex ? i : i + 1;
                var updatedSiblingRow = destSiblings[i] with
                {
                    SortOrder = siblingSort,
                    X = newX,
                    Y = ComputeNormalizedTaskY(targetSection, siblingSort),
                    Width = newWidth,
                };
                destReordered[siblingSort] = ToTaskDto(
                    updatedSiblingRow,
                    targetSection,
                    imagesByTask.GetValueOrDefault(updatedSiblingRow.Id) ?? []);
            }

            destReordered[finalIndex] = dto;

            BoardTaskDto[] reorderedTasks;
            if (compactedSourceSiblings is not null && currentSection is not null && compactedSourceSiblings.Count > 0)
            {
                var combined = new List<BoardTaskDto>(compactedSourceSiblings.Count + destReordered.Length);
                foreach (var srcRow in compactedSourceSiblings)
                {
                    combined.Add(ToTaskDto(
                        srcRow,
                        currentSection,
                        imagesByTask.GetValueOrDefault(srcRow.Id) ?? []));
                }

                combined.AddRange(destReordered);
                reorderedTasks = combined.ToArray();
            }
            else
            {
                reorderedTasks = destReordered;
            }

            return new TaskMutationResponse(dto, updatedSectionDto, reorderedTasks);
        }, cancellationToken).ConfigureAwait(false);

        Broadcast(accountId, result.Task.WorkspaceId, "task", trimmedId, "updated", now);
        return result;
    }

    /// <summary>
    /// 删除指定白板任务及其关联连线与磁盘图片附件文件, 并紧凑重排原泳道剩余卡片序号
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="taskId">待删除任务标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除完成任务</returns>
    public async Task DeleteTaskAsync(
        long accountId,
        string taskId,
        CancellationToken cancellationToken = default)
    {
        var trimmedId = NormalizeEntityId(taskId, "taskId");
        var now = NowMs();

        var (workspaceId, imageIds) = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var existing = await QuerySingleTaskInTxAsync(tx, accountId, trimmedId, ct).ConfigureAwait(false)
                           ?? throw TaskNotFound();
            var imgs = await tx.QueryListAsync(
                "SELECT id FROM board_task_images WHERE account_id = $account AND task_id = $task;",
                static r => r.GetString(0),
                p =>
                {
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$task", trimmedId);
                },
                ct).ConfigureAwait(false);

            await tx.ExecuteAsync(
                "DELETE FROM board_tasks WHERE id = $id AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(existing.SectionId))
            {
                var sections = await QuerySectionsInTxAsync(tx, accountId, existing.WorkspaceId, ct).ConfigureAwait(false);
                var owningSec = sections.FirstOrDefault(s => string.Equals(s.Id, existing.SectionId, StringComparison.Ordinal));
                if (owningSec is not null)
                {
                    var remainingTasks = (await QueryTasksInTxAsync(tx, accountId, existing.WorkspaceId, ct).ConfigureAwait(false))
                        .Where(t => string.Equals(t.SectionId, owningSec.Id, StringComparison.Ordinal))
                        .OrderBy(static t => t.SortOrder)
                        .ThenBy(static t => t.CreatedAtMs)
                        .ThenBy(static t => t.Id, StringComparer.Ordinal)
                        .ToList();
                    var normX = ComputeNormalizedTaskX(owningSec);
                    var normW = ComputeNormalizedTaskWidth(owningSec);
                    for (var i = 0; i < remainingTasks.Count; i++)
                    {
                        var rt = remainingTasks[i];
                        var normY = ComputeNormalizedTaskY(owningSec, i);
                        if (rt.SortOrder != i || rt.X != normX || rt.Y != normY || rt.Width != normW)
                        {
                            await UpdateSiblingTaskSlotInTxAsync(tx, accountId, rt.Id, i, normX, normY, normW, ct)
                                .ConfigureAwait(false);
                        }
                    }
                }
            }

            await TouchWorkspaceInTxAsync(tx, accountId, existing.WorkspaceId, now, ct).ConfigureAwait(false);
            return (existing.WorkspaceId, imgs);
        }, cancellationToken).ConfigureAwait(false);

        foreach (var imgId in imageIds)
        {
            TryDeleteImageFile(accountId, imgId);
        }

        Broadcast(accountId, workspaceId, "task", trimmedId, "deleted", now);
    }

    /// <summary>
    /// 对原始图片字节执行魔数核验并落盘保存为账号隔离附件, 同时递增任务乐观锁版本号
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="taskId">目标任务标识</param>
    /// <param name="rawFileName">查询参数传入的原始文件名</param>
    /// <param name="rawCaption">可选图片说明文字</param>
    /// <param name="rawBytes">不超过 8 MiB 的原始图片二进制内容</param>
    /// <param name="actor">操作者标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新图片元数据与更新后的任务版本号</returns>
    public async Task<UploadTaskImageResponse> UploadTaskImageAsync(
        long accountId,
        string taskId,
        string? rawFileName,
        string? rawCaption,
        byte[] rawBytes,
        string actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rawBytes);
        var trimmedTaskId = NormalizeEntityId(taskId, "taskId");
        var verified = BoardImageInspector.InspectAndVerify(rawBytes);
        var safeFileName = BoardImageInspector.SanitizeFileName(rawFileName, verified.DefaultExtension);
        var caption = NormalizeMultilineText(rawCaption, 300);
        var imageId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var filePath = ResolveAccountImagePath(accountId, imageId);
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);

        var tempFile = filePath + ".tmp";
        await File.WriteAllBytesAsync(tempFile, rawBytes, cancellationToken).ConfigureAwait(false);
        File.Move(tempFile, filePath, overwrite: true);

        var now = NowMs();
        try
        {
            var response = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
            {
                var task = await QuerySingleTaskInTxAsync(tx, accountId, trimmedTaskId, ct).ConfigureAwait(false)
                           ?? throw TaskNotFound();
                var currentCount = await tx.QueryScalarInt64Async(
                    "SELECT count(*) FROM board_task_images WHERE account_id = $account AND task_id = $task;",
                    p =>
                    {
                        p.AddWithValue("$account", accountId);
                        p.AddWithValue("$task", trimmedTaskId);
                    },
                    ct).ConfigureAwait(false);

                if (currentCount >= BoardImageInspector.MaxImagesPerTask)
                {
                    throw new BoardApiException(
                        StatusCodes.Status400BadRequest,
                        "task_image_limit_exceeded",
                        $"单个任务最多允许附加 {BoardImageInspector.MaxImagesPerTask} 张图片",
                        $"A single task may contain at most {BoardImageInspector.MaxImagesPerTask} images");
                }

                await tx.ExecuteAsync(
                    """
                    INSERT INTO board_task_images (
                        id, account_id, workspace_id, task_id, file_name, mime_type, size_bytes, width, height, caption, created_at_ms
                    ) VALUES (
                        $id, $account, $ws, $task, $name, $mime, $size, $w, $h, $caption, $now
                    );
                    """,
                    p =>
                    {
                        p.AddWithValue("$id", imageId);
                        p.AddWithValue("$account", accountId);
                        p.AddWithValue("$ws", task.WorkspaceId);
                        p.AddWithValue("$task", trimmedTaskId);
                        p.AddWithValue("$name", safeFileName);
                        p.AddWithValue("$mime", verified.MimeType);
                        p.AddWithValue("$size", (long)rawBytes.Length);
                        p.AddWithValue("$w", (object?)verified.Width ?? DBNull.Value);
                        p.AddWithValue("$h", (object?)verified.Height ?? DBNull.Value);
                        p.AddWithValue("$caption", caption);
                        p.AddWithValue("$now", now);
                    },
                    ct).ConfigureAwait(false);

                var newRevision = task.Revision + 1;
                await tx.ExecuteAsync(
                    """
                    UPDATE board_tasks
                    SET revision = $rev, updated_by = $actor, updated_at_ms = $now
                    WHERE id = $id AND account_id = $account;
                    """,
                    p =>
                    {
                        p.AddWithValue("$rev", newRevision);
                        p.AddWithValue("$actor", actor);
                        p.AddWithValue("$now", now);
                        p.AddWithValue("$id", trimmedTaskId);
                        p.AddWithValue("$account", accountId);
                    },
                    ct).ConfigureAwait(false);

                await TouchWorkspaceInTxAsync(tx, accountId, task.WorkspaceId, now, ct).ConfigureAwait(false);

                var imageDto = new TaskImageDto(
                    imageId,
                    imageId,
                    trimmedTaskId,
                    task.WorkspaceId,
                    safeFileName,
                    verified.MimeType,
                    rawBytes.Length,
                    verified.Width,
                    verified.Height,
                    caption,
                    now);
                return new UploadTaskImageResponse(imageDto, newRevision);
            }, cancellationToken).ConfigureAwait(false);

            Broadcast(accountId, response.Image.WorkspaceId, "image", imageId, "created", now);
            return response;
        }
        catch
        {
            TryDeleteImageFile(accountId, imageId);
            throw;
        }
    }

    /// <summary>
    /// 核验当前账号对指定图片标识的归属权并读取已认证 MIME 类型与原始字节
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="imageId">32 位小写十六进制图片标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>验证后的媒体类型与图片字节元组</returns>
    public async Task<(string MimeType, byte[] Bytes)> GetTaskImageBytesAsync(
        long accountId,
        string imageId,
        CancellationToken cancellationToken = default)
    {
        var validId = ValidateStrictHexImageId(imageId);
        var mimeType = await _db.QueryScalarStringAsync(
            "SELECT mime_type FROM board_task_images WHERE id = $id AND account_id = $account;",
            p =>
            {
                p.AddWithValue("$id", validId);
                p.AddWithValue("$account", accountId);
            },
            cancellationToken).ConfigureAwait(false) ?? throw ImageNotFound();

        var filePath = ResolveAccountImagePath(accountId, validId);
        if (!File.Exists(filePath))
        {
            throw ImageNotFound();
        }

        var bytes = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
        return (mimeType, bytes);
    }

    /// <summary>
    /// 删除任务下的指定图片记录与二进制文件并递增任务乐观锁版本号
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="taskId">所属任务标识</param>
    /// <param name="imageId">待删除的 32 位十六进制图片标识</param>
    /// <param name="actor">操作者标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除确认与最新任务版本号</returns>
    public async Task<DeleteTaskImageResponse> DeleteTaskImageAsync(
        long accountId,
        string taskId,
        string imageId,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var trimmedTask = NormalizeEntityId(taskId, "taskId");
        var validImageId = ValidateStrictHexImageId(imageId);
        var now = NowMs();

        var (workspaceId, newRevision) = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var task = await QuerySingleTaskInTxAsync(tx, accountId, trimmedTask, ct).ConfigureAwait(false)
                       ?? throw TaskNotFound();
            var deleted = await tx.ExecuteAsync(
                "DELETE FROM board_task_images WHERE id = $img AND task_id = $task AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$img", validImageId);
                    p.AddWithValue("$task", trimmedTask);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false);
            if (deleted == 0)
            {
                throw ImageNotFound();
            }

            var rev = task.Revision + 1;
            await tx.ExecuteAsync(
                """
                UPDATE board_tasks
                SET revision = $rev, updated_by = $actor, updated_at_ms = $now
                WHERE id = $id AND account_id = $account;
                """,
                p =>
                {
                    p.AddWithValue("$rev", rev);
                    p.AddWithValue("$actor", actor);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$id", trimmedTask);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false);

            await TouchWorkspaceInTxAsync(tx, accountId, task.WorkspaceId, now, ct).ConfigureAwait(false);
            return (task.WorkspaceId, rev);
        }, cancellationToken).ConfigureAwait(false);

        TryDeleteImageFile(accountId, validImageId);
        Broadcast(accountId, workspaceId, "image", validImageId, "deleted", now);
        return new DeleteTaskImageResponse(true, newRevision);
    }

    /// <summary>
    /// 在指定工作空间画布上创建自由便签卡片
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">工作空间标识</param>
    /// <param name="actor">创建来源标识</param>
    /// <param name="request">创建便签请求体</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新建便签 DTO</returns>
    public async Task<StickyNoteDto> CreateNoteAsync(
        long accountId,
        string workspaceId,
        string actor,
        CreateNoteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var trimmedWs = NormalizeEntityId(workspaceId, "workspaceId");
        var rawText = request.Text ?? request.Content ?? string.Empty;
        var text = NormalizeMultilineText(rawText, 4000);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new BoardApiException(
                StatusCodes.Status400BadRequest,
                "invalid_note_text",
                "便签内容不能为空",
                "Sticky note text cannot be empty");
        }

        var color = NormalizeColorToken(request.Color, "warning");
        var x = RoundCoord(request.X ?? 1448);
        var y = RoundCoord(request.Y ?? 60);
        var width = ClampDimension(request.Width ?? 240, 140, 960);
        var height = ClampDimension(request.Height ?? 180, 100, 960);
        var noteId = NewPrefixedId("nte_");
        var now = NowMs();

        await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            _ = await QueryWorkspaceRowInTxAsync(tx, accountId, trimmedWs, ct).ConfigureAwait(false)
                ?? throw WorkspaceNotFound();

            await tx.ExecuteAsync(
                """
                INSERT INTO board_notes (
                    id, account_id, workspace_id, text, color, x, y, width, height, created_by, updated_by, revision, created_at_ms, updated_at_ms
                ) VALUES (
                    $id, $account, $ws, $text, $color, $x, $y, $w, $h, $actor, $actor, 1, $now, $now
                );
                """,
                p =>
                {
                    p.AddWithValue("$id", noteId);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$ws", trimmedWs);
                    p.AddWithValue("$text", text);
                    p.AddWithValue("$color", color);
                    p.AddWithValue("$x", x);
                    p.AddWithValue("$y", y);
                    p.AddWithValue("$w", width);
                    p.AddWithValue("$h", height);
                    p.AddWithValue("$actor", actor);
                    p.AddWithValue("$now", now);
                },
                ct).ConfigureAwait(false);

            await TouchWorkspaceInTxAsync(tx, accountId, trimmedWs, now, ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        Broadcast(accountId, trimmedWs, "note", noteId, "created", now);
        return new StickyNoteDto(noteId, noteId, trimmedWs, text, color, x, y, width, height, actor, actor, 1, now, now);
    }

    /// <summary>
    /// 更新白板便签的文本, 色彩或画布几何位置
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="noteId">便签标识</param>
    /// <param name="actor">修改来源标识</param>
    /// <param name="request">更新便签请求体</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>更新后的便签 DTO</returns>
    public async Task<StickyNoteDto> UpdateNoteAsync(
        long accountId,
        string noteId,
        string actor,
        UpdateNoteRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var trimmedId = NormalizeEntityId(noteId, "noteId");
        var now = NowMs();

        var updated = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var existing = await tx.QuerySingleOrDefaultAsync(
                """
                SELECT id, workspace_id, text, color, x, y, width, height, created_by, updated_by, revision, created_at_ms, updated_at_ms
                FROM board_notes
                WHERE id = $id AND account_id = $account;
                """,
                MapNoteDto,
                p =>
                {
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false) ?? throw NoteNotFound();

            if (request.ExpectedRevision.HasValue && existing.Revision != request.ExpectedRevision.Value)
            {
                throw RevisionConflict();
            }

            var rawText = request.Text ?? request.Content;
            string newText;
            if (rawText is not null)
            {
                newText = NormalizeMultilineText(rawText, 4000);
                if (string.IsNullOrWhiteSpace(newText))
                {
                    throw new BoardApiException(
                        StatusCodes.Status400BadRequest,
                        "invalid_note_text",
                        "便签内容不能为空",
                        "Sticky note text cannot be empty");
                }
            }
            else
            {
                newText = existing.Text;
            }

            var newColor = request.Color is not null ? NormalizeColorToken(request.Color, existing.Color) : existing.Color;
            var newX = request.X.HasValue ? RoundCoord(request.X.Value) : existing.X;
            var newY = request.Y.HasValue ? RoundCoord(request.Y.Value) : existing.Y;
            var newW = ClampDimension(request.Width ?? existing.Width, 140, 960);
            var newH = ClampDimension(request.Height ?? existing.Height, 100, 960);
            var newRev = existing.Revision + 1;

            await tx.ExecuteAsync(
                """
                UPDATE board_notes
                SET text = $text, color = $color, x = $x, y = $y, width = $w, height = $h,
                    updated_by = $actor, revision = $rev, updated_at_ms = $now
                WHERE id = $id AND account_id = $account;
                """,
                p =>
                {
                    p.AddWithValue("$text", newText);
                    p.AddWithValue("$color", newColor);
                    p.AddWithValue("$x", newX);
                    p.AddWithValue("$y", newY);
                    p.AddWithValue("$w", newW);
                    p.AddWithValue("$h", newH);
                    p.AddWithValue("$actor", actor);
                    p.AddWithValue("$rev", newRev);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false);

            await TouchWorkspaceInTxAsync(tx, accountId, existing.WorkspaceId, now, ct).ConfigureAwait(false);
            return new StickyNoteDto(
                trimmedId,
                trimmedId,
                existing.WorkspaceId,
                newText,
                newColor,
                newX,
                newY,
                newW,
                newH,
                existing.CreatedBy,
                actor,
                newRev,
                existing.CreatedAtMs,
                now);
        }, cancellationToken).ConfigureAwait(false);

        Broadcast(accountId, updated.WorkspaceId, "note", trimmedId, "updated", now);
        return updated;
    }

    /// <summary>
    /// 删除指定账号拥有的白板便签
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="noteId">便签标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除完成任务</returns>
    public async Task DeleteNoteAsync(
        long accountId,
        string noteId,
        CancellationToken cancellationToken = default)
    {
        var trimmedId = NormalizeEntityId(noteId, "noteId");
        var now = NowMs();

        var workspaceId = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var wsId = await tx.QueryScalarStringAsync(
                "SELECT workspace_id FROM board_notes WHERE id = $id AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false) ?? throw NoteNotFound();

            await tx.ExecuteAsync(
                "DELETE FROM board_notes WHERE id = $id AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false);

            await TouchWorkspaceInTxAsync(tx, accountId, wsId, now, ct).ConfigureAwait(false);
            return wsId;
        }, cancellationToken).ConfigureAwait(false);

        Broadcast(accountId, workspaceId, "note", trimmedId, "deleted", now);
    }

    /// <summary>
    /// 在同一工作空间的两条任务间建立依赖或关联有向连线, 拦截自环与 depends_on 有向环
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">所属工作空间标识</param>
    /// <param name="actor">创建来源标识</param>
    /// <param name="request">创建连线请求体</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新建或已存在的连线 DTO</returns>
    public async Task<BoardEdgeDto> CreateEdgeAsync(
        long accountId,
        string workspaceId,
        string actor,
        CreateEdgeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var trimmedWs = NormalizeEntityId(workspaceId, "workspaceId");
        var fromId = NormalizeEntityId(request.FromTaskId, "fromTaskId");
        var toId = NormalizeEntityId(request.ToTaskId, "toTaskId");
        var kind = NormalizeEdgeKind(request.Kind);
        var label = string.IsNullOrWhiteSpace(request.Label)
            ? null
            : ValidateRequiredText(request.Label, 80, "invalid_edge_label", "连线标签不能超过 80 个字符", "Edge label must not exceed 80 characters");

        if (string.Equals(fromId, toId, StringComparison.Ordinal))
        {
            throw EdgeCycleDetected();
        }

        var now = NowMs();
        var edge = await _db.ExecuteInWriteTransactionAsync(
            (tx, ct) => InsertOrReuseEdgeInTxAsync(tx, accountId, trimmedWs, fromId, toId, kind, label, actor, now, ct),
            cancellationToken).ConfigureAwait(false);

        Broadcast(accountId, trimmedWs, "edge", edge.Id, "created", now);
        return edge;
    }

    /// <summary>
    /// 删除指定账号拥有的任务连线
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="edgeId">连线标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除完成任务</returns>
    public async Task DeleteEdgeAsync(
        long accountId,
        string edgeId,
        CancellationToken cancellationToken = default)
    {
        var trimmedId = NormalizeEntityId(edgeId, "edgeId");
        var now = NowMs();

        var workspaceId = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var wsId = await tx.QueryScalarStringAsync(
                "SELECT workspace_id FROM board_edges WHERE id = $id AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false) ?? throw EdgeNotFound();

            await tx.ExecuteAsync(
                "DELETE FROM board_edges WHERE id = $id AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false);

            await TouchWorkspaceInTxAsync(tx, accountId, wsId, now, ct).ConfigureAwait(false);
            return wsId;
        }, cancellationToken).ConfigureAwait(false);

        Broadcast(accountId, workspaceId, "edge", trimmedId, "deleted", now);
    }

    /// <summary>
    /// 聚合当前账号全部活跃工作空间的任务状态计数, 逾期计数与前 6 条焦点任务供桌面小组件展示
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="isEnglish">是否首选英文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>小组件只读汇总响应</returns>
    public async Task<WidgetSummaryResponse> GetWidgetSummaryAsync(
        long accountId,
        bool isEnglish,
        CancellationToken cancellationToken = default)
    {
        await EnsureDefaultWorkspaceAsync(accountId, isEnglish, cancellationToken).ConfigureAwait(false);
        var now = NowMs();

        var activeWsCount = (int)await _db.QueryScalarInt64Async(
            "SELECT count(*) FROM board_workspaces WHERE account_id = $account AND status = 'active';",
            p => p.AddWithValue("$account", accountId),
            cancellationToken).ConfigureAwait(false);

        var activeTasks = await _db.QueryListAsync(
            """
            SELECT t.id, t.account_id, t.workspace_id, t.section_id, t.title, t.description, t.status, t.priority,
                   t.tags_json, t.checklist_json, t.x, t.y, t.width, t.height, t.color,
                   t.start_at_ms, t.due_at_ms, t.remind_at_ms, t.reminder_fired_at_ms, t.estimated_minutes,
                   t.completed_at_ms, t.linked_path, t.linked_url, t.created_by, t.updated_by, t.revision, t.created_at_ms, t.updated_at_ms, t.sort_order
            FROM board_tasks t
            JOIN board_workspaces w ON w.id = t.workspace_id AND w.account_id = t.account_id
            WHERE t.account_id = $account AND w.status = 'active';
            """,
            MapTaskRow,
            p => p.AddWithValue("$account", accountId),
            cancellationToken).ConfigureAwait(false);

        var todo = 0;
        var inProgress = 0;
        var blocked = 0;
        var done = 0;
        var overdue = 0;

        foreach (var task in activeTasks)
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
            }

            if (task.DueAtMs.HasValue &&
                task.DueAtMs.Value < now &&
                task.Status is not ("done" or "cancelled"))
            {
                overdue++;
            }
        }

        var focusRows = activeTasks
            .Where(static t => t.Status is "in_progress" or "blocked" or "todo")
            .OrderByDescending(t => t.DueAtMs.HasValue && t.DueAtMs.Value < now)
            .ThenBy(static t => StatusFocusRank(t.Status))
            .ThenBy(static t => PriorityFocusRank(t.Priority))
            .ThenBy(static t => t.DueAtMs ?? long.MaxValue)
            .ThenByDescending(static t => t.UpdatedAtMs)
            .Take(6)
            .ToArray();

        var (sectionsByWorkspace, sectionsById) = await QueryAccountSectionMapsAsync(accountId, cancellationToken)
            .ConfigureAwait(false);
        var imagesByTask = await QueryImagesByAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        var focusDtos = focusRows
            .Select(r =>
            {
                var wsSections = sectionsByWorkspace.GetValueOrDefault(r.WorkspaceId) ?? [];
                var owningSection = ResolveTaskSection(r, wsSections, sectionsById);
                return ToTaskDto(r, owningSection, imagesByTask.GetValueOrDefault(r.Id) ?? []);
            })
            .ToArray();

        return new WidgetSummaryResponse(activeWsCount, todo, inProgress, blocked, done, overdue, focusDtos);
    }

    /// <summary>
    /// 在写事务内验证任务归属与 depends_on 无环约束并创建或复用有向连线
    /// </summary>
    /// <param name="tx">写事务会话</param>
    /// <param name="accountId">账号标识</param>
    /// <param name="workspaceId">工作空间标识</param>
    /// <param name="fromTaskId">起点任务标识</param>
    /// <param name="toTaskId">终点任务标识</param>
    /// <param name="kind">连线语义类别</param>
    /// <param name="label">可选标签文本</param>
    /// <param name="actor">创建者</param>
    /// <param name="now">当前毫秒时间戳</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>创建或已存在的连线 DTO</returns>
    private static async Task<BoardEdgeDto> InsertOrReuseEdgeInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        string workspaceId,
        string fromTaskId,
        string toTaskId,
        string kind,
        string? label,
        string actor,
        long now,
        CancellationToken cancellationToken)
    {
        if (string.Equals(fromTaskId, toTaskId, StringComparison.Ordinal))
        {
            throw EdgeCycleDetected();
        }

        var matchedTasks = await tx.QueryScalarInt64Async(
            """
            SELECT count(*) FROM board_tasks
            WHERE account_id = $account AND workspace_id = $ws AND id IN ($fromId, $toId);
            """,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", workspaceId);
                p.AddWithValue("$fromId", fromTaskId);
                p.AddWithValue("$toId", toTaskId);
            },
            cancellationToken).ConfigureAwait(false);
        if (matchedTasks != 2)
        {
            throw TaskNotFound();
        }

        var existingEdge = await tx.QuerySingleOrDefaultAsync(
            """
            SELECT id, workspace_id, from_task_id, to_task_id, kind, label, created_by, created_at_ms, updated_at_ms
            FROM board_edges
            WHERE account_id = $account AND workspace_id = $ws AND from_task_id = $fromId AND to_task_id = $toId AND kind = $kind;
            """,
            MapEdgeDto,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", workspaceId);
                p.AddWithValue("$fromId", fromTaskId);
                p.AddWithValue("$toId", toTaskId);
                p.AddWithValue("$kind", kind);
            },
            cancellationToken).ConfigureAwait(false);
        if (existingEdge is not null)
        {
            return existingEdge;
        }

        if (string.Equals(kind, "depends_on", StringComparison.Ordinal))
        {
            var dependsEdges = await tx.QueryListAsync(
                """
                SELECT from_task_id, to_task_id
                FROM board_edges
                WHERE account_id = $account AND workspace_id = $ws AND kind = 'depends_on';
                """,
                static r => (From: r.GetString(0), To: r.GetString(1)),
                p =>
                {
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$ws", workspaceId);
                },
                cancellationToken).ConfigureAwait(false);

            if (WouldCreateCycle(dependsEdges, fromTaskId, toTaskId))
            {
                throw EdgeCycleDetected();
            }
        }

        var edgeId = NewPrefixedId("edg_");
        await tx.ExecuteAsync(
            """
            INSERT INTO board_edges (
                id, account_id, workspace_id, from_task_id, to_task_id, kind, label, created_by, created_at_ms, updated_at_ms
            ) VALUES (
                $id, $account, $ws, $fromId, $toId, $kind, $label, $actor, $now, $now
            );
            """,
            p =>
            {
                p.AddWithValue("$id", edgeId);
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", workspaceId);
                p.AddWithValue("$fromId", fromTaskId);
                p.AddWithValue("$toId", toTaskId);
                p.AddWithValue("$kind", kind);
                p.AddWithValue("$label", (object?)label ?? DBNull.Value);
                p.AddWithValue("$actor", actor);
                p.AddWithValue("$now", now);
            },
            cancellationToken).ConfigureAwait(false);

        await TouchWorkspaceInTxAsync(tx, accountId, workspaceId, now, cancellationToken).ConfigureAwait(false);
        return new BoardEdgeDto(edgeId, edgeId, workspaceId, fromTaskId, toTaskId, kind, label, actor, now, now);
    }

    /// <summary>
    /// 通过广度优先搜索判断新增有向依赖边是否会在任务有向图中引入环路
    /// </summary>
    /// <param name="existingEdges">工作空间内现有的全部 depends_on 有向边</param>
    /// <param name="newFrom">待添加边的起点任务</param>
    /// <param name="newTo">待添加边的终点任务</param>
    /// <returns>若从终点可沿现有路径到达起点则返回 true</returns>
    private static bool WouldCreateCycle(
        IReadOnlyList<(string From, string To)> existingEdges,
        string newFrom,
        string newTo)
    {
        var adj = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (from, to) in existingEdges)
        {
            if (!adj.TryGetValue(from, out var nextList))
            {
                nextList = [];
                adj[from] = nextList;
            }

            nextList.Add(to);
        }

        var visited = new HashSet<string>(StringComparer.Ordinal) { newTo };
        var queue = new Queue<string>();
        queue.Enqueue(newTo);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (string.Equals(current, newFrom, StringComparison.Ordinal))
            {
                return true;
            }

            if (!adj.TryGetValue(current, out var neighbors))
            {
                continue;
            }

            foreach (var neighbor in neighbors)
            {
                if (visited.Add(neighbor))
                {
                    queue.Enqueue(neighbor);
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 计算泳道内停靠任务卡片的归一化左上角 X 坐标
    /// </summary>
    /// <param name="sectionX">所属泳道画布 X 坐标</param>
    /// <returns>锁定水平内边距后的任务 X 坐标</returns>
    private static double ComputeNormalizedTaskX(double sectionX) =>
        RoundCoord(sectionX + SwimlanePaddingX);

    /// <summary>
    /// 计算所属泳道内停靠任务卡片的归一化左上角 X 坐标
    /// </summary>
    /// <param name="section">所属泳道记录</param>
    /// <returns>锁定水平内边距后的任务 X 坐标</returns>
    private static double ComputeNormalizedTaskX(StoredSectionRow section) =>
        ComputeNormalizedTaskX(section.X);

    /// <summary>
    /// 按所属泳道顶部坐标与从 0 起算的垂直排序序号计算任务归一化 Y 坐标
    /// </summary>
    /// <param name="section">所属泳道记录</param>
    /// <param name="sortOrder">泳道内垂直排序序号</param>
    /// <returns>归一化任务 Y 坐标</returns>
    private static double ComputeNormalizedTaskY(StoredSectionRow section, int sortOrder) =>
        RoundCoord(section.Y + SwimlaneHeaderOffset + (sortOrder * SwimlaneCardStrideY));

    /// <summary>
    /// 按泳道宽度计算内部停靠任务卡片的归一化锁定像素宽度
    /// </summary>
    /// <param name="sectionWidth">所属泳道像素宽度</param>
    /// <returns>不小于 220px 的泳道内宽像素值</returns>
    private static double ComputeNormalizedTaskWidth(double sectionWidth) =>
        Math.Round(Math.Max(MinNormalizedTaskWidth, sectionWidth - (SwimlanePaddingX * 2)), 2);

    /// <summary>
    /// 按所属泳道记录计算内部停靠任务卡片的归一化锁定像素宽度
    /// </summary>
    /// <param name="section">所属泳道记录</param>
    /// <returns>不小于 220px 的泳道内宽像素值</returns>
    private static double ComputeNormalizedTaskWidth(StoredSectionRow section) =>
        ComputeNormalizedTaskWidth(section.Width);

    /// <summary>
    /// 解析任务所属的画布泳道记录, 缺失时回退至同工作空间匹配状态泳道或首条泳道
    /// </summary>
    /// <param name="row">任务内部记录</param>
    /// <param name="workspaceSections">所属工作空间按顺序排列的泳道集合</param>
    /// <param name="sectionsById">按泳道主键索引的字典</param>
    /// <returns>解析到的归属泳道记录, 工作空间无任何泳道时返回空值</returns>
    private static StoredSectionRow? ResolveTaskSection(
        StoredTaskRow row,
        IReadOnlyList<StoredSectionRow> workspaceSections,
        IReadOnlyDictionary<string, StoredSectionRow> sectionsById)
    {
        if (!string.IsNullOrEmpty(row.SectionId) &&
            sectionsById.TryGetValue(row.SectionId, out var matched) &&
            string.Equals(matched.WorkspaceId, row.WorkspaceId, StringComparison.Ordinal))
        {
            return matched;
        }

        if (workspaceSections.Count == 0)
        {
            return null;
        }

        return workspaceSections.FirstOrDefault(s => string.Equals(s.BoundStatus, row.Status, StringComparison.Ordinal))
               ?? workspaceSections[0];
    }

    /// <summary>
    /// 查询账号下全部泳道并构建按工作空间分组及按主键索引的查找表
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工作空间分组字典与泳道主键字典元组</returns>
    private async Task<(Dictionary<string, StoredSectionRow[]> ByWorkspace, Dictionary<string, StoredSectionRow> ById)> QueryAccountSectionMapsAsync(
        long accountId,
        CancellationToken cancellationToken)
    {
        var allSections = await _db.QueryListAsync(
            """
            SELECT id, account_id, workspace_id, name, bound_status, color, x, y, width, height, sort_order, revision, created_at_ms, updated_at_ms
            FROM board_sections
            WHERE account_id = $account
            ORDER BY sort_order ASC, created_at_ms ASC;
            """,
            MapSectionRow,
            p => p.AddWithValue("$account", accountId),
            cancellationToken).ConfigureAwait(false);

        var byWorkspace = allSections
            .GroupBy(static s => s.WorkspaceId, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);
        var byId = allSections.ToDictionary(static s => s.Id, StringComparer.Ordinal);
        return (byWorkspace, byId);
    }

    /// <summary>
    /// 在无泳道的工作空间创建首个任务前自动补齐一条默认待办状态泳道
    /// </summary>
    /// <param name="tx">写事务会话</param>
    /// <param name="accountId">账号标识</param>
    /// <param name="workspaceId">工作空间标识</param>
    /// <param name="now">当前毫秒时间戳</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新插入的默认待办泳道内部记录</returns>
    private static async Task<StoredSectionRow> EnsureFallbackSwimlaneInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        string workspaceId,
        long now,
        CancellationToken cancellationToken)
    {
        var secId = NewPrefixedId("sec_");
        const string fallbackName = "待办 / Todo";
        const string fallbackStatus = "todo";
        const string fallbackColor = "neutral";
        const double fallbackX = 40d;

        await tx.ExecuteAsync(
            """
            INSERT INTO board_sections (
                id, account_id, workspace_id, name, bound_status, color, x, y, width, height, sort_order, revision, created_at_ms, updated_at_ms
            ) VALUES (
                $id, $account, $ws, $name, $bound, $color, $x, $y, $w, $h, 0, 1, $now, $now
            );
            """,
            p =>
            {
                p.AddWithValue("$id", secId);
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", workspaceId);
                p.AddWithValue("$name", fallbackName);
                p.AddWithValue("$bound", fallbackStatus);
                p.AddWithValue("$color", fallbackColor);
                p.AddWithValue("$x", fallbackX);
                p.AddWithValue("$y", DefaultSwimlaneTopY);
                p.AddWithValue("$w", DefaultSwimlaneWidth);
                p.AddWithValue("$h", DefaultSwimlaneHeight);
                p.AddWithValue("$now", now);
            },
            cancellationToken).ConfigureAwait(false);

        return new StoredSectionRow(
            secId,
            accountId,
            workspaceId,
            fallbackName,
            fallbackStatus,
            fallbackColor,
            fallbackX,
            DefaultSwimlaneTopY,
            DefaultSwimlaneWidth,
            DefaultSwimlaneHeight,
            0,
            1,
            now,
            now);
    }

    /// <summary>
    /// 在写事务内被动更新同泳道兄弟卡片的排序序号与归一化几何坐标而不递增其乐观锁版本号
    /// </summary>
    /// <param name="tx">写事务会话</param>
    /// <param name="accountId">账号标识</param>
    /// <param name="taskId">兄弟任务标识</param>
    /// <param name="sortOrder">新垂直排序序号</param>
    /// <param name="x">归一化 X 坐标</param>
    /// <param name="y">归一化 Y 坐标</param>
    /// <param name="width">归一化像素宽度</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>更新完成任务</returns>
    private static Task UpdateSiblingTaskSlotInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        string taskId,
        int sortOrder,
        double x,
        double y,
        double width,
        CancellationToken cancellationToken) =>
        tx.ExecuteAsync(
            """
            UPDATE board_tasks
            SET sort_order = $sort,
                x = $x,
                y = $y,
                width = $w
            WHERE id = $id AND account_id = $account;
            """,
            p =>
            {
                p.AddWithValue("$sort", sortOrder);
                p.AddWithValue("$x", x);
                p.AddWithValue("$y", y);
                p.AddWithValue("$w", width);
                p.AddWithValue("$id", taskId);
                p.AddWithValue("$account", accountId);
            },
            cancellationToken);

    /// <summary>
    /// 当泳道内停靠卡片最大底边超出当前泳道高度时自动增长泳道高度并持久化
    /// </summary>
    /// <param name="tx">写事务会话</param>
    /// <param name="accountId">账号标识</param>
    /// <param name="section">目标泳道记录</param>
    /// <param name="maxCardBottomY">泳道内卡片最大底部 Y 坐标</param>
    /// <param name="newTaskCount">更新后该泳道的任务总数</param>
    /// <param name="now">当前毫秒时间戳</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>若发生高度扩容则返回最新泳道 DTO, 否则返回空值</returns>
    private static async Task<BoardSectionDto?> ExpandSectionForBottomInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        StoredSectionRow section,
        double maxCardBottomY,
        int newTaskCount,
        long now,
        CancellationToken cancellationToken)
    {
        var requiredHeight = Math.Round((maxCardBottomY + SwimlaneBottomPadding) - section.Y, 2);
        if (requiredHeight <= section.Height)
        {
            return null;
        }

        var expandedHeight = ClampDimension(requiredHeight, section.Height, 9600);
        var newRevision = section.Revision + 1;
        await tx.ExecuteAsync(
            """
            UPDATE board_sections
            SET height = $h, revision = $rev, updated_at_ms = $now
            WHERE id = $id AND account_id = $account;
            """,
            p =>
            {
                p.AddWithValue("$h", expandedHeight);
                p.AddWithValue("$rev", newRevision);
                p.AddWithValue("$now", now);
                p.AddWithValue("$id", section.Id);
                p.AddWithValue("$account", accountId);
            },
            cancellationToken).ConfigureAwait(false);

        return new BoardSectionDto(
            section.Id,
            section.Id,
            section.WorkspaceId,
            section.Name,
            section.BoundStatus,
            section.Color,
            section.X,
            section.Y,
            section.Width,
            expandedHeight,
            section.SortOrder,
            newTaskCount,
            newRevision,
            section.CreatedAtMs,
            now);
    }

    /// <summary>
    /// 在写事务内读取单个工作空间的全部任务记录并按垂直排序升序返回
    /// </summary>
    /// <param name="tx">写事务会话</param>
    /// <param name="accountId">账号标识</param>
    /// <param name="workspaceId">工作空间标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>任务内部记录列表</returns>
    private static Task<List<StoredTaskRow>> QueryTasksInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        string workspaceId,
        CancellationToken cancellationToken) =>
        tx.QueryListAsync(
            """
            SELECT id, account_id, workspace_id, section_id, title, description, status, priority, tags_json, checklist_json,
                   x, y, width, height, color, start_at_ms, due_at_ms, remind_at_ms, reminder_fired_at_ms, estimated_minutes,
                   completed_at_ms, linked_path, linked_url, created_by, updated_by, revision, created_at_ms, updated_at_ms, sort_order
            FROM board_tasks
            WHERE account_id = $account AND workspace_id = $ws
            ORDER BY sort_order ASC, created_at_ms ASC, id ASC;
            """,
            MapTaskRow,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", workspaceId);
            },
            cancellationToken);

    /// <summary>
    /// 在写事务内按账号和任务主键读取单条任务记录
    /// </summary>
    /// <param name="tx">写事务会话</param>
    /// <param name="accountId">账号标识</param>
    /// <param name="taskId">任务标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>任务记录或空值</returns>
    private static Task<StoredTaskRow?> QuerySingleTaskInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        string taskId,
        CancellationToken cancellationToken) =>
        tx.QuerySingleOrDefaultAsync(
            """
            SELECT id, account_id, workspace_id, section_id, title, description, status, priority, tags_json, checklist_json,
                   x, y, width, height, color, start_at_ms, due_at_ms, remind_at_ms, reminder_fired_at_ms, estimated_minutes,
                   completed_at_ms, linked_path, linked_url, created_by, updated_by, revision, created_at_ms, updated_at_ms, sort_order
            FROM board_tasks
            WHERE id = $id AND account_id = $account;
            """,
            MapTaskRow,
            p =>
            {
                p.AddWithValue("$id", taskId);
                p.AddWithValue("$account", accountId);
            },
            cancellationToken);

    /// <summary>
    /// 在写事务内查询指定工作空间全部任务图片并按任务主键分组
    /// </summary>
    /// <param name="tx">写事务会话</param>
    /// <param name="accountId">账号标识</param>
    /// <param name="workspaceId">工作空间标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按任务标识索引的图片数组字典</returns>
    private static async Task<Dictionary<string, TaskImageDto[]>> QueryImagesByWorkspaceInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        string workspaceId,
        CancellationToken cancellationToken)
    {
        var list = await tx.QueryListAsync(
            """
            SELECT id, task_id, workspace_id, file_name, mime_type, size_bytes, width, height, caption, created_at_ms
            FROM board_task_images
            WHERE account_id = $account AND workspace_id = $ws
            ORDER BY created_at_ms ASC;
            """,
            MapTaskImageDto,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", workspaceId);
            },
            cancellationToken).ConfigureAwait(false);

        return list
            .GroupBy(static img => img.TaskId, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);
    }

    /// <summary>
    /// 查询指定工作空间内全部任务图片并按 taskId 分组
    /// </summary>
    /// <param name="accountId">账号标识</param>
    /// <param name="workspaceId">工作空间标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按任务标识索引的图片数组字典</returns>
    private async Task<Dictionary<string, TaskImageDto[]>> QueryImagesByWorkspaceAsync(
        long accountId,
        string workspaceId,
        CancellationToken cancellationToken)
    {
        var list = await _db.QueryListAsync(
            """
            SELECT id, task_id, workspace_id, file_name, mime_type, size_bytes, width, height, caption, created_at_ms
            FROM board_task_images
            WHERE account_id = $account AND workspace_id = $ws
            ORDER BY created_at_ms ASC;
            """,
            MapTaskImageDto,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", workspaceId);
            },
            cancellationToken).ConfigureAwait(false);

        return list
            .GroupBy(static img => img.TaskId, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);
    }

    /// <summary>
    /// 查询指定账号全部任务图片并按 taskId 分组
    /// </summary>
    /// <param name="accountId">账号标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按任务标识索引的图片数组字典</returns>
    private async Task<Dictionary<string, TaskImageDto[]>> QueryImagesByAccountAsync(
        long accountId,
        CancellationToken cancellationToken)
    {
        var list = await _db.QueryListAsync(
            """
            SELECT id, task_id, workspace_id, file_name, mime_type, size_bytes, width, height, caption, created_at_ms
            FROM board_task_images
            WHERE account_id = $account
            ORDER BY created_at_ms ASC;
            """,
            MapTaskImageDto,
            p => p.AddWithValue("$account", accountId),
            cancellationToken).ConfigureAwait(false);

        return list
            .GroupBy(static img => img.TaskId, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);
    }

    /// <summary>
    /// 在写事务内查询单个任务已附加的图片元数据列表
    /// </summary>
    /// <param name="tx">写事务会话</param>
    /// <param name="accountId">账号标识</param>
    /// <param name="taskId">任务标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按上传时间升序的图片元数据数组</returns>
    private static async Task<TaskImageDto[]> QueryImagesForTaskInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        string taskId,
        CancellationToken cancellationToken)
    {
        var list = await tx.QueryListAsync(
            """
            SELECT id, task_id, workspace_id, file_name, mime_type, size_bytes, width, height, caption, created_at_ms
            FROM board_task_images
            WHERE account_id = $account AND task_id = $task
            ORDER BY created_at_ms ASC;
            """,
            MapTaskImageDto,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$task", taskId);
            },
            cancellationToken).ConfigureAwait(false);
        return list.ToArray();
    }

    /// <summary>
    /// 解析并严格校验账号专属图片二进制文件路径不越出账号隔离目录
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="imageId">32 位小写十六进制图片标识</param>
    /// <returns>安全落盘文件绝对路径</returns>
    private string ResolveAccountImagePath(long accountId, string imageId)
    {
        var validId = ValidateStrictHexImageId(imageId);
        var accountDir = Path.GetFullPath(Path.Combine(_imagesRoot, accountId.ToString(CultureInfo.InvariantCulture)));
        var target = Path.GetFullPath(Path.Combine(accountDir, validId + ".bin"));
        if (!target.StartsWith(accountDir + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw ImageNotFound();
        }

        return target;
    }

    /// <summary>
    /// 尽力清理已删除图片对应的磁盘二进制文件
    /// </summary>
    /// <param name="accountId">账号标识</param>
    /// <param name="imageId">32 位十六进制图片标识</param>
    private void TryDeleteImageFile(long accountId, string imageId)
    {
        try
        {
            var path = ResolveAccountImagePath(accountId, imageId);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BoardApiException)
        {
        }
    }

    /// <summary>
    /// 校验图片标识严格为 32 位小写十六进制字符
    /// </summary>
    /// <param name="rawImageId">原始图片标识</param>
    /// <returns>校验通过的 32 位十六进制标识</returns>
    private static string ValidateStrictHexImageId(string? rawImageId)
    {
        var trimmed = (rawImageId ?? string.Empty).Trim();
        if (trimmed.Length != 32 || !trimmed.All(char.IsAsciiHexDigitLower))
        {
            throw ImageNotFound();
        }

        return trimmed;
    }

    /// <summary>
    /// 归一化任务检查项输入列表, 自动生成缺失的检查项编号并限制最多 60 项
    /// </summary>
    /// <param name="inputs">客户端输入的检查项集合</param>
    /// <returns>规范化检查项数组</returns>
    private static ChecklistItemDto[] NormalizeChecklist(IReadOnlyList<ChecklistItemInputDto>? inputs)
    {
        if (inputs is null || inputs.Count == 0)
        {
            return [];
        }

        var items = new List<ChecklistItemDto>(Math.Min(inputs.Count, 60));
        foreach (var raw in inputs)
        {
            if (raw is null)
            {
                continue;
            }

            var text = (raw.Text ?? raw.Title ?? string.Empty).Trim();
            text = new string(text.Where(static c => !char.IsControl(c)).ToArray());
            if (text.Length == 0)
            {
                continue;
            }

            if (text.Length > 240)
            {
                text = text[..240];
            }

            var id = !string.IsNullOrWhiteSpace(raw.Id) &&
                     raw.Id.Trim().Length <= 64 &&
                     raw.Id.Trim().All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
                ? raw.Id.Trim()
                : NewPrefixedId("chk_");
            var done = raw.Done ?? raw.Completed ?? false;
            items.Add(new ChecklistItemDto(id, text, done));
            if (items.Count >= 60)
            {
                break;
            }
        }

        return items.ToArray();
    }

    /// <summary>
    /// 从数据库 JSON 字符串反序列化检查项数组
    /// </summary>
    /// <param name="json">检查项 JSON 字符串</param>
    /// <returns>检查项数组</returns>
    private static ChecklistItemDto[] ParseChecklistJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize(json, BoardJsonContext.Default.ChecklistItemDtoArray) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// 归一化可选 UTC 毫秒时间戳, 0 或空值视为未设置, 负数拒绝
    /// </summary>
    /// <param name="timestampMs">输入毫秒时间戳</param>
    /// <param name="fieldName">字段名称</param>
    /// <returns>正整数毫秒时间戳或空值</returns>
    private static long? NormalizeOptionalTimestamp(long? timestampMs, string fieldName)
    {
        if (!timestampMs.HasValue || timestampMs.Value == 0)
        {
            return null;
        }

        if (timestampMs.Value < 0)
        {
            throw new BoardApiException(
                StatusCodes.Status400BadRequest,
                "invalid_timestamp",
                $"时间字段 {fieldName} 不能为负数",
                $"Timestamp field {fieldName} must be non-negative");
        }

        return timestampMs.Value;
    }

    /// <summary>
    /// 归一化可选预计耗时分钟数, 0 或空值视为清空, 限制在 1 到 100000 分钟
    /// </summary>
    /// <param name="minutes">预计分钟数</param>
    /// <returns>合法分钟数或空值</returns>
    private static int? NormalizeOptionalEstimatedMinutes(int? minutes)
    {
        if (!minutes.HasValue || minutes.Value == 0)
        {
            return null;
        }

        if (minutes.Value is < 0 or > 100000)
        {
            throw new BoardApiException(
                StatusCodes.Status400BadRequest,
                "invalid_estimated_minutes",
                "预计耗时须在 1 到 100000 分钟之间",
                "Estimated duration must be between 1 and 100000 minutes");
        }

        return minutes.Value;
    }

    /// <summary>
    /// 校验并归一化任务连线语义类别
    /// </summary>
    /// <param name="rawKind">原始连线类型</param>
    /// <returns>depends_on 或 relates_to</returns>
    private static string NormalizeEdgeKind(string? rawKind)
    {
        var value = (rawKind ?? string.Empty).Trim().ToLowerInvariant();
        if (value is "depends_on" or "relates_to")
        {
            return value;
        }

        throw new BoardApiException(
            StatusCodes.Status400BadRequest,
            "invalid_edge_kind",
            "连线类型仅支持 depends_on 或 relates_to",
            "Edge kind must be depends_on or relates_to");
    }

    /// <summary>
    /// 返回桌面焦点任务排序使用的状态权重
    /// </summary>
    /// <param name="status">任务状态</param>
    /// <returns>越小越优先的排序权重</returns>
    private static int StatusFocusRank(string status) =>
        status switch
        {
            "in_progress" => 0,
            "blocked" => 1,
            "todo" => 2,
            _ => 3,
        };

    /// <summary>
    /// 返回桌面焦点任务排序使用的优先级权重
    /// </summary>
    /// <param name="priority">任务优先级</param>
    /// <returns>越小越优先的排序权重</returns>
    private static int PriorityFocusRank(string priority) =>
        priority switch
        {
            "urgent" => 0,
            "high" => 1,
            "medium" => 2,
            "low" => 3,
            _ => 4,
        };

    /// <summary>
    /// 将数据库行映射为任务内部记录
    /// </summary>
    /// <param name="row">SQLite 当前结果行</param>
    /// <returns>任务内部记录</returns>
    private static StoredTaskRow MapTaskRow(SqliteRow row) =>
        new(
            row.GetString(0),
            row.GetInt64(1),
            row.GetString(2),
            row.GetNullableString(3),
            row.GetString(4),
            row.GetString(5),
            row.GetString(6),
            row.GetString(7),
            row.GetString(8),
            row.GetString(9),
            row.GetNullableDouble(10) ?? 0,
            row.GetNullableDouble(11) ?? 0,
            row.GetNullableDouble(12) ?? DefaultTaskWidth,
            row.GetNullableDouble(13) ?? DefaultTaskHeight,
            row.GetString(14),
            row.GetNullableInt64(15),
            row.GetNullableInt64(16),
            row.GetNullableInt64(17),
            row.GetNullableInt64(18),
            row.GetNullableInt32(19),
            row.GetNullableInt64(20),
            row.GetNullableString(21),
            row.GetNullableString(22),
            row.GetString(23),
            row.GetString(24),
            row.GetInt64(25),
            row.GetInt64(26),
            row.GetInt64(27),
            row.GetInt32(28));

    /// <summary>
    /// 将数据库行映射为任务图片元数据 DTO
    /// </summary>
    /// <param name="row">SQLite 当前结果行</param>
    /// <returns>任务图片 DTO</returns>
    private static TaskImageDto MapTaskImageDto(SqliteRow row)
    {
        var id = row.GetString(0);
        return new TaskImageDto(
            id,
            id,
            row.GetString(1),
            row.GetString(2),
            row.GetString(3),
            row.GetString(4),
            row.GetInt64(5),
            row.GetNullableInt32(6),
            row.GetNullableInt32(7),
            row.GetString(8),
            row.GetInt64(9));
    }

    /// <summary>
    /// 将数据库行映射为自由便签 DTO
    /// </summary>
    /// <param name="row">SQLite 当前结果行</param>
    /// <returns>便签 DTO</returns>
    private static StickyNoteDto MapNoteDto(SqliteRow row)
    {
        var id = row.GetString(0);
        return new StickyNoteDto(
            id,
            id,
            row.GetString(1),
            row.GetString(2),
            row.GetString(3),
            row.GetNullableDouble(4) ?? 0,
            row.GetNullableDouble(5) ?? 0,
            row.GetNullableDouble(6) ?? 240,
            row.GetNullableDouble(7) ?? 180,
            row.GetString(8),
            row.GetString(9),
            row.GetInt64(10),
            row.GetInt64(11),
            row.GetInt64(12));
    }

    /// <summary>
    /// 将数据库行映射为任务连线 DTO
    /// </summary>
    /// <param name="row">SQLite 当前结果行</param>
    /// <returns>连线 DTO</returns>
    private static BoardEdgeDto MapEdgeDto(SqliteRow row)
    {
        var id = row.GetString(0);
        return new BoardEdgeDto(
            id,
            id,
            row.GetString(1),
            row.GetString(2),
            row.GetString(3),
            row.GetString(4),
            row.GetNullableString(5),
            row.GetString(6),
            row.GetInt64(7),
            row.GetInt64(8));
    }

    /// <summary>
    /// 将任务内部记录, 所属泳道与附加图片数组组合为归一化坐标的完整公开任务 DTO
    /// </summary>
    /// <param name="row">任务内部行记录</param>
    /// <param name="section">所属泳道行记录</param>
    /// <param name="images">已附加的图片元数据列表</param>
    /// <returns>公开任务 DTO</returns>
    private static BoardTaskDto ToTaskDto(StoredTaskRow row, StoredSectionRow? section, TaskImageDto[] images)
    {
        var tags = ParseTagsJson(row.TagsJson);
        var checklist = ParseChecklistJson(row.ChecklistJson);
        var doneCount = checklist.Count(static c => c.Done);
        var effectiveSectionId = section?.Id ?? row.SectionId ?? string.Empty;
        var normalizedX = section is not null ? ComputeNormalizedTaskX(section) : row.X;
        var normalizedY = section is not null ? ComputeNormalizedTaskY(section, row.SortOrder) : row.Y;
        var normalizedWidth = section is not null ? ComputeNormalizedTaskWidth(section) : row.Width;
        return new BoardTaskDto(
            row.Id,
            row.Id,
            row.WorkspaceId,
            effectiveSectionId,
            row.Title,
            row.Description,
            row.Status,
            row.Priority,
            tags,
            checklist,
            checklist.Length,
            doneCount,
            images,
            images.Length,
            normalizedX,
            normalizedY,
            normalizedWidth,
            row.Height,
            row.SortOrder,
            row.Color,
            row.StartAtMs,
            row.DueAtMs,
            row.RemindAtMs,
            row.ReminderFiredAtMs,
            row.EstimatedMinutes,
            row.CompletedAtMs,
            row.LinkedPath,
            row.LinkedUrl,
            row.CreatedBy,
            row.UpdatedBy,
            row.Revision,
            row.CreatedAtMs,
            row.UpdatedAtMs);
    }

    /// <summary>
    /// 构造图片附件不存在的 404 异常
    /// </summary>
    /// <returns>404 image_not_found 异常</returns>
    private static BoardApiException ImageNotFound() =>
        new(StatusCodes.Status404NotFound, "image_not_found", "未找到指定的任务图片", "Task image was not found");

    /// <summary>
    /// 构造便签不存在的 404 异常
    /// </summary>
    /// <returns>404 note_not_found 异常</returns>
    private static BoardApiException NoteNotFound() =>
        new(StatusCodes.Status404NotFound, "note_not_found", "未找到指定的白板便签", "Sticky note was not found");

    /// <summary>
    /// 构造连线不存在的 404 异常
    /// </summary>
    /// <returns>404 edge_not_found 异常</returns>
    private static BoardApiException EdgeNotFound() =>
        new(StatusCodes.Status404NotFound, "edge_not_found", "未找到指定的任务连线", "Task edge was not found");

    /// <summary>
    /// 构造任务自环或有向依赖环路的 400 异常
    /// </summary>
    /// <returns>400 edge_cycle_detected 异常</returns>
    private static BoardApiException EdgeCycleDetected() =>
        new(
            StatusCodes.Status400BadRequest,
            "edge_cycle_detected",
            "不允许创建自环或包含循环依赖的任务连线",
            "Self-loops and cyclic depends_on task edges are not permitted");
}
