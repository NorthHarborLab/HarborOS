using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MistyBerry.DataStudio;

/// <summary>
/// 支持将 JSON 数字, 数字字符串或空字符串零反射反序列化为可空 32 位整数的转换器
/// </summary>
internal sealed class FlexibleNullableIntJsonConverter : JsonConverter<int?>
{
    /// <summary>
    /// 读取 JSON 数值, 字符串或空值并转换为可空整数
    /// </summary>
    /// <param name="reader">UTF-8 JSON 读取器</param>
    /// <param name="typeToConvert">目标类型</param>
    /// <param name="options">序列化配置</param>
    /// <returns>解析后的整数或空值</returns>
    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var num))
        {
            return num;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var str = reader.GetString()?.Trim();
            if (string.IsNullOrEmpty(str))
            {
                return null;
            }

            if (int.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    /// <summary>
    /// 将可空整数输出为标准 JSON 数字或 null
    /// </summary>
    /// <param name="writer">UTF-8 JSON 写入器</param>
    /// <param name="value">可空整数值</param>
    /// <param name="options">序列化配置</param>
    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value.HasValue)
        {
            writer.WriteNumberValue(value.Value);
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}

/// <summary>
/// 支持将 JSON 数字或数字字符串零反射反序列化为 64 位整数的转换器
/// </summary>
internal sealed class FlexibleLongJsonConverter : JsonConverter<long>
{
    /// <summary>
    /// 读取 JSON 数字或字符串并解析为 64 位整数
    /// </summary>
    /// <param name="reader">UTF-8 JSON 读取器</param>
    /// <param name="typeToConvert">目标类型</param>
    /// <param name="options">序列化配置</param>
    /// <returns>解析后的 64 位整数</returns>
    public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var num))
        {
            return num;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var str = reader.GetString()?.Trim();
            if (long.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
        }

        return 0L;
    }

    /// <summary>
    /// 将 64 位整数写入 JSON 数字输出
    /// </summary>
    /// <param name="writer">UTF-8 JSON 写入器</param>
    /// <param name="value">64 位整数值</param>
    /// <param name="options">序列化配置</param>
    public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options)
    {
        writer.WriteNumberValue(value);
    }
}

/// <summary>
/// 描述指定关系型数据库引擎支持的高级目录, 设计器与运维特性矩阵
/// </summary>
/// <param name="Schemas">是否支持数据库内多级 Schema 命名空间</param>
/// <param name="Databases">是否支持同实例多数据库枚举与新建删除</param>
/// <param name="MaterializedViews">是否支持物化视图设计与刷新</param>
/// <param name="Sequences">是否支持独立序列对象</param>
/// <param name="Types">是否支持自定义枚举与复合类型</param>
/// <param name="Excludes">是否支持排他约束 EXCLUDE</param>
/// <param name="Rules">是否支持重写规则 RULE</param>
/// <param name="Roles">是否支持角色继承与细粒度角色属性</param>
/// <param name="Users">是否支持数据库账号与权限矩阵管理</param>
/// <param name="Routines">是否支持自定义函数设计器</param>
/// <param name="Procedures">是否支持存储过程设计器与调用</param>
/// <param name="Events">是否支持定时调度事件设计器</param>
/// <param name="Triggers">是否支持表级触发器设计</param>
/// <param name="Partitions">是否支持表分区内省</param>
/// <param name="PhysicalColumnReorder">是否支持原地修改表字段物理顺序</param>
/// <param name="TableRebuild">是否支持通过事务性表重建完成复杂结构变更</param>
/// <param name="Pragma">是否支持 SQLite PRAGMA 诊断与表选项</param>
/// <param name="Engines">是否支持存储引擎选择如 InnoDB</param>
/// <param name="Charsets">是否支持库表列字符集配置</param>
/// <param name="Collations">是否支持排序规则配置</param>
/// <param name="SessionMonitor">是否支持活跃会话与锁阻塞监控</param>
/// <param name="SessionsMonitor">前端兼容的会话监控能力布尔开关</param>
/// <param name="Comments">是否支持表与字段注释持久化</param>
internal sealed record EngineFeatureCapabilities(
    bool Schemas,
    bool Databases,
    bool MaterializedViews,
    bool Sequences,
    bool Types,
    bool Excludes,
    bool Rules,
    bool Roles,
    bool Users,
    bool Routines,
    bool Procedures,
    bool Events,
    bool Triggers,
    bool Partitions,
    bool PhysicalColumnReorder,
    bool TableRebuild,
    bool Pragma,
    bool Engines,
    bool Charsets,
    bool Collations,
    bool SessionMonitor,
    bool SessionsMonitor,
    bool Comments);

/// <summary>
/// 请求目标连接的多层目录结构与引擎特性能力矩阵
/// </summary>
/// <param name="ConnectionId">已保存连接标识, 临时 SQLite 文件时为空</param>
/// <param name="SqliteFilePath">桌面文件授权令牌</param>
/// <param name="Database">需要展开内部 Schema 列表的目标数据库名称</param>
/// <param name="Schema">可选上下文模式名称</param>
internal sealed record CatalogHierarchyRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null);

/// <summary>
/// 表示数据库下的单个模式 Schema 目录节点
/// </summary>
/// <param name="Name">模式名称</param>
/// <param name="Owner">模式所有者角色名</param>
/// <param name="IsDefault">是否为引擎默认模式如 public 或 main</param>
/// <param name="IsSystem">是否为系统内置模式</param>
/// <param name="Comment">模式注释</param>
internal sealed record CatalogSchemaNode(
    string Name,
    string? Owner,
    bool IsDefault,
    bool IsSystem = false,
    string? Comment = null);

/// <summary>
/// 表示实例下的单个数据库节点及其下属 Schema 列表
/// </summary>
/// <param name="Name">数据库名称</param>
/// <param name="Owner">数据库所有者</param>
/// <param name="Charset">默认字符集或编码</param>
/// <param name="Collation">默认排序规则</param>
/// <param name="IsCurrent">是否为当前连接默认选中的数据库</param>
/// <param name="Schemas">该数据库下可见的用户 Schema 列表</param>
internal sealed record CatalogDatabaseNode(
    string Name,
    string? Owner,
    string? Charset,
    string? Collation,
    bool IsCurrent,
    CatalogSchemaNode[] Schemas);

/// <summary>
/// 返回连接实例的多层数据库与模式层级树及引擎能力标记
/// </summary>
/// <param name="Engine">规范化引擎标识</param>
/// <param name="CurrentDatabase">当前默认或选中的数据库名</param>
/// <param name="CurrentSchema">当前默认模式名</param>
/// <param name="ReadOnly">当前连接是否处于只读保护模式</param>
/// <param name="Capabilities">该数据库引擎的特性能力矩阵</param>
/// <param name="Databases">可见数据库节点列表</param>
internal sealed record CatalogHierarchyResponse(
    string Engine,
    string? CurrentDatabase,
    string? CurrentSchema,
    bool ReadOnly,
    EngineFeatureCapabilities Capabilities,
    CatalogDatabaseNode[] Databases);

/// <summary>
/// 请求新建, 重命名, 修改属性或删除数据库与 Schema 命名空间
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Name">目标数据库名或模式名</param>
/// <param name="Action">组合动作名如 createDatabase, alterDatabase, dropDatabase, createSchema, renameSchema, alterSchemaOwner 或 dropSchema</param>
/// <param name="TargetKind">目标层级类型 database 或 schema</param>
/// <param name="Operation">管理动作 create, alter, rename 或 drop</param>
/// <param name="Database">操作 Schema 时所属的目标数据库名</param>
/// <param name="Schema">可选上下文模式名</param>
/// <param name="NewName">重命名后的新名称</param>
/// <param name="Owner">指定新的所有者角色</param>
/// <param name="Charset">指定字符集或编码</param>
/// <param name="Collation">指定排序规则</param>
/// <param name="Cascade">删除时是否级联清理依赖对象</param>
/// <param name="IfExists">删除时是否附加 IF EXISTS 保护</param>
/// <param name="PreviewOnly">是否仅生成预览 SQL 而不落库执行</param>
/// <param name="ConfirmWrite">用户是否已确认高危 DDL 操作</param>
internal sealed record NamespaceManageRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string Name = "",
    string? Action = null,
    string? TargetKind = null,
    string? Operation = null,
    string? Database = null,
    string? Schema = null,
    string? NewName = null,
    string? Owner = null,
    string? Charset = null,
    string? Collation = null,
    bool Cascade = false,
    bool IfExists = true,
    bool PreviewOnly = false,
    bool ConfirmWrite = false);

/// <summary>
/// 返回命名空间管理操作的编译 SQL 与执行结果
/// </summary>
/// <param name="Executed">是否已在目标库实际执行</param>
/// <param name="Statements">按序排列的 DDL 语句数组</param>
/// <param name="SqlStatements">与前端设计器对齐的语句数组别名</param>
/// <param name="Sql">拼接后的完整预览 SQL 脚本</param>
/// <param name="Message">中文处理结果说明</param>
internal sealed record NamespaceManageResponse(
    bool Executed,
    string[] Statements,
    string[] SqlStatements,
    string Sql,
    string Message);

/// <summary>
/// 请求列举指定数据库与模式下的丰富数据库对象目录
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">目标数据库名</param>
/// <param name="Schema">目标模式名</param>
/// <param name="Kinds">可选过滤的对象类别集合</param>
internal sealed record CatalogObjectsRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string[]? Kinds = null);

/// <summary>
/// 描述对象目录中的单个富元数据条目
/// </summary>
/// <param name="Name">对象名称</param>
/// <param name="Schema">所属模式名称</param>
/// <param name="Kind">对象类别如 table, view, materializedView, function, procedure, event, sequence, type, index 或 trigger</param>
/// <param name="Database">所属数据库名</param>
/// <param name="Comment">对象说明注释</param>
/// <param name="EstimatedRows">表估算行数</param>
/// <param name="TableName">索引或触发器归属的父表名</param>
/// <param name="Signature">函数或存储过程的入参签名摘要</param>
/// <param name="ArgumentSignature">前端对象树对齐的入参签名字段</param>
/// <param name="ReturnType">函数返回类型, 类型摘要或事件调度周期描述</param>
/// <param name="EngineName">MySQL 存储引擎名称</param>
/// <param name="UpdatedAt">最近更新时间文本</param>
internal sealed record CatalogRichObjectItem(
    string Name,
    string? Schema,
    string Kind,
    string? Database = null,
    string? Comment = null,
    long? EstimatedRows = null,
    string? TableName = null,
    string? Signature = null,
    string? ArgumentSignature = null,
    string? ReturnType = null,
    string? EngineName = null,
    string? UpdatedAt = null);

/// <summary>
/// 返回指定数据库与模式下的丰富对象目录清单
/// </summary>
/// <param name="Engine">规范化引擎标识</param>
/// <param name="Database">生效数据库名称</param>
/// <param name="Schema">生效模式名称</param>
/// <param name="Items">排序后的富对象列表</param>
internal sealed record CatalogObjectsResponse(
    string Engine,
    string? Database,
    string? Schema,
    CatalogRichObjectItem[] Items);

/// <summary>
/// 请求完整内省单表的全量设计 AST 与子特性树
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">目标数据库名</param>
/// <param name="Schema">目标模式名</param>
/// <param name="Table">目标表名</param>
internal sealed record TableSubfeaturesRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Table = "");

/// <summary>
/// 描述表设计器中的单列完整结构定义 (同时兼容 nullable 与 notNull 及字符串或数值型 length)
/// </summary>
/// <param name="Name">当前列名</param>
/// <param name="DataType">基础数据类型名称</param>
/// <param name="OriginalName">编辑前原始列名, 用于识别列重命名</param>
/// <param name="Id">前端稳定的列编辑标识</param>
/// <param name="Length">字符最大长度或数值总精度</param>
/// <param name="Scale">数值小数位数或时间精度</param>
/// <param name="Nullable">是否允许 NULL 值</param>
/// <param name="NotNull">前端字段编辑器提交的非空标记, 优先于 Nullable</param>
/// <param name="PrimaryKeyOrder">联合主键从 1 开始的序号, 非主键为空</param>
/// <param name="AutoIncrement">是否为自增或 Identity 列</param>
/// <param name="IdentityMode">PostgreSQL Identity 生成模式 ALWAYS 或 BY DEFAULT</param>
/// <param name="IsGenerated">是否为计算生成列</param>
/// <param name="GeneratedKind">生成列存储策略 VIRTUAL 或 STORED</param>
/// <param name="GeneratedExpression">生成列计算表达式</param>
/// <param name="IsUnsigned">是否为 MySQL 无符号数值列</param>
/// <param name="IsZerofill">是否为 MySQL 前导零填充列</param>
/// <param name="OnUpdateCurrentTimestamp">是否开启 MySQL 更新自动刷新当前时间戳</param>
/// <param name="Charset">列级字符集名称</param>
/// <param name="Collation">列级排序规则名称</param>
/// <param name="ArrayDimensions">PostgreSQL 数组维度数</param>
/// <param name="DefaultValue">列默认值表达式或字面量</param>
/// <param name="Comment">列说明注释</param>
internal sealed record TableColumnDesign(
    string Name,
    string DataType,
    string? OriginalName = null,
    string? Id = null,
    [property: JsonConverter(typeof(FlexibleNullableIntJsonConverter))] int? Length = null,
    [property: JsonConverter(typeof(FlexibleNullableIntJsonConverter))] int? Scale = null,
    bool? Nullable = null,
    bool? NotNull = null,
    [property: JsonConverter(typeof(FlexibleNullableIntJsonConverter))] int? PrimaryKeyOrder = null,
    bool AutoIncrement = false,
    string? IdentityMode = null,
    bool IsGenerated = false,
    string? GeneratedKind = null,
    string? GeneratedExpression = null,
    bool IsUnsigned = false,
    bool IsZerofill = false,
    bool OnUpdateCurrentTimestamp = false,
    string? Charset = null,
    string? Collation = null,
    int ArrayDimensions = 0,
    string? DefaultValue = null,
    string? Comment = null)
{
    /// <summary>
    /// 综合 NotNull 与 Nullable 字段计算当前列是否允许空值
    /// </summary>
    [JsonIgnore]
    public bool EffectiveNullable => NotNull.HasValue ? !NotNull.Value : (Nullable ?? true);

    /// <summary>
    /// 综合 IsGenerated 与 GeneratedKind 判断当前列是否属于虚拟或存储生成列
    /// </summary>
    [JsonIgnore]
    public bool EffectiveIsGenerated =>
        (IsGenerated || !string.IsNullOrWhiteSpace(GeneratedKind)) &&
        !string.IsNullOrWhiteSpace(GeneratedExpression);
}

/// <summary>
/// 描述索引中的单列排序方向与前缀长度属性
/// </summary>
/// <param name="Column">列名或索引表达式</param>
/// <param name="ColumnName">前端设计器提交的列名字段</param>
/// <param name="Direction">排序方向 ASC 或 DESC</param>
/// <param name="SortOrder">前端设计器提交的排序方向字段</param>
/// <param name="SubPart">MySQL 前缀索引截取长度</param>
/// <param name="Length">前端设计器提交的前缀长度字段</param>
/// <param name="OpClass">PostgreSQL 操作符类名称</param>
/// <param name="NullsOrder">PostgreSQL 空值排序位置 NULLS FIRST 或 NULLS LAST</param>
internal sealed record TableIndexColumnDesign(
    string? Column = null,
    string? ColumnName = null,
    string? Direction = null,
    string? SortOrder = null,
    [property: JsonConverter(typeof(FlexibleNullableIntJsonConverter))] int? SubPart = null,
    [property: JsonConverter(typeof(FlexibleNullableIntJsonConverter))] int? Length = null,
    string? OpClass = null,
    string? NullsOrder = null)
{
    /// <summary>
    /// 获取生效的索引列名或表达式文本
    /// </summary>
    [JsonIgnore]
    public string EffectiveColumn => !string.IsNullOrWhiteSpace(ColumnName) ? ColumnName.Trim() : (Column?.Trim() ?? string.Empty);

    /// <summary>
    /// 获取生效的索引排序方向 ASC 或 DESC
    /// </summary>
    [JsonIgnore]
    public string EffectiveDirection =>
        string.Equals(SortOrder ?? Direction, "DESC", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";

    /// <summary>
    /// 获取生效的 MySQL 索引前缀截取长度
    /// </summary>
    [JsonIgnore]
    public int? EffectiveSubPart => Length ?? SubPart;
}

/// <summary>
/// 描述表设计器中的单个索引定义
/// </summary>
/// <param name="Name">索引名称</param>
/// <param name="Columns">按顺序排列的索引列配置</param>
/// <param name="Id">前端行标识</param>
/// <param name="OriginalName">编辑前原始索引名称</param>
/// <param name="Unique">是否为唯一索引</param>
/// <param name="Method">索引方法如 BTREE, HASH, GIN, GIST, FULLTEXT</param>
/// <param name="WhereClause">部分索引过滤条件表达式</param>
/// <param name="Comment">索引注释</param>
internal sealed record TableIndexDesign(
    string Name,
    TableIndexColumnDesign[] Columns,
    string? Id = null,
    string? OriginalName = null,
    bool Unique = false,
    string? Method = null,
    string? WhereClause = null,
    string? Comment = null);

/// <summary>
/// 描述表设计器中的单个外键约束定义
/// </summary>
/// <param name="Name">外键约束名称</param>
/// <param name="Columns">本表外键列名数组</param>
/// <param name="ReferencedTable">引用的目标父表名</param>
/// <param name="ReferencedColumns">引用的目标父表列名数组</param>
/// <param name="Id">前端行标识</param>
/// <param name="OriginalName">编辑前原始外键名</param>
/// <param name="ReferencedSchema">引用的目标父表所属模式或数据库</param>
/// <param name="OnDelete">父行删除联动规则如 NO ACTION, RESTRICT, CASCADE, SET NULL</param>
/// <param name="OnUpdate">父键更新联动规则</param>
/// <param name="Deferrable">PostgreSQL 外键是否可延迟检查</param>
/// <param name="InitiallyDeferred">PostgreSQL 事务内是否默认延迟检查</param>
internal sealed record TableForeignKeyDesign(
    string Name,
    string[] Columns,
    string ReferencedTable,
    string[] ReferencedColumns,
    string? Id = null,
    string? OriginalName = null,
    string? ReferencedSchema = null,
    string? OnDelete = "NO ACTION",
    string? OnUpdate = "NO ACTION",
    bool Deferrable = false,
    bool InitiallyDeferred = false);

/// <summary>
/// 描述表设计器中的单个唯一键约束定义
/// </summary>
/// <param name="Name">唯一约束名称</param>
/// <param name="Columns">组成唯一约束的列名数组</param>
/// <param name="Id">前端行标识</param>
/// <param name="OriginalName">编辑前原始约束名称</param>
/// <param name="Comment">唯一键注释</param>
internal sealed record TableUniqueKeyDesign(
    string Name,
    string[] Columns,
    string? Id = null,
    string? OriginalName = null,
    string? Comment = null);

/// <summary>
/// 描述表设计器中的单个检查约束 CHECK 定义
/// </summary>
/// <param name="Name">检查约束名称</param>
/// <param name="Expression">布尔检查条件表达式</param>
/// <param name="Id">前端行标识</param>
/// <param name="OriginalName">编辑前原始约束名称</param>
/// <param name="NoInherit">PostgreSQL 是否禁止子表继承该约束</param>
/// <param name="NotValid">PostgreSQL 是否跳过存量数据即时校验</param>
/// <param name="Enforced">MySQL 是否强制执行该检查约束</param>
internal sealed record TableCheckDesign(
    string Name,
    string Expression,
    string? Id = null,
    string? OriginalName = null,
    bool NoInherit = false,
    bool NotValid = false,
    bool Enforced = true);

/// <summary>
/// 描述 PostgreSQL 排他约束中的单个表达式与冲突运算符对
/// </summary>
/// <param name="Expression">排他列名或表达式</param>
/// <param name="Operator">排他比较操作符如 = 或 &amp;&amp;</param>
internal sealed record TableExcludeElementDesign(
    string Expression,
    string Operator = "=");

/// <summary>
/// 描述 PostgreSQL 表级排他约束 EXCLUDE 定义
/// </summary>
/// <param name="Name">排他约束名称</param>
/// <param name="Id">前端行标识</param>
/// <param name="OriginalName">编辑前原始约束名称</param>
/// <param name="IndexMethod">底层访问方法如 gist 或 spgist</param>
/// <param name="Elements">排他元素与运算符结构化数组</param>
/// <param name="Definition">可选原始排他元素表达式回退</param>
/// <param name="WhereClause">可选局部排他过滤谓词</param>
internal sealed record TableExcludeDesign(
    string Name,
    string? Id = null,
    string? OriginalName = null,
    string? IndexMethod = "gist",
    TableExcludeElementDesign[]? Elements = null,
    string? Definition = null,
    string? WhereClause = null);

/// <summary>
/// 描述 PostgreSQL 表级查询重写规则 RULE 定义
/// </summary>
/// <param name="Name">规则名称</param>
/// <param name="Event">拦截事件 SELECT, INSERT, UPDATE 或 DELETE</param>
/// <param name="Id">前端行标识</param>
/// <param name="Command">重写动作 SQL 或 NOTHING</param>
/// <param name="CommandsSql">前端规则编辑器提交的动作 SQL 字段</param>
/// <param name="OriginalName">编辑前原始规则名称</param>
/// <param name="DoInstead">是否替代原操作执行 INSTEAD</param>
/// <param name="WhereClause">可选触发条件表达式</param>
/// <param name="Definition">数据库逆向出的完整 CREATE RULE 语句</param>
internal sealed record TableRuleDesign(
    string Name,
    string Event = "INSERT",
    string? Id = null,
    string? Command = null,
    string? CommandsSql = null,
    string? OriginalName = null,
    bool DoInstead = false,
    string? WhereClause = null,
    string? Definition = null)
{
    /// <summary>
    /// 获取生效的规则执行动作 SQL 文本
    /// </summary>
    [JsonIgnore]
    public string EffectiveCommand =>
        !string.IsNullOrWhiteSpace(CommandsSql)
            ? CommandsSql.Trim()
            : !string.IsNullOrWhiteSpace(Command)
                ? Command.Trim()
                : "NOTHING";
}

/// <summary>
/// 描述表级触发器 TRIGGER 的可视化结构定义
/// </summary>
/// <param name="Name">触发器名称</param>
/// <param name="Timing">触发时机 BEFORE, AFTER 或 INSTEAD OF</param>
/// <param name="Events">触发事件集合如 INSERT, UPDATE, DELETE</param>
/// <param name="Id">前端行标识</param>
/// <param name="Body">触发器执行体或函数调用语句</param>
/// <param name="BodySql">前端触发器编辑器提交的执行体字段</param>
/// <param name="OriginalName">编辑前原始触发器名称</param>
/// <param name="ForEach">触发粒度 ROW 或 STATEMENT</param>
/// <param name="Level">前端触发器编辑器提交的触发粒度字段</param>
/// <param name="WhenCondition">可选 WHEN 过滤布尔表达式</param>
/// <param name="FunctionSchema">PostgreSQL 触发器函数所属模式</param>
/// <param name="FunctionName">PostgreSQL 触发器调用函数名</param>
/// <param name="FunctionArgs">PostgreSQL 触发器函数附加常量参数</param>
/// <param name="Enabled">触发器是否启用</param>
/// <param name="Definition">逆向提取的完整 CREATE TRIGGER 文本</param>
internal sealed record TableTriggerDesign(
    string Name,
    string Timing = "BEFORE",
    string[]? Events = null,
    string? Id = null,
    string? Body = null,
    string? BodySql = null,
    string? OriginalName = null,
    string? ForEach = null,
    string? Level = null,
    string? WhenCondition = null,
    string? FunctionSchema = null,
    string? FunctionName = null,
    string? FunctionArgs = null,
    bool Enabled = true,
    string? Definition = null)
{
    /// <summary>
    /// 获取生效的触发器主体语句
    /// </summary>
    [JsonIgnore]
    public string EffectiveBody => !string.IsNullOrWhiteSpace(BodySql) ? BodySql.Trim() : (Body?.Trim() ?? string.Empty);

    /// <summary>
    /// 获取生效的触发器行或语句级粒度标识
    /// </summary>
    [JsonIgnore]
    public string EffectiveLevel =>
        string.Equals(Level ?? ForEach, "STATEMENT", StringComparison.OrdinalIgnoreCase) ? "STATEMENT" : "ROW";
}

/// <summary>
/// 描述分区表中的单个子分区边界定义
/// </summary>
/// <param name="Name">子分区名称</param>
/// <param name="BoundExpression">分区边界值表达式</param>
/// <param name="Id">前端行标识</param>
/// <param name="Tablespace">可选子分区表空间</param>
internal sealed record TablePartitionItemDesign(
    string Name,
    string BoundExpression = "",
    string? Id = null,
    string? Tablespace = null);

/// <summary>
/// 描述表的完整分区策略, 分区键与子分区集合
/// </summary>
/// <param name="Strategy">分区策略 RANGE, LIST 或 HASH</param>
/// <param name="Expression">分区键列或表达式</param>
/// <param name="Items">物理子分区条目数组</param>
internal sealed record TablePartitionSpecDesign(
    string? Strategy = null,
    string? Expression = null,
    TablePartitionItemDesign[]? Items = null);

/// <summary>
/// 描述跨引擎表级存储引擎, 字符集, 表空间与行存储选项
/// </summary>
/// <param name="Engine">MySQL 存储引擎如 InnoDB</param>
/// <param name="MysqlEngine">前端设计器提交的 MySQL 存储引擎字段</param>
/// <param name="Charset">MySQL 表默认字符集</param>
/// <param name="Collation">MySQL 表默认排序规则</param>
/// <param name="AutoIncrement">MySQL 自增起始计数值</param>
/// <param name="AutoIncrementStart">前端设计器提交的 MySQL 自增起始值字段</param>
/// <param name="RowFormat">MySQL 行格式如 DYNAMIC</param>
/// <param name="Tablespace">PostgreSQL 表空间名称</param>
/// <param name="Unlogged">PostgreSQL 是否为非日志表 UNLOGGED</param>
/// <param name="Fillfactor">PostgreSQL 页填充因子</param>
/// <param name="WithoutRowId">SQLite 是否启用 WITHOUT ROWID 聚簇主键表</param>
/// <param name="Strict">SQLite 是否启用 STRICT 严格类型检查</param>
/// <param name="PartitionStrategy">表分区策略</param>
/// <param name="PartitionKey">表分区键表达式</param>
internal sealed record TableStorageOptions(
    string? Engine = null,
    string? MysqlEngine = null,
    string? Charset = null,
    string? Collation = null,
    long? AutoIncrement = null,
    long? AutoIncrementStart = null,
    string? RowFormat = null,
    string? Tablespace = null,
    bool Unlogged = false,
    [property: JsonConverter(typeof(FlexibleNullableIntJsonConverter))] int? Fillfactor = null,
    bool WithoutRowId = false,
    bool Strict = false,
    string? PartitionStrategy = null,
    string? PartitionKey = null)
{
    /// <summary>
    /// 获取生效的 MySQL 存储引擎名称
    /// </summary>
    [JsonIgnore]
    public string? EffectiveMysqlEngine => !string.IsNullOrWhiteSpace(MysqlEngine) ? MysqlEngine.Trim() : Engine?.Trim();

    /// <summary>
    /// 获取生效的 MySQL 自增起始计数值
    /// </summary>
    [JsonIgnore]
    public long? EffectiveAutoIncrement => AutoIncrementStart ?? AutoIncrement;
}

/// <summary>
/// 表示单表全量可视化设计抽象语法树 AST, 同时用于内省回填, 差量 DDL 编译与结构同步比对
/// </summary>
/// <param name="Columns">有序字段定义数组</param>
/// <param name="Name">表名称</param>
/// <param name="TableName">前端表设计器提交的表名字段</param>
/// <param name="OriginalTableName">编辑前原始表名称</param>
/// <param name="Database">所属数据库名</param>
/// <param name="Schema">所属模式名</param>
/// <param name="Comment">表级注释</param>
/// <param name="Indexes">索引定义数组</param>
/// <param name="ForeignKeys">外键约束数组</param>
/// <param name="UniqueKeys">唯一约束数组</param>
/// <param name="Checks">检查约束数组</param>
/// <param name="Excludes">PostgreSQL 排他约束数组</param>
/// <param name="Rules">PostgreSQL 重写规则数组</param>
/// <param name="Triggers">表级触发器数组</param>
/// <param name="Partitions">表分区策略与子分区规格</param>
/// <param name="Options">引擎级表存储选项</param>
/// <param name="Ddl">逆向合成的完整建表 DDL 脚本</param>
internal sealed record TableDesignAst(
    TableColumnDesign[] Columns,
    string? Name = null,
    string? TableName = null,
    string? OriginalTableName = null,
    string? Database = null,
    string? Schema = null,
    string? Comment = null,
    TableIndexDesign[]? Indexes = null,
    TableForeignKeyDesign[]? ForeignKeys = null,
    TableUniqueKeyDesign[]? UniqueKeys = null,
    TableCheckDesign[]? Checks = null,
    TableExcludeDesign[]? Excludes = null,
    TableRuleDesign[]? Rules = null,
    TableTriggerDesign[]? Triggers = null,
    TablePartitionSpecDesign? Partitions = null,
    TableStorageOptions? Options = null,
    string? Ddl = null)
{
    /// <summary>
    /// 获取生效的目标表名称
    /// </summary>
    [JsonIgnore]
    public string EffectiveName => !string.IsNullOrWhiteSpace(TableName) ? TableName.Trim() : (Name?.Trim() ?? string.Empty);
}

/// <summary>
/// 请求指定数据库与模式下的轻量级智能补全表与视图列元数据
/// </summary>
/// <param name="ConnectionId">已保存连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">可选目标数据库名称</param>
/// <param name="Schema">可选目标模式名称</param>
internal sealed record AutocompleteColumnsRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null);

/// <summary>
/// 表示智能补全目录中的单列轻量级元数据条目
/// </summary>
/// <param name="Table">所属表名或视图名, 原样保留大小写</param>
/// <param name="Column">列名, 原样保留大小写</param>
/// <param name="DataType">数据库声明类型</param>
/// <param name="Comment">可选字段注释说明</param>
/// <param name="IsPrimaryKey">是否属于主键列</param>
internal sealed record AutocompleteColumnItem(
    string Table,
    string Column,
    string DataType,
    string? Comment,
    bool IsPrimaryKey);

/// <summary>
/// 返回单次极速目录查询提取的当前模式全量智能补全列集合
/// </summary>
/// <param name="Database">生效数据库名称</param>
/// <param name="Schema">生效模式名称</param>
/// <param name="Columns">表与视图的轻量列元数据数组</param>
internal sealed record AutocompleteColumnsResponse(
    string? Database,
    string? Schema,
    AutocompleteColumnItem[] Columns);

/// <summary>
/// 请求提取指定库或模式下全量表节点与外键关系的逆向 ER 图数据
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">目标数据库名</param>
/// <param name="Schema">目标模式名</param>
internal sealed record ErDiagramRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null);

/// <summary>
/// 表示逆向 ER 图中表节点内的单列摘要
/// </summary>
/// <param name="Name">列名</param>
/// <param name="DataType">列类型描述</param>
/// <param name="Nullable">是否可空</param>
/// <param name="IsPrimaryKey">是否为主键列</param>
/// <param name="IsForeignKey">是否为外键列</param>
/// <param name="Comment">列注释</param>
internal sealed record ErDiagramColumnNode(
    string Name,
    string DataType,
    bool Nullable,
    bool IsPrimaryKey,
    bool IsForeignKey,
    string? Comment = null);

/// <summary>
/// 表示逆向 ER 图中的单张表实体节点
/// </summary>
/// <param name="Name">表名</param>
/// <param name="Schema">所属模式名</param>
/// <param name="Comment">表注释</param>
/// <param name="EstimatedRows">估算行数</param>
/// <param name="Columns">列摘要数组</param>
internal sealed record ErDiagramTableNode(
    string Name,
    string? Schema,
    string? Comment,
    long? EstimatedRows,
    ErDiagramColumnNode[] Columns);

/// <summary>
/// 表示逆向 ER 图中子表指向父表的外键关联边
/// </summary>
/// <param name="Name">外键约束名称</param>
/// <param name="ConstraintName">前端 ER 图组件对齐的约束名字段</param>
/// <param name="SourceSchema">子表所属模式</param>
/// <param name="SourceTable">子表名称</param>
/// <param name="SourceColumns">子表外键列数组</param>
/// <param name="TargetSchema">父表所属模式</param>
/// <param name="TargetTable">父表名称</param>
/// <param name="TargetColumns">父表被引用列数组</param>
/// <param name="OnDelete">删除级联规则</param>
/// <param name="OnUpdate">更新级联规则</param>
internal sealed record ErDiagramRelationEdge(
    string Name,
    string ConstraintName,
    string? SourceSchema,
    string SourceTable,
    string[] SourceColumns,
    string? TargetSchema,
    string TargetTable,
    string[] TargetColumns,
    string? OnDelete = null,
    string? OnUpdate = null);

/// <summary>
/// 返回逆向 ER 图所需的全部表实体节点与外键关联边集合
/// </summary>
/// <param name="Engine">规范化引擎标识</param>
/// <param name="Database">数据库名称</param>
/// <param name="Schema">模式名称</param>
/// <param name="Tables">表实体数组</param>
/// <param name="Relations">外键关系边数组</param>
internal sealed record ErDiagramResponse(
    string Engine,
    string? Database,
    string? Schema,
    ErDiagramTableNode[] Tables,
    ErDiagramRelationEdge[] Relations);

/// <summary>
/// 请求编译或执行新建表与修改表的可视化表设计器变更
/// </summary>
/// <param name="Draft">用户编辑后的草稿表设计 AST</param>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">目标数据库名</param>
/// <param name="Schema">目标模式名</param>
/// <param name="IsNewTable">是否为新建表模式</param>
/// <param name="Original">编辑前原始表设计 AST, 新建表时为空</param>
/// <param name="PreviewOnly">是否仅预览编译出的 SQL 脚本</param>
/// <param name="ConfirmWrite">用户是否已确认执行结构变更</param>
internal sealed record TableDesignerSaveRequest(
    TableDesignAst Draft,
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    bool IsNewTable = false,
    TableDesignAst? Original = null,
    bool PreviewOnly = false,
    bool ConfirmWrite = false);

/// <summary>
/// 返回表设计器保存或预览编译出的方言 DDL 结果与 SQLite 重建标记
/// </summary>
/// <param name="Executed">是否已在数据库执行</param>
/// <param name="RequiresSqliteRebuild">本次修改是否触发 SQLite 事务性临时表重建迁移</param>
/// <param name="Statements">编译生成的有序 DDL 语句列表</param>
/// <param name="SqlStatements">前端设计器对齐的语句数组字段</param>
/// <param name="Warnings">可选迁移注意事项告警列表</param>
/// <param name="Sql">拼接后的完整 SQL 预览脚本</param>
/// <param name="Message">中文执行结果或预览提示</param>
internal sealed record TableDesignerSaveResponse(
    bool Executed,
    bool RequiresSqliteRebuild,
    string[] Statements,
    string[] SqlStatements,
    string[] Warnings,
    string Sql,
    string Message);

/// <summary>
/// 请求将拖拽调整后的表字段顺序物理写入数据库表结构 (同时支持 columnOrder 与 orderedColumns)
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">目标数据库名</param>
/// <param name="Schema">目标模式名</param>
/// <param name="Table">目标表名</param>
/// <param name="ColumnOrder">数据工作台提交的目标列名排列顺序</param>
/// <param name="OrderedColumns">表设计器提交的目标列名排列顺序</param>
/// <param name="PreviewOnly">是否仅生成预览 SQL 而不落库</param>
/// <param name="ConfirmWrite">用户是否已确认修改物理表结构</param>
internal sealed record TableColumnReorderRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Table = "",
    string[]? ColumnOrder = null,
    string[]? OrderedColumns = null,
    bool PreviewOnly = false,
    bool ConfirmWrite = false)
{
    /// <summary>
    /// 获取合并兼容后的目标字段排列数组
    /// </summary>
    [JsonIgnore]
    public string[] EffectiveColumns =>
        ColumnOrder is { Length: > 0 } ? ColumnOrder : (OrderedColumns ?? []);
}

/// <summary>
/// 返回字段物理顺序重排的支持状态, 预览 SQL 与执行结果
/// </summary>
/// <param name="Engine">规范化引擎标识</param>
/// <param name="SupportedPhysically">当前引擎是否支持持久化物理列顺序</param>
/// <param name="RequiresSqliteRebuild">是否通过 SQLite 表重建脚本实现</param>
/// <param name="Executed">是否已在目标库执行完成</param>
/// <param name="Statements">生成的 DDL 语句数组</param>
/// <param name="SqlStatements">前端设计器对齐的语句数组字段</param>
/// <param name="Sql">完整预览 SQL 脚本</param>
/// <param name="Message">中文状态说明</param>
internal sealed record TableColumnReorderResponse(
    string Engine,
    bool SupportedPhysically,
    bool RequiresSqliteRebuild,
    bool Executed,
    string[] Statements,
    string[] SqlStatements,
    string Sql,
    string Message);

/// <summary>
/// 请求执行表级维护动作如清空, 删除, 复制, 重命名, Vacuum, Analyze, Optimize 或刷新物化视图
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">目标数据库名</param>
/// <param name="Schema">目标模式名</param>
/// <param name="Table">源表或物化视图名称</param>
/// <param name="Operation">运维操作标识</param>
/// <param name="Action">前端对象树提交的运维动作字段</param>
/// <param name="TargetName">复制表或重命名时的目标表名</param>
/// <param name="Cascade">清空或删除时是否附加 CASCADE</param>
/// <param name="Concurrently">刷新 PostgreSQL 物化视图时是否启用 CONCURRENTLY</param>
/// <param name="PreviewOnly">是否仅返回预览 SQL</param>
/// <param name="ConfirmWrite">用户是否已确认执行写或运维操作</param>
internal sealed record TableMaintainRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Table = "",
    string? Operation = null,
    string? Action = null,
    string? TargetName = null,
    bool Cascade = false,
    bool Concurrently = false,
    bool PreviewOnly = false,
    bool ConfirmWrite = false)
{
    /// <summary>
    /// 获取生效的表级运维动作名称
    /// </summary>
    [JsonIgnore]
    public string EffectiveOperation => !string.IsNullOrWhiteSpace(Action) ? Action.Trim() : (Operation?.Trim() ?? string.Empty);
}

/// <summary>
/// 返回表级运维工具生成的语句, 执行状态与诊断结果集
/// </summary>
/// <param name="Executed">是否已实际执行</param>
/// <param name="Operation">运维操作标识</param>
/// <param name="Statements">对应 SQL 语句列表</param>
/// <param name="SqlStatements">前端对齐的语句列表字段</param>
/// <param name="Sql">拼接后的完整 SQL 文本</param>
/// <param name="Message">中文操作反馈</param>
/// <param name="Messages">多条诊断或执行反馈列表</param>
/// <param name="ResultSets">诊断检查操作返回的结果集列表</param>
internal sealed record TableMaintainResponse(
    bool Executed,
    string Operation,
    string[] Statements,
    string[] SqlStatements,
    string Sql,
    string Message,
    string[] Messages,
    DataStudioResultSet[] ResultSets);

/// <summary>
/// 请求内省已有视图或物化视图的可视化设计元数据
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">目标数据库名</param>
/// <param name="Schema">目标模式名</param>
/// <param name="Name">视图名称</param>
/// <param name="ViewName">前端视图设计器传入的视图名字段</param>
/// <param name="IsMaterialized">是否为 PostgreSQL 物化视图</param>
internal sealed record ViewInspectRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string? Name = null,
    string? ViewName = null,
    bool IsMaterialized = false)
{
    /// <summary>
    /// 获取生效的目标视图名称
    /// </summary>
    [JsonIgnore]
    public string EffectiveName => !string.IsNullOrWhiteSpace(ViewName) ? ViewName.Trim() : (Name?.Trim() ?? string.Empty);
}

/// <summary>
/// 表示普通视图或物化视图的可视化设计 AST
/// </summary>
/// <param name="SelectSql">视图核心 SELECT 查询定义</param>
/// <param name="Name">视图名称</param>
/// <param name="ViewName">前端视图设计器使用的视图名称字段</param>
/// <param name="Database">所属数据库名</param>
/// <param name="Schema">所属模式名</param>
/// <param name="OriginalName">编辑前原始视图名</param>
/// <param name="OriginalViewName">前端提交的编辑前原始视图名</param>
/// <param name="IsMaterialized">是否为 PostgreSQL 物化视图</param>
/// <param name="CheckOption">视图写入检查级别 NONE, LOCAL 或 CASCADED</param>
/// <param name="Algorithm">MySQL 视图算法 UNDEFINED, MERGE 或 TEMPTABLE</param>
/// <param name="SqlSecurity">视图安全上下文 DEFINER 或 INVOKER</param>
/// <param name="Definer">MySQL 视图定义者账号</param>
/// <param name="WithData">PostgreSQL 物化视图创建时是否立即填充数据</param>
/// <param name="Tablespace">PostgreSQL 物化视图表空间</param>
/// <param name="Comment">视图注释</param>
/// <param name="Columns">可选显式导出列名数组</param>
/// <param name="Ddl">逆向合成的完整视图 DDL</param>
internal sealed record ViewDesignAst(
    string SelectSql,
    string? Name = null,
    string? ViewName = null,
    string? Database = null,
    string? Schema = null,
    string? OriginalName = null,
    string? OriginalViewName = null,
    bool IsMaterialized = false,
    string? CheckOption = null,
    string? Algorithm = null,
    string? SqlSecurity = null,
    string? Definer = null,
    bool WithData = true,
    string? Tablespace = null,
    string? Comment = null,
    string[]? Columns = null,
    string? Ddl = null)
{
    /// <summary>
    /// 获取生效的视图名称
    /// </summary>
    [JsonIgnore]
    public string EffectiveName => !string.IsNullOrWhiteSpace(ViewName) ? ViewName.Trim() : (Name?.Trim() ?? string.Empty);

    /// <summary>
    /// 获取生效的原始视图名称
    /// </summary>
    [JsonIgnore]
    public string? EffectiveOriginalName => !string.IsNullOrWhiteSpace(OriginalViewName) ? OriginalViewName.Trim() : OriginalName?.Trim();
}

/// <summary>
/// 请求预览或保存视图与物化视图定义
/// </summary>
/// <param name="Draft">草稿视图设计 AST</param>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">目标数据库名</param>
/// <param name="Schema">目标模式名</param>
/// <param name="IsNew">是否为新建视图</param>
/// <param name="IsNewView">前端视图设计器提交的新建标记</param>
/// <param name="Original">原始视图设计 AST</param>
/// <param name="PreviewOnly">是否仅预览 SQL</param>
/// <param name="ConfirmWrite">用户是否已确认写入</param>
internal sealed record ViewSaveRequest(
    ViewDesignAst Draft,
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    bool? IsNew = null,
    bool? IsNewView = null,
    ViewDesignAst? Original = null,
    bool PreviewOnly = false,
    bool ConfirmWrite = false)
{
    /// <summary>
    /// 获取生效的是否新建视图标志
    /// </summary>
    [JsonIgnore]
    public bool EffectiveIsNew => IsNewView ?? IsNew ?? false;
}

/// <summary>
/// 通用 DDL 设计器预览或执行结果响应
/// </summary>
/// <param name="Executed">是否已在目标数据库落库执行</param>
/// <param name="Statements">生成的有序 SQL 语句数组</param>
/// <param name="SqlStatements">前端设计器对齐的语句数组字段</param>
/// <param name="Sql">拼接后的完整预览 SQL 脚本</param>
/// <param name="Message">中文处理结果说明</param>
internal sealed record DdlSaveResult(
    bool Executed,
    string[] Statements,
    string[] SqlStatements,
    string Sql,
    string Message);

/// <summary>
/// 请求内省已有函数, 存储过程或 MySQL 定时事件的设计定义
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">目标数据库名</param>
/// <param name="Schema">目标模式名</param>
/// <param name="Name">例程或事件名称</param>
/// <param name="Kind">对象类别 function, procedure 或 event</param>
/// <param name="Signature">PostgreSQL 重载函数的可选参数身份签名</param>
internal sealed record RoutineInspectRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Name = "",
    string Kind = "function",
    string? Signature = null);

/// <summary>
/// 描述函数或存储过程中的单个形式参数定义
/// </summary>
/// <param name="Name">参数名称</param>
/// <param name="DataType">参数数据类型</param>
/// <param name="Mode">参数方向 IN, OUT, INOUT 或 VARIADIC</param>
/// <param name="DefaultValue">可选默认值表达式</param>
/// <param name="Id">前端参数行标识</param>
internal sealed record RoutineParameterDesign(
    string Name,
    string DataType,
    string Mode = "IN",
    string? DefaultValue = null,
    string? Id = null);

/// <summary>
/// 表示函数, 存储过程或 MySQL 定时事件的可视化设计 AST
/// </summary>
/// <param name="Name">例程或事件名称</param>
/// <param name="Kind">类别 function, procedure 或 event</param>
/// <param name="Body">函数过程主体代码或定时事件执行体</param>
/// <param name="BodySql">前端例程设计器提交的主体代码字段</param>
/// <param name="Database">所属数据库名</param>
/// <param name="Schema">所属模式名</param>
/// <param name="OriginalName">编辑前原始名称</param>
/// <param name="OriginalSignature">编辑前原始身份参数签名</param>
/// <param name="Parameters">参数定义数组</param>
/// <param name="ReturnType">函数返回类型表达式</param>
/// <param name="ReturnsSet">PostgreSQL 函数是否返回集合 SETOF</param>
/// <param name="Language">实现语言如 plpgsql 或 SQL</param>
/// <param name="Volatility">PostgreSQL 稳定性级别 VOLATILE, STABLE 或 IMMUTABLE</param>
/// <param name="Security">执行安全上下文 INVOKER 或 DEFINER</param>
/// <param name="SecurityDefiner">前端提交的是否使用定义者权限布尔开关</param>
/// <param name="StrictNullInput">PostgreSQL 空入参是否直接返回 NULL</param>
/// <param name="StrictNulls">前端提交的空入参严格返回布尔开关</param>
/// <param name="Deterministic">MySQL 是否标记为 DETERMINISTIC</param>
/// <param name="SqlDataAccess">MySQL 数据访问特征如 CONTAINS SQL 或 READS SQL DATA</param>
/// <param name="EventScheduleType">MySQL 事件调度模式 EVERY 或 AT</param>
/// <param name="ScheduleKind">前端事件设计器提交的调度模式字段</param>
/// <param name="EventIntervalValue">MySQL 周期事件间隔数值</param>
/// <param name="IntervalValue">前端事件设计器提交的间隔数值字段</param>
/// <param name="EventIntervalField">MySQL 周期事件时间单位如 HOUR, DAY, MINUTE</param>
/// <param name="IntervalUnit">前端事件设计器提交的时间单位字段</param>
/// <param name="EventExecuteAt">MySQL 单次事件执行时间点</param>
/// <param name="ExecuteAt">前端提交的单次事件时间点字段</param>
/// <param name="EventStarts">MySQL 周期事件起始时间</param>
/// <param name="StartsAt">前端提交的周期事件起始时间字段</param>
/// <param name="EventEnds">MySQL 周期事件结束时间</param>
/// <param name="EndsAt">前端提交的周期事件结束时间字段</param>
/// <param name="EventStatus">MySQL 事件启用状态 ENABLE 或 DISABLE</param>
/// <param name="EventEnabled">前端提交的事件启用布尔开关</param>
/// <param name="EventPreserveOnCompletion">MySQL 事件完成后是否保留定义</param>
/// <param name="OnCompletionPreserve">前端提交的事件完成后保留布尔开关</param>
/// <param name="Comment">注释说明</param>
/// <param name="Ddl">完整逆向 DDL 文本</param>
internal sealed record RoutineDesignAst(
    string Name,
    string Kind = "function",
    string? Body = null,
    string? BodySql = null,
    string? Database = null,
    string? Schema = null,
    string? OriginalName = null,
    string? OriginalSignature = null,
    RoutineParameterDesign[]? Parameters = null,
    string? ReturnType = null,
    bool ReturnsSet = false,
    string? Language = null,
    string? Volatility = null,
    string? Security = null,
    bool? SecurityDefiner = null,
    bool StrictNullInput = false,
    bool? StrictNulls = null,
    bool Deterministic = false,
    string? SqlDataAccess = null,
    string? EventScheduleType = null,
    string? ScheduleKind = null,
    string? EventIntervalValue = null,
    string? IntervalValue = null,
    string? EventIntervalField = null,
    string? IntervalUnit = null,
    string? EventExecuteAt = null,
    string? ExecuteAt = null,
    string? EventStarts = null,
    string? StartsAt = null,
    string? EventEnds = null,
    string? EndsAt = null,
    string? EventStatus = null,
    bool? EventEnabled = null,
    bool EventPreserveOnCompletion = true,
    bool? OnCompletionPreserve = null,
    string? Comment = null,
    string? Ddl = null)
{
    /// <summary>
    /// 获取生效的例程或事件主体 SQL 代码
    /// </summary>
    [JsonIgnore]
    public string EffectiveBody => !string.IsNullOrWhiteSpace(BodySql) ? BodySql : (Body ?? string.Empty);

    /// <summary>
    /// 获取生效的是否启用 SECURITY DEFINER 模式
    /// </summary>
    [JsonIgnore]
    public bool EffectiveSecurityDefiner =>
        SecurityDefiner ?? string.Equals(Security, "DEFINER", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 获取生效的是否开启 PostgreSQL STRICT 空参数直返标记
    /// </summary>
    [JsonIgnore]
    public bool EffectiveStrict => StrictNulls ?? StrictNullInput;
}

/// <summary>
/// 请求预览或保存函数, 存储过程与 MySQL 事件定义
/// </summary>
/// <param name="Draft">草稿例程 AST</param>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">目标数据库名</param>
/// <param name="Schema">目标模式名</param>
/// <param name="IsNew">是否为新建对象</param>
/// <param name="IsNewRoutine">前端例程设计器提交的新建布尔标记</param>
/// <param name="Original">原始例程 AST</param>
/// <param name="PreviewOnly">是否仅预览 SQL</param>
/// <param name="ConfirmWrite">用户是否已确认变更</param>
internal sealed record RoutineSaveRequest(
    RoutineDesignAst Draft,
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    bool? IsNew = null,
    bool? IsNewRoutine = null,
    RoutineDesignAst? Original = null,
    bool PreviewOnly = false,
    bool ConfirmWrite = false)
{
    /// <summary>
    /// 获取生效的是否新建例程标记
    /// </summary>
    [JsonIgnore]
    public bool EffectiveIsNew => IsNewRoutine ?? IsNew ?? false;
}

/// <summary>
/// 描述参数化一键运行函数或存储过程时的单个实参值
/// </summary>
/// <param name="Name">参数名</param>
/// <param name="Mode">参数方向 IN, OUT 或 INOUT</param>
/// <param name="DataType">声明数据类型</param>
/// <param name="Value">用户输入的文本表示值</param>
/// <param name="IsNull">是否显式传入 SQL NULL</param>
internal sealed record RoutineCallArgument(
    string Name,
    string Mode = "IN",
    string? DataType = null,
    string? Value = null,
    bool IsNull = false);

/// <summary>
/// 请求以参数化绑定方式一键执行目标函数或存储过程
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">目标数据库名</param>
/// <param name="Schema">目标模式名</param>
/// <param name="Name">函数或存储过程名称</param>
/// <param name="Kind">对象类别 function 或 procedure</param>
/// <param name="Arguments">实参数组</param>
/// <param name="Parameters">前端例程运行器提交的实参数组</param>
/// <param name="TimeoutSeconds">执行超时秒数</param>
/// <param name="ConfirmWrite">执行写过程或含写副作用函数时的确认标记</param>
internal sealed record RoutineExecuteRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    string Name = "",
    string Kind = "function",
    RoutineCallArgument[]? Arguments = null,
    RoutineCallArgument[]? Parameters = null,
    int TimeoutSeconds = 30,
    bool ConfirmWrite = false)
{
    /// <summary>
    /// 获取合并兼容后的调用实参数组
    /// </summary>
    [JsonIgnore]
    public RoutineCallArgument[] EffectiveArguments =>
        Parameters is { Length: > 0 } ? Parameters : (Arguments ?? []);
}

/// <summary>
/// 返回参数化运行函数或存储过程的结果集, OUT 返回值与服务端通知日志
/// </summary>
/// <param name="ExecutedSql">实际构造并绑定执行的调用语句模板</param>
/// <param name="DurationMs">执行总耗时毫秒</param>
/// <param name="ResultSets">捕获的全部结果集</param>
/// <param name="OutputParameters">OUT 与 INOUT 参数键值映射</param>
/// <param name="OutParameters">前端运行器对齐的 OUT 参数字典字段</param>
/// <param name="Notices">数据库服务端输出的通知或告警日志列表</param>
/// <param name="Messages">前端运行器对齐的消息日志数组</param>
internal sealed record RoutineExecuteResponse(
    string ExecutedSql,
    long DurationMs,
    DataStudioResultSet[] ResultSets,
    Dictionary<string, string?> OutputParameters,
    Dictionary<string, string?> OutParameters,
    string[] Notices,
    string[] Messages);

/// <summary>
/// 请求列举目标数据库实例的全部角色或用户账号
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
internal sealed record DbUsersListRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null);

/// <summary>
/// 表示用户与角色列表中的单个账号摘要
/// </summary>
/// <param name="Name">角色或用户名</param>
/// <param name="Username">前端用户树对齐的用户名字段</param>
/// <param name="Host">MySQL 主机匹配掩码, PostgreSQL 为空</param>
/// <param name="IsRole">是否为纯角色组而非直接登录用户</param>
/// <param name="CanLogin">是否允许登录</param>
/// <param name="IsSuperuser">是否具备超级管理员权限</param>
/// <param name="AccountLocked">账号是否处于锁定状态</param>
/// <param name="ConnectionLimit">最大并发连接限制</param>
/// <param name="ValidUntil">密码或账号有效期截止时间</param>
/// <param name="MemberOf">所属父角色组名称数组</param>
/// <param name="Comment">角色备注说明</param>
internal sealed record DbUserSummary(
    string Name,
    string Username,
    string? Host,
    bool IsRole,
    bool CanLogin,
    bool IsSuperuser,
    bool AccountLocked,
    int? ConnectionLimit,
    string? ValidUntil,
    string[] MemberOf,
    string? Comment = null);

/// <summary>
/// 返回目标数据库实例的用户与角色列表
/// </summary>
/// <param name="Engine">规范化引擎标识</param>
/// <param name="Users">用户或角色摘要列表</param>
internal sealed record DbUsersListResponse(
    string Engine,
    DbUserSummary[] Users);

/// <summary>
/// 请求内省单个数据库用户或角色的完整属性与权限矩阵
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Name">用户名或角色名</param>
/// <param name="Username">前端权限设计器提交的用户名字段</param>
/// <param name="Host">MySQL 账号主机名</param>
/// <param name="Database">检视对象级权限时的上下文数据库名</param>
internal sealed record DbUserInspectRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Name = null,
    string? Username = null,
    string? Host = null,
    string? Database = null)
{
    /// <summary>
    /// 获取生效的用户名或角色名
    /// </summary>
    [JsonIgnore]
    public string EffectiveName => !string.IsNullOrWhiteSpace(Username) ? Username.Trim() : (Name?.Trim() ?? string.Empty);
}

/// <summary>
/// 描述权限矩阵中的单条多级权限授予项
/// </summary>
/// <param name="Scope">权限层级 global, database, schema, table, routine 或 sequence</param>
/// <param name="Privileges">授予的权限关键字集合如 SELECT, INSERT, USAGE</param>
/// <param name="Id">前端权限行标识</param>
/// <param name="Database">作用数据库名</param>
/// <param name="Schema">作用模式名</param>
/// <param name="ObjectName">具体对象名或通配星号</param>
/// <param name="WithGrantOption">是否允许受权者继续转授 WITH GRANT OPTION</param>
internal sealed record DbPrivilegeGrantItem(
    string Scope,
    string[] Privileges,
    string? Id = null,
    string? Database = null,
    string? Schema = null,
    string? ObjectName = null,
    bool WithGrantOption = false);

/// <summary>
/// 表示 PostgreSQL 角色或 MySQL 用户账号及权限矩阵的完整设计 AST
/// </summary>
/// <param name="Name">角色名或用户名</param>
/// <param name="Username">前端权限设计器提交的用户名字段</param>
/// <param name="Host">MySQL 主机地址如 % 或 localhost</param>
/// <param name="OriginalName">编辑前原始名称</param>
/// <param name="OriginalUsername">前端提交的编辑前原始用户名</param>
/// <param name="OriginalHost">编辑前原始主机地址</param>
/// <param name="Password">仅在新建或重置口令时提交的新密码, 内省响应始终为空</param>
/// <param name="IsRole">是否为纯角色组</param>
/// <param name="CanLogin">PostgreSQL LOGIN 权限开关</param>
/// <param name="IsSuperuser">PostgreSQL SUPERUSER 权限开关</param>
/// <param name="CreateDb">PostgreSQL CREATEDB 权限开关</param>
/// <param name="CreateRole">PostgreSQL CREATEROLE 权限开关</param>
/// <param name="Inherit">PostgreSQL INHERIT 权限继承开关</param>
/// <param name="Replication">PostgreSQL REPLICATION 流复制开关</param>
/// <param name="BypassRls">PostgreSQL BYPASSRLS 绕过行级安全开关</param>
/// <param name="ConnectionLimit">PostgreSQL 并发连接上限, -1 表示不限</param>
/// <param name="ValidUntil">账号或密码过期时间文本</param>
/// <param name="AccountLocked">MySQL ACCOUNT LOCK 锁定开关</param>
/// <param name="MaxQueriesPerHour">MySQL 每小时最大查询数限制</param>
/// <param name="MaxUpdatesPerHour">MySQL 每小时最大更新数限制</param>
/// <param name="MaxConnectionsPerHour">MySQL 每小时最大新连接数限制</param>
/// <param name="MaxUserConnections">MySQL 最大并发用户连接限制</param>
/// <param name="SslType">MySQL TLS 强制策略 NONE, ANY, SSL 或 X509</param>
/// <param name="MemberOf">归属的角色组成员列表</param>
/// <param name="MemberOfRoles">前端权限设计器提交的角色组成员列表字段</param>
/// <param name="Grants">多级对象权限授予矩阵列表</param>
/// <param name="Comment">角色说明注释</param>
/// <param name="Ddl">逆向合成的角色与授权 SQL 脚本</param>
internal sealed record DbUserDesignAst(
    string? Name = null,
    string? Username = null,
    string? Host = null,
    string? OriginalName = null,
    string? OriginalUsername = null,
    string? OriginalHost = null,
    string? Password = null,
    bool IsRole = false,
    bool CanLogin = true,
    bool IsSuperuser = false,
    bool CreateDb = false,
    bool CreateRole = false,
    bool Inherit = true,
    bool Replication = false,
    bool BypassRls = false,
    int ConnectionLimit = -1,
    string? ValidUntil = null,
    bool AccountLocked = false,
    int MaxQueriesPerHour = 0,
    int MaxUpdatesPerHour = 0,
    int MaxConnectionsPerHour = 0,
    int MaxUserConnections = 0,
    string? SslType = null,
    string[]? MemberOf = null,
    string[]? MemberOfRoles = null,
    DbPrivilegeGrantItem[]? Grants = null,
    string? Comment = null,
    string? Ddl = null)
{
    /// <summary>
    /// 获取生效的目标用户名或角色名
    /// </summary>
    [JsonIgnore]
    public string EffectiveName => !string.IsNullOrWhiteSpace(Username) ? Username.Trim() : (Name?.Trim() ?? string.Empty);

    /// <summary>
    /// 获取生效的编辑前原始用户名
    /// </summary>
    [JsonIgnore]
    public string? EffectiveOriginalName => !string.IsNullOrWhiteSpace(OriginalUsername) ? OriginalUsername.Trim() : OriginalName?.Trim();

    /// <summary>
    /// 获取合并兼容后的所属父角色组数组
    /// </summary>
    [JsonIgnore]
    public string[] EffectiveMemberOf =>
        MemberOfRoles is { Length: > 0 } ? MemberOfRoles : (MemberOf ?? []);
}

/// <summary>
/// 请求预览或保存数据库用户角色属性与权限矩阵变更
/// </summary>
/// <param name="Draft">编辑后草稿用户设计 AST</param>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">执行对象级授权时的目标数据库上下文</param>
/// <param name="Schema">可选模式名</param>
/// <param name="IsNew">是否为新建用户或角色</param>
/// <param name="IsNewUser">前端权限设计器提交的新建用户布尔标记</param>
/// <param name="Original">编辑前原始用户设计 AST</param>
/// <param name="PreviewOnly">是否仅返回 SQL 预览</param>
/// <param name="ConfirmWrite">用户是否已确认变更权限</param>
internal sealed record DbUserSaveRequest(
    DbUserDesignAst Draft,
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null,
    bool? IsNew = null,
    bool? IsNewUser = null,
    DbUserDesignAst? Original = null,
    bool PreviewOnly = false,
    bool ConfirmWrite = false)
{
    /// <summary>
    /// 获取生效的是否新建用户标志
    /// </summary>
    [JsonIgnore]
    public bool EffectiveIsNew => IsNewUser ?? IsNew ?? false;
}

/// <summary>
/// 请求预览或删除指定的数据库用户或角色
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Name">待删除用户名或角色名</param>
/// <param name="Username">前端提交的待删除用户名字段</param>
/// <param name="Host">MySQL 账号主机掩码</param>
/// <param name="PreviewOnly">是否仅生成预览 SQL</param>
/// <param name="ConfirmWrite">用户是否已确认删除账号</param>
internal sealed record DbUserDropRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Name = null,
    string? Username = null,
    string? Host = null,
    bool PreviewOnly = false,
    bool ConfirmWrite = false)
{
    /// <summary>
    /// 获取生效的待删除用户名或角色名
    /// </summary>
    [JsonIgnore]
    public string EffectiveName => !string.IsNullOrWhiteSpace(Username) ? Username.Trim() : (Name?.Trim() ?? string.Empty);
}

/// <summary>
/// 请求读取数据库服务器当前活跃连接会话与锁等待快照
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Database">可选按数据库名过滤会话</param>
/// <param name="ActiveOnly">是否仅返回正在执行语句的非空闲会话</param>
internal sealed record ServerSessionsRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    bool ActiveOnly = false);

/// <summary>
/// 表示数据库实例中的单条后端会话与锁阻塞详情
/// </summary>
/// <param name="Pid">服务端后台进程或线程标识</param>
/// <param name="User">登录数据库用户名</param>
/// <param name="Database">当前所在数据库名</param>
/// <param name="ClientAddress">客户端网络地址</param>
/// <param name="Host">前端监控表格对齐的客户端主机字段</param>
/// <param name="ApplicationName">客户端声明的应用名称</param>
/// <param name="State">会话运行状态如 active, idle, Query, Sleep</param>
/// <param name="Command">当前连接命令类型</param>
/// <param name="WaitEventType">等待事件大类如 Lock</param>
/// <param name="WaitEvent">具体锁或等待事件名</param>
/// <param name="BlockingPid">阻塞当前会话的源头会话 PID</param>
/// <param name="DurationSeconds">当前状态或查询已持续秒数</param>
/// <param name="Query">当前或最近执行的 SQL 文本</param>
/// <param name="QueryStart">查询开始时间 ISO 文本</param>
/// <param name="IsCurrentSession">是否为本次监控查询自身持有的连接</param>
internal sealed record ServerSessionItem(
    long Pid,
    string? User,
    string? Database,
    string? ClientAddress,
    string? Host,
    string? ApplicationName,
    string State,
    string Command,
    string? WaitEventType,
    string? WaitEvent,
    long? BlockingPid,
    long? DurationSeconds,
    string? Query,
    string? QueryStart,
    bool IsCurrentSession);

/// <summary>
/// 返回服务器当前会话与锁等待监控列表
/// </summary>
/// <param name="Engine">规范化引擎标识</param>
/// <param name="Sessions">会话快照列表</param>
internal sealed record ServerSessionsResponse(
    string Engine,
    ServerSessionItem[] Sessions);

/// <summary>
/// 请求取消目标会话正在执行的慢查询或强制断开阻塞连接 (支持字符串或数值型 pid 及 cancelOnly)
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">文件授权令牌</param>
/// <param name="Pid">目标服务端会话 PID</param>
/// <param name="Mode">终止级别 cancel 仅取消查询或 terminate 断开会话</param>
/// <param name="CancelOnly">前端会话监控面板提交的仅取消当前查询开关</param>
/// <param name="ConfirmWrite">用户是否已确认终止服务端会话</param>
internal sealed record ServerSessionKillRequest(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    [property: JsonConverter(typeof(FlexibleLongJsonConverter))] long Pid = 0,
    string Mode = "terminate",
    bool? CancelOnly = null,
    bool ConfirmWrite = false);

/// <summary>
/// 返回服务器会话取消或终止操作的执行结果
/// </summary>
/// <param name="Killed">服务端是否成功发送取消或终止信号</param>
/// <param name="Pid">目标会话 PID</param>
/// <param name="Mode">生效的终止级别</param>
/// <param name="Message">中文处理结果说明</param>
internal sealed record ServerSessionKillResponse(
    bool Killed,
    long Pid,
    string Mode,
    string Message);

/// <summary>
/// 指定结构同步源端或目标端的连接, 数据库与模式定位坐标
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">SQLite 文件授权令牌</param>
/// <param name="Database">目标数据库名称</param>
/// <param name="Schema">目标模式名称</param>
internal sealed record StructureSyncTargetSpec(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Database = null,
    string? Schema = null);

/// <summary>
/// 请求对同引擎的两个模式, 数据库或连接执行全量结构差异比对
/// </summary>
/// <param name="Source">作为期望基准的源端坐标</param>
/// <param name="Target">待对齐迁移的目标端坐标</param>
/// <param name="IncludeDrops">是否生成删除目标端多余对象的差异项</param>
/// <param name="IncludeTables">是否比对数据表结构</param>
/// <param name="IncludeViews">是否比对视图与物化视图</param>
/// <param name="IncludeRoutines">是否比对函数与存储过程</param>
/// <param name="IncludeTriggers">是否比对表级触发器</param>
/// <param name="ObjectKinds">可选限定参与比对的对象类别数组</param>
internal sealed record StructureSyncCompareRequest(
    StructureSyncTargetSpec Source,
    StructureSyncTargetSpec Target,
    bool IncludeDrops = true,
    bool? IncludeTables = null,
    bool? IncludeViews = null,
    bool? IncludeRoutines = null,
    bool? IncludeTriggers = null,
    string[]? ObjectKinds = null);

/// <summary>
/// 描述结构同步比对出的单个数据库对象差异详情与并排规范化 DDL
/// </summary>
/// <param name="Id">对象唯一差异键如 table:users</param>
/// <param name="ObjectKind">对象类别 table, view, materializedView, function, procedure 或 trigger</param>
/// <param name="Schema">目标端所属模式名称</param>
/// <param name="ObjectName">对象名称</param>
/// <param name="Action">差异分类 create, alter, drop 或 identical</param>
/// <param name="Status">前端结构同步面板对齐的差异状态字段</param>
/// <param name="Summary">面向用户的差异摘要说明</param>
/// <param name="SourceDdl">源端规范化 DDL, 供 Monaco DiffEditor 左侧展示</param>
/// <param name="TargetDdl">目标端规范化 DDL, 供 Monaco DiffEditor 右侧展示</param>
/// <param name="MigrationStatements">将目标端迁移对齐至源端的 SQL 语句列表</param>
/// <param name="MigrationSql">前端结构同步面板对齐的迁移语句数组字段</param>
/// <param name="DependencyOrder">从 0 开始的拓扑依赖执行序号</param>
/// <param name="Dependencies">拓扑排序前置依赖对象 Id 列表</param>
internal sealed record StructureSyncDiffItem(
    string Id,
    string ObjectKind,
    string Schema,
    string ObjectName,
    string Action,
    string Status,
    string Summary,
    string SourceDdl,
    string TargetDdl,
    string[] MigrationStatements,
    string[] MigrationSql,
    int DependencyOrder,
    string[] Dependencies);

/// <summary>
/// 返回结构同步全量差异清单及按外键依赖拓扑排序后的完整迁移脚本
/// </summary>
/// <param name="Engine">同引擎规范化标识</param>
/// <param name="CreateCount">待新建对象数量</param>
/// <param name="AlterCount">待修改对象数量</param>
/// <param name="DropCount">待删除对象数量</param>
/// <param name="IdenticalCount">结构完全一致的对象数量</param>
/// <param name="Items">按拓扑依赖顺序排列的对象差异列表</param>
/// <param name="OrderedMigrationStatements">拓扑排序后的全量迁移语句数组</param>
/// <param name="SqlStatements">前端结构同步面板提取的全量迁移语句数组</param>
/// <param name="FullMigrationSql">拼接后的完整可部署迁移 SQL 脚本</param>
internal sealed record StructureSyncCompareResponse(
    string Engine,
    int CreateCount,
    int AlterCount,
    int DropCount,
    int IdenticalCount,
    StructureSyncDiffItem[] Items,
    string[] OrderedMigrationStatements,
    string[] SqlStatements,
    string FullMigrationSql);

/// <summary>
/// 请求按勾选差异项在目标库预览或执行拓扑排序后的结构同步迁移脚本
/// </summary>
/// <param name="Target">待执行迁移的目标库坐标</param>
/// <param name="Source">源端基准坐标, 提供时按勾选对象实时重算安全拓扑脚本</param>
/// <param name="SelectedItemIds">用户勾选部署的差异项 Id 列表, 为空时部署全部非一致项</param>
/// <param name="Statements">可选直接提交的预览语句列表</param>
/// <param name="SqlStatements">前端结构同步面板提交的勾选迁移语句数组</param>
/// <param name="IncludeDrops">未显式指定勾选列表时是否包含删除项</param>
/// <param name="PreviewOnly">是否仅预览部署脚本而不执行</param>
/// <param name="ConfirmWrite">用户是否已确认在目标库执行结构部署</param>
internal sealed record StructureSyncDeployRequest(
    StructureSyncTargetSpec Target,
    StructureSyncTargetSpec? Source = null,
    string[]? SelectedItemIds = null,
    string[]? Statements = null,
    string[]? SqlStatements = null,
    bool IncludeDrops = true,
    bool PreviewOnly = false,
    bool ConfirmWrite = false)
{
    /// <summary>
    /// 获取直接传入的候选 SQL 语句数组
    /// </summary>
    [JsonIgnore]
    public string[] EffectiveStatements =>
        SqlStatements is { Length: > 0 } ? SqlStatements : (Statements ?? []);
}

/// <summary>
/// 返回结构同步迁移脚本的预览或目标库部署执行结果
/// </summary>
/// <param name="Executed">是否已在目标库实际执行</param>
/// <param name="ExecutedStatementCount">成功执行或预览的语句条数</param>
/// <param name="ExecutedCount">前端结构同步面板对齐的执行计数</param>
/// <param name="Statements">实际部署的拓扑排序语句数组</param>
/// <param name="SqlStatements">前端结构同步面板对齐的语句数组</param>
/// <param name="Sql">拼接后的完整部署 SQL 文本</param>
/// <param name="Message">中文部署状态说明</param>
/// <param name="Messages">部署执行反馈列表</param>
internal sealed record StructureSyncDeployResponse(
    bool Executed,
    int ExecutedStatementCount,
    int ExecutedCount,
    string[] Statements,
    string[] SqlStatements,
    string Sql,
    string Message,
    string[] Messages);

/// <summary>
/// 为目录内省, 表与对象设计器, 用户权限矩阵, 会话监控及结构同步补充编译期零反射 JSON 契约
/// </summary>
[JsonSerializable(typeof(EngineFeatureCapabilities))]
[JsonSerializable(typeof(CatalogHierarchyRequest))]
[JsonSerializable(typeof(CatalogSchemaNode))]
[JsonSerializable(typeof(CatalogDatabaseNode))]
[JsonSerializable(typeof(CatalogHierarchyResponse))]
[JsonSerializable(typeof(NamespaceManageRequest))]
[JsonSerializable(typeof(NamespaceManageResponse))]
[JsonSerializable(typeof(CatalogObjectsRequest))]
[JsonSerializable(typeof(CatalogRichObjectItem))]
[JsonSerializable(typeof(CatalogObjectsResponse))]
[JsonSerializable(typeof(AutocompleteColumnsRequest))]
[JsonSerializable(typeof(AutocompleteColumnItem))]
[JsonSerializable(typeof(AutocompleteColumnItem[]))]
[JsonSerializable(typeof(AutocompleteColumnsResponse))]
[JsonSerializable(typeof(TableSubfeaturesRequest))]
[JsonSerializable(typeof(TableColumnDesign))]
[JsonSerializable(typeof(TableIndexColumnDesign))]
[JsonSerializable(typeof(TableIndexDesign))]
[JsonSerializable(typeof(TableForeignKeyDesign))]
[JsonSerializable(typeof(TableUniqueKeyDesign))]
[JsonSerializable(typeof(TableCheckDesign))]
[JsonSerializable(typeof(TableExcludeElementDesign))]
[JsonSerializable(typeof(TableExcludeDesign))]
[JsonSerializable(typeof(TableRuleDesign))]
[JsonSerializable(typeof(TableTriggerDesign))]
[JsonSerializable(typeof(TablePartitionItemDesign))]
[JsonSerializable(typeof(TablePartitionSpecDesign))]
[JsonSerializable(typeof(TableStorageOptions))]
[JsonSerializable(typeof(TableDesignAst))]
[JsonSerializable(typeof(ErDiagramRequest))]
[JsonSerializable(typeof(ErDiagramColumnNode))]
[JsonSerializable(typeof(ErDiagramTableNode))]
[JsonSerializable(typeof(ErDiagramRelationEdge))]
[JsonSerializable(typeof(ErDiagramResponse))]
[JsonSerializable(typeof(TableDesignerSaveRequest))]
[JsonSerializable(typeof(TableDesignerSaveResponse))]
[JsonSerializable(typeof(TableColumnReorderRequest))]
[JsonSerializable(typeof(TableColumnReorderResponse))]
[JsonSerializable(typeof(TableMaintainRequest))]
[JsonSerializable(typeof(TableMaintainResponse))]
[JsonSerializable(typeof(ViewInspectRequest))]
[JsonSerializable(typeof(ViewDesignAst))]
[JsonSerializable(typeof(ViewSaveRequest))]
[JsonSerializable(typeof(DdlSaveResult))]
[JsonSerializable(typeof(RoutineInspectRequest))]
[JsonSerializable(typeof(RoutineParameterDesign))]
[JsonSerializable(typeof(RoutineDesignAst))]
[JsonSerializable(typeof(RoutineSaveRequest))]
[JsonSerializable(typeof(RoutineCallArgument))]
[JsonSerializable(typeof(RoutineExecuteRequest))]
[JsonSerializable(typeof(RoutineExecuteResponse))]
[JsonSerializable(typeof(DbUsersListRequest))]
[JsonSerializable(typeof(DbUserSummary))]
[JsonSerializable(typeof(DbUsersListResponse))]
[JsonSerializable(typeof(DbUserInspectRequest))]
[JsonSerializable(typeof(DbPrivilegeGrantItem))]
[JsonSerializable(typeof(DbUserDesignAst))]
[JsonSerializable(typeof(DbUserSaveRequest))]
[JsonSerializable(typeof(DbUserDropRequest))]
[JsonSerializable(typeof(ServerSessionsRequest))]
[JsonSerializable(typeof(ServerSessionItem))]
[JsonSerializable(typeof(ServerSessionsResponse))]
[JsonSerializable(typeof(ServerSessionKillRequest))]
[JsonSerializable(typeof(ServerSessionKillResponse))]
[JsonSerializable(typeof(StructureSyncTargetSpec))]
[JsonSerializable(typeof(StructureSyncCompareRequest))]
[JsonSerializable(typeof(StructureSyncDiffItem))]
[JsonSerializable(typeof(StructureSyncCompareResponse))]
[JsonSerializable(typeof(StructureSyncDeployRequest))]
[JsonSerializable(typeof(StructureSyncDeployResponse))]
internal partial class DbJson : JsonSerializerContext;
