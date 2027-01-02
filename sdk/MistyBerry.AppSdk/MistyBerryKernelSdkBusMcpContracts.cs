using System.Text.Json.Nodes;

namespace MistyBerry.AppSdk;

/// <summary>
/// 描述宿主机单个温度传感器脉冲摘要
/// </summary>
/// <param name="Name">传感器节点名称</param>
/// <param name="Type">传感器类型</param>
/// <param name="TemperatureC">摄氏温度值</param>
public sealed record MistyBerrySdkHostPulseThermal(
    string Name,
    string Type,
    double TemperatureC);

/// <summary>
/// 描述宿主机单块物理磁盘的轻量 SMART 健康脉冲摘要
/// </summary>
/// <param name="DevicePath">设备节点路径</param>
/// <param name="Model">磁盘型号</param>
/// <param name="HealthGrade">健康评级</param>
/// <param name="Assessment">健康评估结论</param>
/// <param name="TemperatureC">最近采样温度</param>
/// <param name="LifeUsedPercent">已用寿命百分比</param>
public sealed record MistyBerrySdkHostPulseDisk(
    string DevicePath,
    string? Model,
    string HealthGrade,
    string Assessment,
    int? TemperatureC,
    int? LifeUsedPercent);

/// <summary>
/// 描述内核面向已授权应用提供的宿主机轻量运行脉冲快照
/// </summary>
/// <param name="LogicalCores">逻辑处理器核数</param>
/// <param name="CpuUsagePercent">当前 CPU 使用率百分比</param>
/// <param name="Load1">1 分钟系统平均负载</param>
/// <param name="Load5">5 分钟系统平均负载</param>
/// <param name="Load15">15 分钟系统平均负载</param>
/// <param name="UptimeSeconds">系统连续运行时长秒数</param>
/// <param name="MemoryTotalBytes">物理内存总量字节数</param>
/// <param name="MemoryUsedBytes">已用内存字节数</param>
/// <param name="MemoryAvailableBytes">可用内存字节数</param>
/// <param name="MemoryUsagePercent">内存使用率百分比</param>
/// <param name="MaxThermalC">当前最高传感器摄氏温度</param>
/// <param name="Thermals">温度传感器列表</param>
/// <param name="DiskTotalCount">纳管磁盘总数</param>
/// <param name="DiskHealthyCount">健康磁盘数</param>
/// <param name="DiskWarningCount">预警或异常磁盘数</param>
/// <param name="DiskActiveAlerts">活跃磁盘告警数</param>
/// <param name="MaxDiskTemperatureC">最高磁盘温度</param>
/// <param name="Disks">磁盘 SMART 摘要集合</param>
/// <param name="TimestampMs">采样 UTC 毫秒时间戳</param>
public sealed record MistyBerrySdkHostPulseResponse(
    int LogicalCores,
    double CpuUsagePercent,
    double Load1,
    double Load5,
    double Load15,
    long UptimeSeconds,
    long MemoryTotalBytes,
    long MemoryUsedBytes,
    long MemoryAvailableBytes,
    double MemoryUsagePercent,
    double? MaxThermalC,
    IReadOnlyList<MistyBerrySdkHostPulseThermal> Thermals,
    int DiskTotalCount,
    int DiskHealthyCount,
    int DiskWarningCount,
    int DiskActiveAlerts,
    int? MaxDiskTemperatureC,
    IReadOnlyList<MistyBerrySdkHostPulseDisk> Disks,
    long TimestampMs);

/// <summary>
/// 描述签发任务级 MCP 能力票据的请求
/// </summary>
/// <param name="BatchId">用于批量撤销的任务批次标识</param>
/// <param name="AllowedTools">允许调用的工具名称白名单</param>
/// <param name="ScopeJson">限定工具参数范围的 JSON 约束对象</param>
/// <param name="MaxCalls">最大允许调用次数预算</param>
/// <param name="TtlSeconds">票据有效秒数</param>
public sealed record MistyBerrySdkMcpTicketIssueRequest(
    string BatchId,
    IReadOnlyList<string> AllowedTools,
    string ScopeJson = "{}",
    int MaxCalls = 16,
    int TtlSeconds = 300);

/// <summary>
/// 描述签发成功后的任务级 MCP 能力票据响应
/// </summary>
/// <param name="TicketId">持久化票据唯一标识</param>
/// <param name="BatchId">所属任务批次标识</param>
/// <param name="SignedToken">经内核签名的不透明票据令牌</param>
/// <param name="AllowedTools">允许调用的工具名称白名单</param>
/// <param name="ScopeJson">生效的参数范围 JSON</param>
/// <param name="MaxCalls">最大调用次数</param>
/// <param name="ExpiresAtMs">过期 UTC 毫秒时间戳</param>
public sealed record MistyBerrySdkMcpTicketIssueResponse(
    string TicketId,
    string BatchId,
    string SignedToken,
    IReadOnlyList<string> AllowedTools,
    string ScopeJson,
    int MaxCalls,
    long ExpiresAtMs);

/// <summary>
/// 描述按批次即时吊销 MCP 能力票据的请求
/// </summary>
/// <param name="BatchId">待吊销的任务批次标识</param>
public sealed record MistyBerrySdkMcpTicketRevokeBatchRequest(
    string BatchId);

/// <summary>
/// 描述批量吊销 MCP 能力票据的执行结果
/// </summary>
/// <param name="BatchId">已处理的任务批次标识</param>
/// <param name="RevokedCount">本次实际吊销的票据条数</param>
public sealed record MistyBerrySdkMcpTicketRevokeBatchResponse(
    string BatchId,
    int RevokedCount);

/// <summary>
/// 描述单个 MCP 能力票据的实时状态视图
/// </summary>
/// <param name="TicketId">票据标识</param>
/// <param name="BatchId">所属批次标识</param>
/// <param name="AppId">归属软件标识</param>
/// <param name="AccountId">归属账号标识</param>
/// <param name="AllowedTools">允许的工具白名单</param>
/// <param name="ScopeJson">范围约束 JSON</param>
/// <param name="MaxCalls">最大调用次数</param>
/// <param name="UsedCalls">已消耗调用次数</param>
/// <param name="ExpiresAtMs">过期 UTC 毫秒时间戳</param>
/// <param name="Revoked">是否已被吊销</param>
/// <param name="CreatedAtMs">签发 UTC 毫秒时间戳</param>
public sealed record MistyBerrySdkMcpTicketStatusResponse(
    string TicketId,
    string BatchId,
    string AppId,
    long AccountId,
    IReadOnlyList<string> AllowedTools,
    string ScopeJson,
    int MaxCalls,
    int UsedCalls,
    long ExpiresAtMs,
    bool Revoked,
    long CreatedAtMs);

/// <summary>
/// 描述零反射 MCP JSON-RPC 2.0 请求信封
/// </summary>
/// <param name="Jsonrpc">协议版本号 (固定为 2.0)</param>
/// <param name="Id">请求关联标识</param>
/// <param name="Method">调用方法名 (initialize, tools/list 或 tools/call)</param>
/// <param name="Params">可选方法参数 JSON 对象</param>
public sealed record MistyBerrySdkMcpRpcRequest(
    string Jsonrpc,
    string Id,
    string Method,
    JsonObject? Params = null);

/// <summary>
/// 描述 MCP JSON-RPC 2.0 错误对象
/// </summary>
/// <param name="Code">JSON-RPC 错误码</param>
/// <param name="Message">错误描述</param>
/// <param name="ErrorCode">可选稳定机器错误码</param>
public sealed record MistyBerrySdkMcpRpcError(
    int Code,
    string Message,
    string? ErrorCode = null);

/// <summary>
/// 描述零反射 MCP JSON-RPC 2.0 响应信封
/// </summary>
/// <param name="Jsonrpc">协议版本号 (固定为 2.0)</param>
/// <param name="Id">请求关联标识</param>
/// <param name="Result">成功时的结果节点</param>
/// <param name="Error">失败时的错误对象</param>
public sealed record MistyBerrySdkMcpRpcResponse(
    string Jsonrpc,
    string Id,
    JsonNode? Result = null,
    MistyBerrySdkMcpRpcError? Error = null);

/// <summary>
/// 描述静态 MCP 网关暴露的单个工具定义
/// </summary>
/// <param name="Name">工具唯一名称</param>
/// <param name="Description">工具功能说明</param>
/// <param name="InputSchemaJson">输入参数的 JSON Schema 文本</param>
public sealed record MistyBerrySdkMcpToolDescriptor(
    string Name,
    string Description,
    string InputSchemaJson);

/// <summary>
/// 描述 MCP tools/list 返回的工具清单结果
/// </summary>
/// <param name="Tools">当前票据可见的工具列表</param>
public sealed record MistyBerrySdkMcpToolsListResult(
    IReadOnlyList<MistyBerrySdkMcpToolDescriptor> Tools);

/// <summary>
/// 描述 MCP 工具调用返回的单段内容块
/// </summary>
/// <param name="Type">内容类型 (固定为 text)</param>
/// <param name="Text">内容文本</param>
public sealed record MistyBerrySdkMcpToolContent(
    string Type,
    string Text);

/// <summary>
/// 描述 MCP tools/call 的结构化结果载荷
/// </summary>
/// <param name="Content">返回内容块集合</param>
/// <param name="IsError">是否代表工具执行错误</param>
public sealed record MistyBerrySdkMcpToolCallResult(
    IReadOnlyList<MistyBerrySdkMcpToolContent> Content,
    bool IsError = false);

/// <summary>
/// 描述通过不透明出站密钥代理发起外部 HTTP 请求的载荷
/// </summary>
/// <param name="Method">HTTP 方法 (GET, POST, PUT, PATCH, DELETE 或 HEAD)</param>
/// <param name="Url">目标 HTTP 或 HTTPS 地址</param>
/// <param name="Headers">可包含 vault:record: 或 vault:kv: 引用的请求头字典</param>
/// <param name="Body">可选可包含密钥引用的请求正文</param>
/// <param name="ContentType">可选正文内容类型</param>
/// <param name="TimeoutSeconds">可选超时秒数</param>
public sealed record MistyBerrySdkSecretProxyRequest(
    string Method,
    string Url,
    IReadOnlyDictionary<string, string>? Headers = null,
    string? Body = null,
    string? ContentType = null,
    int? TimeoutSeconds = null);

/// <summary>
/// 描述不透明出站密钥代理返回的脱敏响应
/// </summary>
/// <param name="StatusCode">上游 HTTP 状态码</param>
/// <param name="Headers">已脱敏的上游响应头字典</param>
/// <param name="Body">已将全部密钥明文替换为脱敏占位符的响应正文</param>
/// <param name="ContentType">响应媒体类型</param>
/// <param name="RedactedSecretCount">本次请求参与解析并受脱敏保护的密钥引用数量</param>
public sealed record MistyBerrySdkSecretProxyResponse(
    int StatusCode,
    IReadOnlyDictionary<string, string> Headers,
    string Body,
    string? ContentType = null,
    int RedactedSecretCount = 0);

/// <summary>
/// 仅供当前应用调度一个低优先级微批的短时许可
/// </summary>
/// <param name="Allowed">当前能否派发</param>
/// <param name="ExpiresAtMs">服务端许可截止毫秒时间</param>
public sealed record MistyBerrySdkBatchPermit(bool Allowed, long ExpiresAtMs);
