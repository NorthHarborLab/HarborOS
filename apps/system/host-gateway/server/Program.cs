using System.Security.Cryptography;
using System.Text.Json;
using Harbor.AppSdk;

namespace Harbor.Gateway.Server;

/// <summary>
/// 在应用专属套接字上托管网关管理接口
/// </summary>
internal static class Program
{
    /// <summary>
    /// 配置静态序列化契约, 调用者鉴权和网关路由
    /// </summary>
    /// <param name="args">进程参数</param>
    public static void Main(string[] args)
    {
        var builder = HarborAppHost.CreateSlimSocketBuilder(args);
        var directory = Environment.GetEnvironmentVariable(HarborAppHost.EnvAppDataDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        directory = Path.GetFullPath(directory);
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, GatewayJson.Default));
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        var app = builder.Build();
        var store = new GatewayStore(directory);
        using (var sdk = HarborKernelSdkClient.CreateFromEnvironment())
        {
            using (var http = new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false, UseCookies = false, UseProxy = false
            }) { Timeout = TimeSpan.FromSeconds(5) })
            {
                var certificates = new Certificates(directory, store, sdk);
                var gateway = new Gateway(store, sdk, http, directory, certificates.Folder);
                app.Use(async (ctx, next) =>
                {
                    try
                    {
                        ctx.Features.Set(HarborAppHost.RequireCaller(ctx));
                        await next(ctx);
                    }
                    catch (Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
                    {
                        var error = ex switch
                        {
                            GatewayError e => e,
                            UnauthorizedAccessException => new GatewayError(403, "access_denied", "无访问权限", "Access denied"),
                            HarborSdkException e => new GatewayError(e.StatusCode, e.ErrorCode, "系统能力调用失败", "OS capability unavailable"),
                            BadHttpRequestException or ArgumentException or CryptographicException or JsonException or FormatException
                                => GatewayError.Invalid(),
                            OperationCanceledException => new GatewayError(504, "timeout", "操作超时", "Request timed out"),
                            _ => new GatewayError(500, "gateway_failed", "网关操作失败", "Gateway operation failed")
                        };
                        if (error.Status >= 500)
                        {
                            app.Logger.LogError("Gateway request failed: {Code}, {Trace}", error.Code, ctx.TraceIdentifier);
                        }
                        ctx.Response.StatusCode = error.Status;
                        await ctx.Response.WriteAsJsonAsync(new HarborSdkErrorResponse(error.Code,
                            English(ctx) ? error.English : error.Message), HarborAppSdkJsonContext.Default.HarborSdkErrorResponse);
                    }
                });
                app.MapGet("/status", (CancellationToken ct) => gateway.OverviewAsync(ct));
                app.MapGet("/overview", (CancellationToken ct) => gateway.OverviewAsync(ct));
                app.MapGet("/sites", () => new SiteList(store.Sites()));
                app.MapGet("/sites/{id}", (string id) => store.Sites(id).SingleOrDefault() ?? throw GatewayError.Missing());
                app.MapPost("/sites", (Site input) => store.Save(null, input));
                app.MapPut("/sites/{id}", (string id, Site input) => store.Save(id, input));
                app.MapDelete("/sites/{id}", (string id, int version) => store.DeleteSite(id, version));
                app.MapGet("/routes", () => new RouteList(store.Sites().Select(SiteRules.ToRoute).ToArray()));
                app.MapGet("/routes/{id}", (string id) =>
                    SiteRules.ToRoute(store.Sites(id).SingleOrDefault() ?? throw GatewayError.Missing()));
                app.MapPost("/routes", (HttpContext ctx, GatewayRoute input) =>
                {
                    var route = SiteRules.ToRoute(store.Save(null, null, input));
                    ctx.Response.StatusCode = StatusCodes.Status201Created;
                    return route;
                });
                app.MapPut("/routes/{id}", (string id, GatewayRoute input) => SiteRules.ToRoute(store.Save(id, null, input)));
                app.MapDelete("/routes/{id}", (string id, int? version) => store.DeleteSite(id, version));
                app.MapPost("/routes/{id}/probe", (string id, CancellationToken ct) =>
                    gateway.ProbeAsync(store.Sites(id).SingleOrDefault() ?? throw GatewayError.Missing(), ct));
                app.MapGet("/config-preview", (string? engine) => gateway.Render(engine ?? "caddy"));
                app.MapPost("/render-config", (EngineInput input) => gateway.Render(input.Engine));
                app.MapPost("/apply", (HttpContext ctx, EngineInput input) => gateway.ApplyAsync(
                    input.Engine, ctx.Features.Get<HarborCallerIdentity>()!, English(ctx), ctx.RequestAborted));
                MapCertificates(app, store, certificates);
                app.Run();
            }
        }
    }

    /// <summary>
    /// 判断调用者是否选择英文响应
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <returns>是否使用英文</returns>
    private static bool English(HttpContext ctx) =>
        ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 注册证书与续期管理接口
    /// </summary>
    /// <param name="app">套接字宿主</param>
    /// <param name="store">网关数据库</param>
    /// <param name="certificates">证书管理服务</param>
    private static void MapCertificates(WebApplication app, GatewayStore store, Certificates certificates)
    {
        app.MapGet("/certificates", () => new CertificateList(store.Certificates()));
        app.MapGet("/certificates/{id}", (string id) =>
            store.Certificates(id).SingleOrDefault() ?? throw GatewayError.Missing());
        app.MapPost("/certificates", async (CertificateInput input, CancellationToken ct) =>
            input.CertificatePem != null || input.CertPem != null
                ? await certificates.ImportAsync(input, ct) : certificates.Generate(input));
        app.MapPost("/certificates/self-signed", (CertificateInput input) => certificates.Generate(input));
        app.MapPost("/certificates/import", (CertificateInput input, CancellationToken ct) => certificates.ImportAsync(input, ct));
        app.MapPost("/certificates/acme", AcmeUnavailable);
        app.MapPost("/certificates/{id}/renew", (string id, VersionInput input) => certificates.Renew(id, input));
        app.MapPut("/certificates/{id}", (string id, RenewalInput input) =>
            store.ChangeCertificate(id, input.Version, input));
        app.MapPut("/certificates/{id}/renewal", (string id, RenewalInput input) =>
            store.ChangeCertificate(id, input.Version, input));
        app.MapDelete("/certificates/{id}", (string id, int version) =>
        {
            certificates.RemoveFiles(store.ChangeCertificate(id, version, null));
            return new Deletion(true);
        });
        app.MapGet("/renewal-schedule", () => store.RenewalSchedule());
        app.MapPut("/renewal-schedule", (Schedule input) => store.RenewalSchedule(input));
    }

    /// <summary>
    /// 在未配置签发服务时拒绝外部证书申请
    /// </summary>
    /// <returns>签发不可用错误</returns>
    private static Certificate AcmeUnavailable() => throw new GatewayError(501, "gateway_acme_unavailable",
        "未配置 ACME 签发服务, 请导入证书", "ACME issuance is unavailable, import a certificate");
}
