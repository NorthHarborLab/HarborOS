using System.Security.Cryptography;
using System.Text.Json;
using MistyBerry.Sqlite;

namespace MistyBerry.Board.Server;

/// <summary>
/// 表示数据库中持久化的工作空间内部行记录
/// </summary>
/// <param name="Id">工作空间标识</param>
/// <param name="AccountId">所属账号标识</param>
/// <param name="Name">名称</param>
/// <param name="Description">描述</param>
/// <param name="Status">状态 (active 或 archived)</param>
/// <param name="IsDefault">是否为默认空间</param>
/// <param name="TagsJson">标签数组 JSON</param>
/// <param name="LinkedPath">可选关联路径</param>
/// <param name="LinkedUrl">可选关联链接</param>
/// <param name="CreatedBy">创建者</param>
/// <param name="UpdatedBy">更新者</param>
/// <param name="Revision">版本号</param>
/// <param name="CreatedAtMs">创建毫秒时间戳</param>
/// <param name="UpdatedAtMs">更新毫秒时间戳</param>
internal sealed record StoredWorkspaceRow(
    string Id,
    long AccountId,
    string Name,
    string Description,
    string Status,
    bool IsDefault,
    string TagsJson,
    string? LinkedPath,
    string? LinkedUrl,
    string CreatedBy,
    string UpdatedBy,
    long Revision,
    long CreatedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 表示数据库中持久化的画布泳道或分组框内部行记录
/// </summary>
/// <param name="Id">泳道标识</param>
/// <param name="AccountId">所属账号标识</param>
/// <param name="WorkspaceId">所属工作空间标识</param>
/// <param name="Name">泳道标题</param>
/// <param name="BoundStatus">可选绑定任务状态</param>
/// <param name="Color">主题色彩标识</param>
/// <param name="X">画布 X 坐标</param>
/// <param name="Y">画布 Y 坐标</param>
/// <param name="Width">泳道宽度</param>
/// <param name="Height">泳道高度</param>
/// <param name="SortOrder">排序序号</param>
/// <param name="Revision">版本号</param>
/// <param name="CreatedAtMs">创建毫秒时间戳</param>
/// <param name="UpdatedAtMs">更新毫秒时间戳</param>
internal sealed record StoredSectionRow(
    string Id,
    long AccountId,
    string WorkspaceId,
    string Name,
    string? BoundStatus,
    string Color,
    double X,
    double Y,
    double Width,
    double Height,
    int SortOrder,
    long Revision,
    long CreatedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 表示数据库中持久化的白板任务内部行记录
/// </summary>
/// <param name="Id">任务标识</param>
/// <param name="AccountId">所属账号标识</param>
/// <param name="WorkspaceId">所属工作空间标识</param>
/// <param name="SectionId">所属泳道标识</param>
/// <param name="Title">标题</param>
/// <param name="Description">详情描述</param>
/// <param name="Status">任务状态</param>
/// <param name="Priority">优先级</param>
/// <param name="TagsJson">标签数组 JSON</param>
/// <param name="ChecklistJson">检查项数组 JSON</param>
/// <param name="X">画布 X 坐标</param>
/// <param name="Y">画布 Y 坐标</param>
/// <param name="Width">卡片宽度</param>
/// <param name="Height">卡片高度</param>
/// <param name="Color">卡片颜色</param>
/// <param name="StartAtMs">计划开始毫秒时间戳</param>
/// <param name="DueAtMs">截止毫秒时间戳</param>
/// <param name="RemindAtMs">提醒毫秒时间戳</param>
/// <param name="ReminderFiredAtMs">提醒已触发毫秒时间戳</param>
/// <param name="EstimatedMinutes">预计耗时分钟数</param>
/// <param name="CompletedAtMs">完成毫秒时间戳</param>
/// <param name="LinkedPath">可选关联路径</param>
/// <param name="LinkedUrl">可选关联链接</param>
/// <param name="CreatedBy">创建者</param>
/// <param name="UpdatedBy">更新者</param>
/// <param name="Revision">乐观锁版本号</param>
/// <param name="CreatedAtMs">创建毫秒时间戳</param>
/// <param name="UpdatedAtMs">更新毫秒时间戳</param>
/// <param name="SortOrder">泳道内从 0 递增的垂直排序序号</param>
internal sealed record StoredTaskRow(
    string Id,
    long AccountId,
    string WorkspaceId,
    string? SectionId,
    string Title,
    string Description,
    string Status,
    string Priority,
    string TagsJson,
    string ChecklistJson,
    double X,
    double Y,
    double Width,
    double Height,
    string Color,
    long? StartAtMs,
    long? DueAtMs,
    long? RemindAtMs,
    long? ReminderFiredAtMs,
    int? EstimatedMinutes,
    long? CompletedAtMs,
    string? LinkedPath,
    string? LinkedUrl,
    string CreatedBy,
    string UpdatedBy,
    long Revision,
    long CreatedAtMs,
    long UpdatedAtMs,
    int SortOrder);

/// <summary>
/// 通过 MistyBerry.Sqlite 写门控管理按账号严格隔离的工作空间, 状态绑定泳道及基础元数据
/// </summary>
internal sealed partial class BoardStore
{
    /// <summary>
    /// 默认状态泳道的标准像素宽度
    /// </summary>
    private const double DefaultSwimlaneWidth = 320;

    /// <summary>
    /// 默认状态泳道的初始像素高度
    /// </summary>
    private const double DefaultSwimlaneHeight = 560;

    /// <summary>
    /// 默认状态泳道的顶部画布 Y 坐标
    /// </summary>
    private const double DefaultSwimlaneTopY = 60;

    /// <summary>
    /// 受写门控保护的应用私有嵌入式 SQLite 数据库实例
    /// </summary>
    private readonly SqliteDatabase _db;

    /// <summary>
    /// 应用私有图片二进制文件存储根目录绝对路径
    /// </summary>
    private readonly string _imagesRoot;

    /// <summary>
    /// 进程内按账号分发的 SSE 实时事件中心
    /// </summary>
    private readonly BoardEventHub _events;

    /// <summary>
    /// 可注入的当前时钟委托, 供测试确定性推进提醒与时间戳
    /// </summary>
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>
    /// 使用已执行迁移的 SqliteDatabase 与私有数据目录初始化个人白板存储层
    /// </summary>
    /// <param name="database">嵌入式 SQLite 写门控实例</param>
    /// <param name="dataDirectory">应用私有持久化数据目录绝对路径</param>
    /// <param name="eventHub">实时 SSE 广播中心</param>
    /// <param name="clock">可选自定义 UTC 时钟源</param>
    public BoardStore(
        SqliteDatabase database,
        string dataDirectory,
        BoardEventHub eventHub,
        Func<DateTimeOffset>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(eventHub);
        _db = database;
        _imagesRoot = Path.GetFullPath(Path.Combine(dataDirectory, "images"));
        Directory.CreateDirectory(_imagesRoot);
        _events = eventHub;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// 获取当前时钟的 UTC Unix 毫秒时间戳
    /// </summary>
    /// <returns>UTC 毫秒整数</returns>
    public long NowMs() => _clock().ToUnixTimeMilliseconds();

    /// <summary>
    /// 确保指定账号至少拥有一个默认收件箱工作空间及四条水平状态泳道
    /// </summary>
    /// <param name="accountId">已认证正整数账号标识</param>
    /// <param name="isEnglish">当前请求是否首选英文文案</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>初始化检查完成的任务</returns>
    public async Task EnsureDefaultWorkspaceAsync(
        long accountId,
        bool isEnglish,
        CancellationToken cancellationToken = default)
    {
        var existingCount = await _db.QueryScalarInt64Async(
            "SELECT count(*) FROM board_workspaces WHERE account_id = $account;",
            p => p.AddWithValue("$account", accountId),
            cancellationToken).ConfigureAwait(false);
        if (existingCount > 0)
        {
            return;
        }

        await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var recheck = await tx.QueryScalarInt64Async(
                "SELECT count(*) FROM board_workspaces WHERE account_id = $account;",
                p => p.AddWithValue("$account", accountId),
                ct).ConfigureAwait(false);
            if (recheck > 0)
            {
                return;
            }

            var now = NowMs();
            var workspaceId = NewPrefixedId("ws_");
            var name = isEnglish ? "Inbox" : "收件箱";
            const string description = "默认个人任务收件箱与日常待办空间";
            var tagsJson = JsonSerializer.Serialize(
                new[] { "inbox", "personal", "default" },
                BoardJsonContext.Default.StringArray);

            await tx.ExecuteAsync(
                """
                INSERT INTO board_workspaces (
                    id, account_id, name, description, status, is_default, tags_json,
                    linked_path, linked_url, created_by, updated_by, revision, created_at_ms, updated_at_ms
                ) VALUES (
                    $id, $account, $name, $desc, 'active', 1, $tags,
                    NULL, NULL, 'system', 'system', 1, $now, $now
                );
                """,
                p =>
                {
                    p.AddWithValue("$id", workspaceId);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$name", name);
                    p.AddWithValue("$desc", description);
                    p.AddWithValue("$tags", tagsJson);
                    p.AddWithValue("$now", now);
                },
                ct).ConfigureAwait(false);

            await InsertDefaultSwimlanesAsync(tx, accountId, workspaceId, now, ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 列出指定账号拥有的全部工作空间摘要并确保默认收件箱已就绪
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="isEnglish">首选英文时用于首次种子空间命名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包含默认空间标识与全部工作空间摘要的响应</returns>
    public async Task<WorkspaceListResponse> ListWorkspacesAsync(
        long accountId,
        bool isEnglish,
        CancellationToken cancellationToken = default)
    {
        await EnsureDefaultWorkspaceAsync(accountId, isEnglish, cancellationToken).ConfigureAwait(false);
        var items = await QueryWorkspaceDtosAsync(accountId, cancellationToken).ConfigureAwait(false);
        var defaultId = items.FirstOrDefault(static w => w.IsDefault)?.Id ?? items[0].Id;
        return new WorkspaceListResponse(defaultId, items);
    }

    /// <summary>
    /// 创建归属当前账号的新工作空间并在默认情况下初始化四条状态绑定泳道
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="actor">创建者身份标记</param>
    /// <param name="isEnglish">是否首选英文</param>
    /// <param name="request">创建工作空间请求体</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新建工作空间的完整画布快照</returns>
    public async Task<WorkspaceBoardSnapshot> CreateWorkspaceAsync(
        long accountId,
        string actor,
        bool isEnglish,
        CreateWorkspaceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureDefaultWorkspaceAsync(accountId, isEnglish, cancellationToken).ConfigureAwait(false);

        var name = ValidateRequiredText(request.Name, 80, "invalid_workspace_name", "工作空间名称长度须在 1 到 80 个字符之间", "Workspace name must be between 1 and 80 characters");
        var description = NormalizeMultilineText(request.Description, 2000);
        var tags = NormalizeTags(request.Tags);
        var linkedPath = NormalizeOptionalPath(request.LinkedPath);
        var linkedUrl = NormalizeOptionalHttpUrl(request.LinkedUrl);
        var createSwimlanes = request.CreateDefaultSwimlanes ?? true;
        var tagsJson = JsonSerializer.Serialize(tags, BoardJsonContext.Default.StringArray);

        var workspaceId = NewPrefixedId("ws_");
        var now = NowMs();

        var sections = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            await tx.ExecuteAsync(
                """
                INSERT INTO board_workspaces (
                    id, account_id, name, description, status, is_default, tags_json,
                    linked_path, linked_url, created_by, updated_by, revision, created_at_ms, updated_at_ms
                ) VALUES (
                    $id, $account, $name, $desc, 'active', 0, $tags,
                    $path, $url, $actor, $actor, 1, $now, $now
                );
                """,
                p =>
                {
                    p.AddWithValue("$id", workspaceId);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$name", name);
                    p.AddWithValue("$desc", description);
                    p.AddWithValue("$tags", tagsJson);
                    p.AddWithValue("$path", (object?)linkedPath ?? DBNull.Value);
                    p.AddWithValue("$url", (object?)linkedUrl ?? DBNull.Value);
                    p.AddWithValue("$actor", actor);
                    p.AddWithValue("$now", now);
                },
                ct).ConfigureAwait(false);

            if (createSwimlanes)
            {
                return await InsertDefaultSwimlanesAsync(tx, accountId, workspaceId, now, ct).ConfigureAwait(false);
            }

            return Array.Empty<BoardSectionDto>();
        }, cancellationToken).ConfigureAwait(false);

        var ws = new WorkspaceDto(
            workspaceId,
            workspaceId,
            name,
            description,
            "active",
            false,
            tags,
            linkedPath,
            linkedUrl,
            0,
            0,
            actor,
            actor,
            1,
            now,
            now);

        Broadcast(accountId, workspaceId, "workspace", workspaceId, "created", now);
        return new WorkspaceBoardSnapshot(ws, sections, [], [], [], now);
    }

    /// <summary>
    /// 读取指定账号名下单个工作空间的完整白板画布快照 (含泳道, 任务图片, 便签与连线)
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">目标工作空间标识 (支持传 default 解析默认收件箱)</param>
    /// <param name="isEnglish">是否首选英文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完整工作空间白板快照</returns>
    public async Task<WorkspaceBoardSnapshot> GetWorkspaceSnapshotAsync(
        long accountId,
        string workspaceId,
        bool isEnglish,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(workspaceId?.Trim(), "default", StringComparison.OrdinalIgnoreCase))
        {
            await EnsureDefaultWorkspaceAsync(accountId, isEnglish, cancellationToken).ConfigureAwait(false);
        }

        var resolvedId = await ResolveWorkspaceIdAsync(accountId, workspaceId, cancellationToken).ConfigureAwait(false);
        var wsRow = await QueryWorkspaceRowAsync(accountId, resolvedId, cancellationToken).ConfigureAwait(false)
                    ?? throw WorkspaceNotFound();
        var sectionRows = await _db.QueryListAsync(
            """
            SELECT id, account_id, workspace_id, name, bound_status, color, x, y, width, height, sort_order, revision, created_at_ms, updated_at_ms
            FROM board_sections
            WHERE account_id = $account AND workspace_id = $ws
            ORDER BY sort_order ASC, created_at_ms ASC;
            """,
            MapSectionRow,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", resolvedId);
            },
            cancellationToken).ConfigureAwait(false);

        var taskRows = await _db.QueryListAsync(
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
                p.AddWithValue("$ws", resolvedId);
            },
            cancellationToken).ConfigureAwait(false);

        var sectionsById = sectionRows.ToDictionary(static s => s.Id, StringComparer.Ordinal);
        var sectionRankById = new Dictionary<string, int>(sectionRows.Count, StringComparer.Ordinal);
        for (var i = 0; i < sectionRows.Count; i++)
        {
            sectionRankById[sectionRows[i].Id] = i;
        }

        var imagesByTask = await QueryImagesByWorkspaceAsync(accountId, resolvedId, cancellationToken).ConfigureAwait(false);
        var tasks = taskRows
            .Select(row =>
            {
                var owningSection = ResolveTaskSection(row, sectionRows, sectionsById);
                return (Row: row, Section: owningSection);
            })
            .OrderBy(item => item.Section is not null ? sectionRankById.GetValueOrDefault(item.Section.Id, int.MaxValue) : int.MaxValue)
            .ThenBy(static item => item.Row.SortOrder)
            .ThenBy(static item => item.Row.CreatedAtMs)
            .ThenBy(static item => item.Row.Id, StringComparer.Ordinal)
            .Select(item => ToTaskDto(item.Row, item.Section, imagesByTask.GetValueOrDefault(item.Row.Id) ?? []))
            .ToArray();

        var taskCountsBySection = new Dictionary<string, int>(StringComparer.Ordinal);
        var activeCount = 0;
        foreach (var t in tasks)
        {
            if (t.Status is not ("done" or "cancelled"))
            {
                activeCount++;
            }

            if (!string.IsNullOrEmpty(t.SectionId))
            {
                taskCountsBySection[t.SectionId] = taskCountsBySection.GetValueOrDefault(t.SectionId) + 1;
            }
        }

        var sections = sectionRows
            .Select(s => ToSectionDto(s, taskCountsBySection.GetValueOrDefault(s.Id)))
            .ToArray();

        var notes = await _db.QueryListAsync(
            """
            SELECT id, workspace_id, text, color, x, y, width, height, created_by, updated_by, revision, created_at_ms, updated_at_ms
            FROM board_notes
            WHERE account_id = $account AND workspace_id = $ws
            ORDER BY created_at_ms ASC;
            """,
            MapNoteDto,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", resolvedId);
            },
            cancellationToken).ConfigureAwait(false);

        var edges = await _db.QueryListAsync(
            """
            SELECT id, workspace_id, from_task_id, to_task_id, kind, label, created_by, created_at_ms, updated_at_ms
            FROM board_edges
            WHERE account_id = $account AND workspace_id = $ws
            ORDER BY created_at_ms ASC;
            """,
            MapEdgeDto,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", resolvedId);
            },
            cancellationToken).ConfigureAwait(false);

        var ws = ToWorkspaceDto(wsRow, activeCount, tasks.Length);
        return new WorkspaceBoardSnapshot(ws, sections, tasks, notes.ToArray(), edges.ToArray(), NowMs());
    }

    /// <summary>
    /// 基于乐观并发版本号更新工作空间名称, 语义描述, 标签, 归档状态或默认空间归属
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">目标工作空间标识</param>
    /// <param name="actor">操作者标记</param>
    /// <param name="request">更新请求体</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>更新后的工作空间摘要</returns>
    public async Task<WorkspaceDto> UpdateWorkspaceAsync(
        long accountId,
        string workspaceId,
        string actor,
        UpdateWorkspaceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var trimmedId = NormalizeEntityId(workspaceId, "workspaceId");
        var now = NowMs();

        await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var existing = await QueryWorkspaceRowInTxAsync(tx, accountId, trimmedId, ct).ConfigureAwait(false)
                           ?? throw WorkspaceNotFound();
            if (existing.Revision != request.ExpectedRevision)
            {
                throw RevisionConflict();
            }

            var newName = request.Name is not null
                ? ValidateRequiredText(request.Name, 80, "invalid_workspace_name", "工作空间名称长度须在 1 到 80 个字符之间", "Workspace name must be between 1 and 80 characters")
                : existing.Name;
            var newDesc = request.Description is not null
                ? NormalizeMultilineText(request.Description, 2000)
                : existing.Description;
            var newStatus = request.Status is not null
                ? NormalizeWorkspaceStatus(request.Status)
                : existing.Status;
            var newTagsJson = request.Tags is not null
                ? JsonSerializer.Serialize(NormalizeTags(request.Tags), BoardJsonContext.Default.StringArray)
                : existing.TagsJson;

            var updateContext = request.UpdateLinkedContext == true;
            var newLinkedPath = updateContext || request.LinkedPath is not null
                ? NormalizeOptionalPath(request.LinkedPath)
                : existing.LinkedPath;
            var newLinkedUrl = updateContext || request.LinkedUrl is not null
                ? NormalizeOptionalHttpUrl(request.LinkedUrl)
                : existing.LinkedUrl;

            var newIsDefault = existing.IsDefault;
            if (request.IsDefault == true && !existing.IsDefault)
            {
                await tx.ExecuteAsync(
                    "UPDATE board_workspaces SET is_default = 0 WHERE account_id = $account AND is_default = 1;",
                    p => p.AddWithValue("$account", accountId),
                    ct).ConfigureAwait(false);
                newIsDefault = true;
                newStatus = "active";
            }
            else if (request.IsDefault == false && existing.IsDefault)
            {
                throw new BoardApiException(
                    StatusCodes.Status400BadRequest,
                    "cannot_unset_default_workspace",
                    "不能直接取消默认收件箱, 请先将其他工作空间设为默认",
                    "Cannot unset the default workspace directly; promote another workspace first");
            }

            if (newIsDefault && newStatus == "archived")
            {
                throw new BoardApiException(
                    StatusCodes.Status400BadRequest,
                    "cannot_archive_default_workspace",
                    "默认收件箱工作空间不可归档",
                    "The default workspace cannot be archived");
            }

            await tx.ExecuteAsync(
                """
                UPDATE board_workspaces
                SET name = $name,
                    description = $desc,
                    status = $status,
                    is_default = $isDefault,
                    tags_json = $tags,
                    linked_path = $path,
                    linked_url = $url,
                    updated_by = $actor,
                    revision = revision + 1,
                    updated_at_ms = $now
                WHERE id = $id AND account_id = $account;
                """,
                p =>
                {
                    p.AddWithValue("$name", newName);
                    p.AddWithValue("$desc", newDesc);
                    p.AddWithValue("$status", newStatus);
                    p.AddWithValue("$isDefault", newIsDefault ? 1 : 0);
                    p.AddWithValue("$tags", newTagsJson);
                    p.AddWithValue("$path", (object?)newLinkedPath ?? DBNull.Value);
                    p.AddWithValue("$url", (object?)newLinkedUrl ?? DBNull.Value);
                    p.AddWithValue("$actor", actor);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        var all = await QueryWorkspaceDtosAsync(accountId, cancellationToken).ConfigureAwait(false);
        var updated = all.First(w => string.Equals(w.Id, trimmedId, StringComparison.Ordinal));
        Broadcast(accountId, trimmedId, "workspace", trimmedId, "updated", now);
        return updated;
    }

    /// <summary>
    /// 删除非默认工作空间及其下属泳道, 任务, 便签, 连线和磁盘图片二进制文件
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">待删除的工作空间标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除完成任务</returns>
    public async Task DeleteWorkspaceAsync(
        long accountId,
        string workspaceId,
        CancellationToken cancellationToken = default)
    {
        var trimmedId = NormalizeEntityId(workspaceId, "workspaceId");
        var now = NowMs();

        var imageIds = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var existing = await QueryWorkspaceRowInTxAsync(tx, accountId, trimmedId, ct).ConfigureAwait(false)
                           ?? throw WorkspaceNotFound();
            var totalWorkspaces = await tx.QueryScalarInt64Async(
                "SELECT count(*) FROM board_workspaces WHERE account_id = $account;",
                p => p.AddWithValue("$account", accountId),
                ct).ConfigureAwait(false);
            if (existing.IsDefault || totalWorkspaces <= 1)
            {
                throw new BoardApiException(
                    StatusCodes.Status400BadRequest,
                    "cannot_delete_default_workspace",
                    "默认或最后一个工作空间不可删除",
                    "Cannot delete the default or last remaining workspace");
            }

            var imgs = await tx.QueryListAsync(
                "SELECT id FROM board_task_images WHERE account_id = $account AND workspace_id = $ws;",
                static r => r.GetString(0),
                p =>
                {
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$ws", trimmedId);
                },
                ct).ConfigureAwait(false);

            await tx.ExecuteAsync(
                "DELETE FROM board_workspaces WHERE id = $id AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false);
            return imgs;
        }, cancellationToken).ConfigureAwait(false);

        foreach (var imageId in imageIds)
        {
            TryDeleteImageFile(accountId, imageId);
        }

        Broadcast(accountId, trimmedId, "workspace", trimmedId, "deleted", now);
    }

    /// <summary>
    /// 在指定工作空间画布上创建状态绑定泳道或自由分组框
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">目标工作空间标识</param>
    /// <param name="request">创建泳道请求体</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新建的泳道响应对象</returns>
    public async Task<BoardSectionDto> CreateSectionAsync(
        long accountId,
        string workspaceId,
        CreateSectionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var trimmedWs = NormalizeEntityId(workspaceId, "workspaceId");
        var name = ValidateRequiredText(request.Name, 80, "invalid_section_name", "泳道名称长度须在 1 到 80 个字符之间", "Section name must be between 1 and 80 characters");
        var boundStatus = string.IsNullOrWhiteSpace(request.BoundStatus) ? null : NormalizeTaskStatus(request.BoundStatus);
        var color = NormalizeColorToken(request.Color, "neutral");
        var width = ClampDimension(request.Width ?? DefaultSwimlaneWidth, 160, 2400);
        var height = ClampDimension(request.Height ?? DefaultSwimlaneHeight, 120, 4800);
        var sectionId = NewPrefixedId("sec_");
        var now = NowMs();

        var section = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            _ = await QueryWorkspaceRowInTxAsync(tx, accountId, trimmedWs, ct).ConfigureAwait(false)
                ?? throw WorkspaceNotFound();

            var existingSections = await QuerySectionsInTxAsync(tx, accountId, trimmedWs, ct).ConfigureAwait(false);
            var defaultX = existingSections.Count == 0
                ? 40d
                : existingSections.Max(static s => s.X + s.Width) + 32d;
            var x = RoundCoord(request.X ?? defaultX);
            var y = RoundCoord(request.Y ?? DefaultSwimlaneTopY);
            var sortOrder = existingSections.Count == 0 ? 0 : existingSections.Max(static s => s.SortOrder) + 1;

            await tx.ExecuteAsync(
                """
                INSERT INTO board_sections (
                    id, account_id, workspace_id, name, bound_status, color, x, y, width, height, sort_order, revision, created_at_ms, updated_at_ms
                ) VALUES (
                    $id, $account, $ws, $name, $bound, $color, $x, $y, $w, $h, $sort, 1, $now, $now
                );
                """,
                p =>
                {
                    p.AddWithValue("$id", sectionId);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$ws", trimmedWs);
                    p.AddWithValue("$name", name);
                    p.AddWithValue("$bound", (object?)boundStatus ?? DBNull.Value);
                    p.AddWithValue("$color", color);
                    p.AddWithValue("$x", x);
                    p.AddWithValue("$y", y);
                    p.AddWithValue("$w", width);
                    p.AddWithValue("$h", height);
                    p.AddWithValue("$sort", sortOrder);
                    p.AddWithValue("$now", now);
                },
                ct).ConfigureAwait(false);

            await TouchWorkspaceInTxAsync(tx, accountId, trimmedWs, now, ct).ConfigureAwait(false);
            return new BoardSectionDto(
                sectionId,
                sectionId,
                trimmedWs,
                name,
                boundStatus,
                color,
                x,
                y,
                width,
                height,
                sortOrder,
                0,
                1,
                now,
                now);
        }, cancellationToken).ConfigureAwait(false);

        Broadcast(accountId, trimmedWs, "section", sectionId, "created", now);
        return section;
    }

    /// <summary>
    /// 更新既有画布泳道的标题, 绑定状态, 颜色, 几何矩形或排序顺序
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="sectionId">目标泳道标识</param>
    /// <param name="request">更新泳道请求体</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>更新后的泳道响应对象</returns>
    public async Task<BoardSectionDto> UpdateSectionAsync(
        long accountId,
        string sectionId,
        UpdateSectionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var trimmedId = NormalizeEntityId(sectionId, "sectionId");
        var now = NowMs();

        var updated = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var existing = await tx.QuerySingleOrDefaultAsync(
                """
                SELECT id, account_id, workspace_id, name, bound_status, color, x, y, width, height, sort_order, revision, created_at_ms, updated_at_ms
                FROM board_sections
                WHERE id = $id AND account_id = $account;
                """,
                MapSectionRow,
                p =>
                {
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false) ?? throw SectionNotFound();

            var newName = request.Name is not null
                ? ValidateRequiredText(request.Name, 80, "invalid_section_name", "泳道名称长度须在 1 到 80 个字符之间", "Section name must be between 1 and 80 characters")
                : existing.Name;
            string? newBoundStatus;
            if (request.UpdateBoundStatus == true || request.BoundStatus is not null)
            {
                newBoundStatus = string.IsNullOrWhiteSpace(request.BoundStatus)
                    ? null
                    : NormalizeTaskStatus(request.BoundStatus);
            }
            else
            {
                newBoundStatus = existing.BoundStatus;
            }

            var newColor = request.Color is not null ? NormalizeColorToken(request.Color, existing.Color) : existing.Color;
            var newX = RoundCoord(request.X ?? existing.X);
            var newY = RoundCoord(request.Y ?? existing.Y);
            var newWidth = ClampDimension(request.Width ?? existing.Width, 160, 2400);
            var newHeight = ClampDimension(request.Height ?? existing.Height, 120, 4800);
            var newSortOrder = request.SortOrder ?? existing.SortOrder;
            var newRevision = existing.Revision + 1;

            await tx.ExecuteAsync(
                """
                UPDATE board_sections
                SET name = $name,
                    bound_status = $bound,
                    color = $color,
                    x = $x,
                    y = $y,
                    width = $w,
                    height = $h,
                    sort_order = $sort,
                    revision = $rev,
                    updated_at_ms = $now
                WHERE id = $id AND account_id = $account;
                """,
                p =>
                {
                    p.AddWithValue("$name", newName);
                    p.AddWithValue("$bound", (object?)newBoundStatus ?? DBNull.Value);
                    p.AddWithValue("$color", newColor);
                    p.AddWithValue("$x", newX);
                    p.AddWithValue("$y", newY);
                    p.AddWithValue("$w", newWidth);
                    p.AddWithValue("$h", newHeight);
                    p.AddWithValue("$sort", newSortOrder);
                    p.AddWithValue("$rev", newRevision);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false);

            var taskCount = (int)await tx.QueryScalarInt64Async(
                "SELECT count(*) FROM board_tasks WHERE account_id = $account AND section_id = $sec;",
                p =>
                {
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$sec", trimmedId);
                },
                ct).ConfigureAwait(false);

            if (taskCount > 0)
            {
                var normalizedTaskX = ComputeNormalizedTaskX(newX);
                var normalizedTaskWidth = ComputeNormalizedTaskWidth(newWidth);
                await tx.ExecuteAsync(
                    """
                    UPDATE board_tasks
                    SET x = $tx,
                        y = ROUND($sy + 56.0 + (sort_order * 156.0), 2),
                        width = $tw
                    WHERE account_id = $account AND section_id = $sec;
                    """,
                    p =>
                    {
                        p.AddWithValue("$tx", normalizedTaskX);
                        p.AddWithValue("$sy", newY);
                        p.AddWithValue("$tw", normalizedTaskWidth);
                        p.AddWithValue("$account", accountId);
                        p.AddWithValue("$sec", trimmedId);
                    },
                    ct).ConfigureAwait(false);
            }

            await TouchWorkspaceInTxAsync(tx, accountId, existing.WorkspaceId, now, ct).ConfigureAwait(false);
            return new BoardSectionDto(
                trimmedId,
                trimmedId,
                existing.WorkspaceId,
                newName,
                newBoundStatus,
                newColor,
                newX,
                newY,
                newWidth,
                newHeight,
                newSortOrder,
                taskCount,
                newRevision,
                existing.CreatedAtMs,
                now);
        }, cancellationToken).ConfigureAwait(false);

        Broadcast(accountId, updated.WorkspaceId, "section", trimmedId, "updated", now);
        return updated;
    }

    /// <summary>
    /// 删除指定画布泳道并将其内任务按匹配状态迁移追加至剩余泳道末尾, 禁止删除最后一条泳道
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="sectionId">待删除的泳道标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除完成任务</returns>
    public async Task DeleteSectionAsync(
        long accountId,
        string sectionId,
        CancellationToken cancellationToken = default)
    {
        var trimmedId = NormalizeEntityId(sectionId, "sectionId");
        var now = NowMs();

        var workspaceId = await _db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
        {
            var existingSection = await tx.QuerySingleOrDefaultAsync(
                """
                SELECT id, account_id, workspace_id, name, bound_status, color, x, y, width, height, sort_order, revision, created_at_ms, updated_at_ms
                FROM board_sections
                WHERE id = $id AND account_id = $account;
                """,
                MapSectionRow,
                p =>
                {
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false) ?? throw SectionNotFound();

            var wsId = existingSection.WorkspaceId;
            var allSections = await QuerySectionsInTxAsync(tx, accountId, wsId, ct).ConfigureAwait(false);
            var remainingSections = allSections
                .Where(s => !string.Equals(s.Id, trimmedId, StringComparison.Ordinal))
                .ToList();
            if (remainingSections.Count == 0)
            {
                throw CannotDeleteLastSection();
            }

            var allTasks = await QueryTasksInTxAsync(tx, accountId, wsId, ct).ConfigureAwait(false);
            var tasksToMigrate = allTasks
                .Where(t => string.Equals(t.SectionId, trimmedId, StringComparison.Ordinal))
                .OrderBy(static t => t.SortOrder)
                .ThenBy(static t => t.CreatedAtMs)
                .ThenBy(static t => t.Id, StringComparer.Ordinal)
                .ToList();

            if (tasksToMigrate.Count > 0)
            {
                var nextSortOrderBySection = new Dictionary<string, int>(remainingSections.Count, StringComparer.Ordinal);
                var maxBottomBySection = new Dictionary<string, double>(remainingSections.Count, StringComparer.Ordinal);
                var touchedDestIds = new HashSet<string>(StringComparer.Ordinal);

                foreach (var remSec in remainingSections)
                {
                    var remTasks = allTasks
                        .Where(t => string.Equals(t.SectionId, remSec.Id, StringComparison.Ordinal))
                        .OrderBy(static t => t.SortOrder)
                        .ThenBy(static t => t.CreatedAtMs)
                        .ThenBy(static t => t.Id, StringComparer.Ordinal)
                        .ToList();

                    var maxBottom = remSec.Y + 56d;
                    for (var i = 0; i < remTasks.Count; i++)
                    {
                        var rt = remTasks[i];
                        var normX = ComputeNormalizedTaskX(remSec);
                        var normY = ComputeNormalizedTaskY(remSec, i);
                        var normW = ComputeNormalizedTaskWidth(remSec);
                        if (rt.SortOrder != i || rt.X != normX || rt.Y != normY || rt.Width != normW)
                        {
                            await UpdateSiblingTaskSlotInTxAsync(tx, accountId, rt.Id, i, normX, normY, normW, ct)
                                .ConfigureAwait(false);
                        }

                        var bottom = normY + rt.Height;
                        if (bottom > maxBottom)
                        {
                            maxBottom = bottom;
                        }
                    }

                    nextSortOrderBySection[remSec.Id] = remTasks.Count;
                    maxBottomBySection[remSec.Id] = maxBottom;
                }

                foreach (var task in tasksToMigrate)
                {
                    var destSection = remainingSections.FirstOrDefault(
                                          s => string.Equals(s.BoundStatus, task.Status, StringComparison.Ordinal))
                                      ?? remainingSections[0];
                    var newStatus = destSection.BoundStatus ?? task.Status;
                    long? newCompletedAtMs = string.Equals(newStatus, "done", StringComparison.Ordinal)
                        ? (string.Equals(task.Status, "done", StringComparison.Ordinal) ? (task.CompletedAtMs ?? now) : now)
                        : null;
                    var newSortOrder = nextSortOrderBySection[destSection.Id];
                    nextSortOrderBySection[destSection.Id] = newSortOrder + 1;

                    var newX = ComputeNormalizedTaskX(destSection);
                    var newY = ComputeNormalizedTaskY(destSection, newSortOrder);
                    var newWidth = ComputeNormalizedTaskWidth(destSection);

                    await tx.ExecuteAsync(
                        """
                        UPDATE board_tasks
                        SET section_id = $sec,
                            status = $status,
                            completed_at_ms = $doneAt,
                            sort_order = $sort,
                            x = $x,
                            y = $y,
                            width = $w,
                            updated_at_ms = $now
                        WHERE id = $id AND account_id = $account;
                        """,
                        p =>
                        {
                            p.AddWithValue("$sec", destSection.Id);
                            p.AddWithValue("$status", newStatus);
                            p.AddWithValue("$doneAt", (object?)newCompletedAtMs ?? DBNull.Value);
                            p.AddWithValue("$sort", newSortOrder);
                            p.AddWithValue("$x", newX);
                            p.AddWithValue("$y", newY);
                            p.AddWithValue("$w", newWidth);
                            p.AddWithValue("$now", now);
                            p.AddWithValue("$id", task.Id);
                            p.AddWithValue("$account", accountId);
                        },
                        ct).ConfigureAwait(false);

                    touchedDestIds.Add(destSection.Id);
                    var migratedBottom = newY + task.Height;
                    if (migratedBottom > maxBottomBySection[destSection.Id])
                    {
                        maxBottomBySection[destSection.Id] = migratedBottom;
                    }
                }

                foreach (var destId in touchedDestIds)
                {
                    var destSec = remainingSections.First(s => string.Equals(s.Id, destId, StringComparison.Ordinal));
                    var totalInDest = nextSortOrderBySection[destId];
                    _ = await ExpandSectionForBottomInTxAsync(
                            tx,
                            accountId,
                            destSec,
                            maxBottomBySection[destId],
                            totalInDest,
                            now,
                            ct)
                        .ConfigureAwait(false);
                }
            }

            await tx.ExecuteAsync(
                "DELETE FROM board_sections WHERE id = $id AND account_id = $account;",
                p =>
                {
                    p.AddWithValue("$id", trimmedId);
                    p.AddWithValue("$account", accountId);
                },
                ct).ConfigureAwait(false);

            await TouchWorkspaceInTxAsync(tx, accountId, wsId, now, ct).ConfigureAwait(false);
            return wsId;
        }, cancellationToken).ConfigureAwait(false);

        Broadcast(accountId, workspaceId, "section", trimmedId, "deleted", now);
    }

    /// <summary>
    /// 在写事务内为新建工作空间批量插入四条水平排布的默认状态泳道
    /// </summary>
    /// <param name="tx">当前活跃 SQLite 写事务会话</param>
    /// <param name="accountId">所属账号标识</param>
    /// <param name="workspaceId">目标工作空间标识</param>
    /// <param name="now">统一毫秒时间戳</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按顺序创建的四条泳道 DTO 数组</returns>
    private static async Task<BoardSectionDto[]> InsertDefaultSwimlanesAsync(
        SqliteWriteSession tx,
        long accountId,
        string workspaceId,
        long now,
        CancellationToken cancellationToken)
    {
        (string Status, string Name, string Color, double X, int Order)[] specs =
        [
            ("todo", "待办 / Todo", "neutral", 40, 0),
            ("in_progress", "进行中 / In Progress", "accent", 392, 1),
            ("blocked", "已阻塞 / Blocked", "warning", 744, 2),
            ("done", "已完成 / Done", "success", 1096, 3),
        ];

        var results = new BoardSectionDto[specs.Length];
        for (var i = 0; i < specs.Length; i++)
        {
            var spec = specs[i];
            var secId = NewPrefixedId("sec_");
            await tx.ExecuteAsync(
                """
                INSERT INTO board_sections (
                    id, account_id, workspace_id, name, bound_status, color, x, y, width, height, sort_order, revision, created_at_ms, updated_at_ms
                ) VALUES (
                    $id, $account, $ws, $name, $bound, $color, $x, $y, $w, $h, $sort, 1, $now, $now
                );
                """,
                p =>
                {
                    p.AddWithValue("$id", secId);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$ws", workspaceId);
                    p.AddWithValue("$name", spec.Name);
                    p.AddWithValue("$bound", spec.Status);
                    p.AddWithValue("$color", spec.Color);
                    p.AddWithValue("$x", spec.X);
                    p.AddWithValue("$y", DefaultSwimlaneTopY);
                    p.AddWithValue("$w", DefaultSwimlaneWidth);
                    p.AddWithValue("$h", DefaultSwimlaneHeight);
                    p.AddWithValue("$sort", spec.Order);
                    p.AddWithValue("$now", now);
                },
                cancellationToken).ConfigureAwait(false);

            results[i] = new BoardSectionDto(
                secId,
                secId,
                workspaceId,
                spec.Name,
                spec.Status,
                spec.Color,
                spec.X,
                DefaultSwimlaneTopY,
                DefaultSwimlaneWidth,
                DefaultSwimlaneHeight,
                spec.Order,
                0,
                1,
                now,
                now);
        }

        return results;
    }

    /// <summary>
    /// 查询指定账号下全部工作空间及其活跃任务数与总任务数
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按默认标记与更新时间排序的工作空间数组</returns>
    private async Task<WorkspaceDto[]> QueryWorkspaceDtosAsync(
        long accountId,
        CancellationToken cancellationToken)
    {
        var rows = await _db.QueryListAsync(
            """
            SELECT w.id, w.account_id, w.name, w.description, w.status, w.is_default, w.tags_json,
                   w.linked_path, w.linked_url, w.created_by, w.updated_by, w.revision, w.created_at_ms, w.updated_at_ms,
                   COALESCE((SELECT count(*) FROM board_tasks t WHERE t.account_id = w.account_id AND t.workspace_id = w.id AND t.status NOT IN ('done', 'cancelled')), 0),
                   COALESCE((SELECT count(*) FROM board_tasks t WHERE t.account_id = w.account_id AND t.workspace_id = w.id), 0)
            FROM board_workspaces w
            WHERE w.account_id = $account
            ORDER BY w.is_default DESC, w.updated_at_ms DESC, w.created_at_ms ASC;
            """,
            static r =>
            {
                var row = MapWorkspaceRow(r);
                var active = r.GetInt32(14);
                var total = r.GetInt32(15);
                return ToWorkspaceDto(row, active, total);
            },
            p => p.AddWithValue("$account", accountId),
            cancellationToken).ConfigureAwait(false);
        return rows.ToArray();
    }

    /// <summary>
    /// 解析工作空间编号并将 default 占位符映射至当前账号默认收件箱
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">原始工作空间编号</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>实际工作空间主键</returns>
    private async Task<string> ResolveWorkspaceIdAsync(
        long accountId,
        string? workspaceId,
        CancellationToken cancellationToken)
    {
        var trimmed = NormalizeEntityId(workspaceId, "workspaceId");
        if (!string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        var defaultId = await _db.QueryScalarStringAsync(
            """
            SELECT id FROM board_workspaces
            WHERE account_id = $account
            ORDER BY is_default DESC, created_at_ms ASC
            LIMIT 1;
            """,
            p => p.AddWithValue("$account", accountId),
            cancellationToken).ConfigureAwait(false);
        return defaultId ?? throw WorkspaceNotFound();
    }

    /// <summary>
    /// 按账号和主键读取单行工作空间内部记录
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">工作空间标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>找到的记录或空值</returns>
    private Task<StoredWorkspaceRow?> QueryWorkspaceRowAsync(
        long accountId,
        string workspaceId,
        CancellationToken cancellationToken) =>
        _db.QuerySingleOrDefaultAsync(
            """
            SELECT id, account_id, name, description, status, is_default, tags_json,
                   linked_path, linked_url, created_by, updated_by, revision, created_at_ms, updated_at_ms
            FROM board_workspaces
            WHERE id = $id AND account_id = $account;
            """,
            MapWorkspaceRow,
            p =>
            {
                p.AddWithValue("$id", workspaceId);
                p.AddWithValue("$account", accountId);
            },
            cancellationToken);

    /// <summary>
    /// 在写事务内按账号和主键读取单行工作空间内部记录
    /// </summary>
    /// <param name="tx">写事务会话</param>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">工作空间标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>找到的记录或空值</returns>
    private static Task<StoredWorkspaceRow?> QueryWorkspaceRowInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        string workspaceId,
        CancellationToken cancellationToken) =>
        tx.QuerySingleOrDefaultAsync(
            """
            SELECT id, account_id, name, description, status, is_default, tags_json,
                   linked_path, linked_url, created_by, updated_by, revision, created_at_ms, updated_at_ms
            FROM board_workspaces
            WHERE id = $id AND account_id = $account;
            """,
            MapWorkspaceRow,
            p =>
            {
                p.AddWithValue("$id", workspaceId);
                p.AddWithValue("$account", accountId);
            },
            cancellationToken);

    /// <summary>
    /// 在写事务内列出指定工作空间的全部泳道行记录
    /// </summary>
    /// <param name="tx">写事务会话</param>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">工作空间标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按排序序号升序的泳道记录列表</returns>
    private static Task<List<StoredSectionRow>> QuerySectionsInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        string workspaceId,
        CancellationToken cancellationToken) =>
        tx.QueryListAsync(
            """
            SELECT id, account_id, workspace_id, name, bound_status, color, x, y, width, height, sort_order, revision, created_at_ms, updated_at_ms
            FROM board_sections
            WHERE account_id = $account AND workspace_id = $ws
            ORDER BY sort_order ASC, created_at_ms ASC;
            """,
            MapSectionRow,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$ws", workspaceId);
            },
            cancellationToken);

    /// <summary>
    /// 在写事务内刷新所属工作空间的最后更新时间戳
    /// </summary>
    /// <param name="tx">写事务会话</param>
    /// <param name="accountId">账号标识</param>
    /// <param name="workspaceId">工作空间标识</param>
    /// <param name="now">当前毫秒时间戳</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>执行完成任务</returns>
    private static Task TouchWorkspaceInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        string workspaceId,
        long now,
        CancellationToken cancellationToken) =>
        tx.ExecuteAsync(
            "UPDATE board_workspaces SET updated_at_ms = $now WHERE id = $ws AND account_id = $account;",
            p =>
            {
                p.AddWithValue("$now", now);
                p.AddWithValue("$ws", workspaceId);
                p.AddWithValue("$account", accountId);
            },
            cancellationToken);

    /// <summary>
    /// 将数据库行映射为工作空间内部记录
    /// </summary>
    /// <param name="row">SQLite 当前结果行</param>
    /// <returns>工作空间内部记录</returns>
    private static StoredWorkspaceRow MapWorkspaceRow(SqliteRow row) =>
        new(
            row.GetString(0),
            row.GetInt64(1),
            row.GetString(2),
            row.GetString(3),
            row.GetString(4),
            row.GetInt64(5) != 0,
            row.GetString(6),
            row.GetNullableString(7),
            row.GetNullableString(8),
            row.GetString(9),
            row.GetString(10),
            row.GetInt64(11),
            row.GetInt64(12),
            row.GetInt64(13));

    /// <summary>
    /// 将数据库行映射为泳道内部记录
    /// </summary>
    /// <param name="row">SQLite 当前结果行</param>
    /// <returns>泳道内部记录</returns>
    private static StoredSectionRow MapSectionRow(SqliteRow row) =>
        new(
            row.GetString(0),
            row.GetInt64(1),
            row.GetString(2),
            row.GetString(3),
            row.GetNullableString(4),
            row.GetString(5),
            row.GetNullableDouble(6) ?? 0,
            row.GetNullableDouble(7) ?? 0,
            row.GetNullableDouble(8) ?? DefaultSwimlaneWidth,
            row.GetNullableDouble(9) ?? DefaultSwimlaneHeight,
            row.GetInt32(10),
            row.GetInt64(11),
            row.GetInt64(12),
            row.GetInt64(13));

    /// <summary>
    /// 将工作空间内部记录转换为公开响应 DTO
    /// </summary>
    /// <param name="row">内部行记录</param>
    /// <param name="activeTaskCount">活跃任务计数</param>
    /// <param name="totalTaskCount">总任务计数</param>
    /// <returns>公开工作空间 DTO</returns>
    private static WorkspaceDto ToWorkspaceDto(StoredWorkspaceRow row, int activeTaskCount, int totalTaskCount) =>
        new(
            row.Id,
            row.Id,
            row.Name,
            row.Description,
            row.Status,
            row.IsDefault,
            ParseTagsJson(row.TagsJson),
            row.LinkedPath,
            row.LinkedUrl,
            activeTaskCount,
            totalTaskCount,
            row.CreatedBy,
            row.UpdatedBy,
            row.Revision,
            row.CreatedAtMs,
            row.UpdatedAtMs);

    /// <summary>
    /// 将泳道内部记录转换为公开响应 DTO
    /// </summary>
    /// <param name="row">内部泳道记录</param>
    /// <param name="taskCount">归属该泳道的任务数</param>
    /// <returns>公开泳道 DTO</returns>
    private static BoardSectionDto ToSectionDto(StoredSectionRow row, int taskCount) =>
        new(
            row.Id,
            row.Id,
            row.WorkspaceId,
            row.Name,
            row.BoundStatus,
            row.Color,
            row.X,
            row.Y,
            row.Width,
            row.Height,
            row.SortOrder,
            taskCount,
            row.Revision,
            row.CreatedAtMs,
            row.UpdatedAtMs);

    /// <summary>
    /// 生成带指定前缀的 16 位随机小写十六进制安全实体主键
    /// </summary>
    /// <param name="prefix">实体类别短前缀</param>
    /// <returns>随机唯一实体标识</returns>
    private static string NewPrefixedId(string prefix) =>
        prefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    /// <summary>
    /// 向当前账号的在线 SSE 订阅流广播单次白板实体变更通知
    /// </summary>
    /// <param name="accountId">归属账号标识</param>
    /// <param name="workspaceId">工作空间标识</param>
    /// <param name="entityKind">实体种类</param>
    /// <param name="entityId">实体主键</param>
    /// <param name="action">变更动作</param>
    /// <param name="timestampMs">时间戳毫秒数</param>
    private void Broadcast(
        long accountId,
        string workspaceId,
        string entityKind,
        string entityId,
        string action,
        long timestampMs)
    {
        _events.Publish(accountId, new BoardUpdatedEventDto(workspaceId, entityKind, entityId, action, timestampMs));
    }

    /// <summary>
    /// 校验实体编号仅包含安全 ASCII 字母, 数字, 连字符或下划线
    /// </summary>
    /// <param name="rawId">原始编号文本</param>
    /// <param name="fieldName">字段名称</param>
    /// <returns>校验通过的实体编号</returns>
    private static string NormalizeEntityId(string? rawId, string fieldName)
    {
        var trimmed = (rawId ?? string.Empty).Trim();
        if (trimmed.Length is 0 or > 64 ||
            !trimmed.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new BoardApiException(
                StatusCodes.Status400BadRequest,
                "invalid_identifier",
                $"参数 {fieldName} 标识格式非法",
                $"Invalid identifier format for {fieldName}");
        }

        return trimmed;
    }

    /// <summary>
    /// 校验必填单行文本非空, 不含控制字符且不超过最大长度
    /// </summary>
    /// <param name="raw">原始文本</param>
    /// <param name="maxLength">最大字符长度</param>
    /// <param name="errorCode">失败时的机器错误码</param>
    /// <param name="zhMessage">中文错误消息</param>
    /// <param name="enMessage">英文错误消息</param>
    /// <returns>去除首尾空白后的合法文本</returns>
    private static string ValidateRequiredText(
        string? raw,
        int maxLength,
        string errorCode,
        string zhMessage,
        string enMessage)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.Length == 0 || trimmed.Length > maxLength || trimmed.Any(char.IsControl))
        {
            throw new BoardApiException(StatusCodes.Status400BadRequest, errorCode, zhMessage, enMessage);
        }

        return trimmed;
    }

    /// <summary>
    /// 归一化多行 Markdown 文本换行符, 剥离空字符并检查最大长度上限
    /// </summary>
    /// <param name="raw">原始多行输入</param>
    /// <param name="maxLength">最大允许字符数</param>
    /// <returns>清洗后的文本</returns>
    private static string NormalizeMultilineText(string? raw, int maxLength)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var normalized = raw.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace("\0", string.Empty, StringComparison.Ordinal)
            .Trim();
        if (normalized.Length > maxLength)
        {
            throw new BoardApiException(
                StatusCodes.Status400BadRequest,
                "text_too_long",
                $"文本长度不能超过 {maxLength} 个字符",
                $"Text length must not exceed {maxLength} characters");
        }

        return normalized;
    }

    /// <summary>
    /// 归一化并去重标签数组, 限制至多 20 个安全短标签
    /// </summary>
    /// <param name="rawTags">原始标签集合</param>
    /// <returns>去重后的标签数组</returns>
    private static string[] NormalizeTags(IEnumerable<string>? rawTags)
    {
        if (rawTags is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (var item in rawTags)
        {
            if (string.IsNullOrWhiteSpace(item))
            {
                continue;
            }

            var tag = new string(item.Trim().Where(static c => !char.IsControl(c)).ToArray());
            if (tag.Length == 0)
            {
                continue;
            }

            if (tag.Length > 40)
            {
                tag = tag[..40];
            }

            if (seen.Add(tag))
            {
                list.Add(tag);
                if (list.Count >= 20)
                {
                    break;
                }
            }
        }

        return list.ToArray();
    }

    /// <summary>
    /// 从数据库 JSON 字符串安全反序列化标签数组
    /// </summary>
    /// <param name="tagsJson">存储的标签 JSON 字符串</param>
    /// <returns>标签字符串数组</returns>
    private static string[] ParseTagsJson(string? tagsJson)
    {
        if (string.IsNullOrWhiteSpace(tagsJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize(tagsJson, BoardJsonContext.Default.StringArray) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// 校验并归一化工作空间状态枚举值
    /// </summary>
    /// <param name="rawStatus">原始状态文本</param>
    /// <returns>合法工作空间状态 (active 或 archived)</returns>
    private static string NormalizeWorkspaceStatus(string? rawStatus)
    {
        var value = (rawStatus ?? string.Empty).Trim().ToLowerInvariant();
        if (value is "active" or "archived")
        {
            return value;
        }

        throw new BoardApiException(
            StatusCodes.Status400BadRequest,
            "invalid_workspace_status",
            "工作空间状态仅支持 active 或 archived",
            "Workspace status must be active or archived");
    }

    /// <summary>
    /// 校验并归一化任务状态枚举值
    /// </summary>
    /// <param name="rawStatus">原始任务状态文本</param>
    /// <returns>合法任务状态字符串</returns>
    private static string NormalizeTaskStatus(string? rawStatus)
    {
        var value = (rawStatus ?? string.Empty).Trim().ToLowerInvariant();
        if (value is "todo" or "in_progress" or "blocked" or "done" or "cancelled")
        {
            return value;
        }

        throw new BoardApiException(
            StatusCodes.Status400BadRequest,
            "invalid_task_status",
            "任务状态仅支持 todo, in_progress, blocked, done 或 cancelled",
            "Task status must be todo, in_progress, blocked, done, or cancelled");
    }

    /// <summary>
    /// 校验并归一化任务优先级枚举值
    /// </summary>
    /// <param name="rawPriority">原始优先级文本</param>
    /// <returns>合法优先级字符串</returns>
    private static string NormalizeTaskPriority(string? rawPriority)
    {
        var value = (rawPriority ?? string.Empty).Trim().ToLowerInvariant();
        if (value is "low" or "medium" or "high" or "urgent")
        {
            return value;
        }

        throw new BoardApiException(
            StatusCodes.Status400BadRequest,
            "invalid_task_priority",
            "任务优先级仅支持 low, medium, high 或 urgent",
            "Task priority must be low, medium, high, or urgent");
    }

    /// <summary>
    /// 归一化可选本地关联路径并拦截控制字符或超长输入
    /// </summary>
    /// <param name="rawPath">原始路径输入</param>
    /// <returns>清洗后的路径或空值</returns>
    private static string? NormalizeOptionalPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return null;
        }

        var trimmed = rawPath.Trim();
        if (trimmed.Length > 512 || trimmed.Any(char.IsControl))
        {
            throw new BoardApiException(
                StatusCodes.Status400BadRequest,
                "invalid_linked_path",
                "关联路径格式非法或长度超过 512 个字符",
                "Linked path is invalid or exceeds 512 characters");
        }

        return trimmed;
    }

    /// <summary>
    /// 校验可选关联外部链接必须为不含用户凭据的绝对 HTTP 或 HTTPS URI
    /// </summary>
    /// <param name="rawUrl">原始链接文本</param>
    /// <returns>校验通过的链接字符串或空值</returns>
    private static string? NormalizeOptionalHttpUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        var trimmed = rawUrl.Trim();
        if (trimmed.Length > 1024 ||
            trimmed.Any(char.IsControl) ||
            !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new BoardApiException(
                StatusCodes.Status400BadRequest,
                "invalid_linked_url",
                "关联链接必须为有效的 HTTP 或 HTTPS 绝对地址",
                "Linked URL must be a valid absolute HTTP or HTTPS URI");
        }

        return trimmed;
    }

    /// <summary>
    /// 校验画布颜色标识令牌仅含安全 ASCII 字符
    /// </summary>
    /// <param name="rawColor">原始颜色令牌</param>
    /// <param name="fallback">为空时的默认颜色</param>
    /// <returns>安全颜色令牌</returns>
    private static string NormalizeColorToken(string? rawColor, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawColor))
        {
            return fallback;
        }

        var trimmed = rawColor.Trim().ToLowerInvariant();
        if (trimmed.Length > 24 || !trimmed.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            return fallback;
        }

        return trimmed;
    }

    /// <summary>
    /// 检查画布坐标数值为有限实数并保留两位小数
    /// </summary>
    /// <param name="value">原始坐标值</param>
    /// <returns>规整后的安全坐标</returns>
    private static double RoundCoord(double value)
    {
        if (!double.IsFinite(value) || value is < -100000 or > 100000)
        {
            throw new BoardApiException(
                StatusCodes.Status400BadRequest,
                "invalid_coordinates",
                "画布坐标超出允许范围",
                "Canvas coordinates are out of range");
        }

        return Math.Round(value, 2);
    }

    /// <summary>
    /// 将画布元素宽高限制在指定最小与最大像素区间内
    /// </summary>
    /// <param name="value">输入尺寸</param>
    /// <param name="min">最小允许像素</param>
    /// <param name="max">最大允许像素</param>
    /// <returns>截断后的像素尺寸</returns>
    private static double ClampDimension(double value, double min, double max)
    {
        if (!double.IsFinite(value))
        {
            return min;
        }

        return Math.Round(Math.Clamp(value, min, max), 2);
    }

    /// <summary>
    /// 构造工作空间不存在的 404 异常
    /// </summary>
    /// <returns>404 workspace_not_found 异常</returns>
    private static BoardApiException WorkspaceNotFound() =>
        new(StatusCodes.Status404NotFound, "workspace_not_found", "未找到指定的工作空间", "Workspace was not found");

    /// <summary>
    /// 构造画布泳道不存在的 404 异常
    /// </summary>
    /// <returns>404 section_not_found 异常</returns>
    private static BoardApiException SectionNotFound() =>
        new(StatusCodes.Status404NotFound, "section_not_found", "未找到指定的画布泳道", "Board section was not found");

    /// <summary>
    /// 构造白板任务不存在的 404 异常
    /// </summary>
    /// <returns>404 task_not_found 异常</returns>
    private static BoardApiException TaskNotFound() =>
        new(StatusCodes.Status404NotFound, "task_not_found", "未找到指定的白板任务", "Board task was not found");

    /// <summary>
    /// 构造禁止删除工作空间最后一条泳道的 400 异常
    /// </summary>
    /// <returns>400 cannot_delete_last_section 异常</returns>
    private static BoardApiException CannotDeleteLastSection() =>
        new(
            StatusCodes.Status400BadRequest,
            "cannot_delete_last_section",
            "工作空间至少须保留一条泳道, 不可删除最后一条泳道",
            "Cannot delete the last remaining swimlane in a workspace");

    /// <summary>
    /// 构造乐观锁版本号冲突的 409 异常
    /// </summary>
    /// <returns>409 revision_conflict 异常</returns>
    private static BoardApiException RevisionConflict() =>
        new(
            StatusCodes.Status409Conflict,
            "revision_conflict",
            "数据已被其他窗口或主脑更新, 请刷新后重试",
            "Item revision has changed; please refresh the board and retry");
}
