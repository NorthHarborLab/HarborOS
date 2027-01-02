using System.Runtime.Versioning;
using System.Text.Json;
using MistyBerry.AppSdk;

[assembly: SupportedOSPlatform("linux")]

namespace MistyBerry.Terminal.Server;

/// <summary>
/// 可向桌面公开的业务错误
/// </summary>
/// <param name="status">响应状态</param>
/// <param name="code">机器码</param>
/// <param name="detail">公开指纹</param>
internal sealed class Fault(int status, string code, string? detail = null) : Exception(code)
{
    /// <summary>
    /// 客户端响应状态
    /// </summary>
    internal int Status { get; } = status;

    /// <summary>
    /// 已核对可公开的补充信息
    /// </summary>
    internal string? Detail { get; } = detail;

    /// <summary>
    /// 将内部异常映射为稳定的双语错误
    /// </summary>
    /// <param name="ex">内部异常</param>
    /// <param name="english">使用英文</param>
    /// <returns>响应状态和错误</returns>
    internal static (int Status, MistyBerrySdkErrorResponse Body) Describe(Exception ex, bool english)
    {
        var (status, code) = ex switch
        {
            Fault f => (f.Status, f.Message),
            MistyBerrySdkException e => (e.StatusCode, e.ErrorCode),
            UnauthorizedAccessException => (403, "access_denied"),
            ArgumentException or BadHttpRequestException or JsonException or FormatException or OverflowException => (400, "invalid_request"),
            FileNotFoundException or DirectoryNotFoundException => (404, "not_found"),
            OperationCanceledException => (504, "timeout"),
            _ => (502, "terminal_unavailable")
        };
        var (zh, en) = code switch
        {
            "sudo_elevation_required" => ("需要 Sudo 提权", "Sudo elevation required"),
            "ssh_host_key_untrusted" => ("请核验并信任主机公钥指纹", "Verify the host key before connecting"),
            "ssh_host_key_mismatch" => ("主机公钥指纹不匹配", "Host key mismatch"),
            "ssh_host_key_unavailable" => ("无法读取主机公钥", "Could not read the host key"),
            "ssh_secret_invalid" => ("无效的凭据引用或内容", "Invalid SSH credential"),
            "sftp_file_conflict" => ("目标文件已存在或已更改", "File exists or has changed"),
            "sftp_failed" => ("文件操作失败, 请检查路径和登录凭据", "Check path and SFTP credentials"),
            "remote_host_version_conflict" => ("档案已更改, 请刷新", "Profile changed, please refresh"),
            _ => status switch
            {
                400 => ("请求参数无效", "Invalid request"),
                401 => ("终端票据无效或过期", "Invalid or expired ticket"),
                403 => ("访问被拒绝", "Access denied"),
                404 => ("目标不存在", "Target not found"),
                413 => ("文件或消息过大", "File or message too large"),
                504 => ("连接超时", "Connection timed out"),
                _ => ("终端服务暂不可用", "Terminal service unavailable")
            }
        };
        return (status, new(code, (english ? en : zh) + (ex as Fault)?.Detail));
    }
}

/// <summary>
/// 应用套接字宿主与路由
/// </summary>
internal static class Program
{
    /// <summary>
    /// 从当前请求上下文获取已验证的调用方账号身份
    /// </summary>
    /// <param name="ctx">当前 HTTP 请求上下文</param>
    /// <returns>已认证的调用方账号身份</returns>
    internal static MistyBerryCallerIdentity Caller(HttpContext ctx) => ctx.GetMistyBerryCaller();

    /// <summary>
    /// 判断桌面请求语言偏好是否为英文
    /// </summary>
    /// <param name="ctx">当前 HTTP 请求上下文</param>
    /// <returns>偏好英文时返回 true</returns>
    internal static bool English(HttpContext ctx) =>
        ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 查询当前应用获准借用的密钥引用元数据列表
    /// </summary>
    /// <param name="sdk">内核 SDK 客户端抽象</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>密钥引用选项数组</returns>
    private static async Task<SecretOption[]> Secrets(IMistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            return (await sdk.ListSecretsAsync(limit.Token)).Items.Select(x =>
                new SecretOption(x.SecretKey, string.IsNullOrWhiteSpace(x.Name) ? x.SecretKey : x.Name)).ToArray();
        }
        catch (Exception e) when (!ct.IsCancellationRequested &&
            e is MistyBerrySdkException or HttpRequestException or OperationCanceledException or JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// 初始化本地套接字或开发回环宿主并启动终端与 SFTP 服务
    /// </summary>
    /// <param name="args">命令行启动参数</param>
    public static void Main(string[] args)
    {
        if (args is ["--pty", ..])
        {
            LinuxPty.Exec(args);
            return;
        }

        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(TerminalJson.Default);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

        var app = builder.Build();
        var runtime = app.Services.GetRequiredService<MistyBerryAppRuntime>();
        if (runtime.IsKernelHosted && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppDataDir)))
        {
            throw new InvalidOperationException($"缺少必需环境变量 {MistyBerryAppHost.EnvAppDataDir}");
        }

        var directory = runtime.DataDir;
        var sdk = app.Services.GetRequiredService<IMistyBerryKernelSdkClient>();
        var store = new ProfileStore(directory);
        var ssh = new Ssh(store, sdk);
        var sessions = new Sessions(store, sdk, ssh, directory);

        app.UseMistyBerryGateway(new MistyBerryGatewayOptions
        {
            RequireCallerByDefault = false,
            EnableWebSockets = true,
        });
        app.Use(async (ctx, next) =>
        {
            try
            {
                _ = ctx.GetMistyBerryCaller();
                await next(ctx);
            }
            catch (Exception e) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
            {
                var error = Fault.Describe(e, English(ctx));
                ctx.Response.StatusCode = error.Status;
                await ctx.Response.WriteAsJsonAsync(error.Body, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
            }
        });

        app.MapGet("/status", () => new Status("ok", "1.4.0"));
        app.MapGet("/hosts", (HttpContext ctx) =>
        {
            var caller = Caller(ctx);
            var items = store.List(caller.AccountId);
            return new HostList(items, items.Length, caller.Username, Local.Home(caller, directory),
                caller.SudoActive || caller.IsAdmin, caller.SudoActive);
        });
        app.MapGet("/secrets", (CancellationToken ct) => Secrets(sdk, ct));
        app.MapPost("/hosts", (HttpContext ctx, ProfileInput input) => store.Save(Caller(ctx).AccountId, null, input));
        app.MapPut("/hosts/{id}", (HttpContext ctx, string id, ProfileInput input) => store.Save(Caller(ctx).AccountId, id, input));
        app.MapDelete("/hosts/{id}", (HttpContext ctx, string id, long? version) => store.Delete(Caller(ctx).AccountId, id, version));
        app.MapPost("/hosts/{id}/probe", (HttpContext ctx, string id, Trust? input, CancellationToken ct) =>
            ssh.Probe(Caller(ctx).AccountId, id, input?.TrustFingerprint, ct));
        app.MapPost("/ticket", (HttpContext ctx, LaunchInput input) => sessions.Issue(Caller(ctx), input));
        app.MapGet("/ws", (RequestDelegate)sessions.Connect);
        new Files(store, ssh, directory).Map(app);
        app.Run();
    }
}
