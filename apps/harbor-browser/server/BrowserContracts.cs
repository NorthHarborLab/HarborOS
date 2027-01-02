using System.Text.Json.Serialization;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 表示携带 HTTP 状态码, 稳定机器错误码与中英双语提示的浏览器业务异常
/// </summary>
public sealed class BrowserApiException : Exception
{
    /// <summary>
    /// 获取对外返回的 HTTP 状态码
    /// </summary>
    public int StatusCode { get; }

    /// <summary>
    /// 获取稳定的机器可读错误码
    /// </summary>
    public string ErrorCode { get; }

    /// <summary>
    /// 获取面向中文界面的错误提示文本
    /// </summary>
    public string ZhMessage { get; }

    /// <summary>
    /// 获取面向英文界面的错误提示文本
    /// </summary>
    public string EnMessage { get; }

    /// <summary>
    /// 创建带双语说明的浏览器业务异常实例
    /// </summary>
    /// <param name="statusCode">HTTP 响应状态码</param>
    /// <param name="errorCode">稳定机器错误码</param>
    /// <param name="zhMessage">中文错误提示</param>
    /// <param name="enMessage">英文错误提示</param>
    public BrowserApiException(int statusCode, string errorCode, string zhMessage, string enMessage)
        : base(zhMessage)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
        ZhMessage = zhMessage;
        EnMessage = enMessage;
    }
}

/// <summary>
/// 描述浏览器前端聚合工作台状态响应
/// </summary>
/// <param name="Profiles">归属当前账号的会话仓列表</param>
/// <param name="Sessions">归属当前账号的运行中会话列表</param>
/// <param name="Bookmarks">归属当前账号的书签列表</param>
/// <param name="RuntimeAvailable">宿主机是否同时具备可用浏览器与虚拟屏幕环境</param>
/// <param name="BrowserBinary">探测到的宿主机 Chromium 或 Chrome 可执行路径</param>
/// <param name="XvfbAvailable">宿主机是否安装可用 Xvfb 虚拟显示服务</param>
/// <param name="Engine">账号为后续普通会话选择的引擎</param>
/// <param name="Desktop">当前账号下次启动容器使用的桌面配置</param>
public sealed record BrowserStateDto(
    IReadOnlyList<BrowserProfileDto> Profiles,
    IReadOnlyList<BrowserSessionDto> Sessions,
    IReadOnlyList<BrowserBookmarkDto> Bookmarks,
    bool RuntimeAvailable,
    string? BrowserBinary,
    bool XvfbAvailable,
    string Engine = "native", DesktopOptions? Desktop = null);

/// <summary>
/// 仅用于桌面配置的账号引擎偏好
/// </summary>
/// <param name="Engine">系统沙箱 native 或容器桌面 selkies</param>
/// <param name="Desktop">可选的受限桌面规格, 省略时沿用已有配置</param>
public sealed record EnginePreference(string Engine, DesktopOptions? Desktop = null);

/// <summary>
/// 前台设置页可见的本机镜像状态
/// </summary>
/// <param name="Image">随包固定的镜像标签</param>
/// <param name="Ready">本地镜像和隔离策略是否可用</param>
public sealed record DesktopImageState(string Image, bool Ready);

/// <summary>
/// 描述单个浏览器会话仓的元数据与加密封存状态
/// </summary>
/// <param name="Id">会话仓唯一标识</param>
/// <param name="Name">会话仓显示名称</param>
/// <param name="Kind">会话仓类型 (anonymous 或 authenticated)</param>
/// <param name="UpstreamProxyUrl">可选串联上游洁净出口代理地址 (http:// 或 socks5://)</param>
/// <param name="Sealed">已登录个人仓是否已在磁盘生成 AES-GCM 加密封存归档</param>
/// <param name="CreatedAt">创建 UTC ISO-8601 时间文本</param>
/// <param name="PersonalDefault">是否为手动浏览专属默认仓</param>
public sealed record BrowserProfileDto(
    string Id,
    string Name,
    string Kind,
    string? UpstreamProxyUrl,
    bool Sealed,
    string CreatedAt, bool PersonalDefault = false);

/// <summary>
/// 描述新建浏览器会话仓的请求载荷
/// </summary>
/// <param name="Name">会话仓名称</param>
/// <param name="Kind">会话仓模式 (anonymous 或 authenticated)</param>
/// <param name="UpstreamProxyUrl">可选上游代理地址</param>
public sealed record BrowserCreateProfileRequest(
    string Name,
    string Kind,
    string? UpstreamProxyUrl = null);

/// <summary>
/// 描述单个浏览器标签页摘要
/// </summary>
/// <param name="Id">标签页目标标识</param>
/// <param name="Title">当前网页标题</param>
/// <param name="Url">当前网页地址</param>
/// <param name="Active">是否为当前激活标签页</param>
public sealed record BrowserTabDto(
    string Id,
    string Title,
    string Url,
    bool Active);

/// <summary>
/// 描述活动隔离浏览器会话的实时运行快照
/// </summary>
/// <param name="Id">会话唯一标识</param>
/// <param name="ProfileId">绑定的会话仓标识</param>
/// <param name="ProfileName">绑定的会话仓名称</param>
/// <param name="ProfileKind">绑定的会话仓类型 (anonymous 或 authenticated)</param>
/// <param name="Status">会话状态 (running 或 closing)</param>
/// <param name="ActiveTabId">当前激活标签页标识</param>
/// <param name="CurrentUrl">当前激活标签页地址</param>
/// <param name="Title">当前激活标签页标题</param>
/// <param name="CanGoBack">是否可后退</param>
/// <param name="CanGoForward">是否可前进</param>
/// <param name="Tabs">打开的标签页列表</param>
/// <param name="TakeoverActive">是否开启人工接管与隐私幕布</param>
/// <param name="TakeoverReason">人工接管原因说明</param>
/// <param name="MindActive">主脑是否正在操作当前会话</param>
/// <param name="MindSummary">主脑最近一次操作脱敏摘要</param>
/// <param name="ViewportWidth">虚拟视口像素宽度</param>
/// <param name="ViewportHeight">虚拟视口像素高度</param>
/// <param name="CreatedAt">会话启动 UTC ISO-8601 时间文本</param>
/// <param name="LastActiveAt">最后活跃 UTC ISO-8601 时间文本</param>
/// <param name="Engine">启动时固定的实际引擎, 不随账号偏好变动</param>
/// <param name="Mode">会话启动时锁定的个人浏览或主脑协作模式</param>
/// <param name="IntranetAllowed">本次会话是否已获内网访问许可</param>
/// <param name="PickerId">浏览器当前文件选择请求的临时编号</param>
/// <param name="PickerMultiple">当前网页请求是否允许选择多个文件</param>
/// <param name="BookmarkRevision">当前会话已同步的原生书签变更序号</param>
public sealed record BrowserSessionDto(
    string Id,
    string ProfileId,
    string ProfileName,
    string ProfileKind,
    string Status,
    string ActiveTabId,
    string CurrentUrl,
    string Title,
    bool CanGoBack,
    bool CanGoForward,
    IReadOnlyList<BrowserTabDto> Tabs,
    bool TakeoverActive,
    string? TakeoverReason,
    bool MindActive,
    string? MindSummary,
    int ViewportWidth,
    int ViewportHeight,
    string CreatedAt,
    string LastActiveAt,
    string Engine = "native",
    string Mode = "personal",
    bool IntranetAllowed = false,
    string? PickerId = null,
    bool PickerMultiple = false,
    long BookmarkRevision = 0);

/// <summary>
/// 描述启动新浏览器隔离会话的请求载荷
/// </summary>
/// <param name="ProfileId">目标会话仓标识</param>
/// <param name="InitialUrl">可选初始导航网址</param>
/// <param name="ViewportWidth">可选初始视口宽度</param>
/// <param name="ViewportHeight">可选初始视口高度</param>
/// <param name="Mode">前台创建默认个人浏览, 协作需显式选择</param>
public sealed record BrowserCreateSessionRequest(
    string ProfileId,
    string? InitialUrl = null,
    int? ViewportWidth = null,
    int? ViewportHeight = null,
    string Mode = "personal");

/// <summary>
/// 描述浏览器会话地址栏导航请求
/// </summary>
/// <param name="Url">目标 HTTP 或 HTTPS 网址</param>
public sealed record BrowserNavigateRequest(string Url);

/// <summary>
/// 描述会话工具栏控制或单向显式粘贴动作请求
/// </summary>
/// <param name="Action">动作枚举 (current-page, back, forward, reload, new-tab, switch-tab, close-tab 或 paste)</param>
/// <param name="TabId">切换或关闭标签页时的目标标签页标识</param>
/// <param name="Url">新建标签页时的可选初始网址</param>
/// <param name="Text">单向粘贴动作显式传入的文本内容</param>
public sealed record BrowserSessionActionRequest(
    string Action,
    string? TabId = null,
    string? Url = null,
    string? Text = null);

/// <summary>
/// 描述人工接管与隐私幕布开关切换请求
/// </summary>
/// <param name="Active">是否启用人工接管与隐私幕布</param>
/// <param name="Reason">可选接管原因摘要</param>
public sealed record BrowserTakeoverRequest(
    bool Active,
    string? Reason = null);

/// <summary>
/// 描述经内核文件授权令牌向沙箱上传单个文件的请求
/// </summary>
/// <param name="FileGrantToken">用户通过系统打开文件对话框授予的单文件读取令牌</param>
public sealed record BrowserUploadRequest(string FileGrantToken);

/// <summary>
/// 描述已拷入沙箱临时只读上传槽的单文件回执
/// </summary>
/// <param name="SessionId">目标会话标识</param>
/// <param name="FileName">清洗后的安全文件名</param>
/// <param name="SandboxPath">沙箱内可见的文件路径 (/sandbox/uploads/...)</param>
/// <param name="SizeBytes">文件字节大小</param>
/// <param name="UploadedAt">上传完成 UTC ISO-8601 时间文本</param>
public sealed record BrowserUploadResultDto(
    string SessionId,
    string FileName,
    string SandboxPath,
    long SizeBytes,
    string UploadedAt);

/// <summary>
/// 描述沙箱下载检疫区内单个文件的元数据
/// </summary>
/// <param name="Id">检疫文件标识</param>
/// <param name="FileName">文件名</param>
/// <param name="SizeBytes">文件字节长度</param>
/// <param name="MimeType">推断的媒体类型</param>
/// <param name="SourceUrl">可选下载来源地址</param>
/// <param name="Sha256">文件内容小写十六进制 SHA-256 摘要</param>
/// <param name="Status">检疫状态 (quarantined 或 exported)</param>
/// <param name="CreatedAt">落盘 UTC ISO-8601 时间文本</param>
public sealed record BrowserDownloadDto(
    string Id,
    string FileName,
    long SizeBytes,
    string MimeType,
    string? SourceUrl,
    string Sha256,
    string Status,
    string CreatedAt);

/// <summary>
/// 描述会话下载检疫区列表与配额占用快照
/// </summary>
/// <param name="Items">检疫文件条目列表</param>
/// <param name="UsedBytes">当前已占用检疫区字节总数</param>
/// <param name="LimitBytes">检疫区硬性字节上限 (256 MiB)</param>
public sealed record BrowserDownloadListDto(
    IReadOnlyList<BrowserDownloadDto> Items,
    long UsedBytes,
    long LimitBytes);

/// <summary>
/// 描述将检疫区文件经保存文件授权令牌导出至宿主机目标位置的请求
/// </summary>
/// <param name="SaveGrantToken">用户经保存对话框授予的目标文件写入令牌</param>
public sealed record BrowserDownloadExportRequest(string SaveGrantToken);

/// <summary>
/// 描述检疫文件安全导出完成的回执
/// </summary>
/// <param name="DownloadId">导出的检疫文件标识</param>
/// <param name="FileName">文件名</param>
/// <param name="SizeBytes">导出的字节数</param>
/// <param name="ExportedAt">导出 UTC ISO-8601 时间文本</param>
/// <param name="Exported">目标文件授权写入是否已完成</param>
public sealed record BrowserDownloadExportResultDto(
    string DownloadId,
    string FileName,
    long SizeBytes,
    string ExportedAt,
    bool Exported = true);

/// <summary>
/// 描述用户收藏的单个书签记录
/// </summary>
/// <param name="Id">书签唯一标识</param>
/// <param name="Title">书签标题</param>
/// <param name="Url">书签 HTTP 或 HTTPS 地址</param>
/// <param name="CreatedAt">创建 UTC ISO-8601 时间文本</param>
public sealed record BrowserBookmarkDto(
    string Id,
    string Title,
    string Url,
    string CreatedAt);

/// <summary>
/// 描述新增书签请求载荷
/// </summary>
/// <param name="Title">书签标题</param>
/// <param name="Url">书签网址</param>
public sealed record BrowserCreateBookmarkRequest(
    string Title,
    string Url);

/// <summary>
/// 描述通用资源删除成功回执
/// </summary>
/// <param name="Ok">固定为 true 表示删除完成</param>
/// <param name="Id">被删除资源标识</param>
public sealed record BrowserDeleteResultDto(
    bool Ok,
    string Id);

/// <summary>
/// 描述服务端向同屏 WebSocket 推送的会话状态帧
/// </summary>
/// <param name="Type">帧类型标识 (固定为 session)</param>
/// <param name="Session">最新会话快照</param>
public sealed record BrowserWsSessionEnvelopeDto(
    string Type,
    BrowserSessionDto Session);

/// <summary>
/// 描述服务端向同屏 WebSocket 推送的主脑光标与动作指示帧
/// </summary>
/// <param name="Type">帧类型标识 (固定为 mind_cursor)</param>
/// <param name="X">视口横坐标</param>
/// <param name="Y">视口纵坐标</param>
/// <param name="Label">动作短标签</param>
/// <param name="Active">主脑指示器是否激活显示</param>
public sealed record BrowserWsMindCursorEnvelopeDto(
    string Type,
    double X,
    double Y,
    string Label,
    bool Active = true);

/// <summary>
/// 描述服务端向同屏 WebSocket 推送的结构化错误帧
/// </summary>
/// <param name="Type">帧类型标识 (固定为 error)</param>
/// <param name="Code">机器错误码</param>
/// <param name="Message">本地化错误说明</param>
public sealed record BrowserWsErrorEnvelopeDto(
    string Type,
    string Code,
    string Message);

/// <summary>
/// 描述前端同屏画布经 WebSocket 发往服务端的键鼠, 中文输入法或视口尺寸帧
/// </summary>
/// <param name="Type">消息类别 (mouse, key, ime, viewport 或受限的桌面及媒体控制)</param>
/// <param name="EventType">细分事件名 (如 mouseMoved, mousePressed, keyDown 等)</param>
/// <param name="X">鼠标横坐标</param>
/// <param name="Y">鼠标纵坐标</param>
/// <param name="Button">鼠标按键名 (none, left, middle 或 right)</param>
/// <param name="ClickCount">点击计数</param>
/// <param name="DeltaX">滚轮水平增量</param>
/// <param name="DeltaY">滚轮垂直增量</param>
/// <param name="Modifiers">修饰键位掩码</param>
/// <param name="Key">键盘按键标识</param>
/// <param name="Code">物理按键码</param>
/// <param name="Text">输入文本或中文输入法合成结果</param>
/// <param name="KeyCode">虚拟键码数值</param>
/// <param name="Width">调整后的视口像素宽度</param>
/// <param name="Height">调整后的视口像素高度</param>
/// <param name="Gesture">当前观看者的鼠标或复制手势编号, 零表示无关联</param>
public sealed record BrowserWsClientMessageDto(
    string Type,
    string? EventType = null,
    double X = 0,
    double Y = 0,
    string? Button = null,
    int ClickCount = 1,
    double DeltaX = 0,
    double DeltaY = 0,
    int Modifiers = 0,
    string? Key = null,
    string? Code = null,
    string? Text = null,
    int KeyCode = 0,
    int Width = 0,
    int Height = 0,
    int Gesture = 0);

/// <summary>
/// 只向发起输入的观看者确认原生拖动或复制
/// </summary>
/// <param name="Type">桌面手势事件名称</param>
/// <param name="Gesture">当前连接内的正整数序号</param>
/// <param name="Text">仅复制成功时包含受限纯文本</param>
internal sealed record BrowserDesktopGestureDto(string Type, int Gesture, string? Text = null);

/// <summary>
/// 描述内核静态 MCP 工具 browser.observe 转发至本服务的观察请求
/// </summary>
/// <param name="ProfileKind">会话仓类型 (anonymous 或 authenticated)</param>
/// <param name="ProfileId">目标会话仓标识</param>
/// <param name="Action">观察动作 (navigate, snapshot 或 screenshot)</param>
/// <param name="Url">navigate 动作的目标网址</param>
/// <param name="SessionId">可选复用现有会话标识</param>
public sealed record McpObserveRequestDto(
    string ProfileKind,
    string ProfileId,
    string Action,
    string? Url = null,
    string? SessionId = null);

/// <summary>
/// 描述清洗后无障碍树中单个可交互节点的稳定引用与几何摘要
/// </summary>
/// <param name="RefId">会话快照内确定性短引用 (如 e1)</param>
/// <param name="Role">无障碍语义角色</param>
/// <param name="Name">清洗后的无障碍名称</param>
/// <param name="NodeDigest">绑定源站, 角色, 名称与量化包围盒的 64 位十六进制 SHA-256 指纹</param>
/// <param name="CenterX">元素点击中心横坐标</param>
/// <param name="CenterY">元素点击中心纵坐标</param>
public sealed record McpObserveNodeRefDto(
    string RefId,
    string Role,
    string Name,
    string NodeDigest,
    double CenterX,
    double CenterY);

/// <summary>
/// 描述 /mcp-service/observe 返回的受污点边界包裹观察结果
/// </summary>
/// <param name="SessionId">执行的浏览器会话标识</param>
/// <param name="ProfileId">会话仓标识</param>
/// <param name="ProfileKind">会话仓类型</param>
/// <param name="Url">当前页面 URL</param>
/// <param name="Title">当前页面标题</param>
/// <param name="Snapshot">包裹在随机 nonce 的 untrusted_web_data 标签内的语义快照</param>
/// <param name="ScreenshotBase64">screenshot 动作返回的图像 Base64 字符串</param>
/// <param name="MimeType">screenshot 动作返回的图像 MIME 类型</param>
/// <param name="Nonce">本次不可信网页数据边界使用的单次随机标识</param>
/// <param name="Refs">供后续防点击劫持交互核验的节点指纹列表</param>
public sealed record McpObserveResponseDto(
    string SessionId,
    string ProfileId,
    string ProfileKind,
    string Url,
    string Title,
    string? Snapshot,
    string? ScreenshotBase64,
    string? MimeType,
    string? Nonce,
    IReadOnlyList<McpObserveNodeRefDto> Refs);

/// <summary>
/// 描述内核静态 MCP 工具 browser.interact 转发至本服务的页面交互请求
/// </summary>
/// <param name="OperationId">32 位小写十六进制幂等操作标识</param>
/// <param name="SessionId">目标活动会话标识</param>
/// <param name="Action">交互动作 (click, type, scroll 或 submit_sensitive)</param>
/// <param name="RefId">目标元素引用标识 (如 e1)</param>
/// <param name="ExpectedNodeDigest">观察阶段记录的 64 位节点摘要指纹</param>
/// <param name="Text">type 动作输入文本或 scroll 方向说明</param>
/// <param name="Sensitivity">调用方声明的敏感级别 (normal 或 sensitive)</param>
/// <param name="ConsentId">经内核 GovernanceService 核验通过的持久化同意票据标识</param>
/// <param name="ConsentVerified">内核静态网关已完成 governed_consents 核验时的可选显式标记</param>
public sealed record McpInteractRequestDto(
    string OperationId,
    string SessionId,
    string Action,
    string? RefId = null,
    string? ExpectedNodeDigest = null,
    string? Text = null,
    string? Sensitivity = null,
    string? ConsentId = null,
    bool ConsentVerified = false);

/// <summary>
/// 描述 /mcp-service/interact 执行完成后的响应载荷
/// </summary>
/// <param name="SessionId">会话标识</param>
/// <param name="OperationId">对应的操作标识</param>
/// <param name="Action">已执行的动作</param>
/// <param name="Status">执行结果状态 (completed)</param>
/// <param name="Url">交互后的当前网址</param>
/// <param name="Title">交互后的当前标题</param>
/// <param name="Snapshot">交互后更新的不可信网页语义快照</param>
public sealed record McpInteractResponseDto(
    string SessionId,
    string OperationId,
    string Action,
    string Status,
    string Url,
    string Title,
    string? Snapshot);

/// <summary>
/// 描述内核静态 MCP 工具 browser.takeover 请求人工接管的载荷
/// </summary>
/// <param name="SessionId">目标浏览器会话标识</param>
/// <param name="Reason">请求人类接管的原因说明</param>
public sealed record McpTakeoverRequestDto(
    string SessionId,
    string Reason);

/// <summary>
/// 描述 /mcp-service/takeover 激活人工接管与隐私幕布后的响应
/// </summary>
/// <param name="SessionId">目标会话标识</param>
/// <param name="TakeoverActive">隐私幕布与人工接管状态 (固定为 true)</param>
/// <param name="TakeoverReason">接管原因</param>
public sealed record McpTakeoverResponseDto(
    string SessionId,
    bool TakeoverActive,
    string TakeoverReason);

/// <summary>
/// 描述调用内核 /sdk/v1/host/isolated-units/prepare-bridge 准备专属 IPC 桥接目录的请求
/// </summary>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
public sealed record IsolatedUnitPrepareBridgeRequest(string UnitId);

/// <summary>
/// 描述内核返回的瞬态隔离单元桥接目录与沙箱挂载点信息
/// </summary>
/// <param name="UnitId">隔离单元标识</param>
/// <param name="BridgeHostPath">宿主机侧专属桥接目录路径</param>
/// <param name="SandboxMountPath">沙箱内读写挂载路径 (/sandbox)</param>
/// <param name="ReadOnlyMountPath">沙箱内只读挂载路径 (/sandbox-ro)</param>
public sealed record IsolatedUnitPrepareBridgeResponse(
    string UnitId,
    string BridgeHostPath,
    string SandboxMountPath,
    string ReadOnlyMountPath);

/// <summary>
/// 描述调用内核 /sdk/v1/host/isolated-units/start 启动瞬态 systemd 隔离单元的请求
/// </summary>
/// <param name="UnitId">隔离单元标识</param>
/// <param name="Executable">沙箱内启动的可执行文件绝对路径</param>
/// <param name="Arguments">传递给可执行文件的参数数组</param>
/// <param name="BridgeSubdir">可选桥接子目录</param>
/// <param name="ReadOnlyBindSource">严格位于当前应用 private_server_dir 内的只读绑定源目录</param>
/// <param name="Environment">显式注入沙箱的安全环境变量字典</param>
/// <param name="PrivateNetwork">是否启用 PrivateNetwork=yes 物理断网命名空间</param>
/// <param name="AllowInnerUserNamespaceSandbox">是否保留浏览器内部原生 UserNS 与 Seccomp 沙箱能力</param>
/// <param name="PrivateShmSizeMb">私有 /dev/shm 内存文件系统配额 (MB)</param>
/// <param name="MemoryHighMb">cgroup v2 内存节流水位 (MB)</param>
/// <param name="MemoryMaxMb">cgroup v2 内存硬上限 (MB)</param>
/// <param name="CpuQuotaPercent">CPU 配额百分比</param>
/// <param name="TasksMax">最大进程/线程总数上限</param>
public sealed record IsolatedUnitStartRequest(
    string UnitId,
    string Executable,
    IReadOnlyList<string> Arguments,
    string? BridgeSubdir,
    string? ReadOnlyBindSource,
    IReadOnlyDictionary<string, string>? Environment,
    bool PrivateNetwork = true,
    bool AllowInnerUserNamespaceSandbox = true,
    int PrivateShmSizeMb = 256,
    int MemoryHighMb = 640,
    int MemoryMaxMb = 896,
    int CpuQuotaPercent = 150,
    int TasksMax = 256);

/// <summary>
/// 描述瞬态隔离单元成功启动后的响应快照
/// </summary>
/// <param name="UnitId">隔离单元标识</param>
/// <param name="SystemdUnitName">生成的 systemd 瞬态服务单元名</param>
/// <param name="BridgeHostPath">宿主机桥接目录路径</param>
/// <param name="SandboxMountPath">沙箱内读写挂载路径</param>
/// <param name="ReadOnlyMountPath">沙箱内只读挂载路径</param>
/// <param name="Status">运行状态 (running)</param>
public sealed record IsolatedUnitStartResponse(
    string UnitId,
    string SystemdUnitName,
    string BridgeHostPath,
    string SandboxMountPath,
    string ReadOnlyMountPath,
    string Status);

/// <summary>
/// 描述停止瞬态隔离单元并按需保留或擦除桥接目录的请求
/// </summary>
/// <param name="CleanupBridge">是否在停止后立即删除桥接目录</param>
public sealed record IsolatedUnitStopRequest(bool CleanupBridge);

/// <summary>
/// 描述查询瞬态隔离单元存活状态的响应
/// </summary>
/// <param name="UnitId">隔离单元标识</param>
/// <param name="Active">单元当前是否存活</param>
/// <param name="Status">状态文本 (running, stopped 或 failed)</param>
public sealed record IsolatedUnitStatusResponse(
    string UnitId,
    bool Active,
    string Status);

/// <summary>
/// 为 MistyBerry Browser 全部 REST, WebSocket, MCP 与沙箱桥接契约提供编译期零反射 JSON 源生成上下文
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(IReadOnlyList<int>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
[JsonSerializable(typeof(SessionDiagnostics))]
[JsonSerializable(typeof(DesktopProbe))]
[JsonSerializable(typeof(DesktopOptions))]
[JsonSerializable(typeof(EnginePreference))]
[JsonSerializable(typeof(DesktopImageState))]
[JsonSerializable(typeof(BrowserStateDto))]
[JsonSerializable(typeof(BrowserProfileDto))]
[JsonSerializable(typeof(IReadOnlyList<BrowserProfileDto>))]
[JsonSerializable(typeof(ScoutCommand))]
[JsonSerializable(typeof(ScoutShareReceipt))]
[JsonSerializable(typeof(ScoutJournal))]
[JsonSerializable(typeof(ScoutState))]
[JsonSerializable(typeof(BrowserCreateProfileRequest))]
[JsonSerializable(typeof(BrowserTabDto))]
[JsonSerializable(typeof(IReadOnlyList<BrowserTabDto>))]
[JsonSerializable(typeof(BrowserSessionDto))]
[JsonSerializable(typeof(IReadOnlyList<BrowserSessionDto>))]
[JsonSerializable(typeof(BrowserCreateSessionRequest))]
[JsonSerializable(typeof(BrowserNavigateRequest))]
[JsonSerializable(typeof(BrowserSessionActionRequest))]
[JsonSerializable(typeof(BrowserTakeoverRequest))]
[JsonSerializable(typeof(PortalEvent))]
[JsonSerializable(typeof(PortalSelection))]
[JsonSerializable(typeof(PortalReply))]
[JsonSerializable(typeof(BrowserUploadRequest))]
[JsonSerializable(typeof(BrowserUploadResultDto))]
[JsonSerializable(typeof(BrowserDownloadDto))]
[JsonSerializable(typeof(IReadOnlyList<BrowserDownloadDto>))]
[JsonSerializable(typeof(BrowserDownloadListDto))]
[JsonSerializable(typeof(BrowserDownloadExportRequest))]
[JsonSerializable(typeof(BrowserDownloadExportResultDto))]
[JsonSerializable(typeof(BrowserBookmarkDto))]
[JsonSerializable(typeof(IReadOnlyList<BrowserBookmarkDto>))]
[JsonSerializable(typeof(BrowserCreateBookmarkRequest))]
[JsonSerializable(typeof(BrowserDeleteResultDto))]
[JsonSerializable(typeof(BrowserWsSessionEnvelopeDto))]
[JsonSerializable(typeof(BrowserWsMindCursorEnvelopeDto))]
[JsonSerializable(typeof(BrowserWsErrorEnvelopeDto))]
[JsonSerializable(typeof(BrowserWsClientMessageDto))]
[JsonSerializable(typeof(BrowserDesktopGestureDto))]
[JsonSerializable(typeof(McpObserveRequestDto))]
[JsonSerializable(typeof(McpObserveNodeRefDto))]
[JsonSerializable(typeof(IReadOnlyList<McpObserveNodeRefDto>))]
[JsonSerializable(typeof(ConnectTarget[]))]
[JsonSerializable(typeof(ConnectMessage))]
[JsonSerializable(typeof(McpObserveResponseDto))]
[JsonSerializable(typeof(McpInteractRequestDto))]
[JsonSerializable(typeof(McpInteractResponseDto))]
[JsonSerializable(typeof(McpTakeoverRequestDto))]
[JsonSerializable(typeof(McpTakeoverResponseDto))]
[JsonSerializable(typeof(IsolatedUnitPrepareBridgeRequest))]
[JsonSerializable(typeof(IsolatedUnitPrepareBridgeResponse))]
[JsonSerializable(typeof(IsolatedUnitStartRequest))]
[JsonSerializable(typeof(IsolatedUnitStartResponse))]
[JsonSerializable(typeof(IsolatedUnitStopRequest))]
[JsonSerializable(typeof(IsolatedUnitStatusResponse))]
internal sealed partial class BrowserJsonContext : JsonSerializerContext
{
}
