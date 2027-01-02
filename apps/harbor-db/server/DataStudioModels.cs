namespace MistyBerry.DataStudio;

/// <summary>
/// 表示目标库连通性测试结果
/// </summary>
/// <param name="Reachable">是否成功建立连接并完成探测查询</param>
/// <param name="Engine">规范化引擎标识</param>
/// <param name="ServerVersion">服务端版本文本</param>
/// <param name="LatencyMs">建立连接与探测往返耗时毫秒</param>
/// <param name="ReadOnly">本次连接是否以只读方式打开</param>
/// <param name="Message">中文结果说明或失败原因</param>
public sealed record DataStudioTestResult(
    bool Reachable,
    string Engine,
    string? ServerVersion,
    long LatencyMs,
    bool ReadOnly,
    string Message);

/// <summary>
/// 表示对象树中的单个数据库对象
/// </summary>
/// <param name="Name">对象名称</param>
/// <param name="Schema">所属 schema, SQLite 为 main</param>
/// <param name="Kind">对象类别 table, view, index, function, procedure, trigger 或 sequence</param>
/// <param name="EstimatedRows">表的估算行数, 未知时为空</param>
public sealed record DataStudioObjectItem(
    string Name,
    string? Schema,
    string Kind,
    long? EstimatedRows);

/// <summary>
/// 表示目标库 schema 列表与对象树
/// </summary>
/// <param name="Engine">规范化引擎标识</param>
/// <param name="Schemas">可见 schema 名称列表</param>
/// <param name="Items">按 schema, 类别与名称排序的对象列表</param>
public sealed record DataStudioObjectList(
    string Engine,
    string[] Schemas,
    DataStudioObjectItem[] Items);

/// <summary>
/// 表示表结构中的单列定义
/// </summary>
/// <param name="Name">列名</param>
/// <param name="DataType">数据库声明类型</param>
/// <param name="Nullable">是否允许空值</param>
/// <param name="IsPrimaryKey">是否属于主键</param>
/// <param name="DefaultValue">默认值表达式</param>
public sealed record DataStudioColumnInfo(
    string Name,
    string DataType,
    bool Nullable,
    bool IsPrimaryKey,
    string? DefaultValue);

/// <summary>
/// 表示表结构中的单个索引定义
/// </summary>
/// <param name="Name">索引名称</param>
/// <param name="Unique">是否唯一索引</param>
/// <param name="Columns">按顺序排列的索引列</param>
public sealed record DataStudioIndexInfo(
    string Name,
    bool Unique,
    string[] Columns);

/// <summary>
/// 表示单表的列, 主键, 索引与建表 DDL 描述
/// </summary>
/// <param name="Schema">所属 schema</param>
/// <param name="Table">表名</param>
/// <param name="Ddl">建表 DDL 文本, 无法获取时为空</param>
/// <param name="Columns">列定义列表</param>
/// <param name="Indexes">索引定义列表</param>
public sealed record DataStudioTableDescription(
    string? Schema,
    string Table,
    string? Ddl,
    DataStudioColumnInfo[] Columns,
    DataStudioIndexInfo[] Indexes);

/// <summary>
/// 表示结果集中的单列名称与类型
/// </summary>
/// <param name="Name">列名</param>
/// <param name="DataType">数据库报告的列类型</param>
public sealed record DataStudioResultColumn(
    string Name,
    string DataType);

/// <summary>
/// 表示分页浏览单表数据的请求, 标识符由驱动按方言转义且过滤值一律参数化
/// </summary>
/// <param name="Schema">可选 schema</param>
/// <param name="Table">表名</param>
/// <param name="Page">从 1 开始的页码</param>
/// <param name="PageSize">每页行数</param>
/// <param name="SortColumn">可选排序列</param>
/// <param name="SortOrder">排序方向 asc 或 desc</param>
/// <param name="FilterColumn">可选过滤列</param>
/// <param name="FilterOperator">过滤运算符 eq, neq, gt, gte, lt, lte, contains, startsWith, isNull 或 isNotNull</param>
/// <param name="FilterValue">过滤值</param>
/// <param name="TimeoutSeconds">语句超时秒数</param>
public sealed record DataStudioBrowseRequest(
    string? Schema,
    string Table,
    int Page,
    int PageSize,
    string? SortColumn,
    string? SortOrder,
    string? FilterColumn,
    string? FilterOperator,
    string? FilterValue,
    int TimeoutSeconds);

/// <summary>
/// 表示单表分页浏览结果
/// </summary>
/// <param name="Columns">结果列</param>
/// <param name="Rows">与列同序的位置数组行</param>
/// <param name="Total">满足过滤条件的总行数</param>
/// <param name="Page">当前页码</param>
/// <param name="PageSize">每页行数</param>
/// <param name="DurationMs">查询耗时毫秒</param>
public sealed record DataStudioTablePage(
    DataStudioResultColumn[] Columns,
    object?[][] Rows,
    long Total,
    int Page,
    int PageSize,
    long DurationMs);

/// <summary>
/// 表示执行用户提交 SQL 的请求
/// </summary>
/// <param name="Sql">用户提交的 SQL 文本, 可含多条语句</param>
/// <param name="MaxRows">单结果集最大返回行数</param>
/// <param name="TimeoutSeconds">单语句超时秒数</param>
public sealed record DataStudioExecuteRequest(
    string Sql,
    int MaxRows,
    int TimeoutSeconds);

/// <summary>
/// 表示单条语句的执行结果集
/// </summary>
/// <param name="Title">结果集标题</param>
/// <param name="Columns">结果列, 非查询语句为空数组</param>
/// <param name="Rows">与列同序的位置数组行</param>
/// <param name="RowCount">实际返回行数</param>
/// <param name="Truncated">是否因超出最大行数而截断</param>
/// <param name="AffectedRows">写入语句影响行数, 查询语句为空</param>
/// <param name="Message">中文执行说明</param>
public sealed record DataStudioResultSet(
    string Title,
    DataStudioResultColumn[] Columns,
    object?[][] Rows,
    int RowCount,
    bool Truncated,
    long? AffectedRows,
    string? Message);

/// <summary>
/// 表示一次 SQL 批次的执行结果
/// </summary>
/// <param name="Classification">整体分类 read, write 或 ddl</param>
/// <param name="DurationMs">批次总耗时毫秒</param>
/// <param name="TotalAffectedRows">全部写入语句影响行数之和</param>
/// <param name="ResultSets">逐条语句结果集</param>
public sealed record DataStudioExecutionResult(
    string Classification,
    long DurationMs,
    long TotalAffectedRows,
    DataStudioResultSet[] ResultSets);

/// <summary>
/// 表示经过头部校验的 SQLite 数据库文件信息
/// </summary>
/// <param name="FilePath">规范化绝对路径</param>
/// <param name="FileName">文件名</param>
/// <param name="SizeBytes">文件字节大小</param>
/// <param name="WritableByProcess">当前进程是否具备写权限</param>
public sealed record DataStudioSqliteFileInfo(
    string FilePath,
    string FileName,
    long SizeBytes,
    bool WritableByProcess);
