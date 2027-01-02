using System.Text.Json;
using System.Text.Json.Serialization;

namespace MistyBerry.ApiMan.Server;

/// <summary>
/// 可启用的请求参数
/// </summary>
/// <param name="Key">参数名</param>
/// <param name="Value">参数值</param>
/// <param name="Enabled">是否启用</param>
internal sealed record Pair(
    string Key,
    string Value,
    bool Enabled = true);

/// <summary>
/// 环境变量及可选的密钥引用
/// </summary>
/// <param name="Key">变量名</param>
/// <param name="Value">普通值</param>
/// <param name="SecretReference">密钥引用</param>
/// <param name="Enabled">是否启用</param>
internal sealed record Variable(
    string Key,
    string? Value,
    string? SecretReference,
    bool Enabled = true);

/// <summary>
/// 保存接口调试使用的环境变量及版本
/// </summary>
internal sealed record ApiEnvironment
{
    /// <summary>
    /// 调试环境的持久化标识
    /// </summary>
    public string Id { get; init; } = "";

    /// <summary>
    /// 调试环境在工作区内的显示名称
    /// </summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// 客户端提交变更时用于检测并发冲突的版本
    /// </summary>
    public int Version { get; init; }

    /// <summary>
    /// 发送请求前用于占位符替换的环境变量
    /// </summary>
    public Variable[] Variables { get; init; } = [];
}

/// <summary>
/// 有序请求集合
/// </summary>
internal sealed record Collection
{
    /// <summary>
    /// 请求集合的持久化标识
    /// </summary>
    public string Id { get; init; } = "";

    /// <summary>
    /// 请求集合在工作区内的显示名称
    /// </summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// 客户端提交变更时用于检测并发冲突的版本
    /// </summary>
    public int Version { get; init; }

    /// <summary>
    /// 同级条目在工作区内的显示顺序
    /// </summary>
    public int SortOrder { get; init; }

    /// <summary>
    /// 描述同组接口用途的可选说明
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// 归属于当前集合的已保存请求
    /// </summary>
    public RequestSpec[] Requests { get; init; } = [];
}

/// <summary>
/// 保存的请求或临时调试配置
/// </summary>
internal sealed record RequestSpec
{
    /// <summary>
    /// 接口请求的持久化标识
    /// </summary>
    public string Id { get; init; } = "";

    /// <summary>
    /// 接口请求在工作区内的显示名称
    /// </summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// 客户端提交变更时用于检测并发冲突的版本
    /// </summary>
    public int Version { get; init; }

    /// <summary>
    /// 同级条目在工作区内的显示顺序
    /// </summary>
    public int SortOrder { get; init; }

    /// <summary>
    /// 当前请求所属的接口集合标识
    /// </summary>
    public string CollectionId { get; init; } = "";

    /// <summary>
    /// 关联原始请求的标识, 用于追溯请求来源
    /// </summary>
    public string? RequestId { get; init; }

    /// <summary>
    /// 本次请求选用的变量环境标识
    /// </summary>
    public string? EnvironmentId { get; init; }

    /// <summary>
    /// 发往目标服务的 HTTP 方法
    /// </summary>
    public string Method { get; init; } = "GET";

    /// <summary>
    /// 发送调试请求时使用的目标 URL
    /// </summary>
    public string Url { get; init; } = "";

    /// <summary>
    /// 追加到目标地址的查询键值对
    /// </summary>
    public Pair[] QueryParams { get; init; } = [];

    /// <summary>
    /// 随调试请求发往上游的头字段
    /// </summary>
    public Pair[] Headers { get; init; } = [];

    /// <summary>
    /// 决定请求正文的编码和组装方式
    /// </summary>
    public string BodyMode { get; init; } = "none";

    /// <summary>
    /// 发送请求时使用的原始正文
    /// </summary>
    public string? BodyText { get; init; }

    /// <summary>
    /// 按表单模式提交的字段键值对
    /// </summary>
    public Pair[] FormFields { get; init; } = [];

    /// <summary>
    /// 决定向上游提供凭据的方式
    /// </summary>
    public string AuthType { get; init; } = "none";

    /// <summary>
    /// 仅用于上游请求鉴权的敏感令牌, 禁止写入日志
    /// </summary>
    public string? AuthToken { get; init; }

    /// <summary>
    /// 向目标服务认证所用的账号名
    /// </summary>
    public string? AuthUsername { get; init; }

    /// <summary>
    /// 仅用于目标服务认证的密码, 禁止写入日志
    /// </summary>
    public string? AuthPassword { get; init; }

    /// <summary>
    /// 传递自定义认证凭据的 HTTP 头名称
    /// </summary>
    public string? AuthHeaderName { get; init; }

    /// <summary>
    /// 是否跟随重定向
    /// </summary>
    public bool FollowRedirects { get; init; } = true;

    /// <summary>
    /// 是否校验证书
    /// </summary>
    public bool VerifyTls { get; init; } = true;

    /// <summary>
    /// 等待目标服务响应的超时上限, 单位为秒
    /// </summary>
    public int TimeoutSeconds { get; init; } = 30;

    /// <summary>
    /// 决定长连接响应的流式解析方式
    /// </summary>
    public string? Mode { get; init; }

    /// <summary>
    /// 建立 WebSocket 连接时协商的子协议
    /// </summary>
    public string[] Subprotocols { get; init; } = [];
}

/// <summary>
/// 请求耗时统计
/// </summary>
/// <param name="ConnectMs">建连毫秒数</param>
/// <param name="TtfbMs">首字节毫秒数</param>
/// <param name="TotalMs">总毫秒数</param>
internal sealed record Timing(
    long? ConnectMs,
    long TtfbMs,
    long TotalMs);

/// <summary>
/// 脱敏后的响应详情
/// </summary>
/// <param name="HistoryId">历史标识</param>
/// <param name="ResolvedUrl">目标地址</param>
/// <param name="StatusCode">状态码</param>
/// <param name="ReasonPhrase">状态说明</param>
/// <param name="HttpVersion">协议版本</param>
/// <param name="ContentType">媒体类型</param>
/// <param name="SizeBytes">正文大小</param>
/// <param name="Truncated">是否截断</param>
/// <param name="IsBinary">是否二进制</param>
/// <param name="BodyText">文本正文</param>
/// <param name="BodyBase64">二进制编码</param>
/// <param name="Headers">响应头</param>
/// <param name="Timings">耗时</param>
/// <param name="CurlPreview">命令预览</param>
internal sealed record Reply(
    string HistoryId,
    string ResolvedUrl,
    int StatusCode,
    string? ReasonPhrase,
    string HttpVersion,
    string? ContentType,
    int SizeBytes,
    bool Truncated,
    bool IsBinary,
    string? BodyText,
    string? BodyBase64,
    Pair[] Headers,
    Timing Timings,
    string CurlPreview);

/// <summary>
/// 请求与响应的脱敏快照
/// </summary>
/// <param name="Id">记录标识</param>
/// <param name="Request">请求快照</param>
/// <param name="Response">响应快照</param>
/// <param name="OccurredAt">发生时间</param>
internal sealed record History(
    string Id,
    RequestSpec Request,
    Reply Response,
    DateTimeOffset OccurredAt);

/// <summary>
/// 历史列表的轻量摘要
/// </summary>
/// <param name="Id">记录标识</param>
/// <param name="Method">请求方法</param>
/// <param name="ResolvedUrl">目标地址</param>
/// <param name="StatusCode">状态码</param>
/// <param name="DurationMs">耗时毫秒数</param>
/// <param name="ResponseSizeBytes">响应大小</param>
/// <param name="OccurredAt">发生时间</param>
internal sealed record Summary(
    string Id,
    string Method,
    string ResolvedUrl,
    int StatusCode,
    long DurationMs,
    int ResponseSizeBytes,
    DateTimeOffset OccurredAt);

/// <summary>
/// 当前用户的调试工作区
/// </summary>
/// <param name="Collections">集合列表</param>
/// <param name="Environments">环境列表</param>
/// <param name="History">历史摘要</param>
/// <param name="SecretReferences">可选密钥引用</param>
/// <param name="CanExecute">允许执行</param>
/// <param name="CanManage">允许管理</param>
internal sealed record Workspace(
    Collection[] Collections,
    ApiEnvironment[] Environments,
    Summary[] History,
    string[] SecretReferences,
    bool CanExecute = true,
    bool CanManage = true);

/// <summary>
/// 脚本导入导出参数
/// </summary>
/// <param name="CollectionId">导出集合标识</param>
/// <param name="CollectionName">导入集合名称</param>
/// <param name="Content">导入文本</param>
/// <param name="GrantToken">文件授权令牌</param>
internal sealed record Transfer(
    string? CollectionId,
    string? CollectionName,
    string? Content,
    string? GrantToken);

/// <summary>
/// 脚本导出结果
/// </summary>
/// <param name="CollectionId">集合标识</param>
/// <param name="Content">脚本内容</param>
/// <param name="SavedFilePath">授权文件名称</param>
internal sealed record Exported(
    string CollectionId,
    string Content,
    string? SavedFilePath);

/// <summary>
/// 删除或清空结果
/// </summary>
/// <param name="Deleted">是否删除</param>
/// <param name="Cleared">是否清空</param>
internal sealed record Change(
    bool Deleted,
    bool Cleared = false);

/// <summary>
/// 后端运行状态
/// </summary>
/// <param name="AppId">软件标识</param>
/// <param name="Version">软件版本</param>
/// <param name="Pid">进程标识</param>
internal sealed record Status(
    string AppId,
    string Version,
    int Pid);

/// <summary>
/// 本地化错误信息
/// </summary>
/// <param name="Code">错误码</param>
/// <param name="Message">错误文案</param>
internal sealed record Failure(
    string Code,
    string Message);

/// <summary>
/// 流连接的一次性凭据
/// </summary>
/// <param name="Token">随机标识</param>
/// <param name="ResolvedUrl">模板地址</param>
internal sealed record Ticket(
    string Token,
    string ResolvedUrl);

/// <summary>
/// 中继消息与连接状态
/// </summary>
/// <param name="Type">帧类型</param>
/// <param name="Timestamp">时间戳</param>
/// <param name="Data">数据内容</param>
/// <param name="EventName">事件名称</param>
/// <param name="EventId">事件标识</param>
/// <param name="IsBinary">是否二进制</param>
/// <param name="StatusCode">状态码</param>
internal sealed record Frame(
    string Type,
    DateTimeOffset Timestamp,
    string? Data = null,
    string? EventName = null,
    string? EventId = null,
    bool IsBinary = false,
    int? StatusCode = null);

/// <summary>
/// 客户端发送的消息
/// </summary>
/// <param name="Type">消息类型</param>
/// <param name="Data">消息内容</param>
/// <param name="IsBinary">是否二进制</param>
internal sealed record ClientFrame(
    string Type,
    string? Data,
    bool IsBinary);

/// <summary>
/// 提供接口和数据库文档的编译期序列化元数据
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Pair))]
[JsonSerializable(typeof(Variable))]
[JsonSerializable(typeof(ApiEnvironment))]
[JsonSerializable(typeof(Collection))]
[JsonSerializable(typeof(RequestSpec))]
[JsonSerializable(typeof(Timing))]
[JsonSerializable(typeof(Reply))]
[JsonSerializable(typeof(History))]
[JsonSerializable(typeof(Summary))]
[JsonSerializable(typeof(Workspace))]
[JsonSerializable(typeof(Transfer))]
[JsonSerializable(typeof(Exported))]
[JsonSerializable(typeof(Change))]
[JsonSerializable(typeof(Status))]
[JsonSerializable(typeof(Failure))]
[JsonSerializable(typeof(Ticket))]
[JsonSerializable(typeof(Frame))]
[JsonSerializable(typeof(ClientFrame))]
[JsonSerializable(typeof(Collection[]))]
[JsonSerializable(typeof(ApiEnvironment[]))]
[JsonSerializable(typeof(RequestSpec[]))]
[JsonSerializable(typeof(Summary[]))]
internal partial class ApiJson : JsonSerializerContext;
