using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Harbor.AppSdk;

/// <summary>
/// 表示由 Harbor.Kernel 网关通过受控 Unix 域套接字注入的不可伪造调用方身份快照
/// </summary>
/// <param name="AccountId">当前已认证 OS 账号雪花标识</param>
/// <param name="Username">当前已认证 OS 登录名</param>
/// <param name="LinuxUid">可选绑定的宿主机 Linux UID</param>
/// <param name="IsAdmin">当前账号是否为 OS 管理员</param>
/// <param name="SudoActive">当前会话是否处于有效短时 Sudo 提权期内</param>
/// <param name="TraceId">请求链路追踪标识</param>
public sealed record HarborCallerIdentity(
    long AccountId,
    string Username,
    uint? LinuxUid,
    bool IsAdmin,
    bool SudoActive,
    string TraceId);

/// <summary>
/// 提供 .hpkg 后端进程在专属 Unix 域套接字上快速构建 Native AOT Minimal API 宿主与提取调用身份的辅助入口
/// </summary>
public static class HarborAppHost
{
    /// <summary>
    /// 内核网关注入的已认证账号 ID 请求头名称
    /// </summary>
    public const string HeaderAccountId = "X-Harbor-Account-Id";

    /// <summary>
    /// 内核网关注入的已认证登录用户名请求头名称
    /// </summary>
    public const string HeaderUsername = "X-Harbor-Username";

    /// <summary>
    /// 内核网关注入的宿主机 Linux UID 请求头名称
    /// </summary>
    public const string HeaderLinuxUid = "X-Harbor-Linux-Uid";

    /// <summary>
    /// 内核网关注入的管理员身份标记请求头名称
    /// </summary>
    public const string HeaderIsAdmin = "X-Harbor-Is-Admin";

    /// <summary>
    /// 内核网关注入的短时 Sudo 提权状态请求头名称
    /// </summary>
    public const string HeaderSudoActive = "X-Harbor-Sudo-Active";

    /// <summary>
    /// 内核网关注入的请求链路标识请求头名称
    /// </summary>
    public const string HeaderTraceId = "X-Harbor-Trace-Id";

    /// <summary>
    /// 后台受托任务传递的任务身份令牌请求头名称
    /// </summary>
    public const string HeaderDelegatedTaskToken = "X-Harbor-Task-Token";

    /// <summary>
    /// 调用静态 MCP 网关时传递能力票据的请求头名称
    /// </summary>
    public const string HeaderMcpTicket = "X-Harbor-Mcp-Ticket";

    /// <summary>
    /// 内核启动软件进程时注入的入站监听 Unix 域套接字路径环境变量名
    /// </summary>
    public const string EnvAppSocket = "HARBOR_APP_SOCKET";

    /// <summary>
    /// 内核启动软件进程时注入的软件私有数据持久化目录环境变量名
    /// </summary>
    public const string EnvAppDataDir = "HARBOR_APP_DATA_DIR";

    /// <summary>
    /// 内核启动软件进程时注入的出站系统能力网关套接字路径环境变量名
    /// </summary>
    public const string EnvKernelSdkSocket = "HARBOR_KERNEL_SDK_SOCKET";

    /// <summary>
    /// 内核启动软件进程时注入的单次运行实例认证令牌环境变量名
    /// </summary>
    public const string EnvInstanceToken = "HARBOR_APP_INSTANCE_TOKEN";

    /// <summary>
    /// 创建绑定至环境变量 HARBOR_APP_SOCKET 指定 Unix 域套接字的精简 Native AOT WebApplicationBuilder
    /// </summary>
    /// <param name="args">进程命令行参数</param>
    /// <returns>已完成 Kestrel Unix Socket 绑定的精简应用构建器</returns>
    public static WebApplicationBuilder CreateSlimSocketBuilder(string[] args)
    {
        var socketPath = Environment.GetEnvironmentVariable(EnvAppSocket);
        if (string.IsNullOrWhiteSpace(socketPath))
        {
            throw new InvalidOperationException($"缺少必需环境变量 {EnvAppSocket}，软件后端须由 Harbor.Kernel 按需唤醒或显式指定监听套接字");
        }

        var fullSocketPath = Path.GetFullPath(socketPath);
        var socketDir = Path.GetDirectoryName(fullSocketPath);
        if (!string.IsNullOrEmpty(socketDir))
        {
            Directory.CreateDirectory(socketDir);
        }

        if (File.Exists(fullSocketPath))
        {
            File.Delete(fullSocketPath);
        }

        var builder = WebApplication.CreateSlimBuilder(args);
        builder.Services.AddHttpContextAccessor();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.ListenUnixSocket(fullSocketPath);
        });
        return builder;
    }

    /// <summary>
    /// 从当前 HTTP 请求头解析由 Harbor.Kernel 网关注入的已认证用户身份
    /// </summary>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <returns>解析成功的调用方身份快照</returns>
    public static HarborCallerIdentity RequireCaller(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var headers = context.Request.Headers;
        if (!headers.TryGetValue(HeaderAccountId, out var rawId) ||
            !long.TryParse(rawId.ToString(), out var accountId) ||
            accountId <= 0)
        {
            throw new UnauthorizedAccessException("缺少有效的 Harbor 内核网关身份头");
        }

        var username = headers.TryGetValue(HeaderUsername, out var rawUser) && !string.IsNullOrWhiteSpace(rawUser)
            ? rawUser.ToString()
            : "unknown";

        uint? linuxUid = null;
        if (headers.TryGetValue(HeaderLinuxUid, out var rawUid) && uint.TryParse(rawUid.ToString(), out var parsedUid))
        {
            linuxUid = parsedUid;
        }

        var isAdmin = headers.TryGetValue(HeaderIsAdmin, out var rawAdmin) &&
                      string.Equals(rawAdmin.ToString(), "1", StringComparison.Ordinal);
        var sudoActive = headers.TryGetValue(HeaderSudoActive, out var rawSudo) &&
                         string.Equals(rawSudo.ToString(), "1", StringComparison.Ordinal);
        var traceId = headers.TryGetValue(HeaderTraceId, out var rawTrace) && !string.IsNullOrWhiteSpace(rawTrace)
            ? rawTrace.ToString()
            : context.TraceIdentifier;

        return new HarborCallerIdentity(accountId, username, linuxUid, isAdmin, sudoActive, traceId);
    }
}
