using System.Text.Json;
using System.Text.Json.Serialization;

namespace MistyBerry.Board.Server;

/// <summary>
/// 兼容 JSON 布尔值与整数 0 或 1 的可空布尔零反射转换器, 适配静态 MCP 整数开关字段
/// </summary>
internal sealed class FlexibleNullableBoolConverter : JsonConverter<bool?>
{
    /// <summary>
    /// 读取布尔或整数 0 与 1 令牌并转换为可空布尔值
    /// </summary>
    /// <param name="reader">UTF-8 JSON 读取器</param>
    /// <param name="typeToConvert">目标转换类型</param>
    /// <param name="options">序列化配置</param>
    /// <returns>解析后的可空布尔值</returns>
    public override bool? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.True => true,
            JsonTokenType.False => false,
            JsonTokenType.Number when reader.TryGetInt64(out var num) => num != 0,
            _ => throw new JsonException("Expected boolean or integer flag"),
        };
    }

    /// <summary>
    /// 将可空布尔值序列化为标准 JSON 布尔字面量或 null
    /// </summary>
    /// <param name="writer">UTF-8 JSON 写入器</param>
    /// <param name="value">待写出的可空布尔值</param>
    /// <param name="options">序列化配置</param>
    public override void Write(Utf8JsonWriter writer, bool? value, JsonSerializerOptions options)
    {
        if (value.HasValue)
        {
            writer.WriteBooleanValue(value.Value);
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}

/// <summary>
/// 表示个人白板工作空间摘要及元数据响应对象
/// </summary>
/// <param name="Id">工作空间唯一标识</param>
/// <param name="WorkspaceId">与 Id 相同的工作空间标识字段, 兼容前端与 MCP 读取</param>
/// <param name="Name">工作空间名称</param>
/// <param name="Description">供用户阅读与主脑语义匹配的工作空间描述</param>
/// <param name="Status">工作空间状态 (active 或 archived)</param>
/// <param name="IsDefault">是否为账号默认收件箱空间</param>
/// <param name="Tags">工作空间语义标签数组</param>
/// <param name="LinkedPath">可选关联的本地项目路径</param>
/// <param name="LinkedUrl">可选关联的外部 HTTP 或 HTTPS 链接</param>
/// <param name="ActiveTaskCount">当前未完成且未取消的活跃任务数</param>
/// <param name="TotalTaskCount">当前工作空间总任务数</param>
/// <param name="CreatedBy">创建来源标识</param>
/// <param name="UpdatedBy">最后更新来源标识</param>
/// <param name="Revision">乐观并发版本号</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
public sealed record WorkspaceDto(
    string Id,
    string WorkspaceId,
    string Name,
    string Description,
    string Status,
    bool IsDefault,
    string[] Tags,
    string? LinkedPath,
    string? LinkedUrl,
    int ActiveTaskCount,
    int TotalTaskCount,
    string CreatedBy,
    string UpdatedBy,
    long Revision,
    long CreatedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 表示白板画布上的状态泳道或自由分组框响应对象
/// </summary>
/// <param name="Id">泳道或分组框唯一标识</param>
/// <param name="SectionId">与 Id 相同的泳道标识字段</param>
/// <param name="WorkspaceId">所属工作空间标识</param>
/// <param name="Name">泳道标题</param>
/// <param name="BoundStatus">绑定的任务状态 (为空表示自由分组框)</param>
/// <param name="Color">泳道主题色彩标识</param>
/// <param name="X">画布左上角 X 坐标</param>
/// <param name="Y">画布左上角 Y 坐标</param>
/// <param name="Width">泳道像素宽度</param>
/// <param name="Height">泳道像素高度</param>
/// <param name="SortOrder">排序序号</param>
/// <param name="TaskCount">当前泳道内归属的任务数</param>
/// <param name="Revision">乐观并发版本号</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
public sealed record BoardSectionDto(
    string Id,
    string SectionId,
    string WorkspaceId,
    string Name,
    string? BoundStatus,
    string Color,
    double X,
    double Y,
    double Width,
    double Height,
    int SortOrder,
    int TaskCount,
    long Revision,
    long CreatedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 表示任务卡片内部的单条子检查项
/// </summary>
/// <param name="Id">检查项唯一标识</param>
/// <param name="Text">检查项正文文本</param>
/// <param name="Done">是否已完成</param>
public sealed record ChecklistItemDto(
    string Id,
    string Text,
    bool Done);

/// <summary>
/// 表示客户端提交的任务检查项输入契约, 兼容省略 Id 或别名字段
/// </summary>
/// <param name="Id">可选检查项标识, 为空时由服务端自动分配</param>
/// <param name="Text">检查项文本</param>
/// <param name="Title">可选兼容检查项标题字段</param>
/// <param name="Done">是否已完成</param>
/// <param name="Completed">可选兼容完成布尔字段</param>
public sealed record ChecklistItemInputDto(
    string? Id = null,
    string? Text = null,
    string? Title = null,
    bool? Done = null,
    bool? Completed = null);

/// <summary>
/// 表示任务关联的单张已核验二进制图片附件元数据
/// </summary>
/// <param name="Id">32 位小写十六进制图片标识</param>
/// <param name="ImageId">与 Id 相同的图片标识字段</param>
/// <param name="TaskId">所属任务标识</param>
/// <param name="WorkspaceId">所属工作空间标识</param>
/// <param name="FileName">清洗后的显示文件名</param>
/// <param name="MimeType">经魔数核验的真实 MIME 类型</param>
/// <param name="SizeBytes">文件字节大小</param>
/// <param name="Width">可选图片像素宽度</param>
/// <param name="Height">可选图片像素高度</param>
/// <param name="Caption">图片说明文字</param>
/// <param name="CreatedAtMs">上传 UTC 毫秒时间戳</param>
public sealed record TaskImageDto(
    string Id,
    string ImageId,
    string TaskId,
    string WorkspaceId,
    string FileName,
    string MimeType,
    long SizeBytes,
    int? Width,
    int? Height,
    string Caption,
    long CreatedAtMs);

/// <summary>
/// 表示白板画布或列表视图中的完整任务卡片对象
/// </summary>
/// <param name="Id">任务唯一标识</param>
/// <param name="TaskId">与 Id 相同的任务标识字段</param>
/// <param name="WorkspaceId">所属工作空间标识</param>
/// <param name="SectionId">所属泳道标识 (严格非空归属泳道)</param>
/// <param name="Title">任务标题</param>
/// <param name="Description">支持多行 Markdown 的任务详情描述</param>
/// <param name="Status">任务状态 (todo, in_progress, blocked, done 或 cancelled)</param>
/// <param name="Priority">任务优先级 (low, medium, high 或 urgent)</param>
/// <param name="Tags">任务标签数组</param>
/// <param name="Checklist">子检查项列表</param>
/// <param name="ChecklistCount">子检查项总数</param>
/// <param name="ChecklistDoneCount">已完成子检查项数量</param>
/// <param name="Images">附加图片元数据列表</param>
/// <param name="ImageCount">附加图片总数</param>
/// <param name="X">按所属泳道归一化的画布左上角 X 坐标</param>
/// <param name="Y">按所属泳道与垂直排序归一化的画布左上角 Y 坐标</param>
/// <param name="Width">按所属泳道内宽归一化的卡片像素宽度</param>
/// <param name="Height">卡片像素高度</param>
/// <param name="SortOrder">泳道内从 0 递增的垂直排序序号</param>
/// <param name="Color">卡片外观颜色标记</param>
/// <param name="StartAtMs">可选计划开始 UTC 毫秒时间戳</param>
/// <param name="DueAtMs">可选截止 UTC 毫秒时间戳</param>
/// <param name="RemindAtMs">可选提醒触发 UTC 毫秒时间戳</param>
/// <param name="ReminderFiredAtMs">已触发提醒的 UTC 毫秒时间戳</param>
/// <param name="EstimatedMinutes">可选预计耗时分钟数</param>
/// <param name="CompletedAtMs">进入 done 状态时记录的完成 UTC 毫秒时间戳</param>
/// <param name="LinkedPath">可选关联文件路径</param>
/// <param name="LinkedUrl">可选关联外部 HTTP 或 HTTPS 地址</param>
/// <param name="CreatedBy">创建者标识 (用户或 mcp:&lt;appId&gt;)</param>
/// <param name="UpdatedBy">最后更新者标识</param>
/// <param name="Revision">乐观并发版本号</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
public sealed record BoardTaskDto(
    string Id,
    string TaskId,
    string WorkspaceId,
    string SectionId,
    string Title,
    string Description,
    string Status,
    string Priority,
    string[] Tags,
    ChecklistItemDto[] Checklist,
    int ChecklistCount,
    int ChecklistDoneCount,
    TaskImageDto[] Images,
    int ImageCount,
    double X,
    double Y,
    double Width,
    double Height,
    int SortOrder,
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
    long UpdatedAtMs);

/// <summary>
/// 表示白板画布上的自由便签对象
/// </summary>
/// <param name="Id">便签唯一标识</param>
/// <param name="NoteId">与 Id 相同的便签标识字段</param>
/// <param name="WorkspaceId">所属工作空间标识</param>
/// <param name="Text">便签多行文本内容</param>
/// <param name="Color">便签背景色标识</param>
/// <param name="X">画布 X 坐标</param>
/// <param name="Y">画布 Y 坐标</param>
/// <param name="Width">便签像素宽度</param>
/// <param name="Height">便签像素高度</param>
/// <param name="CreatedBy">创建者标识</param>
/// <param name="UpdatedBy">最后修改者标识</param>
/// <param name="Revision">乐观并发版本号</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="UpdatedAtMs">最后修改 UTC 毫秒时间戳</param>
public sealed record StickyNoteDto(
    string Id,
    string NoteId,
    string WorkspaceId,
    string Text,
    string Color,
    double X,
    double Y,
    double Width,
    double Height,
    string CreatedBy,
    string UpdatedBy,
    long Revision,
    long CreatedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 表示同一工作空间内两条任务卡片之间的依赖或关联有向连线
/// </summary>
/// <param name="Id">连线唯一标识</param>
/// <param name="EdgeId">与 Id 相同的连线标识字段</param>
/// <param name="WorkspaceId">所属工作空间标识</param>
/// <param name="FromTaskId">起点任务标识</param>
/// <param name="ToTaskId">终点任务标识</param>
/// <param name="Kind">连线语义类型 (depends_on 或 relates_to)</param>
/// <param name="Label">可选连线文字标签</param>
/// <param name="CreatedBy">创建来源标识</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="UpdatedAtMs">更新 UTC 毫秒时间戳</param>
public sealed record BoardEdgeDto(
    string Id,
    string EdgeId,
    string WorkspaceId,
    string FromTaskId,
    string ToTaskId,
    string Kind,
    string? Label,
    string CreatedBy,
    long CreatedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 表示列出当前账号全部工作空间与默认空间标识的响应
/// </summary>
/// <param name="DefaultWorkspaceId">当前账号默认收件箱工作空间标识</param>
/// <param name="Items">工作空间摘要列表</param>
public sealed record WorkspaceListResponse(
    string DefaultWorkspaceId,
    WorkspaceDto[] Items);

/// <summary>
/// 表示单个工作空间白板完整画布快照响应
/// </summary>
/// <param name="Workspace">工作空间详情</param>
/// <param name="Sections">画布泳道与分组框列表</param>
/// <param name="Tasks">画布任务卡片列表 (含检查项与图片列表)</param>
/// <param name="Notes">画布便签列表</param>
/// <param name="Edges">任务间有向连线列表</param>
/// <param name="ServerTimeMs">服务端当前 UTC 毫秒时间戳</param>
public sealed record WorkspaceBoardSnapshot(
    WorkspaceDto Workspace,
    BoardSectionDto[] Sections,
    BoardTaskDto[] Tasks,
    StickyNoteDto[] Notes,
    BoardEdgeDto[] Edges,
    long ServerTimeMs);

/// <summary>
/// 表示新建工作空间的 REST 请求体
/// </summary>
/// <param name="Name">工作空间名称</param>
/// <param name="Description">可选工作空间语义描述</param>
/// <param name="Tags">可选工作空间标签数组</param>
/// <param name="LinkedPath">可选关联路径</param>
/// <param name="LinkedUrl">可选关联 HTTP 或 HTTPS 链接</param>
/// <param name="CreateDefaultSwimlanes">是否自动初始化四条状态绑定泳道 (默认 true)</param>
public sealed record CreateWorkspaceRequest(
    string Name,
    string? Description = null,
    string[]? Tags = null,
    string? LinkedPath = null,
    string? LinkedUrl = null,
    bool? CreateDefaultSwimlanes = null);

/// <summary>
/// 表示基于乐观锁更新工作空间元数据的 REST 请求体
/// </summary>
/// <param name="ExpectedRevision">客户端持有的当前版本号</param>
/// <param name="Name">可选新名称</param>
/// <param name="Description">可选新描述</param>
/// <param name="Status">可选新状态 (active 或 archived)</param>
/// <param name="IsDefault">可选是否设为默认收件箱空间</param>
/// <param name="Tags">可选替换标签数组</param>
/// <param name="LinkedPath">可选关联路径</param>
/// <param name="LinkedUrl">可选关联外部链接</param>
/// <param name="UpdateLinkedContext">是否显式覆盖或清空关联路径与链接</param>
public sealed record UpdateWorkspaceRequest(
    long ExpectedRevision,
    string? Name = null,
    string? Description = null,
    string? Status = null,
    bool? IsDefault = null,
    string[]? Tags = null,
    string? LinkedPath = null,
    string? LinkedUrl = null,
    bool? UpdateLinkedContext = null);

/// <summary>
/// 包装单个工作空间对象的响应信封
/// </summary>
/// <param name="Workspace">更新后的工作空间</param>
public sealed record WorkspaceEnvelopeResponse(WorkspaceDto Workspace);

/// <summary>
/// 表示新建画布泳道或自由分组框的 REST 请求体
/// </summary>
/// <param name="Name">泳道名称</param>
/// <param name="BoundStatus">可选绑定的任务状态</param>
/// <param name="Color">可选主题色标识</param>
/// <param name="X">可选画布 X 坐标</param>
/// <param name="Y">可选画布 Y 坐标</param>
/// <param name="Width">可选泳道宽度</param>
/// <param name="Height">可选泳道高度</param>
public sealed record CreateSectionRequest(
    string Name,
    string? BoundStatus = null,
    string? Color = null,
    double? X = null,
    double? Y = null,
    double? Width = null,
    double? Height = null);

/// <summary>
/// 表示更新画布泳道属性, 绑定状态或几何尺寸的 REST 请求体
/// </summary>
/// <param name="Name">可选新名称</param>
/// <param name="BoundStatus">可选新绑定状态</param>
/// <param name="UpdateBoundStatus">是否显式应用 BoundStatus (含清空为自由分组框)</param>
/// <param name="Color">可选主题色</param>
/// <param name="X">可选新 X 坐标</param>
/// <param name="Y">可选新 Y 坐标</param>
/// <param name="Width">可选新宽度</param>
/// <param name="Height">可选新高度</param>
/// <param name="SortOrder">可选新排序序号</param>
public sealed record UpdateSectionRequest(
    string? Name = null,
    string? BoundStatus = null,
    bool? UpdateBoundStatus = null,
    string? Color = null,
    double? X = null,
    double? Y = null,
    double? Width = null,
    double? Height = null,
    int? SortOrder = null);

/// <summary>
/// 包装单个泳道对象的响应信封
/// </summary>
/// <param name="Section">创建或更新后的泳道对象</param>
public sealed record SectionEnvelopeResponse(BoardSectionDto Section);

/// <summary>
/// 表示新建白板任务卡片的 REST 请求体
/// </summary>
/// <param name="Title">任务标题</param>
/// <param name="Description">可选多行描述</param>
/// <param name="SectionId">可选目标泳道标识, 为空时自动归入匹配状态泳道或首条泳道</param>
/// <param name="Status">可选初始状态</param>
/// <param name="Priority">可选初始优先级</param>
/// <param name="Tags">可选标签数组</param>
/// <param name="Checklist">可选子检查项数组</param>
/// <param name="StartAtMs">可选计划开始 UTC 毫秒时间戳</param>
/// <param name="DueAtMs">可选截止 UTC 毫秒时间戳</param>
/// <param name="RemindAtMs">可选提醒 UTC 毫秒时间戳</param>
/// <param name="EstimatedMinutes">可选预计耗时分钟数</param>
/// <param name="X">可选兼容画布 X 坐标, 持久化时按所属泳道归一化</param>
/// <param name="Y">可选兼容画布 Y 坐标, 持久化时按所属泳道与排序序号归一化</param>
/// <param name="Width">可选兼容卡片宽度, 持久化时按所属泳道内宽归一化</param>
/// <param name="Height">可选卡片高度</param>
/// <param name="Color">可选卡片颜色标识</param>
/// <param name="LinkedPath">可选关联路径</param>
/// <param name="LinkedUrl">可选关联 HTTP 或 HTTPS 链接</param>
/// <param name="TargetIndex">可选插入目标泳道的从 0 起算槽位序号, 省略时追加至泳道末尾</param>
/// <param name="SortOrder">可选兼容排序序号, TargetIndex 未指定时作为插入槽位</param>
public sealed record CreateTaskRequest(
    string Title,
    string? Description = null,
    string? SectionId = null,
    string? Status = null,
    string? Priority = null,
    string[]? Tags = null,
    ChecklistItemInputDto[]? Checklist = null,
    long? StartAtMs = null,
    long? DueAtMs = null,
    long? RemindAtMs = null,
    int? EstimatedMinutes = null,
    double? X = null,
    double? Y = null,
    double? Width = null,
    double? Height = null,
    string? Color = null,
    string? LinkedPath = null,
    string? LinkedUrl = null,
    int? TargetIndex = null,
    int? SortOrder = null);

/// <summary>
/// 表示基于乐观锁更新任务内容, 时间元数据, 垂直排序槽位或状态泳道归属的 REST 请求体
/// </summary>
/// <param name="ExpectedRevision">客户端持有的当前任务版本号</param>
/// <param name="Title">可选新标题</param>
/// <param name="Description">可选新描述</param>
/// <param name="SectionId">可选新泳道标识</param>
/// <param name="UpdateSectionId">是否显式更新泳道归属 (传空时保持原泳道或吸附匹配状态泳道)</param>
/// <param name="Status">可选新任务状态</param>
/// <param name="Priority">可选新优先级</param>
/// <param name="Tags">可选替换标签数组</param>
/// <param name="Checklist">可选替换检查项列表</param>
/// <param name="StartAtMs">可选计划开始毫秒时间戳</param>
/// <param name="UpdateStartAt">是否显式更新或清空计划开始时间</param>
/// <param name="DueAtMs">可选截止毫秒时间戳</param>
/// <param name="UpdateDueAt">是否显式更新或清空截止时间</param>
/// <param name="RemindAtMs">可选提醒毫秒时间戳</param>
/// <param name="UpdateRemindAt">是否显式更新或清空提醒时间</param>
/// <param name="EstimatedMinutes">可选预计耗时分钟数</param>
/// <param name="UpdateEstimatedMinutes">是否显式更新或清空预计耗时</param>
/// <param name="X">可选兼容 X 坐标, 服务端按所属泳道锁定归一化</param>
/// <param name="Y">可选兼容 Y 坐标, 服务端按泳道与垂直排序归一化</param>
/// <param name="Width">可选兼容宽度, 服务端按泳道内宽锁定归一化</param>
/// <param name="Height">可选新高度</param>
/// <param name="Color">可选新卡片颜色</param>
/// <param name="LinkedPath">可选关联路径</param>
/// <param name="LinkedUrl">可选关联链接</param>
/// <param name="UpdateLinkedContext">是否显式更新或清空关联路径与链接</param>
/// <param name="TargetIndex">可选目标泳道内垂直插入槽位序号 (优先于 SortOrder)</param>
/// <param name="SortOrder">可选兼容垂直排序序号 (TargetIndex 省略时采用)</param>
public sealed record UpdateTaskRequest(
    long ExpectedRevision,
    string? Title = null,
    string? Description = null,
    string? SectionId = null,
    bool? UpdateSectionId = null,
    string? Status = null,
    string? Priority = null,
    string[]? Tags = null,
    ChecklistItemInputDto[]? Checklist = null,
    long? StartAtMs = null,
    bool? UpdateStartAt = null,
    long? DueAtMs = null,
    bool? UpdateDueAt = null,
    long? RemindAtMs = null,
    bool? UpdateRemindAt = null,
    int? EstimatedMinutes = null,
    bool? UpdateEstimatedMinutes = null,
    double? X = null,
    double? Y = null,
    double? Width = null,
    double? Height = null,
    string? Color = null,
    string? LinkedPath = null,
    string? LinkedUrl = null,
    bool? UpdateLinkedContext = null,
    int? TargetIndex = null,
    int? SortOrder = null);

/// <summary>
/// 表示任务创建或更新成功后的响应信封, 包含可能的泳道自动扩容信息与受影响泳道的重排任务快照
/// </summary>
/// <param name="Task">最新任务对象</param>
/// <param name="UpdatedSection">当自动排布扩展了目标泳道高度时返回更新后的泳道对象</param>
/// <param name="ReorderedTasks">受影响泳道内按最新 sortOrder 排列的全部任务列表 (未直接编辑的兄弟卡片保持原 revision)</param>
public sealed record TaskMutationResponse(
    BoardTaskDto Task,
    BoardSectionDto? UpdatedSection = null,
    BoardTaskDto[]? ReorderedTasks = null);

/// <summary>
/// 表示上传任务图片成功后的响应信封
/// </summary>
/// <param name="Image">新保存的图片附件元数据</param>
/// <param name="TaskRevision">递增后的所属任务乐观锁版本号</param>
public sealed record UploadTaskImageResponse(
    TaskImageDto Image,
    long TaskRevision);

/// <summary>
/// 表示删除任务图片成功后的响应信封
/// </summary>
/// <param name="Deleted">固定为 true 表示已删除</param>
/// <param name="TaskRevision">递增后的所属任务乐观锁版本号</param>
public sealed record DeleteTaskImageResponse(
    bool Deleted,
    long TaskRevision);

/// <summary>
/// 表示通用删除成功的响应信封
/// </summary>
/// <param name="Deleted">固定为 true 表示删除成功</param>
public sealed record DeleteEntityResponse(bool Deleted);

/// <summary>
/// 表示新建白板便签的 REST 请求体
/// </summary>
/// <param name="Text">便签正文文本</param>
/// <param name="Content">可选兼容便签内容字段</param>
/// <param name="Color">可选便签颜色标识</param>
/// <param name="X">可选画布 X 坐标</param>
/// <param name="Y">可选画布 Y 坐标</param>
/// <param name="Width">可选便签宽度</param>
/// <param name="Height">可选便签高度</param>
public sealed record CreateNoteRequest(
    string? Text = null,
    string? Content = null,
    string? Color = null,
    double? X = null,
    double? Y = null,
    double? Width = null,
    double? Height = null);

/// <summary>
/// 表示更新白板便签文本, 颜色或位置的 REST 请求体
/// </summary>
/// <param name="ExpectedRevision">可选乐观并发版本号</param>
/// <param name="Text">可选新便签文本</param>
/// <param name="Content">可选兼容便签内容字段</param>
/// <param name="Color">可选新颜色标识</param>
/// <param name="X">可选新 X 坐标</param>
/// <param name="Y">可选新 Y 坐标</param>
/// <param name="Width">可选新宽度</param>
/// <param name="Height">可选新高度</param>
public sealed record UpdateNoteRequest(
    long? ExpectedRevision = null,
    string? Text = null,
    string? Content = null,
    string? Color = null,
    double? X = null,
    double? Y = null,
    double? Width = null,
    double? Height = null);

/// <summary>
/// 包装单个便签对象的响应信封
/// </summary>
/// <param name="Note">创建或更新后的便签对象</param>
public sealed record NoteEnvelopeResponse(StickyNoteDto Note);

/// <summary>
/// 表示在两条任务间创建依赖或关联连线的 REST 请求体
/// </summary>
/// <param name="FromTaskId">起点任务标识</param>
/// <param name="ToTaskId">终点任务标识</param>
/// <param name="Kind">连线类型 (depends_on 或 relates_to)</param>
/// <param name="Label">可选连线标签</param>
public sealed record CreateEdgeRequest(
    string FromTaskId,
    string ToTaskId,
    string Kind,
    string? Label = null);

/// <summary>
/// 包装单条连线对象的响应信封
/// </summary>
/// <param name="Edge">新建连线对象</param>
public sealed record EdgeEnvelopeResponse(BoardEdgeDto Edge);

/// <summary>
/// 表示桌面小组件只读汇总计数与焦点任务响应
/// </summary>
/// <param name="ActiveWorkspaceCount">活跃工作空间数量</param>
/// <param name="TodoCount">待办任务总数</param>
/// <param name="InProgressCount">进行中任务总数</param>
/// <param name="BlockedCount">已阻塞任务总数</param>
/// <param name="DoneCount">已完成任务总数</param>
/// <param name="OverdueCount">未完成且已逾期任务总数</param>
/// <param name="FocusTasks">按逾期与优先级排序的焦点任务列表</param>
public sealed record WidgetSummaryResponse(
    int ActiveWorkspaceCount,
    int TodoCount,
    int InProgressCount,
    int BlockedCount,
    int DoneCount,
    int OverdueCount,
    BoardTaskDto[] FocusTasks);

/// <summary>
/// 表示经 /events/stream SSE 实时推送的白板更新通知数据帧
/// </summary>
/// <param name="WorkspaceId">发生变更的工作空间标识</param>
/// <param name="EntityKind">变更实体类别 (workspace, section, task, image, note 或 edge)</param>
/// <param name="EntityId">变更实体标识</param>
/// <param name="Action">变更动作 (created, updated, deleted 或 reminder_fired)</param>
/// <param name="TimestampMs">事件产生 UTC 毫秒时间戳</param>
public sealed record BoardUpdatedEventDto(
    string WorkspaceId,
    string EntityKind,
    string EntityId,
    string Action,
    long TimestampMs);

/// <summary>
/// 表示静态 MCP 匹配候选工作空间的请求契约
/// </summary>
internal sealed class McpWorkspaceMatchRequest
{
    /// <summary>
    /// 获取或初始化可选语义匹配查询词
    /// </summary>
    public string? Query { get; init; }

    /// <summary>
    /// 获取或初始化是否包含已归档工作空间 (兼容 0 或 1 整数与布尔值)
    /// </summary>
    [JsonConverter(typeof(FlexibleNullableBoolConverter))]
    public bool? IncludeArchived { get; init; }

    /// <summary>
    /// 获取或初始化最大返回候选条数
    /// </summary>
    public int? Limit { get; init; }
}

/// <summary>
/// 表示 MCP 工作空间匹配结果中的精简泳道描述
/// </summary>
/// <param name="SectionId">泳道标识</param>
/// <param name="Name">泳道名称</param>
/// <param name="BoundStatus">绑定状态</param>
public sealed record McpSectionBriefDto(
    string SectionId,
    string Name,
    string? BoundStatus);

/// <summary>
/// 表示 MCP 工作空间语义评分匹配的单个候选条目
/// </summary>
/// <param name="WorkspaceId">工作空间标识</param>
/// <param name="Name">工作空间名称</param>
/// <param name="Description">工作空间描述</param>
/// <param name="Status">工作空间状态</param>
/// <param name="IsDefault">是否为默认收件箱</param>
/// <param name="Tags">标签数组</param>
/// <param name="LinkedPath">可选关联路径</param>
/// <param name="LinkedUrl">可选关联链接</param>
/// <param name="Score">综合语义匹配得分</param>
/// <param name="MatchReason">命中维度原因说明</param>
/// <param name="ActiveTaskCount">活跃任务计数</param>
/// <param name="Sections">工作空间内泳道列表</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
public sealed record McpWorkspaceMatchItemDto(
    string WorkspaceId,
    string Name,
    string Description,
    string Status,
    bool IsDefault,
    string[] Tags,
    string? LinkedPath,
    string? LinkedUrl,
    int Score,
    string MatchReason,
    int ActiveTaskCount,
    McpSectionBriefDto[] Sections,
    long UpdatedAtMs);

/// <summary>
/// 表示 MCP 工作空间语义匹配响应对象
/// </summary>
/// <param name="DefaultWorkspaceId">默认收件箱工作空间标识</param>
/// <param name="Matches">按分数降序排列的候选工作空间列表</param>
public sealed record McpWorkspaceMatchResponse(
    string DefaultWorkspaceId,
    McpWorkspaceMatchItemDto[] Matches);

/// <summary>
/// 表示 MCP 检视工作空间时的泳道计数摘要
/// </summary>
/// <param name="SectionId">泳道标识</param>
/// <param name="Name">泳道名称</param>
/// <param name="BoundStatus">绑定状态</param>
/// <param name="Color">主题色</param>
/// <param name="TaskCount">该泳道内任务数</param>
public sealed record McpInspectSectionDto(
    string SectionId,
    string Name,
    string? BoundStatus,
    string Color,
    int TaskCount);

/// <summary>
/// 表示工作空间各任务状态分布统计对象
/// </summary>
internal sealed class McpStatusCountsDto
{
    /// <summary>
    /// 获取或初始化待办状态任务数
    /// </summary>
    [JsonPropertyName("todo")]
    public int Todo { get; init; }

    /// <summary>
    /// 获取或初始化进行中状态任务数
    /// </summary>
    [JsonPropertyName("in_progress")]
    public int InProgress { get; init; }

    /// <summary>
    /// 获取或初始化已阻塞状态任务数
    /// </summary>
    [JsonPropertyName("blocked")]
    public int Blocked { get; init; }

    /// <summary>
    /// 获取或初始化已完成状态任务数
    /// </summary>
    [JsonPropertyName("done")]
    public int Done { get; init; }

    /// <summary>
    /// 获取或初始化已取消状态任务数
    /// </summary>
    [JsonPropertyName("cancelled")]
    public int Cancelled { get; init; }
}

/// <summary>
/// 表示 MCP 检视工作空间返回的精简便签条目
/// </summary>
/// <param name="NoteId">便签标识</param>
/// <param name="Text">便签正文</param>
/// <param name="UpdatedAtMs">更新时间毫秒数</param>
public sealed record McpNoteBriefDto(
    string NoteId,
    string Text,
    long UpdatedAtMs);

/// <summary>
/// 表示 MCP 检视工作空间返回的精简连线条目
/// </summary>
/// <param name="EdgeId">连线标识</param>
/// <param name="FromTaskId">起点任务标识</param>
/// <param name="ToTaskId">终点任务标识</param>
/// <param name="Kind">连线类型</param>
public sealed record McpEdgeBriefDto(
    string EdgeId,
    string FromTaskId,
    string ToTaskId,
    string Kind);

/// <summary>
/// 表示 MCP 任务检索与检视中的精简图片摘要
/// </summary>
/// <param name="ImageId">32 位小写十六进制图片标识</param>
/// <param name="FileName">文件名</param>
/// <param name="MimeType">真实 MIME 类型</param>
/// <param name="SizeBytes">字节大小</param>
/// <param name="Caption">图片说明</param>
public sealed record McpTaskImageBriefDto(
    string ImageId,
    string FileName,
    string MimeType,
    long SizeBytes,
    string Caption);

/// <summary>
/// 表示面向 MCP 受控工具输出的任务摘要对象
/// </summary>
/// <param name="TaskId">任务标识</param>
/// <param name="WorkspaceId">工作空间标识</param>
/// <param name="SectionId">所属泳道标识 (严格非空)</param>
/// <param name="SortOrder">泳道内从 0 递增的垂直排序序号</param>
/// <param name="Title">任务标题</param>
/// <param name="Description">任务描述</param>
/// <param name="Status">任务状态</param>
/// <param name="Priority">任务优先级</param>
/// <param name="Tags">标签数组</param>
/// <param name="ChecklistCount">检查项总数</param>
/// <param name="ChecklistDoneCount">已完成检查项数</param>
/// <param name="ImageCount">附加图片数</param>
/// <param name="Images">图片脱敏摘要列表</param>
/// <param name="StartAtMs">计划开始毫秒时间戳</param>
/// <param name="DueAtMs">截止毫秒时间戳</param>
/// <param name="RemindAtMs">提醒毫秒时间戳</param>
/// <param name="EstimatedMinutes">预计耗时分钟数</param>
/// <param name="CompletedAtMs">完成毫秒时间戳</param>
/// <param name="LinkedPath">关联路径</param>
/// <param name="LinkedUrl">关联链接</param>
/// <param name="CreatedBy">创建来源</param>
/// <param name="UpdatedBy">更新来源</param>
/// <param name="Revision">当前乐观锁版本号</param>
/// <param name="UpdatedAtMs">最后更新毫秒时间戳</param>
public sealed record McpTaskItemDto(
    string TaskId,
    string WorkspaceId,
    string SectionId,
    int SortOrder,
    string Title,
    string Description,
    string Status,
    string Priority,
    string[] Tags,
    int ChecklistCount,
    int ChecklistDoneCount,
    int ImageCount,
    McpTaskImageBriefDto[] Images,
    long? StartAtMs,
    long? DueAtMs,
    long? RemindAtMs,
    int? EstimatedMinutes,
    long? CompletedAtMs,
    string? LinkedPath,
    string? LinkedUrl,
    string CreatedBy,
    string UpdatedBy,
    long Revision,
    long UpdatedAtMs);

/// <summary>
/// 表示 MCP 检视指定工作空间的完整摘要响应
/// </summary>
/// <param name="Workspace">工作空间元数据</param>
/// <param name="Sections">泳道与计数列表</param>
/// <param name="StatusCounts">各状态任务计数</param>
/// <param name="Notes">便签摘要列表</param>
/// <param name="RecentTasks">近期更新的至多 50 条任务</param>
/// <param name="Edges">依赖与关联连线列表</param>
internal sealed record McpWorkspaceInspectResponse(
    WorkspaceDto Workspace,
    McpInspectSectionDto[] Sections,
    McpStatusCountsDto StatusCounts,
    McpNoteBriefDto[] Notes,
    McpTaskItemDto[] RecentTasks,
    McpEdgeBriefDto[] Edges);

/// <summary>
/// 表示 MCP 检索任务的过滤请求体
/// </summary>
/// <param name="WorkspaceId">可选限定工作空间标识</param>
/// <param name="Query">可选关键词过滤</param>
/// <param name="Status">可选状态过滤</param>
/// <param name="Priority">可选优先级过滤</param>
/// <param name="Limit">可选返回条数上限 (1 到 50)</param>
public sealed record McpTaskSearchRequest(
    string? WorkspaceId = null,
    string? Query = null,
    string? Status = null,
    string? Priority = null,
    int? Limit = null);

/// <summary>
/// 表示 MCP 检索任务的响应对象
/// </summary>
/// <param name="Total">匹配过滤条件的任务总数</param>
/// <param name="Tasks">按更新时间排序的当前批次任务列表</param>
public sealed record McpTaskSearchResponse(
    int Total,
    McpTaskItemDto[] Tasks);

/// <summary>
/// 表示 MCP 幂等创建工作空间的请求体
/// </summary>
/// <param name="OperationId">幂等操作标识</param>
/// <param name="CallerAppId">发起调用的应用标识</param>
/// <param name="BatchId">可选票据批次标识</param>
/// <param name="Name">工作空间名称</param>
/// <param name="Description">可选工作空间描述</param>
/// <param name="TagsCsv">可选逗号分隔标签字符串</param>
/// <param name="LinkedPath">可选关联路径</param>
/// <param name="LinkedUrl">可选关联 HTTP 或 HTTPS 地址</param>
public sealed record McpCreateWorkspaceRequest(
    string OperationId,
    string? CallerAppId,
    string? BatchId,
    string Name,
    string? Description = null,
    string? TagsCsv = null,
    string? LinkedPath = null,
    string? LinkedUrl = null);

/// <summary>
/// 表示 MCP 幂等创建工作空间的响应对象
/// </summary>
/// <param name="OperationId">原样回显的幂等操作标识</param>
/// <param name="Created">首次创建为 true, 幂等重放为 false</param>
/// <param name="Workspace">创建的工作空间对象</param>
/// <param name="Sections">初始化的默认状态泳道列表</param>
public sealed record McpCreateWorkspaceResponse(
    string OperationId,
    bool Created,
    WorkspaceDto Workspace,
    BoardSectionDto[] Sections);

/// <summary>
/// 表示 MCP 幂等创建白板任务卡片的请求体
/// </summary>
/// <param name="OperationId">幂等操作标识</param>
/// <param name="CallerAppId">发起调用的应用标识</param>
/// <param name="BatchId">可选票据批次标识</param>
/// <param name="WorkspaceId">目标工作空间标识</param>
/// <param name="Title">任务标题</param>
/// <param name="Description">可选多行描述</param>
/// <param name="SectionId">可选目标泳道标识</param>
/// <param name="Status">可选任务状态</param>
/// <param name="Priority">可选任务优先级</param>
/// <param name="TagsCsv">可选逗号分隔标签文本</param>
/// <param name="ChecklistLines">可选按换行分隔的检查项文本</param>
/// <param name="StartAtMs">可选计划开始毫秒时间戳</param>
/// <param name="DueAtMs">可选截止毫秒时间戳</param>
/// <param name="RemindAtMs">可选提醒毫秒时间戳</param>
/// <param name="EstimatedMinutes">可选预计耗时分钟数</param>
/// <param name="DependsOnTaskId">可选前置依赖任务标识</param>
/// <param name="LinkedPath">可选关联路径</param>
/// <param name="LinkedUrl">可选关联 HTTP 或 HTTPS 地址</param>
/// <param name="TargetIndex">可选泳道内插入位置索引</param>
/// <param name="SortOrder">可选兼容排序序号</param>
public sealed record McpCreateTaskRequest(
    string OperationId,
    string? CallerAppId,
    string? BatchId,
    string WorkspaceId,
    string Title,
    string? Description = null,
    string? SectionId = null,
    string? Status = null,
    string? Priority = null,
    string? TagsCsv = null,
    string? ChecklistLines = null,
    long? StartAtMs = null,
    long? DueAtMs = null,
    long? RemindAtMs = null,
    int? EstimatedMinutes = null,
    string? DependsOnTaskId = null,
    string? LinkedPath = null,
    string? LinkedUrl = null,
    int? TargetIndex = null,
    int? SortOrder = null);

/// <summary>
/// 表示 MCP 幂等创建任务的响应对象
/// </summary>
/// <param name="OperationId">幂等操作标识</param>
/// <param name="Created">首次创建为 true, 幂等重放为 false</param>
/// <param name="Task">创建的任务对象</param>
public sealed record McpCreateTaskResponse(
    string OperationId,
    bool Created,
    McpTaskItemDto Task);

/// <summary>
/// 表示 MCP 基于乐观锁版本号幂等更新任务的请求体
/// </summary>
/// <param name="OperationId">幂等操作标识</param>
/// <param name="CallerAppId">发起调用的应用标识</param>
/// <param name="BatchId">可选票据批次标识</param>
/// <param name="ExpectedRevision">期望的当前任务乐观锁版本号</param>
/// <param name="Title">可选新标题</param>
/// <param name="Description">可选新描述</param>
/// <param name="SectionId">可选新泳道标识</param>
/// <param name="Status">可选新状态</param>
/// <param name="Priority">可选新优先级</param>
/// <param name="TagsCsv">可选逗号分隔标签</param>
/// <param name="ChecklistLines">可选换行分隔检查项</param>
/// <param name="StartAtMs">可选计划开始毫秒数 (传 0 清空)</param>
/// <param name="DueAtMs">可选截止毫秒数 (传 0 清空)</param>
/// <param name="RemindAtMs">可选提醒毫秒数 (传 0 清空)</param>
/// <param name="EstimatedMinutes">可选预计耗时分钟数 (传 0 清空)</param>
/// <param name="TargetIndex">可选目标泳道内垂直插入位置索引</param>
/// <param name="SortOrder">可选兼容排序序号</param>
public sealed record McpUpdateTaskRequest(
    string OperationId,
    string? CallerAppId,
    string? BatchId,
    long ExpectedRevision,
    string? Title = null,
    string? Description = null,
    string? SectionId = null,
    string? Status = null,
    string? Priority = null,
    string? TagsCsv = null,
    string? ChecklistLines = null,
    long? StartAtMs = null,
    long? DueAtMs = null,
    long? RemindAtMs = null,
    int? EstimatedMinutes = null,
    int? TargetIndex = null,
    int? SortOrder = null);

/// <summary>
/// 表示 MCP 幂等更新任务的响应对象
/// </summary>
/// <param name="OperationId">幂等操作标识</param>
/// <param name="Updated">固定为 true 表示更新已生效</param>
/// <param name="Task">更新后的任务摘要对象</param>
public sealed record McpUpdateTaskResponse(
    string OperationId,
    bool Updated,
    McpTaskItemDto Task);

/// <summary>
/// 表示 MCP 幂等添加或移除任务连线的请求体
/// </summary>
/// <param name="OperationId">幂等操作标识</param>
/// <param name="CallerAppId">发起调用的应用标识</param>
/// <param name="BatchId">可选票据批次标识</param>
/// <param name="WorkspaceId">所属工作空间标识</param>
/// <param name="FromTaskId">起点任务标识</param>
/// <param name="ToTaskId">终点任务标识</param>
/// <param name="Kind">连线类型 (depends_on 或 relates_to)</param>
/// <param name="Action">操作动作 (add 或 remove, 默认 add)</param>
public sealed record McpEdgeMutationRequest(
    string OperationId,
    string? CallerAppId,
    string? BatchId,
    string WorkspaceId,
    string FromTaskId,
    string ToTaskId,
    string Kind,
    string? Action = null);

/// <summary>
/// 表示 MCP 幂等变更任务连线的响应对象
/// </summary>
/// <param name="OperationId">幂等操作标识</param>
/// <param name="Action">实际执行的动作 (add 或 remove)</param>
/// <param name="EdgeId">连线标识 (移除不存在连线时为空字符串)</param>
/// <param name="WorkspaceId">所属工作空间标识</param>
/// <param name="FromTaskId">起点任务标识</param>
/// <param name="ToTaskId">终点任务标识</param>
/// <param name="Kind">连线类型</param>
/// <param name="UpdatedAtMs">操作完成 UTC 毫秒时间戳</param>
public sealed record McpEdgeMutationResponse(
    string OperationId,
    string Action,
    string EdgeId,
    string WorkspaceId,
    string FromTaskId,
    string ToTaskId,
    string Kind,
    long UpdatedAtMs);

/// <summary>
/// 个人白板全部 REST, SSE, 数据库存储片段与 MCP 服务契约的零反射编译期 JSON 源生成上下文
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(ChecklistItemDto[]))]
[JsonSerializable(typeof(ChecklistItemInputDto[]))]
[JsonSerializable(typeof(TaskImageDto[]))]
[JsonSerializable(typeof(WorkspaceDto))]
[JsonSerializable(typeof(WorkspaceDto[]))]
[JsonSerializable(typeof(BoardSectionDto))]
[JsonSerializable(typeof(BoardSectionDto[]))]
[JsonSerializable(typeof(BoardTaskDto))]
[JsonSerializable(typeof(BoardTaskDto[]))]
[JsonSerializable(typeof(StickyNoteDto))]
[JsonSerializable(typeof(StickyNoteDto[]))]
[JsonSerializable(typeof(BoardEdgeDto))]
[JsonSerializable(typeof(BoardEdgeDto[]))]
[JsonSerializable(typeof(WorkspaceListResponse))]
[JsonSerializable(typeof(WorkspaceBoardSnapshot))]
[JsonSerializable(typeof(CreateWorkspaceRequest))]
[JsonSerializable(typeof(UpdateWorkspaceRequest))]
[JsonSerializable(typeof(WorkspaceEnvelopeResponse))]
[JsonSerializable(typeof(CreateSectionRequest))]
[JsonSerializable(typeof(UpdateSectionRequest))]
[JsonSerializable(typeof(SectionEnvelopeResponse))]
[JsonSerializable(typeof(CreateTaskRequest))]
[JsonSerializable(typeof(UpdateTaskRequest))]
[JsonSerializable(typeof(TaskMutationResponse))]
[JsonSerializable(typeof(UploadTaskImageResponse))]
[JsonSerializable(typeof(DeleteTaskImageResponse))]
[JsonSerializable(typeof(DeleteEntityResponse))]
[JsonSerializable(typeof(CreateNoteRequest))]
[JsonSerializable(typeof(UpdateNoteRequest))]
[JsonSerializable(typeof(NoteEnvelopeResponse))]
[JsonSerializable(typeof(CreateEdgeRequest))]
[JsonSerializable(typeof(EdgeEnvelopeResponse))]
[JsonSerializable(typeof(WidgetSummaryResponse))]
[JsonSerializable(typeof(BoardUpdatedEventDto))]
[JsonSerializable(typeof(McpWorkspaceMatchRequest))]
[JsonSerializable(typeof(McpWorkspaceMatchResponse))]
[JsonSerializable(typeof(McpWorkspaceInspectResponse))]
[JsonSerializable(typeof(McpTaskSearchRequest))]
[JsonSerializable(typeof(McpTaskSearchResponse))]
[JsonSerializable(typeof(McpCreateWorkspaceRequest))]
[JsonSerializable(typeof(McpCreateWorkspaceResponse))]
[JsonSerializable(typeof(McpCreateTaskRequest))]
[JsonSerializable(typeof(McpCreateTaskResponse))]
[JsonSerializable(typeof(McpUpdateTaskRequest))]
[JsonSerializable(typeof(McpUpdateTaskResponse))]
[JsonSerializable(typeof(McpEdgeMutationRequest))]
[JsonSerializable(typeof(McpEdgeMutationResponse))]
internal sealed partial class BoardJsonContext : JsonSerializerContext
{
}
