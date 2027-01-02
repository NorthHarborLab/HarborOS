namespace MistyBerry.HostBridge;

/// <summary>
/// 描述已授权的本地交互式终端启动请求
/// </summary>
/// <param name="Uid">目标系统用户编号</param>
/// <param name="WorkingDirectory">初始目录, 默认使用用户主目录</param>
/// <param name="Shell">交互程序绝对路径, 默认使用登录程序</param>
/// <param name="Cols">初始列数</param>
/// <param name="Rows">初始行数</param>
/// <param name="Arguments">传给交互程序的独立参数</param>
/// <param name="Sudo">内核已验证的管理员提权状态</param>
/// <param name="SshPrivateKeyPem">仅在握手瞬间写入匿名 memfd 的 SSH 私钥 PEM 内容</param>
/// <param name="OneTimePromptSecret">仅用于无回显口令或密码提示的单次注入凭据</param>
public sealed record HostPtyStartPayload(int Uid = -1, string? WorkingDirectory = null, string? Shell = null,
    int Cols = 120, int Rows = 32, string[]? Arguments = null, bool Sudo = false,
    string? SshPrivateKeyPem = null, string? OneTimePromptSecret = null);

/// <summary>
/// 描述终端就绪时的进程和窗口状态
/// </summary>
/// <param name="ProcessId">会话首进程编号</param>
/// <param name="Cols">实际列数</param>
/// <param name="Rows">实际行数</param>
/// <param name="SlavePath">终端从端路径</param>
public sealed record HostPtyHandshakeResponse(int ProcessId, int Cols, int Rows, string SlavePath);
