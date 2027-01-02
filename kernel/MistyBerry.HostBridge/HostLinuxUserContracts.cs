namespace MistyBerry.HostBridge;

/// <summary>
/// 表示宿主机控制或认证操作的结构化执行结果
/// </summary>
/// <param name="Success">操作是否成功</param>
/// <param name="ErrorCode">失败时的机器可读错误代码</param>
/// <param name="Message">操作说明或错误详情</param>
public sealed record HostOperationResult(
    bool Success,
    string? ErrorCode = null,
    string? Message = null)
{
    /// <summary>
    /// 创建表示执行成功的结果实例
    /// </summary>
    /// <param name="message">可选成功说明</param>
    /// <returns>成功结果对象</returns>
    public static HostOperationResult Ok(string? message = null) => new(true, null, message);

    /// <summary>
    /// 创建表示执行失败的结果实例
    /// </summary>
    /// <param name="errorCode">稳定错误代码</param>
    /// <param name="message">失败原因说明</param>
    /// <returns>失败结果对象</returns>
    public static HostOperationResult Fail(string errorCode, string message) => new(false, errorCode, message);
}

/// <summary>
/// 表示从宿主机账户数据库解析出的 Linux 用户快照
/// </summary>
/// <param name="Username">Linux 登录用户名</param>
/// <param name="Uid">数字用户标识 UID</param>
/// <param name="Gid">主用户组数字标识 GID</param>
/// <param name="PrimaryGroup">主用户组名称</param>
/// <param name="SupplementaryGids">附加用户组数字标识列表</param>
/// <param name="SupplementaryGroups">附加用户组名称列表</param>
/// <param name="Gecos">账户备注描述字段</param>
/// <param name="HomeDirectory">主目录绝对路径</param>
/// <param name="Shell">登录 Shell 绝对路径</param>
/// <param name="IsLocked">账户密码是否处于锁定状态</param>
/// <param name="IsLoginCapable">是否属于允许交互登录的账号</param>
public sealed record HostLinuxUserRecord(
    string Username,
    int Uid,
    int Gid,
    string PrimaryGroup,
    int[] SupplementaryGids,
    string[] SupplementaryGroups,
    string Gecos,
    string HomeDirectory,
    string Shell,
    bool IsLocked,
    bool IsLoginCapable);

/// <summary>
/// 表示枚举宿主机 Linux 用户列表的查询载荷
/// </summary>
/// <param name="IncludeSystemAccounts">是否包含不可交互登录的系统服务账户</param>
public sealed record HostLinuxUsersQueryPayload(
    bool IncludeSystemAccounts = false);

/// <summary>
/// 表示在宿主机新建真实 Linux 用户的请求参数
/// </summary>
/// <param name="Username">符合 POSIX 规范的登录用户名</param>
/// <param name="Password">可选初始登录密码</param>
/// <param name="HomeDirectory">可选主目录路径, 为空时默认 /home/用户名</param>
/// <param name="Shell">可选登录 Shell, 为空时默认 /bin/bash</param>
/// <param name="Gecos">可选用户描述备注</param>
/// <param name="SupplementaryGroups">可选附加用户组名称集合</param>
/// <param name="CreateHome">是否自动创建用户主目录</param>
public sealed record CreateLinuxUserRequest(
    string Username,
    string? Password = null,
    string? HomeDirectory = null,
    string? Shell = "/bin/bash",
    string? Gecos = null,
    string[]? SupplementaryGroups = null,
    bool CreateHome = true);

/// <summary>
/// 表示更新宿主机既有 Linux 用户主目录, Shell 或备注的请求参数
/// </summary>
/// <param name="Username">目标 Linux 用户名</param>
/// <param name="HomeDirectory">可选新主目录绝对路径</param>
/// <param name="Shell">可选新登录 Shell 绝对路径</param>
/// <param name="Gecos">可选新备注信息</param>
/// <param name="MoveHome">修改主目录时是否迁移原目录内容</param>
public sealed record UpdateLinuxUserRequest(
    string Username,
    string? HomeDirectory = null,
    string? Shell = null,
    string? Gecos = null,
    bool MoveHome = false);

/// <summary>
/// 表示向 HostAgent 传递的 PAM 认证, 改密或重置密码载荷
/// </summary>
/// <param name="Username">目标 Linux 用户名</param>
/// <param name="Password">当前密码或重置目标密码</param>
/// <param name="NewPassword">PAM 改密时的新密码</param>
public sealed record HostLinuxPasswordPayload(
    string Username,
    string Password,
    string? NewPassword = null);

/// <summary>
/// 表示锁定或解锁宿主机 Linux 账户的请求载荷
/// </summary>
/// <param name="Username">目标 Linux 用户名</param>
/// <param name="Locked">为 true 时锁定账户, 为 false 时解锁账户</param>
public sealed record HostLinuxLockPayload(
    string Username,
    bool Locked);
