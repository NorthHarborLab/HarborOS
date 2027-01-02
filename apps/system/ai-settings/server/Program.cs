using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.AiSettings;

/// <summary>
/// 仅在受内核监管的应用套接字上提供本机 AI 配置管理
/// </summary>
internal static partial class Program
{
    /// <summary>
    /// 读取内核实际授予进程的 Linux 身份
    /// </summary>
    /// <returns>有效用户标识</returns>
    [LibraryImport("libc", EntryPoint = "geteuid")]
    private static partial uint EffectiveUid();

    /// <summary>
    /// 从宿主账号表解析唯一匹配的主目录, 禁止使用客户端或环境变量指定的路径
    /// </summary>
    /// <param name="uid">应用有效用户</param>
    /// <returns>宿主账号主目录</returns>
    private static string Home(uint uid)
    {
        var id = uid.ToString(CultureInfo.InvariantCulture);
        var entry = File.ReadLines("/etc/passwd").Select(line => line.Split(':'))
            .SingleOrDefault(parts => parts.Length >= 7 && parts[2] == id);
        return entry?[5] ?? throw new UnauthorizedAccessException("uid_mismatch");
    }

    /// <summary>
    /// 配置有界请求和固定路由, 禁止独立调试实例修改用户文件
    /// </summary>
    /// <param name="args">启动参数</param>
    public static void Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp();
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = Workspace.MaxBytes);
        var app = builder.Build();
        var runtime = app.Services.GetRequiredService<MistyBerryAppRuntime>();
        if (!runtime.IsKernelHosted)
        {
            throw new InvalidOperationException("kernel_required");
        }
        var workspace = new Workspace(runtime.DataDir, TimeProvider.System);
        app.UseMistyBerryGateway();
        app.MapGet("/management", (HttpContext ctx) => HandleAsync(ctx, workspace, "read"));
        app.MapPost("/management/save", (HttpContext ctx) => HandleAsync(ctx, workspace, "save"));
        app.MapPost("/management/plan", (HttpContext ctx) => HandleAsync(ctx, workspace, "plan"));
        app.MapPost("/management/apply", (HttpContext ctx) => HandleAsync(ctx, workspace, "apply"));
        app.Run();
    }

    /// <summary>
    /// 拒绝缺失明确在途身份及后台委托的调用, 仅返回允许的错误码
    /// </summary>
    /// <param name="ctx">内核代理请求</param>
    /// <param name="workspace">应用私有配置与审核状态</param>
    /// <param name="operation">路由确定的操作名称</param>
    /// <returns>管理响应</returns>
    private static async Task HandleAsync(HttpContext ctx, Workspace workspace, string operation)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        try
        {
            if (ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
                !ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderTraceId))
            {
                throw new UnauthorizedAccessException("management_denied");
            }
            var caller = ctx.GetMistyBerryCaller();
            var sdk = ctx.RequestServices.GetRequiredService<IMistyBerryKernelSdkClient>().WithCallerTrace(caller.TraceId);
            var uid = EffectiveUid();
            var request = operation == "read" ? new JsonObject() :
                (await JsonNode.ParseAsync(ctx.Request.Body, null, new JsonDocumentOptions
                {
                    MaxDepth = 12, AllowDuplicateProperties = false
                }, ctx.RequestAborted))?.AsObject() ?? throw new ArgumentException();
            var response = await workspace.ExecuteAsync(caller, sdk, uid, Home(uid), operation, request, ctx.RequestAborted);
            await Results.Text(response.ToJsonString(), "application/json").ExecuteAsync(ctx);
        }
        catch (Exception error) when (error is ArgumentException or JsonException or UnauthorizedAccessException
            or InvalidOperationException or InvalidDataException or IOException or FormatException)
        {
            await Failure(ctx, error).ExecuteAsync(ctx);
        }
    }

    /// <summary>
    /// 限定对外可见的稳定错误与中英文提示, 不输出原生文件内容及异常路径
    /// </summary>
    /// <param name="ctx">语言上下文</param>
    /// <param name="error">内部异常</param>
    /// <returns>双语错误结果</returns>
    private static IResult Failure(HttpContext ctx, Exception error)
    {
        var (status, code, zh, en) = error.Message switch
        {
            "uid_mismatch" => (403, "uid_mismatch", "请使用与应用进程相同的非 root Linux 账号。", "Use the same non-root Linux account as the app process."),
            "elevation_required" => (403, "elevation_required", "请检查编辑和审计授权并重新提权。", "Check edit and audit grants and elevate again."),
            "stale_profile" => (409, "stale_profile", "清单已更新，请刷新后重试。", "The profile changed. Refresh and try again."),
            "review_expired" or "stale_preview" or "concurrent_edit" => (409, "review_expired", "确认已失效或文件已改变，请重新预览。", "Review expired or files changed. Preview again."),
            "rollback_conflict" => (409, "rollback_conflict", "撤回未完成，请核对两端文件后再同步。", "Rollback incomplete. Inspect both platforms before syncing again."),
            "skill_conflict" => (409, "skill_conflict", "技能同名或已在外部修改，请检查技能目录。", "A skill name conflicts or files have changed externally."),
            "agy_name_conflict" or "codex_name_conflict" or "agy_managed_entry_changed" or "codex_managed_block_changed" or
            "codex_unowned_block" or "codex_config_invalid_or_duplicate" or "invalid_agy_config" =>
                (409, "mcp_conflict", "MCP 配置同名、格式无效或已在外部修改，请核对原生配置。", "Check native MCP files for conflicts, edits or invalid data."),
            "invalid_or_sensitive_argument" => (400, "sensitive_argument", "命令参数无效或疑似包含凭据。", "An argument is invalid or may contain credentials."),
            _ when error is UnauthorizedAccessException => (403, "management_denied", "请检查管理员身份、应用授权及目录权限。", "Check the administrator account, grants and file access."),
            _ when error is IOException => (409, "file_unavailable", "文件不可访问，请检查路径、链接及写入权限。", "Check file paths, symbolic links and write access."),
            _ => (400, "invalid_profile", "请检查技能正文、目标平台和 MCP 配置格式。", "Check skill content, target platforms and MCP configuration.")
        };
        var message = ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase) ? en : zh;
        return Results.Json(new MistyBerrySdkErrorResponse(code, message), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse, statusCode: status);
    }
}
