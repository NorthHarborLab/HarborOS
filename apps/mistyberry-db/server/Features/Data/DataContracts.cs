using System.Text.Json;
using System.Text.Json.Serialization;

namespace MistyBerry.DataStudio;

/// <summary>
/// 开启有状态交互式事务会话的请求
/// </summary>
/// <param name="ConnectionId">已保存连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选覆盖的目标数据库名</param>
/// <param name="Schema">可选默认模式名</param>
/// <param name="IsolationLevel">可选事务隔离级别如 readCommitted, repeatableRead 或 serializable</param>
internal sealed record TransactionBeginInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string? IsolationLevel = null);

/// <summary>
/// 表示当前活跃的有状态事务会话元数据快照
/// </summary>
/// <param name="TransactionId">事务会话唯一标识</param>
/// <param name="ConnectionId">关联连接标识</param>
/// <param name="Engine">数据库引擎标识</param>
/// <param name="Database">绑定的数据库名</param>
/// <param name="Schema">绑定的默认模式名</param>
/// <param name="IsolationLevel">生效的隔离级别名称</param>
/// <param name="StartedAt">事务开启时间</param>
/// <param name="LastActiveAt">最近一次活动时间</param>
/// <param name="ExpiresAt">空闲自动回滚截止时间</param>
/// <param name="StatementCount">事务内已执行语句计数</param>
internal sealed record TransactionSessionInfo(
    string TransactionId,
    string? ConnectionId,
    string Engine,
    string? Database,
    string? Schema,
    string IsolationLevel,
    DateTimeOffset StartedAt,
    DateTimeOffset LastActiveAt,
    DateTimeOffset ExpiresAt,
    int StatementCount);

/// <summary>
/// 当前账号活跃事务会话列表响应
/// </summary>
/// <param name="Items">活跃事务列表</param>
/// <param name="Total">活跃事务总数</param>
internal sealed record TransactionSessionList(
    TransactionSessionInfo[] Items,
    int Total);

/// <summary>
/// 提交或回滚指定事务会话的请求
/// </summary>
/// <param name="TransactionId">事务会话唯一标识</param>
/// <param name="ConfirmWrite">写操作二次确认标记</param>
internal sealed record TransactionActionInput(
    string TransactionId,
    bool ConfirmWrite = true);

/// <summary>
/// 提交或回滚事务会话后的执行结果
/// </summary>
/// <param name="TransactionId">事务会话唯一标识</param>
/// <param name="Status">最终状态 committed 或 rolled_back</param>
/// <param name="CompletedAt">完成时间戳</param>
internal sealed record TransactionActionResult(
    string TransactionId,
    string Status,
    DateTimeOffset CompletedAt);

/// <summary>
/// 表示单条原子筛选条件节点
/// </summary>
/// <param name="Id">可选前端节点标识</param>
/// <param name="Enabled">该条件是否参与编译生效</param>
/// <param name="Column">目标列名</param>
/// <param name="Operator">20 类筛选运算符之一</param>
/// <param name="Value">单值或范围起始值</param>
/// <param name="SecondValue">范围结束值, 用于 between 与 notBetween</param>
/// <param name="Values">列表多值集合, 用于 inList 与 notInList</param>
internal sealed record FilterConditionItem(
    string? Id = null,
    bool Enabled = true,
    string Column = "",
    string Operator = "eq",
    string? Value = null,
    string? SecondValue = null,
    string[]? Values = null);

/// <summary>
/// 表示支持 AND 与 OR 括号嵌套的递归组合筛选条件树节点
/// </summary>
/// <param name="Id">可选前端节点标识</param>
/// <param name="Kind">节点类型 group 或 condition</param>
/// <param name="Enabled">该分组或条件是否参与编译生效</param>
/// <param name="Logic">括号组逻辑连接符 AND 或 OR</param>
/// <param name="Column">当节点为单条条件时的列名</param>
/// <param name="Operator">当节点为单条条件时的运算符</param>
/// <param name="Value">当节点为单条条件时的主比较值</param>
/// <param name="SecondValue">当节点为范围条件时的第二比较值</param>
/// <param name="Values">当节点为列表条件时的多值数组</param>
/// <param name="Children">统一递归子节点列表</param>
/// <param name="Conditions">可选平铺原子条件列表</param>
/// <param name="Groups">可选嵌套子分组列表</param>
internal sealed record FilterGroupNode(
    string? Id = null,
    string? Kind = "group",
    bool Enabled = true,
    string Logic = "AND",
    string? Column = null,
    string? Operator = null,
    string? Value = null,
    string? SecondValue = null,
    string[]? Values = null,
    FilterGroupNode[]? Children = null,
    FilterConditionItem[]? Conditions = null,
    FilterGroupNode[]? Groups = null);

/// <summary>
/// 表示多列排序构建器中的单条排序规则
/// </summary>
/// <param name="Column">排序列名</param>
/// <param name="Direction">排序方向 ASC 或 DESC</param>
/// <param name="Enabled">该排序项是否启用</param>
internal sealed record SortSpecItem(
    string Column,
    string Direction = "ASC",
    bool Enabled = true);

/// <summary>
/// 表示用户在单表下保存的命名表配置文件方案
/// </summary>
/// <param name="Id">方案唯一标识</param>
/// <param name="Name">方案显示名称</param>
/// <param name="FilterTree">保存的组合筛选树</param>
/// <param name="Sorts">保存的多列排序项</param>
/// <param name="ColumnOrder">保存的列显示顺序</param>
/// <param name="HiddenColumns">保存的隐藏列名集合</param>
/// <param name="ShowFieldName">三行表头是否展示字段名行</param>
/// <param name="ShowDataType">三行表头是否展示字段类型</param>
/// <param name="ShowComment">三行表头是否展示字段说明</param>
/// <param name="LimitEnabled">是否开启限制记录数</param>
/// <param name="RowLimit">单页或最多数据量上限</param>
/// <param name="PageSize">分页单页记录数</param>
/// <param name="IncludeTotalCount">浏览时是否默认计算精确总行数</param>
internal sealed record TableProfilePreset(
    string Id,
    string Name,
    FilterGroupNode? FilterTree = null,
    SortSpecItem[]? Sorts = null,
    string[]? ColumnOrder = null,
    string[]? HiddenColumns = null,
    bool ShowFieldName = true,
    bool ShowDataType = true,
    bool ShowComment = true,
    bool LimitEnabled = true,
    int RowLimit = 100,
    int PageSize = 100,
    bool IncludeTotalCount = true);

/// <summary>
/// 读取单表本地表视图配置的定位请求
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选数据库名</param>
/// <param name="Schema">可选模式名</param>
/// <param name="Table">目标表名</param>
internal sealed record TableConfigQueryInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Table = "");

/// <summary>
/// 保存单表本地三行表头, 列顺序, 隐藏列与表配置文件方案的请求
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选数据库名</param>
/// <param name="Schema">可选模式名</param>
/// <param name="Table">目标表名</param>
/// <param name="ShowFieldName">是否显示字段名行</param>
/// <param name="ShowDataType">是否显示字段类型行</param>
/// <param name="ShowComment">是否显示字段说明行</param>
/// <param name="ColumnOrder">拖拽后的列顺序</param>
/// <param name="HiddenColumns">隐藏列名数组</param>
/// <param name="LimitEnabled">是否启用限制记录数</param>
/// <param name="RowLimit">限制记录数上限, 最高 50000</param>
/// <param name="PageSize">单页显示记录数, 最高 50000</param>
/// <param name="IncludeTotalCount">浏览时是否默认计算精确总行数</param>
/// <param name="ActiveProfileId">当前激活的表配置文件标识</param>
/// <param name="Profiles">命名表配置文件集合</param>
internal sealed record TableConfigSaveInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Table = "",
    bool ShowFieldName = true,
    bool ShowDataType = true,
    bool ShowComment = true,
    string[]? ColumnOrder = null,
    string[]? HiddenColumns = null,
    bool LimitEnabled = true,
    int RowLimit = 100,
    int PageSize = 100,
    bool IncludeTotalCount = true,
    string? ActiveProfileId = null,
    TableProfilePreset[]? Profiles = null);

/// <summary>
/// 单表持久化的本地视图与表头配置对象
/// </summary>
/// <param name="TargetKey">连接或文件隔离键</param>
/// <param name="DbName">数据库名</param>
/// <param name="SchemaName">模式名</param>
/// <param name="TableName">表名</param>
/// <param name="ShowFieldName">是否显示字段名行</param>
/// <param name="ShowDataType">是否显示字段类型行</param>
/// <param name="ShowComment">是否显示字段说明行</param>
/// <param name="ColumnOrder">本地列显示顺序</param>
/// <param name="HiddenColumns">隐藏列名数组</param>
/// <param name="LimitEnabled">是否启用限制记录</param>
/// <param name="RowLimit">记录数上限</param>
/// <param name="PageSize">单页显示记录数</param>
/// <param name="IncludeTotalCount">浏览时是否默认计算精确总行数</param>
/// <param name="ActiveProfileId">当前激活的表配置文件标识</param>
/// <param name="Profiles">命名表配置文件列表</param>
/// <param name="UpdatedAt">最近保存时间</param>
internal sealed record TableViewConfig(
    string TargetKey,
    string DbName,
    string SchemaName,
    string TableName,
    bool ShowDataType,
    bool ShowComment,
    string[] ColumnOrder,
    string[] HiddenColumns,
    bool LimitEnabled,
    int RowLimit,
    string? ActiveProfileId,
    TableProfilePreset[] Profiles,
    DateTimeOffset? UpdatedAt,
    bool ShowFieldName = true,
    int PageSize = 100,
    bool IncludeTotalCount = true);

/// <summary>
/// 新建或更新命名保存 SQL 查询的请求
/// </summary>
/// <param name="Id">已有查询标识, 为空时新建</param>
/// <param name="ConnectionId">关联连接标识</param>
/// <param name="Database">关联数据库名</param>
/// <param name="Schema">关联模式名</param>
/// <param name="Name">查询显示名称</param>
/// <param name="Folder">可选分组目录名</param>
/// <param name="SqlText">SQL 语句正文</param>
internal sealed record SavedQueryInput(
    string? Id = null,
    string? ConnectionId = null,
    string? Database = null,
    string? Schema = null,
    string Name = "",
    string? Folder = null,
    string SqlText = "");

/// <summary>
/// 已保存的命名 SQL 查询条目
/// </summary>
/// <param name="Id">查询唯一标识</param>
/// <param name="ConnectionId">关联连接标识</param>
/// <param name="DbName">关联数据库名</param>
/// <param name="SchemaName">关联模式名</param>
/// <param name="Name">查询显示名称</param>
/// <param name="Folder">分组目录名</param>
/// <param name="SqlText">SQL 语句正文</param>
/// <param name="CreatedAt">创建时间</param>
/// <param name="UpdatedAt">最后修改时间</param>
internal sealed record SavedQueryItem(
    string Id,
    string ConnectionId,
    string DbName,
    string SchemaName,
    string Name,
    string Folder,
    string SqlText,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// 已保存命名 SQL 查询列表响应
/// </summary>
/// <param name="Items">已保存查询数组</param>
/// <param name="Total">查询总数</param>
internal sealed record SavedQueryList(
    SavedQueryItem[] Items,
    int Total);

/// <summary>
/// 单条 SQL 执行历史记录条目
/// </summary>
/// <param name="Id">历史记录唯一标识</param>
/// <param name="ConnectionId">连接标识或授权标记</param>
/// <param name="DbName">执行时的数据库名</param>
/// <param name="SchemaName">执行时的模式名</param>
/// <param name="SqlText">执行的 SQL 文本</param>
/// <param name="Classification">读写分类 read, write 或 ddl</param>
/// <param name="DurationMs">耗时毫秒数</param>
/// <param name="AffectedRows">累计影响行数</param>
/// <param name="Status">执行状态 success 或 error</param>
/// <param name="ExecutedAt">执行时间戳</param>
internal sealed record QueryHistoryEntry(
    string Id,
    string ConnectionId,
    string DbName,
    string SchemaName,
    string SqlText,
    string Classification,
    long DurationMs,
    long AffectedRows,
    string Status,
    DateTimeOffset ExecutedAt);

/// <summary>
/// SQL 执行历史列表响应
/// </summary>
/// <param name="Items">历史记录数组</param>
/// <param name="Total">返回记录数</param>
internal sealed record QueryHistoryList(
    QueryHistoryEntry[] Items,
    int Total);

/// <summary>
/// 支撑三行富表头与外键穿透的增强列元数据
/// </summary>
/// <param name="Name">列名</param>
/// <param name="DataType">数据库列声明类型</param>
/// <param name="Comment">列注释说明文本</param>
/// <param name="IsPrimaryKey">是否为主键列</param>
/// <param name="PrimaryKeyOrder">联合主键中的从 1 开始序号, 非主键为 0</param>
/// <param name="IsForeignKey">是否为外键引用列</param>
/// <param name="FkTargetSchema">外键引用目标模式名</param>
/// <param name="FkTargetTable">外键引用目标表名</param>
/// <param name="FkTargetColumn">外键引用目标列名</param>
/// <param name="Nullable">是否允许 NULL 值</param>
/// <param name="DefaultValue">默认值表达式</param>
/// <param name="IsAutoIncrement">是否为自增或标识列</param>
internal sealed record TableColumnRichMeta(
    string Name,
    string DataType,
    string? Comment,
    bool IsPrimaryKey,
    int PrimaryKeyOrder,
    bool IsForeignKey,
    string? FkTargetSchema,
    string? FkTargetTable,
    string? FkTargetColumn,
    bool Nullable,
    string? DefaultValue,
    bool IsAutoIncrement);

/// <summary>
/// 升级版单表数据浏览请求, 支持未提交事务读取, 50000 行上限与组合筛选排序
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选覆盖数据库名</param>
/// <param name="Schema">可选模式名</param>
/// <param name="Table">目标表名</param>
/// <param name="TransactionId">可选活跃事务会话标识</param>
/// <param name="Page">从 1 开始的页码</param>
/// <param name="PageSize">单页记录数</param>
/// <param name="LimitEnabled">是否开启限制记录数</param>
/// <param name="MaxRows">可选显式最多数据量上限, 最高 50000</param>
/// <param name="IncludeTotalCount">是否立即执行精确 COUNT(*) 查询</param>
/// <param name="FilterTree">递归组合筛选条件树</param>
/// <param name="Sorts">多列排序规则列表</param>
/// <param name="TimeoutSeconds">查询超时秒数</param>
internal sealed record TableBrowseV2Input(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Table = "",
    string? TransactionId = null,
    int Page = 1,
    int PageSize = 100,
    bool LimitEnabled = true,
    int? MaxRows = null,
    bool IncludeTotalCount = false,
    FilterGroupNode? FilterTree = null,
    SortSpecItem[]? Sorts = null,
    int TimeoutSeconds = 30);

/// <summary>
/// 升级版单表数据浏览结果
/// </summary>
/// <param name="Columns">富表头列元数据数组</param>
/// <param name="Rows">与列同序的位置单元格二维数组</param>
/// <param name="RowLocators">无主键表对应的底层物理行定位符数组如 ctid 或 rowid</param>
/// <param name="Total">精确总行数, 未请求精确计数时为空</param>
/// <param name="EstimatedTotal">目录统计估算总行数</param>
/// <param name="TotalIsExact">当前返回的总数是否为精确计数</param>
/// <param name="Page">当前页码</param>
/// <param name="PageSize">生效单页上限</param>
/// <param name="LimitEnabled">限制记录开关状态</param>
/// <param name="HasMore">当前页之后是否仍有更多记录</param>
/// <param name="CompiledWhereSql">编译后的 WHERE 子句预览</param>
/// <param name="CompiledOrderSql">编译后的 ORDER BY 子句预览</param>
/// <param name="DurationMs">查询耗时毫秒数</param>
internal sealed record TableBrowseV2Result(
    TableColumnRichMeta[] Columns,
    object?[][] Rows,
    string?[]? RowLocators,
    long? Total,
    long? EstimatedTotal,
    bool TotalIsExact,
    int Page,
    int PageSize,
    bool LimitEnabled,
    bool HasMore,
    string CompiledWhereSql,
    string CompiledOrderSql,
    long DurationMs);

/// <summary>
/// 按需精确统计满足当前筛选条件总行数的请求
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选覆盖数据库名</param>
/// <param name="Schema">可选模式名</param>
/// <param name="Table">目标表名</param>
/// <param name="TransactionId">可选活跃事务会话标识</param>
/// <param name="FilterTree">递归组合筛选条件树</param>
/// <param name="TimeoutSeconds">查询超时秒数</param>
internal sealed record TableCountInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Table = "",
    string? TransactionId = null,
    FilterGroupNode? FilterTree = null,
    int TimeoutSeconds = 60);

/// <summary>
/// 按需精确行数统计结果
/// </summary>
/// <param name="Total">满足筛选条件的精确总行数</param>
/// <param name="DurationMs">统计耗时毫秒数</param>
internal sealed record TableCountResult(
    long Total,
    long DurationMs);

/// <summary>
/// 按主键或全行匹配读取未截断原始大字段单元格的请求
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选覆盖数据库名</param>
/// <param name="Schema">可选模式名</param>
/// <param name="Table">目标表名</param>
/// <param name="Column">待拉取的目标列名</param>
/// <param name="PrimaryKey">主键键值字典或无主键表的整行匹配字典</param>
/// <param name="RowLocator">可选物理行定位符如 ctid 或 rowid</param>
/// <param name="TransactionId">可选活跃事务会话标识</param>
/// <param name="TimeoutSeconds">查询超时秒数</param>
internal sealed record TableCellReadInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Table = "",
    string Column = "",
    Dictionary<string, JsonElement>? PrimaryKey = null,
    string? RowLocator = null,
    string? TransactionId = null,
    int TimeoutSeconds = 30);

/// <summary>
/// 未截断原始单元格数据与图片 MIME 嗅探结果
/// </summary>
/// <param name="Column">列名</param>
/// <param name="DataType">列类型</param>
/// <param name="IsNull">单元格是否为 NULL</param>
/// <param name="IsBinary">底层存储是否为二进制字节流</param>
/// <param name="ByteLength">原始字节总长度</param>
/// <param name="Truncated">超过 8 MiB 硬上限时为 true</param>
/// <param name="TextValue">UTF-8 文本内容, 非文本二进制时可为空</param>
/// <param name="Base64Value">原始字节的 Base64 编码</param>
/// <param name="MimeType">嗅探出的图片或媒体 MIME 类型</param>
internal sealed record TableCellReadResult(
    string Column,
    string DataType,
    bool IsNull,
    bool IsBinary,
    long ByteLength,
    bool Truncated,
    string? TextValue,
    string? Base64Value,
    string? MimeType);

/// <summary>
/// 网格行内单行更新变更项
/// </summary>
/// <param name="Keys">主键列键值映射</param>
/// <param name="Changes">被修改列的新值映射</param>
/// <param name="OriginalRow">无主键表全列匹配保护所需的原始整行数据</param>
/// <param name="RowLocator">可选底层行定位符如 PG ctid 或 SQLite rowid</param>
internal sealed record TableRowUpdateItem(
    Dictionary<string, JsonElement>? Keys = null,
    Dictionary<string, JsonElement>? Changes = null,
    Dictionary<string, JsonElement>? OriginalRow = null,
    string? RowLocator = null);

/// <summary>
/// 网格行内单行删除变更项
/// </summary>
/// <param name="Keys">主键列键值映射</param>
/// <param name="OriginalRow">无主键表全列匹配保护所需的原始整行数据</param>
/// <param name="RowLocator">可选底层行定位符如 PG ctid 或 SQLite rowid</param>
internal sealed record TableRowDeleteItem(
    Dictionary<string, JsonElement>? Keys = null,
    Dictionary<string, JsonElement>? OriginalRow = null,
    string? RowLocator = null);

/// <summary>
/// 网格行内批量增删改请求, 支持参数化 SQL 预览或事务内执行
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选覆盖数据库名</param>
/// <param name="Schema">可选模式名</param>
/// <param name="Table">目标表名</param>
/// <param name="TransactionId">可选活跃事务标识, 传入时在该事务内执行且不自动提交</param>
/// <param name="PreviewOnly">为 true 时仅编译返回参数化预览 SQL 列表而不落库</param>
/// <param name="ConfirmWrite">写操作二次确认标记</param>
/// <param name="Inserts">待插入的新行键值字典数组</param>
/// <param name="Updates">待更新的行变更数组</param>
/// <param name="Deletes">待删除的行定位数组</param>
/// <param name="TimeoutSeconds">执行超时秒数</param>
internal sealed record TableMutateInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Table = "",
    string? TransactionId = null,
    bool PreviewOnly = false,
    bool ConfirmWrite = false,
    Dictionary<string, JsonElement>[]? Inserts = null,
    TableRowUpdateItem[]? Updates = null,
    TableRowDeleteItem[]? Deletes = null,
    int TimeoutSeconds = 30);

/// <summary>
/// 网格行内批量增删改预览或执行结果
/// </summary>
/// <param name="PreviewOnly">本次调用是否为纯 SQL 预览</param>
/// <param name="PreviewStatements">生成的参数化 SQL 预览语句列表</param>
/// <param name="InsertedCount">影响或计划插入行数</param>
/// <param name="UpdatedCount">影响或计划更新行数</param>
/// <param name="DeletedCount">影响或计划删除行数</param>
/// <param name="TotalAffectedRows">总受影响行数</param>
/// <param name="InTransaction">是否在交互式未提交事务内执行</param>
/// <param name="DurationMs">处理耗时毫秒数</param>
internal sealed record TableMutateResult(
    bool PreviewOnly,
    string[] PreviewStatements,
    int InsertedCount,
    int UpdatedCount,
    int DeletedCount,
    long TotalAffectedRows,
    bool InTransaction,
    long DurationMs);

/// <summary>
/// 单表列级数据分析画像请求
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选覆盖数据库名</param>
/// <param name="Schema">可选模式名</param>
/// <param name="Table">目标表名</param>
/// <param name="FilterTree">可选筛选条件树</param>
/// <param name="TransactionId">可选活跃事务会话标识</param>
/// <param name="TimeoutSeconds">统计超时秒数</param>
internal sealed record TableAnalyzeInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Table = "",
    FilterGroupNode? FilterTree = null,
    string? TransactionId = null,
    int TimeoutSeconds = 60);

/// <summary>
/// 列高频取值分布中的单项统计
/// </summary>
/// <param name="Value">格式化后的单元格显示值</param>
/// <param name="Count">出现频次</param>
/// <param name="Ratio">占总行数的比例 0 到 1</param>
internal sealed record ColumnTopValueItem(
    string? Value,
    long Count,
    double Ratio);

/// <summary>
/// 单列的空值率, 唯一基数, 数值极值均值与 Top 10 频次画像
/// </summary>
/// <param name="Column">列名</param>
/// <param name="DataType">列类型</param>
/// <param name="IsNumeric">是否为数值统计列</param>
/// <param name="NonNullCount">非空行数</param>
/// <param name="NullCount">NULL 行数</param>
/// <param name="NullRate">空值率 0 到 1</param>
/// <param name="DistinctCount">唯一值基数</param>
/// <param name="MinValue">最小值文本</param>
/// <param name="MaxValue">最大值文本</param>
/// <param name="AvgValue">数值列平均值</param>
/// <param name="SumValue">数值列总和</param>
/// <param name="TopValues">Top 10 高频非空值列表</param>
internal sealed record ColumnProfileStat(
    string Column,
    string DataType,
    bool IsNumeric,
    long NonNullCount,
    long NullCount,
    double NullRate,
    long DistinctCount,
    string? MinValue,
    string? MaxValue,
    double? AvgValue,
    double? SumValue,
    ColumnTopValueItem[] TopValues);

/// <summary>
/// 单表全列数据分析画像结果
/// </summary>
/// <param name="Schema">所属模式名</param>
/// <param name="Table">目标表名</param>
/// <param name="TotalRows">分析样本总行数</param>
/// <param name="Columns">各列画像统计数组</param>
/// <param name="DurationMs">分析总耗时毫秒数</param>
internal sealed record TableAnalyzeResult(
    string? Schema,
    string Table,
    long TotalRows,
    ColumnProfileStat[] Columns,
    long DurationMs);

/// <summary>
/// 升级版手动 SQL 批次执行请求, 支持绑定交互式事务, 上下文库模式与遇错继续
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选覆盖数据库名</param>
/// <param name="Schema">可选默认模式名</param>
/// <param name="TransactionId">可选活跃事务标识</param>
/// <param name="Sql">待执行 SQL 脚本</param>
/// <param name="MaxRows">单结果集最大返回行数, 最高 50000</param>
/// <param name="TimeoutSeconds">单语句超时秒数</param>
/// <param name="ContinueOnError">单句报错后是否继续执行后续语句</param>
/// <param name="ConfirmWrite">写或 DDL 操作二次确认标记</param>
internal sealed record SqlExecuteV2Input(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string? TransactionId = null,
    string Sql = "",
    int MaxRows = 500,
    int TimeoutSeconds = 30,
    bool ContinueOnError = false,
    bool ConfirmWrite = false);

/// <summary>
/// 单条 SQL 语句的执行摘要与服务端 Notice 消息记录
/// </summary>
/// <param name="StatementIndex">从 1 开始的语句序号</param>
/// <param name="SqlSnippet">语句摘要文本</param>
/// <param name="Keyword">语句首关键字</param>
/// <param name="Status">执行状态 success 或 error</param>
/// <param name="DurationMs">本句耗时毫秒数</param>
/// <param name="AffectedRows">受影响行数</param>
/// <param name="ReturnedRows">结果集返回行数</param>
/// <param name="Message">执行结果或错误说明</param>
/// <param name="Notices">捕获的 PostgreSQL Notice 或 MySQL InfoMessage 列表</param>
internal sealed record SqlStatementLogEntry(
    int StatementIndex,
    string SqlSnippet,
    string Keyword,
    string Status,
    long DurationMs,
    long? AffectedRows,
    int? ReturnedRows,
    string Message,
    string[] Notices);

/// <summary>
/// 升级版手动 SQL 批次执行响应
/// </summary>
/// <param name="Classification">批次整体分类 read, write 或 ddl</param>
/// <param name="DurationMs">总耗时毫秒数</param>
/// <param name="TotalAffectedRows">总受影响行数</param>
/// <param name="StatementCount">总语句数</param>
/// <param name="SuccessCount">成功语句数</param>
/// <param name="ErrorCount">失败语句数</param>
/// <param name="InTransaction">是否运行在交互式未提交事务中</param>
/// <param name="TransactionId">关联的活跃事务标识</param>
/// <param name="ResultSets">全部结果集数组</param>
/// <param name="Messages">逐语句执行日志与服务端通知列表</param>
internal sealed record SqlExecuteV2Result(
    string Classification,
    long DurationMs,
    long TotalAffectedRows,
    int StatementCount,
    int SuccessCount,
    int ErrorCount,
    bool InTransaction,
    string? TransactionId,
    DataStudioResultSet[] ResultSets,
    SqlStatementLogEntry[] Messages);

/// <summary>
/// 可视化 SQL 执行计划解析请求
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选覆盖数据库名</param>
/// <param name="Schema">可选默认模式名</param>
/// <param name="TransactionId">可选活跃事务标识</param>
/// <param name="Sql">待解释的查询 SQL</param>
/// <param name="Analyze">是否启用 EXPLAIN ANALYZE 真实运行采样</param>
/// <param name="ConfirmWrite">当 Analyze 包含写语句时的二次确认标记</param>
/// <param name="TimeoutSeconds">超时秒数</param>
internal sealed record SqlExplainInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string? TransactionId = null,
    string Sql = "",
    bool Analyze = false,
    bool ConfirmWrite = false,
    int TimeoutSeconds = 30);

/// <summary>
/// 跨引擎统一的树状执行计划节点模型
/// </summary>
/// <param name="Id">节点标识</param>
/// <param name="Operation">算子或扫描方式名称</param>
/// <param name="ObjectName">关联表名或索引名</param>
/// <param name="AccessType">访问方式如 Seq Scan, Index Scan, ALL 或 ref</param>
/// <param name="StartupCost">优化器估算启动代价</param>
/// <param name="TotalCost">优化器估算总代价</param>
/// <param name="PlanRows">优化器估算行数</param>
/// <param name="ActualRows">真实执行返回行数</param>
/// <param name="ActualTimeMs">真实执行耗时毫秒</param>
/// <param name="Filter">附加过滤谓词</param>
/// <param name="Extra">附加执行细节如 Using index 或 Using filesort</param>
/// <param name="IsFullTableScan">是否命中全表扫描性能告警</param>
/// <param name="Warning">节点级性能告警文案</param>
/// <param name="Children">子计划节点数组</param>
internal sealed record ExplainPlanNode(
    string Id,
    string Operation,
    string? ObjectName,
    string? AccessType,
    double? StartupCost,
    double? TotalCost,
    long? PlanRows,
    long? ActualRows,
    double? ActualTimeMs,
    string? Filter,
    string? Extra,
    bool IsFullTableScan,
    string? Warning,
    ExplainPlanNode[] Children);

/// <summary>
/// 可视化 SQL 执行计划解析结果
/// </summary>
/// <param name="Engine">目标数据库引擎标识</param>
/// <param name="RawPlan">引擎返回的原始 JSON 或文本计划</param>
/// <param name="Nodes">归一化树状计划根节点数组</param>
/// <param name="Warnings">汇总的全表扫描等性能告警列表</param>
/// <param name="TotalCost">顶层估算总代价</param>
/// <param name="DurationMs">解析耗时毫秒数</param>
internal sealed record SqlExplainResult(
    string Engine,
    string RawPlan,
    ExplainPlanNode[] Nodes,
    string[] Warnings,
    double? TotalCost,
    long DurationMs);

/// <summary>
/// 多格式流式数据与结构导出请求
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选覆盖数据库名</param>
/// <param name="Schema">可选模式名</param>
/// <param name="Table">单表导出时的目标表名</param>
/// <param name="Tables">多表批量转储时的目标表名数组</param>
/// <param name="CustomSql">自定义查询结果导出时的 SELECT 语句</param>
/// <param name="FilterTree">单表导出时的组合筛选条件树</param>
/// <param name="Sorts">单表导出时的多列排序规则</param>
/// <param name="SelectedColumns">可选指定导出的列子集</param>
/// <param name="Format">导出格式 csv, tsv, json, ndjson, sql, markdown 或 xlsx</param>
/// <param name="SqlDumpMode">SQL 转储模式 data, structure 或 both</param>
/// <param name="IncludeHeaders">CSV, TSV 或 XLSX 是否输出首行表头</param>
/// <param name="MaxRows">最大导出行数上限</param>
/// <param name="TimeoutSeconds">导出超时秒数</param>
internal sealed record DataExportInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string? Table = null,
    string[]? Tables = null,
    string? CustomSql = null,
    FilterGroupNode? FilterTree = null,
    SortSpecItem[]? Sorts = null,
    string[]? SelectedColumns = null,
    string Format = "csv",
    string SqlDumpMode = "both",
    bool IncludeHeaders = true,
    int? MaxRows = null,
    int TimeoutSeconds = 120);

/// <summary>
/// 流式导出生成的文件内容响应
/// </summary>
/// <param name="FileName">建议下载的文件名</param>
/// <param name="Format">规范化导出格式标识</param>
/// <param name="MimeType">内容 MIME 类型</param>
/// <param name="IsBase64">Content 字段是否为 Base64 编码二进制如 xlsx</param>
/// <param name="Content">文本内容或 Base64 编码载荷</param>
/// <param name="RowCount">累计导出的数据行数</param>
/// <param name="ByteLength">导出文件原始字节数</param>
/// <param name="DurationMs">导出耗时毫秒数</param>
internal sealed record DataExportResult(
    string FileName,
    string Format,
    string MimeType,
    bool IsBase64,
    string Content,
    long RowCount,
    long ByteLength,
    long DurationMs);

/// <summary>
/// 数据导入向导第一步文件或文本解析预览请求
/// </summary>
/// <param name="GrantToken">可选系统授权文件令牌</param>
/// <param name="RawContent">可选直接粘贴或上传的原始文本内容</param>
/// <param name="Format">可选显式格式 csv, tsv, json 或 ndjson, 为空时自动推导</param>
/// <param name="HasHeader">CSV 或 TSV 首行是否为列名表头</param>
/// <param name="Delimiter">可选自定义单字符分隔符</param>
internal sealed record DataImportPreviewInput(
    string? GrantToken = null,
    string? RawContent = null,
    string? Format = null,
    bool HasHeader = true,
    string? Delimiter = null);

/// <summary>
/// 导入向导推导出的单列字段映射与类型信息
/// </summary>
/// <param name="SourceColumn">源数据列名</param>
/// <param name="SuggestedTargetColumn">清洗后的建议目标表列名</param>
/// <param name="InferredType">推导出的通用 SQL 类型如 INTEGER, DOUBLE PRECISION, BOOLEAN 或 TEXT</param>
/// <param name="Nullable">样本中是否包含空值</param>
/// <param name="SampleValue">首个非空样本值预览</param>
internal sealed record ImportColumnInference(
    string SourceColumn,
    string SuggestedTargetColumn,
    string InferredType,
    bool Nullable,
    string? SampleValue);

/// <summary>
/// 数据导入向导预览解析结果
/// </summary>
/// <param name="DetectedFormat">识别出的源数据格式</param>
/// <param name="FileName">源文件名, 原始文本导入时为空</param>
/// <param name="Columns">推导出的列结构与默认映射</param>
/// <param name="SampleRows">前 50 行二维样本数据</param>
/// <param name="TotalPreviewRows">预览样本行数</param>
internal sealed record DataImportPreviewResult(
    string DetectedFormat,
    string? FileName,
    ImportColumnInference[] Columns,
    string?[][] SampleRows,
    int TotalPreviewRows);

/// <summary>
/// 数据导入执行时的单列源到目标字段映射规则
/// </summary>
/// <param name="SourceColumn">源字段名</param>
/// <param name="TargetColumn">目标表字段名</param>
/// <param name="TargetType">自动建表时的目标字段类型</param>
/// <param name="IsKey">是否作为 update 或 upsert 的主键匹配列</param>
/// <param name="Ignore">是否跳过忽略该列</param>
internal sealed record ImportColumnMapping(
    string SourceColumn,
    string TargetColumn,
    string? TargetType = null,
    bool IsKey = false,
    bool Ignore = false);

/// <summary>
/// 数据导入向导执行请求, 支持四种写入模式, 自动建表与分批容错
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选覆盖数据库名</param>
/// <param name="Schema">可选模式名</param>
/// <param name="TargetTable">目标表名</param>
/// <param name="AutoCreateTable">目标表不存在时是否按推导或映射类型自动建表</param>
/// <param name="Mode">导入模式 insert, update, upsert 或 replace</param>
/// <param name="GrantToken">可选系统授权文件令牌</param>
/// <param name="RawContent">可选直接提交的原始文本内容</param>
/// <param name="Format">可选源格式 csv, tsv, json 或 ndjson</param>
/// <param name="HasHeader">CSV 或 TSV 是否包含表头行</param>
/// <param name="Delimiter">可选自定义分隔符</param>
/// <param name="Mappings">列映射配置列表, 为空时按同名默认映射</param>
/// <param name="SingleTransaction">是否使用单一大事务原子提交, 为 false 时按批次独立提交</param>
/// <param name="ContinueOnError">遇到单行错误时是否记录并继续导入后续行</param>
/// <param name="ConfirmWrite">写操作二次确认标记</param>
/// <param name="TimeoutSeconds">导入超时秒数</param>
internal sealed record DataImportExecuteInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string TargetTable = "",
    bool AutoCreateTable = false,
    string Mode = "insert",
    string? GrantToken = null,
    string? RawContent = null,
    string? Format = null,
    bool HasHeader = true,
    string? Delimiter = null,
    ImportColumnMapping[]? Mappings = null,
    bool SingleTransaction = true,
    bool ContinueOnError = false,
    bool ConfirmWrite = false,
    int TimeoutSeconds = 120);

/// <summary>
/// 数据导入执行完成后的统计与错误报告
/// </summary>
/// <param name="TargetTable">目标表名</param>
/// <param name="Mode">生效导入模式</param>
/// <param name="TableCreated">本次导入是否自动新建了目标表</param>
/// <param name="ProcessedRows">已扫描源记录总行数</param>
/// <param name="SucceededRows">成功写入或更新行数</param>
/// <param name="FailedRows">失败跳过行数</param>
/// <param name="Errors">前 50 条行级错误诊断信息</param>
/// <param name="DurationMs">导入总耗时毫秒数</param>
internal sealed record DataImportExecuteResult(
    string TargetTable,
    string Mode,
    bool TableCreated,
    long ProcessedRows,
    long SucceededRows,
    long FailedRows,
    string[] Errors,
    long DurationMs);

/// <summary>
/// 流式分句执行超过 1 MiB 大型 SQL 脚本文件的请求
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选覆盖数据库名</param>
/// <param name="Schema">可选默认模式名</param>
/// <param name="GrantToken">已授权的 .sql 文件令牌</param>
/// <param name="RawSql">可选直接传入的脚本内容回退</param>
/// <param name="SingleTransaction">是否包裹在单个事务内执行</param>
/// <param name="ContinueOnError">单条语句失败时是否继续执行后续语句</param>
/// <param name="ConfirmWrite">写操作二次确认标记</param>
/// <param name="TimeoutSeconds">单语句执行超时秒数</param>
internal sealed record SqlFileExecuteInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string? GrantToken = null,
    string? RawSql = null,
    bool SingleTransaction = false,
    bool ContinueOnError = false,
    bool ConfirmWrite = false,
    int TimeoutSeconds = 300);

/// <summary>
/// 大型 SQL 脚本文件流式分句执行报告
/// </summary>
/// <param name="FileName">执行的脚本文件名</param>
/// <param name="FileSizeBytes">脚本字节数</param>
/// <param name="TotalStatements">解析并执行的语句总数</param>
/// <param name="SucceededStatements">成功语句数</param>
/// <param name="FailedStatements">失败语句数</param>
/// <param name="TotalAffectedRows">累计影响行数</param>
/// <param name="Errors">前 50 条错误诊断信息</param>
/// <param name="DurationMs">总执行耗时毫秒数</param>
internal sealed record SqlFileExecuteResult(
    string FileName,
    long FileSizeBytes,
    int TotalStatements,
    int SucceededStatements,
    int FailedStatements,
    long TotalAffectedRows,
    string[] Errors,
    long DurationMs);

/// <summary>
/// 同引擎源表与目标表基于主键游标的数据同步比对请求
/// </summary>
/// <param name="SourceConnectionId">源连接标识</param>
/// <param name="SourceSqliteFilePath">源 SQLite 文件授权令牌</param>
/// <param name="SourceDatabase">可选源数据库名</param>
/// <param name="SourceSchema">可选源模式名</param>
/// <param name="SourceTable">可选单表比对时的源表名</param>
/// <param name="TargetConnectionId">目标连接标识</param>
/// <param name="TargetSqliteFilePath">目标 SQLite 文件授权令牌</param>
/// <param name="TargetDatabase">可选目标数据库名</param>
/// <param name="TargetSchema">可选目标模式名</param>
/// <param name="TargetTable">可选单表比对时的目标表名</param>
/// <param name="Tables">可选批量比对的同名表清单, 为空且未指定单表时自动发现共有表</param>
/// <param name="MaxSamplesPerTable">每张表最多返回的单元格级差异样本行数</param>
/// <param name="TimeoutSeconds">比对超时秒数</param>
internal sealed record DataSyncCompareInput(
    string? SourceConnectionId = null,
    string? SourceSqliteFilePath = null,
    string? SourceDatabase = null,
    string? SourceSchema = null,
    string? SourceTable = null,
    string? TargetConnectionId = null,
    string? TargetSqliteFilePath = null,
    string? TargetDatabase = null,
    string? TargetSchema = null,
    string? TargetTable = null,
    string[]? Tables = null,
    int MaxSamplesPerTable = 100,
    int TimeoutSeconds = 120);

/// <summary>
/// 数据同步比对中单行差异的单元格级新旧值样本
/// </summary>
/// <param name="DiffKind">差异类别 insert, update 或 delete</param>
/// <param name="Key">主键值字典</param>
/// <param name="SourceRow">源表该行各列值字典, delete 时为空</param>
/// <param name="TargetRow">目标表该行各列值字典, insert 时为空</param>
/// <param name="ChangedColumns">update 时值发生变化的列名列表</param>
internal sealed record DataSyncRowDiffSample(
    string DiffKind,
    Dictionary<string, JsonElement> Key,
    Dictionary<string, JsonElement>? SourceRow,
    Dictionary<string, JsonElement>? TargetRow,
    string[] ChangedColumns);

/// <summary>
/// 单对源与目标表的数据同步比对统计与差异样本摘要
/// </summary>
/// <param name="SourceTable">源表名</param>
/// <param name="TargetTable">目标表名</param>
/// <param name="PrimaryKeys">比对使用的有序主键列</param>
/// <param name="Columns">参与比对的共有列清单</param>
/// <param name="SkippedReason">因缺少主键或共有列跳过比对时的原因说明</param>
/// <param name="SameCount">完全一致的行数</param>
/// <param name="InsertCount">仅存在于源表需插入目标表的行数</param>
/// <param name="UpdateCount">主键相同但字段有差异需更新目标表的行数</param>
/// <param name="DeleteCount">仅存在于目标表需从目标表删除的行数</param>
/// <param name="Samples">差异行单元格对比样本数组</param>
internal sealed record DataSyncTableSummary(
    string SourceTable,
    string TargetTable,
    string[] PrimaryKeys,
    string[] Columns,
    string? SkippedReason,
    long SameCount,
    long InsertCount,
    long UpdateCount,
    long DeleteCount,
    DataSyncRowDiffSample[] Samples);

/// <summary>
/// 同引擎数据同步比对整体汇总响应
/// </summary>
/// <param name="Engine">数据库引擎标识</param>
/// <param name="Tables">逐表比对结果列表</param>
/// <param name="TotalSameCount">全部表一致总行数</param>
/// <param name="TotalInsertCount">全部表待插入总行数</param>
/// <param name="TotalUpdateCount">全部表待更新总行数</param>
/// <param name="TotalDeleteCount">全部表待删除总行数</param>
/// <param name="DurationMs">比对耗时毫秒数</param>
internal sealed record DataSyncCompareResult(
    string Engine,
    DataSyncTableSummary[] Tables,
    long TotalSameCount,
    long TotalInsertCount,
    long TotalUpdateCount,
    long TotalDeleteCount,
    long DurationMs);

/// <summary>
/// 数据同步增量部署或 SQL 预览请求
/// </summary>
/// <param name="SourceConnectionId">源连接标识</param>
/// <param name="SourceSqliteFilePath">源 SQLite 文件授权令牌</param>
/// <param name="SourceDatabase">可选源数据库名</param>
/// <param name="SourceSchema">可选源模式名</param>
/// <param name="SourceTable">可选源表名</param>
/// <param name="TargetConnectionId">目标连接标识</param>
/// <param name="TargetSqliteFilePath">目标 SQLite 文件授权令牌</param>
/// <param name="TargetDatabase">可选目标数据库名</param>
/// <param name="TargetSchema">可选目标模式名</param>
/// <param name="TargetTable">可选目标表名</param>
/// <param name="Tables">勾选同步的目标表清单</param>
/// <param name="ApplyInserts">是否同步插入缺失行</param>
/// <param name="ApplyUpdates">是否同步更新差异行</param>
/// <param name="ApplyDeletes">是否同步删除多余行</param>
/// <param name="PreviewOnly">为 true 时仅预览同步 SQL 脚本而不落库</param>
/// <param name="ConfirmWrite">写操作二次确认标记</param>
/// <param name="TimeoutSeconds">同步执行超时秒数</param>
internal sealed record DataSyncDeployInput(
    string? SourceConnectionId = null,
    string? SourceSqliteFilePath = null,
    string? SourceDatabase = null,
    string? SourceSchema = null,
    string? SourceTable = null,
    string? TargetConnectionId = null,
    string? TargetSqliteFilePath = null,
    string? TargetDatabase = null,
    string? TargetSchema = null,
    string? TargetTable = null,
    string[]? Tables = null,
    bool ApplyInserts = true,
    bool ApplyUpdates = true,
    bool ApplyDeletes = false,
    bool PreviewOnly = false,
    bool ConfirmWrite = false,
    int TimeoutSeconds = 180);

/// <summary>
/// 数据同步增量部署或 SQL 预览执行结果
/// </summary>
/// <param name="PreviewOnly">是否为纯 SQL 预览</param>
/// <param name="PreviewStatements">前 200 条增量同步 SQL 预览语句</param>
/// <param name="InsertedCount">累计插入或计划插入行数</param>
/// <param name="UpdatedCount">累计更新或计划更新行数</param>
/// <param name="DeletedCount">累计删除或计划删除行数</param>
/// <param name="TotalAffectedRows">目标库总受影响行数</param>
/// <param name="DurationMs">部署耗时毫秒数</param>
internal sealed record DataSyncDeployResult(
    bool PreviewOnly,
    string[] PreviewStatements,
    long InsertedCount,
    long UpdatedCount,
    long DeletedCount,
    long TotalAffectedRows,
    long DurationMs);

/// <summary>
/// 为 MistyBerry DB 2.0 数据工作台, 事务, 筛选树与流式导入导出同步契约补充零反射 JSON 源生成注册
/// </summary>
[JsonSerializable(typeof(TransactionBeginInput))]
[JsonSerializable(typeof(TransactionSessionInfo))]
[JsonSerializable(typeof(TransactionSessionInfo[]))]
[JsonSerializable(typeof(TransactionSessionList))]
[JsonSerializable(typeof(TransactionActionInput))]
[JsonSerializable(typeof(TransactionActionResult))]
[JsonSerializable(typeof(FilterConditionItem))]
[JsonSerializable(typeof(FilterConditionItem[]))]
[JsonSerializable(typeof(FilterGroupNode))]
[JsonSerializable(typeof(FilterGroupNode[]))]
[JsonSerializable(typeof(SortSpecItem))]
[JsonSerializable(typeof(SortSpecItem[]))]
[JsonSerializable(typeof(TableProfilePreset))]
[JsonSerializable(typeof(TableProfilePreset[]))]
[JsonSerializable(typeof(TableConfigQueryInput))]
[JsonSerializable(typeof(TableConfigSaveInput))]
[JsonSerializable(typeof(TableViewConfig))]
[JsonSerializable(typeof(SavedQueryInput))]
[JsonSerializable(typeof(SavedQueryItem))]
[JsonSerializable(typeof(SavedQueryItem[]))]
[JsonSerializable(typeof(SavedQueryList))]
[JsonSerializable(typeof(QueryHistoryEntry))]
[JsonSerializable(typeof(QueryHistoryEntry[]))]
[JsonSerializable(typeof(QueryHistoryList))]
[JsonSerializable(typeof(TableColumnRichMeta))]
[JsonSerializable(typeof(TableColumnRichMeta[]))]
[JsonSerializable(typeof(TableBrowseV2Input))]
[JsonSerializable(typeof(TableBrowseV2Result))]
[JsonSerializable(typeof(TableCountInput))]
[JsonSerializable(typeof(TableCountResult))]
[JsonSerializable(typeof(TableCellReadInput))]
[JsonSerializable(typeof(TableCellReadResult))]
[JsonSerializable(typeof(TableRowUpdateItem))]
[JsonSerializable(typeof(TableRowUpdateItem[]))]
[JsonSerializable(typeof(TableRowDeleteItem))]
[JsonSerializable(typeof(TableRowDeleteItem[]))]
[JsonSerializable(typeof(TableMutateInput))]
[JsonSerializable(typeof(TableMutateResult))]
[JsonSerializable(typeof(TableAnalyzeInput))]
[JsonSerializable(typeof(ColumnTopValueItem))]
[JsonSerializable(typeof(ColumnTopValueItem[]))]
[JsonSerializable(typeof(ColumnProfileStat))]
[JsonSerializable(typeof(ColumnProfileStat[]))]
[JsonSerializable(typeof(TableAnalyzeResult))]
[JsonSerializable(typeof(SqlExecuteV2Input))]
[JsonSerializable(typeof(SqlStatementLogEntry))]
[JsonSerializable(typeof(SqlStatementLogEntry[]))]
[JsonSerializable(typeof(SqlExecuteV2Result))]
[JsonSerializable(typeof(SqlExplainInput))]
[JsonSerializable(typeof(ExplainPlanNode))]
[JsonSerializable(typeof(ExplainPlanNode[]))]
[JsonSerializable(typeof(SqlExplainResult))]
[JsonSerializable(typeof(DataExportInput))]
[JsonSerializable(typeof(DataExportResult))]
[JsonSerializable(typeof(DataImportPreviewInput))]
[JsonSerializable(typeof(ImportColumnInference))]
[JsonSerializable(typeof(ImportColumnInference[]))]
[JsonSerializable(typeof(DataImportPreviewResult))]
[JsonSerializable(typeof(ImportColumnMapping))]
[JsonSerializable(typeof(ImportColumnMapping[]))]
[JsonSerializable(typeof(DataImportExecuteInput))]
[JsonSerializable(typeof(DataImportExecuteResult))]
[JsonSerializable(typeof(SqlFileExecuteInput))]
[JsonSerializable(typeof(SqlFileExecuteResult))]
[JsonSerializable(typeof(DataSyncCompareInput))]
[JsonSerializable(typeof(DataSyncRowDiffSample))]
[JsonSerializable(typeof(DataSyncRowDiffSample[]))]
[JsonSerializable(typeof(DataSyncTableSummary))]
[JsonSerializable(typeof(DataSyncTableSummary[]))]
[JsonSerializable(typeof(DataSyncCompareResult))]
[JsonSerializable(typeof(DataSyncDeployInput))]
[JsonSerializable(typeof(DataSyncDeployResult))]
internal partial class DbJson : JsonSerializerContext;
