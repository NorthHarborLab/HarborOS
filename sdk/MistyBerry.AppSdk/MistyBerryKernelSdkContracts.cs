namespace MistyBerry.AppSdk;

/// <summary>
/// 描述内核 SDK 网关返回的当前运行中软件包身份与已获批系统能力快照
/// </summary>
/// <param name="AppId">应用唯一标识</param>
/// <param name="Version">当前运行版本号</param>
/// <param name="GrantedCapabilities">已获管理员批准的系统能力列表</param>
/// <param name="DataDirectory">专属私有持久化目录路径</param>
public sealed record MistyBerrySdkContextResponse(
    string AppId,
    string Version,
    string[] GrantedCapabilities,
    string DataDirectory);

/// <summary>
/// 描述软件包经内核 SDK 网关借用解密的单条密钥响应
/// </summary>
/// <param name="SecretKey">密钥引用键名</param>
/// <param name="Plaintext">解密后的密钥明文</param>
public sealed record MistyBerrySdkSecretResponse(
    string SecretKey,
    string Plaintext);

/// <summary>
/// 描述软件包向 OS 桌面统一收件箱发送通知请求
/// </summary>
/// <param name="Title">通知标题</param>
/// <param name="Body">通知正文</param>
/// <param name="Severity">通知级别 (info, warning, critical)</param>
public sealed record MistyBerrySdkNotificationRequest(
    string Title,
    string Body,
    string Severity = "info");

/// <summary>
/// 描述软件包发送系统通知成功响应
/// </summary>
/// <param name="MessageId">生成的收件箱消息标识</param>
public sealed record MistyBerrySdkNotificationResponse(
    string MessageId);

/// <summary>
/// 描述软件包调用 OS AI 底座单轮或多轮对话请求
/// </summary>
/// <param name="Prompt">用户输入提示词</param>
/// <param name="ModelLogicalName">可选指定逻辑模型名 (为空使用系统默认模型)</param>
/// <param name="SystemPrompt">可选系统角色设定</param>
/// <param name="Messages">可选多轮对话消息</param>
/// <param name="Tools">可选工具定义列表</param>
/// <param name="Temperature">可选采样温度</param>
/// <param name="MaxTokens">可选最大输出 Token 上限</param>
public sealed record MistyBerrySdkAiChatRequest(
    string Prompt = "",
    string? ModelLogicalName = null,
    string? SystemPrompt = null,
    IReadOnlyList<MistyBerrySdkAiMessage>? Messages = null,
    IReadOnlyList<MistyBerrySdkAiToolDefinition>? Tools = null,
    double? Temperature = null,
    int? MaxTokens = null);

/// <summary>
/// 描述软件包调用 OS AI 底座推理响应
/// </summary>
/// <param name="ModelLogicalName">实际命中的逻辑模型名</param>
/// <param name="Reply">模型回复文本</param>
/// <param name="PromptTokens">输入 Token 数</param>
/// <param name="CompletionTokens">输出 Token 数</param>
/// <param name="CostDecimal">精确十进制成本字符串</param>
/// <param name="ToolCalls">模型请求的工具调用列表</param>
public sealed record MistyBerrySdkAiChatResponse(
    string ModelLogicalName,
    string Reply,
    int PromptTokens,
    int CompletionTokens,
    string CostDecimal,
    IReadOnlyList<MistyBerrySdkAiToolCall>? ToolCalls = null);

/// <summary>
/// 描述软件包通过 workspace 能力枚举的单个受控工作区条目
/// </summary>
/// <param name="Name">文件或目录名</param>
/// <param name="RelativePath">相对于工作区根的路径</param>
/// <param name="IsDirectory">是否为目录</param>
/// <param name="SizeBytes">文件字节大小</param>
public sealed record MistyBerrySdkWorkspaceEntry(
    string Name,
    string RelativePath,
    bool IsDirectory,
    long SizeBytes);

/// <summary>
/// 描述软件包列举工作区目录响应
/// </summary>
/// <param name="CurrentPath">当前相对路径</param>
/// <param name="Items">文件与目录条目数组</param>
public sealed record MistyBerrySdkWorkspaceListResponse(
    string CurrentPath,
    MistyBerrySdkWorkspaceEntry[] Items);

/// <summary>
/// 描述软件包读写工作区文本文件契约
/// </summary>
/// <param name="RelativePath">相对路径</param>
/// <param name="Content">UTF-8 文本内容</param>
public sealed record MistyBerrySdkWorkspaceTextPayload(
    string RelativePath,
    string Content);

/// <summary>
/// 描述内核 SDK 网关返回的机器可读错误结构
/// </summary>
/// <param name="Code">稳定机器错误码</param>
/// <param name="Message">错误原因描述</param>
public sealed record MistyBerrySdkErrorResponse(
    string Code,
    string Message);
