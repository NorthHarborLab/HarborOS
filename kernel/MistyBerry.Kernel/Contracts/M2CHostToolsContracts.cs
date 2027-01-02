using MistyBerry.HostBridge;
using MistyBerry.HostBridge.Disks;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 描述已保存的远端 SSH 连接配置档案
/// </summary>
/// <param name="Id">配置雪花标识</param>
/// <param name="Name">显示名称</param>
/// <param name="Host">远端主机或 IP</param>
/// <param name="Port">SSH 端口</param>
/// <param name="Username">登录用户名</param>
/// <param name="AuthKind">认证方式 (key 或 password)</param>
/// <param name="SecretKeyRef">关联密钥库引用键</param>
/// <param name="DefaultDirectory">默认工作目录</param>
/// <param name="UpdatedAtMs">最后更新时间戳</param>
public sealed record SshProfileDto(
    string Id,
    string Name,
    string Host,
    int Port,
    string Username,
    string AuthKind,
    string? SecretKeyRef,
    string DefaultDirectory,
    long UpdatedAtMs);

/// <summary>
/// 描述新增或编辑 SSH 连接档案参数
/// </summary>
/// <param name="Name">显示名称</param>
/// <param name="Host">远端主机或 IP</param>
/// <param name="Port">SSH 端口</param>
/// <param name="Username">登录用户名</param>
/// <param name="AuthKind">认证方式</param>
/// <param name="SecretKeyRef">关联密钥库引用键</param>
/// <param name="DefaultDirectory">默认工作目录</param>
public sealed record SshProfileInput(
    string Name,
    string Host,
    int Port,
    string Username,
    string AuthKind,
    string? SecretKeyRef,
    string DefaultDirectory);

/// <summary>
/// 描述 SSH 档案列表响应
/// </summary>
/// <param name="Items">SSH 档案列表</param>
public sealed record SshProfileListResponse(
    SshProfileDto[] Items);

/// <summary>
/// 描述签发交互式终端单次 WebSocket 票据请求
/// </summary>
/// <param name="ProfileId">可选远端 SSH 档案标识 (为空表示本机 Shell)</param>
/// <param name="Cols">终端列宽</param>
/// <param name="Rows">终端行高</param>
/// <param name="TargetKind">目标类型</param>
/// <param name="Sudo">是否申请提权</param>
/// <param name="Cwd">初始工作目录</param>
/// <param name="Shell">终端程序</param>
public sealed record TerminalTicketInput(
    string? ProfileId = null,
    int? Cols = 100,
    int? Rows = 28,
    string? TargetKind = null,
    bool? Sudo = null,
    string? Cwd = null,
    string? Shell = null);

/// <summary>
/// 描述已签发的交互式终端 WebSocket 票据响应
/// </summary>
/// <param name="Ticket">60 秒单次加密票据</param>
/// <param name="WsPath">相对 WebSocket 升级路径</param>
/// <param name="TargetLabel">连接目标描述</param>
public sealed record TerminalTicketDto(
    string Ticket,
    string WsPath,
    string TargetLabel);

/// <summary>
/// 描述前端与终端 WebSocket 双向传输帧
/// </summary>
/// <param name="Type">帧类型 (input, output, exit, error, ready)</param>
/// <param name="Data">数据内容</param>
/// <param name="ExitCode">可选退出码</param>
/// <param name="Cols">列数</param>
/// <param name="Rows">行数</param>
/// <param name="Shell">终端程序</param>
/// <param name="Title">窗口标题</param>
/// <param name="Timestamp">心跳时间戳</param>
public sealed record TerminalWsFrame(
    string Type,
    string? Data = null,
    int? ExitCode = null,
    int? Cols = null,
    int? Rows = null,
    string? Shell = null,
    string? Title = null,
    long? Timestamp = null);

/// <summary>
/// 描述带双语自然语言解释的宿主机防火墙规则 DTO
/// </summary>
/// <param name="Id">规则标识</param>
/// <param name="Priority">优先级序号</param>
/// <param name="Direction">方向 (INPUT 或 OUTPUT)</param>
/// <param name="Action">动作 (ACCEPT, DROP, REJECT)</param>
/// <param name="Protocol">协议 (tcp, udp, icmp, all)</param>
/// <param name="PortRange">端口或端口区间</param>
/// <param name="SourceCidr">来源 CIDR 网段</param>
/// <param name="Comment">备注</param>
/// <param name="Enabled">是否启用</param>
/// <param name="SummaryZh">中文可读规则解释</param>
/// <param name="SummaryEn">英文可读规则解释</param>
/// <param name="UpdatedAtMs">更新时间戳</param>
public sealed record FirewallRuleDto(
    string Id,
    int Priority,
    string Direction,
    string Action,
    string Protocol,
    string PortRange,
    string SourceCidr,
    string Comment,
    bool Enabled,
    string SummaryZh,
    string SummaryEn,
    long UpdatedAtMs);

/// <summary>
/// 描述新增或编辑防火墙规则请求
/// </summary>
/// <param name="Priority">优先级序号</param>
/// <param name="Direction">方向</param>
/// <param name="Action">动作</param>
/// <param name="Protocol">协议</param>
/// <param name="PortRange">端口或端口区间</param>
/// <param name="SourceCidr">来源网段</param>
/// <param name="Comment">备注</param>
/// <param name="Enabled">是否启用</param>
public sealed record FirewallRuleInput(
    int Priority,
    string Direction,
    string Action,
    string Protocol,
    string PortRange,
    string SourceCidr,
    string Comment,
    bool Enabled);

/// <summary>
/// 描述应用防火墙默认入站策略请求
/// </summary>
/// <param name="DefaultInputPolicy">默认入站策略 (ACCEPT 或 DROP)</param>
public sealed record FirewallApplyInput(
    string DefaultInputPolicy = "ACCEPT");

/// <summary>
/// 描述防火墙完整状态与 30 秒待确认回滚快照响应
/// </summary>
/// <param name="DefaultInputPolicy">默认入站策略</param>
/// <param name="ProtectedPorts">防失联自动保底放行端口列表</param>
/// <param name="Rules">托管规则列表</param>
/// <param name="LiveBackend">当前活动后端类型</param>
/// <param name="GeneratedRuleset">编译生成的 iptables-restore 规则集</param>
/// <param name="PendingConfirmation">待确认倒计时状态</param>
public sealed record FirewallStateDto(
    string DefaultInputPolicy,
    int[] ProtectedPorts,
    FirewallRuleDto[] Rules,
    string LiveBackend,
    string GeneratedRuleset,
    HostFirewallPendingPayload? PendingConfirmation);

/// <summary>
/// 描述反向代理网关路由配置 DTO
/// </summary>
/// <param name="Id">路由标识</param>
/// <param name="Name">路由名称</param>
/// <param name="Domain">匹配域名</param>
/// <param name="PathPrefix">匹配路径前缀</param>
/// <param name="UpstreamUrl">上游目标地址</param>
/// <param name="TlsMode">TLS 模式 (none, auto, custom)</param>
/// <param name="CertSecretRef">自定义证书密钥引用</param>
/// <param name="PreserveHost">是否保留原始 Host 头</param>
/// <param name="WebsocketEnabled">是否启用 WebSocket 透传</param>
/// <param name="Enabled">是否启用</param>
/// <param name="LastHealthStatus">最近健康探测结果</param>
/// <param name="LastCheckedAtMs">最近健康探测时间戳</param>
/// <param name="UpdatedAtMs">更新时间戳</param>
public sealed record GatewayRouteDto(
    string Id,
    string Name,
    string Domain,
    string PathPrefix,
    string UpstreamUrl,
    string TlsMode,
    string? CertSecretRef,
    bool PreserveHost,
    bool WebsocketEnabled,
    bool Enabled,
    string? LastHealthStatus,
    long? LastCheckedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 描述新增或编辑网关路由请求
/// </summary>
/// <param name="Name">路由名称</param>
/// <param name="Domain">匹配域名</param>
/// <param name="PathPrefix">匹配路径前缀</param>
/// <param name="UpstreamUrl">上游目标地址</param>
/// <param name="TlsMode">TLS 模式</param>
/// <param name="CertSecretRef">自定义证书密钥引用</param>
/// <param name="PreserveHost">是否保留原始 Host 头</param>
/// <param name="WebsocketEnabled">是否启用 WebSocket 透传</param>
/// <param name="Enabled">是否启用</param>
public sealed record GatewayRouteInput(
    string Name,
    string Domain,
    string PathPrefix,
    string UpstreamUrl,
    string TlsMode,
    string? CertSecretRef,
    bool PreserveHost,
    bool WebsocketEnabled,
    bool Enabled);

/// <summary>
/// 描述网关路由列表响应
/// </summary>
/// <param name="Items">网关路由列表</param>
public sealed record GatewayRouteListResponse(
    GatewayRouteDto[] Items);

/// <summary>
/// 描述网关上游主动健康探测结果 DTO
/// </summary>
/// <param name="Id">路由标识</param>
/// <param name="Healthy">是否健康可达</param>
/// <param name="StatusCode">HTTP 状态码</param>
/// <param name="LatencyMs">往返毫秒耗时</param>
/// <param name="Detail">状态摘要</param>
public sealed record GatewayProbeResultDto(
    string Id,
    bool Healthy,
    int StatusCode,
    long LatencyMs,
    string Detail);

/// <summary>
/// 描述网关生成的标准化配置预览响应
/// </summary>
/// <param name="Engine">引擎标识 (caddy 或 nginx)</param>
/// <param name="ConfigText">完整配置文件文本</param>
public sealed record GatewayConfigPreviewDto(
    string Engine,
    string ConfigText);

/// <summary>
/// 描述系统在线加密备份归档记录 DTO
/// </summary>
/// <param name="Id">备份记录标识</param>
/// <param name="Name">备份显示名称</param>
/// <param name="IncludeDatabases">是否包含全部系统 SQLite 在线快照</param>
/// <param name="IncludeWorkspace">是否包含受控文件工作区</param>
/// <param name="FileName">加密备份文件名 (.hbk)</param>
/// <param name="SizeBytes">归档字节大小</param>
/// <param name="Sha256Hex">密文文件 SHA-256 摘要</param>
/// <param name="CustomPassphrase">是否使用自定义口令派生密钥</param>
/// <param name="CreatedBy">创建管理员用户名</param>
/// <param name="CreatedAtMs">创建时间戳</param>
public sealed record BackupRecordDto(
    string Id,
    string Name,
    bool IncludeDatabases,
    bool IncludeWorkspace,
    string FileName,
    long SizeBytes,
    string Sha256Hex,
    bool CustomPassphrase,
    string CreatedBy,
    long CreatedAtMs);

/// <summary>
/// 描述创建在线加密备份请求
/// </summary>
/// <param name="Name">备份显示名称</param>
/// <param name="IncludeDatabases">是否包含系统 SQLite 在线快照</param>
/// <param name="IncludeWorkspace">是否包含受控文件工作区</param>
/// <param name="Passphrase">可选自定义恢复口令 (留空使用内核或 TPM 2.0 密钥)</param>
/// <param name="EncryptionMode">可选加密模式 (host-key, password 或 tpm2)</param>
public sealed record CreateBackupInput(
    string Name,
    bool IncludeDatabases = true,
    bool IncludeWorkspace = true,
    string? Passphrase = null,
    string? EncryptionMode = null);

/// <summary>
/// 描述校验加密备份完整性请求
/// </summary>
/// <param name="Passphrase">创建时使用的自定义口令 (使用内核密钥创建时留空)</param>
public sealed record VerifyBackupInput(
    string? Passphrase = null);

/// <summary>
/// 描述加密备份校验结果 DTO
/// </summary>
/// <param name="Id">备份标识</param>
/// <param name="Valid">SHA-256 与 AEAD 解密标签是否全部校验通过</param>
/// <param name="Sha256Hex">实测文件 SHA-256 摘要</param>
/// <param name="Entries">归档内包含的快照条目清单</param>
/// <param name="Detail">校验说明</param>
public sealed record BackupVerifyResultDto(
    string Id,
    bool Valid,
    string Sha256Hex,
    string[] Entries,
    string Detail);

/// <summary>
/// 描述备份记录列表响应
/// </summary>
/// <param name="Items">备份记录数组</param>
/// <param name="BackupRootPath">备份根目录</param>
public sealed record BackupListResponse(
    BackupRecordDto[] Items,
    string BackupRootPath);

/// <summary>
/// 描述宿主机磁盘 SMART 健康报告列表响应
/// </summary>
/// <param name="Items">物理磁盘 SMART 报告列表</param>
public sealed record HostSmartReportListResponse(
    HostSmartDeviceReport[] Items);

/// <summary>
/// 描述宿主机磁盘变更操作审计流水列表响应
/// </summary>
/// <param name="Items">操作执行流水数组</param>
public sealed record HostDiskJournalListResponse(
    HostDiskOperationExecutionResult[] Items);

/// <summary>
/// 封装一次性终端连接所需的受信参数
/// </summary>
/// <param name="Start">伪终端启动参数</param>
/// <param name="Title">标题</param>
/// <param name="Until">提权截止时间</param>
public sealed record TerminalLaunch(HostPtyStartPayload Start, string Title, long? Until);
