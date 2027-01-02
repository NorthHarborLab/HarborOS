namespace MistyBerry.AppSdk;

/// <summary>
/// 描述软件包对可被 MistyBerry Backup 纳管的数据路径与备份钩子声明
/// </summary>
/// <param name="IncludePaths">相对于私有数据目录的备份子路径列表</param>
/// <param name="PreBackupEndpoint">可选备份前一致性检查点回调路径</param>
/// <param name="PostRestoreEndpoint">可选恢复后重载回调路径</param>
public sealed record MistyBerryAppBackupSpec(
    IReadOnlyList<string>? IncludePaths = null,
    string? PreBackupEndpoint = null,
    string? PostRestoreEndpoint = null);

/// <summary>
/// 描述受授权密钥库中的单条脱敏元数据条目
/// </summary>
/// <param name="SecretKey">密钥唯一引用键名</param>
/// <param name="Name">显示名称</param>
/// <param name="Category">分类标识</param>
/// <param name="Description">用途说明</param>
/// <param name="UpdatedAtMs">最后更新毫秒时间戳</param>
public sealed record MistyBerrySdkSecretMetadata(
    string SecretKey,
    string Name,
    string Category,
    string Description,
    long UpdatedAtMs);

/// <summary>
/// 描述当前应用获准访问的密钥元数据列表
/// </summary>
/// <param name="Items">脱敏密钥元数据集合</param>
public sealed record MistyBerrySdkSecretListResponse(
    IReadOnlyList<MistyBerrySdkSecretMetadata> Items);

/// <summary>
/// 描述应用写入或更新加密密钥的请求
/// </summary>
/// <param name="Name">显示名称</param>
/// <param name="Plaintext">待加密保存的明文值</param>
/// <param name="Category">分类标签</param>
/// <param name="Description">用途说明</param>
public sealed record MistyBerrySdkSecretPutRequest(
    string Name,
    string Plaintext,
    string Category = "app",
    string Description = "");

/// <summary>
/// 描述授权目录内新建子目录的请求
/// </summary>
/// <param name="Path">相对路径</param>
public sealed record MistyBerrySdkFileGrantMkdirRequest(
    string Path);

/// <summary>
/// 描述授权目录内重命名或移动条目的请求
/// </summary>
/// <param name="Path">源相对路径</param>
/// <param name="NewName">新文件名或目录名</param>
public sealed record MistyBerrySdkFileGrantRenameRequest(
    string Path,
    string NewName);

/// <summary>
/// 描述授权文件真实本地路径解析结果
/// </summary>
/// <param name="Path">已通过归属与安全校验的真实路径</param>
/// <param name="IsDirectory">是否为目录</param>
/// <param name="CanWrite">是否允许写入</param>
public sealed record MistyBerrySdkFileGrantResolvedPath(
    string Path,
    bool IsDirectory,
    bool CanWrite);

/// <summary>
/// 描述应用上报至系统审计库的事件请求
/// </summary>
/// <param name="Category">业务分类</param>
/// <param name="Action">动作名称</param>
/// <param name="Target">目标对象标识</param>
/// <param name="Outcome">执行结果 (success, failed, denied)</param>
/// <param name="Detail">脱敏细节摘要</param>
public sealed record MistyBerrySdkAuditWriteRequest(
    string Category,
    string Action,
    string Target,
    string Outcome = "success",
    string Detail = "");

/// <summary>
/// 描述应用向桌面任务中心上报的任务状态快照
/// </summary>
/// <param name="TaskId">应用内任务标识</param>
/// <param name="Title">任务显示标题</param>
/// <param name="Status">任务状态 (running, completed, failed, cancelled)</param>
/// <param name="Progress">可选进度百分比 (0 到 100)</param>
/// <param name="Message">可选最新进度说明</param>
/// <param name="Cancellable">是否允许用户请求取消</param>
public sealed record MistyBerrySdkTaskUpsertRequest(
    string TaskId,
    string Title,
    string Status,
    double? Progress = null,
    string? Message = null,
    bool Cancellable = false);

/// <summary>
/// 描述系统任务中心保存的应用后台任务视图
/// </summary>
/// <param name="TaskId">任务标识</param>
/// <param name="AppId">归属软件标识</param>
/// <param name="Title">任务标题</param>
/// <param name="Status">当前状态</param>
/// <param name="Progress">可选进度百分比</param>
/// <param name="Message">可选进度说明</param>
/// <param name="Cancellable">是否可取消</param>
/// <param name="CancelRequested">桌面用户是否已发起取消请求</param>
/// <param name="UpdatedAtMs">最后更新毫秒时间戳</param>
public sealed record MistyBerrySdkTaskItem(
    string TaskId,
    string AppId,
    string Title,
    string Status,
    double? Progress,
    string? Message,
    bool Cancellable,
    bool CancelRequested,
    long UpdatedAtMs);

/// <summary>
/// 描述应用后台任务列表响应
/// </summary>
/// <param name="Items">任务集合</param>
public sealed record MistyBerrySdkTaskListResponse(
    IReadOnlyList<MistyBerrySdkTaskItem> Items);

/// <summary>
/// 描述应用申请本地开发服务 :83 预览票据的请求
/// </summary>
/// <param name="Port">目标回环监听端口</param>
/// <param name="RedirectPath">初始相对跳转路径</param>
/// <param name="ForwardedHost">可选请求访问主机头</param>
/// <param name="ForwardedProto">可选请求协议头 (http 或 https)</param>
public sealed record MistyBerrySdkPreviewTicketRequest(
    int Port,
    string? RedirectPath = "/",
    string? ForwardedHost = null,
    string? ForwardedProto = null);

/// <summary>
/// 描述系统签发的 :83 隔离预览票据响应
/// </summary>
/// <param name="Port">目标端口</param>
/// <param name="Ticket">60 秒单次兑换票据</param>
/// <param name="PreviewOrigin">预览源地址</param>
/// <param name="BootstrapUrl">完整引导 URL</param>
/// <param name="ExpiresInSeconds">有效期秒数</param>
public sealed record MistyBerrySdkPreviewTicketResponse(
    int Port,
    string Ticket,
    string PreviewOrigin,
    string BootstrapUrl,
    int ExpiresInSeconds);

/// <summary>
/// 描述系统 AI 底座中已启用的逻辑模型条目
/// </summary>
/// <param name="LogicalName">逻辑模型名</param>
/// <param name="UpstreamModel">上游模型标识</param>
/// <param name="ProviderName">供应商名称</param>
/// <param name="Protocol">接入协议</param>
/// <param name="IsDefault">是否为系统默认模型</param>
/// <param name="InputPricePer1M">每百万输入 Token 单价</param>
/// <param name="OutputPricePer1M">每百万输出 Token 单价</param>
/// <param name="InputModalities">模型在系统中显式声明的输入类型</param>
public sealed record MistyBerrySdkAiModelInfo(
    string LogicalName,
    string UpstreamModel,
    string ProviderName,
    string Protocol,
    bool IsDefault,
    string InputPricePer1M,
    string OutputPricePer1M,
    IReadOnlyList<string>? InputModalities = null);

/// <summary>
/// 描述系统 AI 逻辑模型列表响应
/// </summary>
/// <param name="Items">模型集合</param>
public sealed record MistyBerrySdkAiModelListResponse(
    IReadOnlyList<MistyBerrySdkAiModelInfo> Items);

/// <summary>
/// 描述宿主机探测到的单个 AI CLI 或系统引擎信息
/// </summary>
/// <param name="Engine">引擎标识 (agy, codex, claude, custom)</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="Available">当前是否可用</param>
/// <param name="ExecutablePath">探测到的可执行文件路径</param>
/// <param name="Version">探测到的版本字符串</param>
/// <param name="Note">不可用原因或使用提示</param>
/// <param name="Enabled">系统设置中是否启用</param>
/// <param name="ConfiguredExecutablePath">管理员配置的覆写路径</param>
/// <param name="SupportedModes">支持的执行模式</param>
/// <param name="SupportedEfforts">支持的推理强度</param>
public sealed record MistyBerrySdkAiCliEngineInfo(
    string Engine,
    string DisplayName,
    bool Available,
    string? ExecutablePath = null,
    string? Version = null,
    string? Note = null,
    bool Enabled = true,
    string? ConfiguredExecutablePath = null,
    IReadOnlyList<string>? SupportedModes = null,
    IReadOnlyList<string>? SupportedEfforts = null);

/// <summary>
/// 描述发现本机 CLI 引擎目录请求
/// </summary>
/// <param name="Engine">引擎代码 (agy 或 codex)</param>
/// <param name="WorkingDirectory">可选工作区绝对路径</param>
/// <param name="Refresh">是否强制刷新当日缓存</param>
public sealed record MistyBerrySdkAiCliDiscoverRequest(
    string Engine,
    string? WorkingDirectory = null,
    bool Refresh = false);

/// <summary>
/// 描述 CLI 引擎发现的单个模型选项
/// </summary>
/// <param name="Id">模型标识</param>
/// <param name="DisplayName">模型展示名</param>
/// <param name="Description">可选说明</param>
/// <param name="IsDefault">是否为默认模型</param>
/// <param name="Efforts">支持的推理强度</param>
/// <param name="DefaultEffort">默认推理强度</param>
/// <param name="InputModalities">支持的输入模态</param>
/// <param name="ServiceTiers">支持的服务档位</param>
public sealed record MistyBerrySdkAiCliModelOption(
    string Id,
    string DisplayName,
    string? Description,
    bool IsDefault,
    IReadOnlyList<string> Efforts,
    string? DefaultEffort,
    IReadOnlyList<string> InputModalities,
    IReadOnlyList<string> ServiceTiers);

/// <summary>
/// 描述 CLI 引擎发现的命令或技能条目
/// </summary>
/// <param name="Name">命令名称</param>
/// <param name="Description">说明文本</param>
/// <param name="InputHint">可选输入提示</param>
/// <param name="Scope">作用域</param>
public sealed record MistyBerrySdkAiCliCommand(
    string Name,
    string Description,
    string? InputHint,
    string Scope);

/// <summary>
/// 描述 CLI 订阅额度窗口
/// </summary>
/// <param name="Label">窗口标签</param>
/// <param name="RemainingPercent">剩余百分比</param>
/// <param name="ResetsAt">可选重置 UTC 时间</param>
public sealed record MistyBerrySdkAiCliQuotaWindow(
    string Label,
    int RemainingPercent,
    string? ResetsAt);

/// <summary>
/// 描述 CLI 引擎发现完整目录响应
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="Protocol">交互协议标识</param>
/// <param name="AccountType">账号订阅类型</param>
/// <param name="LoginRequired">是否需要宿主机登录</param>
/// <param name="Models">模型列表</param>
/// <param name="Modes">支持模式列表</param>
/// <param name="Commands">命令技能列表</param>
/// <param name="Quotas">额度窗口列表</param>
/// <param name="CapturedAt">采样时间</param>
/// <param name="FromCache">是否命中缓存</param>
/// <param name="Warnings">警告信息列表</param>
/// <param name="SessionOperations">已协商的原生会话操作</param>
public sealed record MistyBerrySdkAiCliCatalogResponse(
    string Engine,
    string Protocol,
    string? AccountType,
    bool LoginRequired,
    IReadOnlyList<MistyBerrySdkAiCliModelOption> Models,
    IReadOnlyList<string> Modes,
    IReadOnlyList<MistyBerrySdkAiCliCommand> Commands,
    IReadOnlyList<MistyBerrySdkAiCliQuotaWindow> Quotas,
    string CapturedAt,
    bool FromCache,
    IReadOnlyList<string> Warnings, IReadOnlyList<string>? SessionOperations = null);

/// <summary>
/// 描述经本机 CLI 执行无状态只读纯文本生成的请求
/// </summary>
/// <param name="Engine">引擎代码 (agy 或 codex)</param>
/// <param name="Model">目标模型标识</param>
/// <param name="Prompt">纯文本提示词</param>
/// <param name="Scene">调用场景标识</param>
public sealed record MistyBerrySdkAiCliCompleteRequest(
    string Engine,
    string Model,
    string Prompt,
    string Scene = "app.cli");

/// <summary>
/// 描述本机 CLI 只读纯文本生成响应
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="Model">模型标识</param>
/// <param name="Text">生成的纯文本回复</param>
/// <param name="CompletedAt">完成 UTC 时间</param>
public sealed record MistyBerrySdkAiCliCompleteResponse(
    string Engine,
    string Model,
    string Text,
    string CompletedAt);

/// <summary>
/// 描述经内核统一托管的流式 CLI 轮次执行请求
/// </summary>
/// <param name="Engine">引擎代码 (agy 或 codex)</param>
/// <param name="Prompt">当前轮次用户输入提示词</param>
/// <param name="Model">可选模型标识 (为空或 default 使用引擎默认模型)</param>
/// <param name="Mode">执行模式 (plan, accept-edits, auto 或 default)</param>
/// <param name="Effort">可选推理强度 (minimal, low, medium, high, xhigh 或 max)</param>
/// <param name="ExternalSessionId">可选外部会话续接标识 (agy conversation_id 或 codex threadId)</param>
/// <param name="ExecutionMode">运行形态 (workspace 或 cleanroom, 默认 workspace)</param>
/// <param name="WorkspaceId">workspace 模式下的共享工作区标识 (由内核校验归属与读写权限)</param>
/// <param name="Scene">调用来源场景标识</param>
/// <param name="TaskId">可选已注册后台委托任务标识 (用于任务级预算核验)</param>
/// <param name="SystemInstructions">可选洁净室模式系统指令覆写文本</param>
/// <param name="McpSignedTicket">洁净室模式下可选挂载的单轮受限 MCP 签名票据</param>
/// <param name="McpServerName">洁净室模式下可选注册的受控 MCP 服务名</param>
/// <param name="ControlId">前台工作区 Codex 单轮随机标识, 缺省关闭交互</param>
/// <param name="Images">用户选择的内联图片</param>
public sealed record MistyBerrySdkAiCliTurnRequest(
    string Engine,
    string Prompt,
    string? Model = null,
    string Mode = "plan",
    string? Effort = null,
    string? ExternalSessionId = null,
    string ExecutionMode = "workspace",
    string? WorkspaceId = null,
    string Scene = "app.cli",
    string? TaskId = null,
    string? SystemInstructions = null,
    string? McpSignedTicket = null,
    string? McpServerName = null,
    string? ControlId = null,
    IReadOnlyList<MistyBerrySdkAiImage>? Images = null);

/// <summary>
/// 限定工作区中的交互操作, 不允许调用方指定任意 RPC 方法或路径
/// </summary>
/// <param name="WorkspaceId">当前账号的共享工作区编号</param>
/// <param name="Action">控制动作或原生历史查询类型</param>
/// <param name="ControlId">运行轮次的随机标识</param>
/// <param name="RequestId">单次审批或回答标识</param>
/// <param name="Text">追加指令或原生历史游标</param>
/// <param name="Answers">按问题顺序排列的答案</param>
/// <param name="ThreadId">原生线程编号</param>
/// <param name="Revision">原生历史预览版本</param>
/// <param name="ThroughTurnId">分叉保留的最后一个轮次编号</param>
/// <param name="Engine">原生控制所属的引擎</param>
public sealed record MistyBerrySdkCodexRequest(
    string WorkspaceId, string Action, string? ControlId = null, string? RequestId = null,
    string? Text = null, string[][]? Answers = null, string? ThreadId = null,
    string? Revision = null, string? ThroughTurnId = null, string Engine = "codex");

/// <summary>
/// 返回已过滤的交互确认, 历史预览或工具目录
/// </summary>
/// <param name="Data">对应操作的结构化结果</param>
public sealed record MistyBerrySdkCodexResponse(System.Text.Json.Nodes.JsonObject Data);

/// <summary>
/// 描述内核统一流式 CLI 轮次推送的归一化事件帧
/// </summary>
/// <param name="Kind">事件类别 (session, thinking, assistant, tool, usage, error 或 done)</param>
/// <param name="Content">可选文本增量, 工具摘要或错误消息</param>
/// <param name="ToolName">可选工具名称 (仅 tool 事件携带)</param>
/// <param name="ExternalSessionId">可选外部会话续接标识 (session 或 done 事件携带)</param>
/// <param name="PromptTokens">可选输入令牌统计</param>
/// <param name="CompletionTokens">可选输出令牌统计</param>
/// <param name="Done">是否为终态完成帧</param>
/// <param name="CostDecimal">仅成功终帧携带的本轮美元费用, 缺失或无法区分累计金额时为空</param>
public sealed record MistyBerrySdkAiCliTurnEvent(
    string Kind,
    string? Content = null,
    string? ToolName = null,
    string? ExternalSessionId = null,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    bool Done = false,
    string? CostDecimal = null);

/// <summary>
/// 描述查询 CLI 扩展清单请求
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="Kind">扩展类别 (mcp, plugin 或 hook)</param>
/// <param name="WorkingDirectory">可选工作区路径</param>
public sealed record MistyBerrySdkAiCliExtensionsRequest(
    string Engine,
    string Kind,
    string? WorkingDirectory = null);

/// <summary>
/// 描述 CLI 钩子脱敏元数据
/// </summary>
/// <param name="EventName">触发事件名</param>
/// <param name="HandlerType">处理器类型</param>
/// <param name="Source">来源层级</param>
/// <param name="TrustStatus">信任状态</param>
/// <param name="Managed">是否允许受控启停</param>
/// <param name="DisplayOrder">显示序号</param>
public sealed record MistyBerrySdkAiCliHookInfo(
    string EventName,
    string HandlerType,
    string Source,
    string TrustStatus,
    bool Managed,
    int DisplayOrder);

/// <summary>
/// 描述 CLI 扩展条目
/// </summary>
/// <param name="Name">扩展名</param>
/// <param name="Transport">传输或类型</param>
/// <param name="Enabled">是否启用</param>
/// <param name="Manageable">是否允许切换启停</param>
/// <param name="Lifecycle">可选生命周期动作</param>
/// <param name="Hook">可选钩子详情</param>
public sealed record MistyBerrySdkAiCliExtensionItem(
    string Name,
    string Transport,
    bool Enabled,
    bool? Manageable = null,
    string? Lifecycle = null,
    MistyBerrySdkAiCliHookInfo? Hook = null);

/// <summary>
/// 描述 CLI 扩展清单响应
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="Kind">扩展类别</param>
/// <param name="Items">条目集合</param>
public sealed record MistyBerrySdkAiCliExtensionsResponse(
    string Engine,
    string Kind,
    IReadOnlyList<MistyBerrySdkAiCliExtensionItem> Items);

/// <summary>
/// 描述 CLI 扩展启停变更请求
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="Kind">扩展类别</param>
/// <param name="Name">扩展名称</param>
/// <param name="Enabled">目标状态</param>
/// <param name="ReviewId">可选二次确认码</param>
public sealed record MistyBerrySdkAiCliExtensionChangeRequest(
    string Engine,
    string Kind,
    string Name,
    bool Enabled,
    string? ReviewId = null);

/// <summary>
/// 描述 CLI 扩展启停变更响应
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="Kind">扩展类别</param>
/// <param name="Name">扩展名称</param>
/// <param name="Enabled">目标状态</param>
/// <param name="ReviewId">预览阶段确认码</param>
public sealed record MistyBerrySdkAiCliExtensionChangeResponse(
    string Engine,
    string Kind,
    string Name,
    bool Enabled,
    string? ReviewId);

/// <summary>
/// 描述向系统 AI 账本上报一次 CLI 调用记录的请求
/// </summary>
/// <param name="Engine">引擎代码 (agy 或 codex)</param>
/// <param name="Model">模型标识</param>
/// <param name="PromptTokens">输入令牌数</param>
/// <param name="CompletionTokens">输出令牌数</param>
/// <param name="DurationMs">耗时毫秒数</param>
/// <param name="Status">状态 (success 或 failed)</param>
/// <param name="Scene">可选来源场景</param>
/// <param name="ErrorMessage">可选错误摘要</param>
public sealed record MistyBerrySdkAiCliInvocationRecordRequest(
    string Engine,
    string Model,
    int PromptTokens,
    int CompletionTokens,
    long DurationMs,
    string Status,
    string? Scene = null,
    string? ErrorMessage = null);

/// <summary>
/// 描述内核流式子进程桥接的双向协议帧
/// </summary>
/// <param name="Kind">帧类型 (stdout, stderr, stdin, eof, signal 或 exit)</param>
/// <param name="Data">载荷文本或 Base64 内容</param>
/// <param name="ExitCode">退出码</param>
/// <param name="Signal">信号编号</param>
/// <param name="IsBase64">是否 Base64 编码</param>
public sealed record MistyBerrySdkProcessStreamFrame(
    string Kind,
    string? Data = null,
    int? ExitCode = null,
    int? Signal = null,
    bool IsBase64 = false);

/// <summary>
/// 描述宿主机全部可用 AI 引擎目录
/// </summary>
/// <param name="Items">引擎信息数组</param>
public sealed record MistyBerrySdkAiCliEngineListResponse(
    IReadOnlyList<MistyBerrySdkAiCliEngineInfo> Items);

/// <summary>
/// 描述流式容器代理请求载荷
/// </summary>
/// <param name="Method">HTTP 方法</param>
/// <param name="Path">相对 Docker API 路径及查询参数</param>
/// <param name="BodyJson">可选 JSON 请求体</param>
/// <param name="TimeoutSeconds">可选最长持续秒数</param>
public sealed record MistyBerrySdkDockerStreamRequest(
    string Method,
    string Path,
    string? BodyJson = null,
    int? TimeoutSeconds = null);

/// <summary>
/// 描述向伪终端会话发送信号的请求
/// </summary>
/// <param name="Signal">目标信号 (SIGINT, SIGTERM 或 SIGKILL)</param>
public sealed record MistyBerrySdkHostPtySignalRequest(
    string Signal);

/// <summary>
/// 描述宿主机网络网卡地址条目
/// </summary>
/// <param name="Name">网卡名</param>
/// <param name="Status">链路状态</param>
/// <param name="MacAddress">物理地址</param>
/// <param name="Addresses">IP 地址与前缀长度列表</param>
/// <param name="IsLoopback">是否为回环接口</param>
public sealed record MistyBerrySdkNetworkInterfaceInfo(
    string Name,
    string Status,
    string MacAddress,
    IReadOnlyList<string> Addresses,
    bool IsLoopback);

/// <summary>
/// 描述宿主机活动监听端口条目
/// </summary>
/// <param name="Protocol">协议 (tcp, tcp6, udp, udp6)</param>
/// <param name="LocalAddress">监听地址</param>
/// <param name="Port">监听端口</param>
/// <param name="Pid">所属进程 PID</param>
/// <param name="ProcessName">所属进程名</param>
/// <param name="Cwd">可选进程工作目录</param>
public sealed record MistyBerrySdkListeningPortInfo(
    string Protocol,
    string LocalAddress,
    int Port,
    int? Pid,
    string? ProcessName,
    string? Cwd);

/// <summary>
/// 描述宿主机网络接口与监听端口综合快照
/// </summary>
/// <param name="Interfaces">网卡列表</param>
/// <param name="ListeningPorts">监听端口列表</param>
/// <param name="TimestampMs">采集时间戳毫秒值</param>
public sealed record MistyBerrySdkNetworkSnapshotResponse(
    IReadOnlyList<MistyBerrySdkNetworkInterfaceInfo> Interfaces,
    IReadOnlyList<MistyBerrySdkListeningPortInfo> ListeningPorts,
    long TimestampMs);

/// <summary>
/// 描述已启用软件包向内核注册的单条跨应用服务元数据
/// </summary>
/// <param name="AppId">提供该服务的目标软件标识</param>
/// <param name="ServiceId">软件内唯一服务标识</param>
/// <param name="Name">本地化服务显示名称</param>
/// <param name="Description">可选本地化服务说明</param>
/// <param name="RequiredCapability">调用该服务所需的能力名称</param>
/// <param name="HasBackend">目标软件是否包含可唤醒后端进程</param>
public sealed record MistyBerrySdkAppServiceInfo(
    string AppId,
    string ServiceId,
    string Name,
    string? Description,
    string RequiredCapability,
    bool HasBackend);

/// <summary>
/// 描述内核已注册的跨应用服务发现列表响应
/// </summary>
/// <param name="Items">已注册服务元数据集合</param>
public sealed record MistyBerrySdkAppServiceListResponse(
    IReadOnlyList<MistyBerrySdkAppServiceInfo> Items);

/// <summary>
/// 描述系统共享项目工作区元数据
/// </summary>
/// <param name="Id">工作区唯一标识</param>
/// <param name="Name">工作区显示名称</param>
/// <param name="RootPath">规范化根目录绝对路径</param>
/// <param name="OwnerAccountId">所属账号标识</param>
/// <param name="LinuxUid">所属 Linux UID</param>
/// <param name="CreatedAtMs">创建毫秒时间戳</param>
/// <param name="UpdatedAtMs">最后更新毫秒时间戳</param>
public sealed record MistyBerrySdkSharedWorkspace(
    string Id,
    string Name,
    string RootPath,
    string OwnerAccountId,
    uint? LinuxUid,
    long CreatedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 描述共享工作区列表响应
/// </summary>
/// <param name="Items">工作区集合</param>
public sealed record MistyBerrySdkSharedWorkspaceListResponse(
    IReadOnlyList<MistyBerrySdkSharedWorkspace> Items);

/// <summary>
/// 描述注册共享工作区的请求
/// </summary>
/// <param name="RootPath">宿主机项目根目录绝对路径</param>
/// <param name="Name">可选显示名称</param>
public sealed record MistyBerrySdkSharedWorkspaceRegisterRequest(
    string RootPath,
    string? Name = null);

/// <summary>
/// 描述共享工作区文件树中的单个条目
/// </summary>
/// <param name="Name">文件或目录名</param>
/// <param name="RelativePath">相对于工作区根的路径</param>
/// <param name="IsDirectory">是否为目录</param>
/// <param name="SizeBytes">文件字节数</param>
/// <param name="ModifiedAtMs">最后修改毫秒时间戳</param>
public sealed record MistyBerrySdkSharedWorkspaceEntry(
    string Name,
    string RelativePath,
    bool IsDirectory,
    long SizeBytes,
    long ModifiedAtMs);

/// <summary>
/// 描述共享工作区目录树查询响应
/// </summary>
/// <param name="WorkspaceId">工作区标识</param>
/// <param name="RelativePath">当前相对目录路径</param>
/// <param name="Items">条目列表</param>
/// <param name="Truncated">是否因条目上限被截断</param>
public sealed record MistyBerrySdkSharedWorkspaceTreeResponse(
    string WorkspaceId,
    string RelativePath,
    IReadOnlyList<MistyBerrySdkSharedWorkspaceEntry> Items,
    bool Truncated = false);

/// <summary>
/// 描述工作区文件协作租约锁状态快照
/// </summary>
/// <param name="RelativePath">被锁定的相对文件路径</param>
/// <param name="HolderAppId">持锁软件标识</param>
/// <param name="OwnerTag">持锁标签 (如 sessionId 或 editorTabId)</param>
/// <param name="ExpiresAtMs">租约到期毫秒时间戳</param>
/// <param name="LockToken">持锁令牌 (仅颁发给持锁方)</param>
public sealed record MistyBerrySdkWorkspaceFileLockInfo(
    string RelativePath,
    string HolderAppId,
    string OwnerTag,
    long ExpiresAtMs,
    string? LockToken = null);

/// <summary>
/// 描述读取共享工作区文件后的内容与并发状态
/// </summary>
/// <param name="WorkspaceId">工作区标识</param>
/// <param name="RelativePath">相对文件路径</param>
/// <param name="Content">UTF-8 文本内容 (二进制文件时可为 Base64)</param>
/// <param name="Etag">内容 SHA-256 哈希标签</param>
/// <param name="SizeBytes">字节长度</param>
/// <param name="ModifiedAtMs">最后修改毫秒时间戳</param>
/// <param name="IsBinary">是否为二进制文件</param>
/// <param name="Lock">可选当前活跃锁信息</param>
public sealed record MistyBerrySdkSharedWorkspaceFileResponse(
    string WorkspaceId,
    string RelativePath,
    string Content,
    string Etag,
    long SizeBytes,
    long ModifiedAtMs,
    bool IsBinary = false,
    MistyBerrySdkWorkspaceFileLockInfo? Lock = null);

/// <summary>
/// 描述写入共享工作区文件的乐观并发与租约锁请求
/// </summary>
/// <param name="RelativePath">相对文件路径</param>
/// <param name="Content">待写入的 UTF-8 文本或 Base64 内容</param>
/// <param name="ExpectedEtag">可选期望原文件 SHA-256 哈希标签</param>
/// <param name="LockToken">可选当前应用持有的协作锁令牌</param>
/// <param name="IsBase64">是否按 Base64 解码写入二进制</param>
/// <param name="CreateParents">是否自动创建父目录</param>
public sealed record MistyBerrySdkSharedWorkspaceWriteRequest(
    string RelativePath,
    string Content,
    string? ExpectedEtag = null,
    string? LockToken = null,
    bool IsBase64 = false,
    bool CreateParents = false);

/// <summary>
/// 描述共享工作区文件写入结果
/// </summary>
/// <param name="RelativePath">相对文件路径</param>
/// <param name="Etag">新文件 SHA-256 哈希标签</param>
/// <param name="SizeBytes">新文件字节大小</param>
/// <param name="ModifiedAtMs">新修改毫秒时间戳</param>
public sealed record MistyBerrySdkSharedWorkspaceWriteResponse(
    string RelativePath,
    string Etag,
    long SizeBytes,
    long ModifiedAtMs);

/// <summary>
/// 描述共享工作区目录条目变更操作请求
/// </summary>
/// <param name="Action">操作类型 (mkdir, rename 或 delete)</param>
/// <param name="RelativePath">目标相对路径</param>
/// <param name="NewRelativePath">重命名时的目标相对路径</param>
/// <param name="LockToken">可选协作锁令牌</param>
public sealed record MistyBerrySdkSharedWorkspaceEntryRequest(
    string Action,
    string RelativePath,
    string? NewRelativePath = null,
    string? LockToken = null);

/// <summary>
/// 描述共享工作区全文搜索请求
/// </summary>
/// <param name="Query">搜索文本或正则表达式</param>
/// <param name="UseRegex">是否按正则表达式匹配</param>
/// <param name="CaseSensitive">是否区分大小写</param>
/// <param name="SubPath">可选限定相对子目录</param>
/// <param name="MaxMatches">最大命中条数</param>
public sealed record MistyBerrySdkSharedWorkspaceSearchRequest(
    string Query,
    bool UseRegex = false,
    bool CaseSensitive = false,
    string? SubPath = null,
    int MaxMatches = 200);

/// <summary>
/// 描述共享工作区单条搜索命中
/// </summary>
/// <param name="RelativePath">命中文件相对路径</param>
/// <param name="Line">1 起始行号</param>
/// <param name="Column">1 起始列号</param>
/// <param name="Preview">命中行预览文本</param>
public sealed record MistyBerrySdkSharedWorkspaceSearchMatch(
    string RelativePath,
    int Line,
    int Column,
    string Preview);

/// <summary>
/// 描述共享工作区全文搜索响应
/// </summary>
/// <param name="Matches">命中集合</param>
/// <param name="Truncated">是否因上限被截断</param>
public sealed record MistyBerrySdkSharedWorkspaceSearchResponse(
    IReadOnlyList<MistyBerrySdkSharedWorkspaceSearchMatch> Matches,
    bool Truncated = false);

/// <summary>
/// 描述共享工作区协作文件租约锁操作请求
/// </summary>
/// <param name="Action">操作类型 (acquire, renew 或 release)</param>
/// <param name="RelativePath">目标相对文件路径</param>
/// <param name="OwnerTag">可选持有标签</param>
/// <param name="LockToken">续租或释放时提供的令牌</param>
/// <param name="TtlSeconds">租约秒数 (默认 30, 上限 120)</param>
public sealed record MistyBerrySdkWorkspaceLockRequest(
    string Action,
    string RelativePath,
    string? OwnerTag = null,
    string? LockToken = null,
    int TtlSeconds = 30);

/// <summary>
/// 描述工作区文件监听 SSE 推送事件
/// </summary>
/// <param name="ChangeType">变更类型 (created, modified, deleted, renamed)</param>
/// <param name="RelativePath">变更文件相对路径</param>
/// <param name="TimestampMs">发生时间戳毫秒值</param>
public sealed record MistyBerrySdkWorkspaceWatchEvent(
    string ChangeType,
    string RelativePath,
    long TimestampMs);
