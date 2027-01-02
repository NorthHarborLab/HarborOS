using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 在独立于个人会话及普通出站代理的临时单元中执行工作区验证
/// </summary>
internal sealed partial class BrowserSessionManager
{
    /// <summary>
    /// 每个账号最多占用一个临时单元
    /// </summary>
    private readonly ConcurrentDictionary<long, string> _verifying = new();

    /// <summary>
    /// 单次审阅只保留计划摘要和过期时间, 不保存页面内容
    /// </summary>
    /// <param name="Fingerprint">含一次性编号和会话范围的完整计划摘要</param>
    /// <param name="Expires">凭据失效时刻</param>
    private sealed record PlanReview(string Fingerprint, long Expires);

    /// <summary>
    /// 每个账号与工作区仅保留最近一次前台审阅
    /// </summary>
    private readonly ConcurrentDictionary<(long Account, string Workspace), PlanReview> _planReviews = new();

    /// <summary>
    /// 只接受在途用户的有限验证计划, 拒绝委托和模拟会话
    /// </summary>
    /// <param name="app">已安装网关的应用宿主</param>
    internal void MapVerification(WebApplication app)
    {
        app.MapPost("/dev-verify/{action}", (RequestDelegate)(async ctx =>
        {
            var action = ctx.Request.RouteValues["action"]?.ToString();
            var caller = ctx.GetMistyBerryCaller();
            if (caller.AccountId <= 0 || string.IsNullOrWhiteSpace(caller.TraceId) ||
                ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
                ctx.Request.Headers.ContainsKey("X-MistyBerry-Browser-Mcp") || ctx.Request.QueryString.HasValue)
            {
                throw new BrowserApiException(403, "foreground_required", "需要前台用户", "Foreground user required");
            }
            ctx.Response.Headers.CacheControl = "no-store";
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, app.Lifetime.ApplicationStopping);
            deadline.CancelAfter(TimeSpan.FromSeconds(24));
            var ct = deadline.Token;
            try
            {
                if (action is not ("review" or "run") || ctx.Request.ContentLength is not (> 0 and <= 32768))
                {
                    throw new JsonException();
                }
                var plan = await JsonSerializer.DeserializeAsync(ctx.Request.Body, VerificationJson.Default.VerificationPlan, ct)
                    ?? throw new JsonException();
                if (action == "review")
                {
                    if (plan.RunId is not null)
                    {
                        throw new JsonException();
                    }
                    plan = plan with { RunId = Guid.NewGuid().ToString("N") };
                }
                plan.Validate();
                var sdk = _sdk.WithCallerTrace(caller.TraceId);
                if (!(await sdk.ListSharedWorkspacesAsync(ct)).Items.Any(w => w.Id == plan.WorkspaceId))
                {
                    throw new BrowserApiException(404, "workspace_unknown", "工作区不可用", "Workspace not available");
                }
                var now = _clock().ToUnixTimeMilliseconds();
                var key = (caller.AccountId, plan.WorkspaceId);
                var fingerprint = Convert.ToHexString(SHA256.HashData(
                    JsonSerializer.SerializeToUtf8Bytes(plan, VerificationJson.Default.VerificationPlan)));
                if (action == "review")
                {
                    foreach (var pending in _planReviews)
                    {
                        if (pending.Value.Expires <= now)
                        {
                            _planReviews.TryRemove(pending);
                        }
                    }
                    var review = new PlanReview(fingerprint, now + 60000);
                    _planReviews[key] = review;
                    var grant = new JsonObject { ["runId"] = plan.RunId, ["expires"] = review.Expires };
                    await ctx.Response.WriteAsJsonAsync(grant, VerificationJson.Default.JsonObject, cancellationToken: ct);
                    return;
                }
                if (!_planReviews.TryGetValue(key, out var current) || current.Expires <= now ||
                    current.Fingerprint != fingerprint || !_planReviews.TryRemove(new KeyValuePair<(long, string), PlanReview>(key, current)))
                {
                    throw new BrowserApiException(409, "review_required", "请重新核对计划", "Review the plan again");
                }
                if (!_verifying.TryAdd(caller.AccountId, plan.RunId))
                {
                    throw new BrowserApiException(409, "verification_busy", "已有验证正在进行", "Verification already running");
                }
                try
                {
                    await sdk.WriteAuditAsync(new("browser.verify", "start", plan.RunId, Detail: $"port:{plan.Port},steps:{plan.Steps.Length}"), ct);
                    using var channel = await PreviewChannel.OpenAsync(sdk, plan.Port, ct);
                    var report = await VerifyDevelopmentAsync(plan, channel, ct);
                    await sdk.WriteAuditAsync(new("browser.verify", "finish", plan.RunId, Detail: report["code"]!.ToString()), ct);
                    await ctx.Response.WriteAsJsonAsync(report, VerificationJson.Default.JsonObject, cancellationToken: ct);
                }
                finally
                {
                    _verifying.TryRemove(caller.AccountId, out _);
                }
            }
            catch (JsonException)
            {
                throw new BrowserApiException(400, "invalid_plan", "验证计划格式无效", "Invalid verification plan");
            }
            catch (OperationCanceledException) when (!ctx.RequestAborted.IsCancellationRequested)
            {
                throw new BrowserApiException(504, "verification_timeout", "验证已超时", "Verification timed out");
            }
            catch (MistyBerrySdkException ex)
            {
                throw new BrowserApiException(ex.StatusCode, "verification_denied", "请检查预览端口和应用授权", "Check the preview port and app permissions");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or InvalidDataException)
            {
                throw new BrowserApiException(503, "verification_unavailable", "无法启动验证或读取页面", "Cannot start verification or read the page");
            }
        }));
    }

    /// <summary>
    /// 使用独占的空白配置和管道, 退出时不保留会话或网络桥
    /// </summary>
    /// <param name="plan">已检查的验证计划</param>
    /// <param name="channel">仅通往当前端口的只读开发预览</param>
    /// <param name="ct">关闭与超时令牌</param>
    /// <returns>步骤状态与选定的图像证据</returns>
    private async Task<JsonObject> VerifyDevelopmentAsync(VerificationPlan plan, PreviewChannel channel, CancellationToken ct)
    {
        var probe = BrowserRuntimeProbe.Probe();
        if (_stopping || !_sandboxClient.IsRealKernelSandbox || !probe.RuntimeAvailable)
        {
            throw new BrowserApiException(503, "browser_runtime_unavailable",
                "需要系统沙箱, Chrome 和 Xvfb", "System sandbox, Chrome and Xvfb are required");
        }
        var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));
        try
        {
            var bridge = (await _sandboxClient.PrepareBridgeAsync(id, ct)).BridgeHostPath;
            if (OperatingSystem.IsLinux())
            {
                var profile = Directory.CreateDirectory(Path.Combine(bridge, "profile"));
                profile.UnixFileMode |= UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute;
            }
            await _sandboxClient.StartUnitAsync(new IsolatedUnitStartRequest(
                id, "/bin/bash", ["/sandbox-ro/mistyberry-browser-sandbox-init.sh", probe.BrowserBinary!, "1280", "720", "about:blank"],
                BridgeSubdir: null, ReadOnlyBindSource: BrowserRuntimeProbe.ResolveReadOnlySandboxAssetsDirectory(),
                Environment: new Dictionary<string, string>
                {
                    ["DISPLAY"] = ":99", ["HOME"] = "/tmp/browser-home", ["LANG"] = "C.UTF-8", ["XDG_RUNTIME_DIR"] = "/tmp/xdg-runtime"
                },
                PrivateNetwork: true, AllowInnerUserNamespaceSandbox: true, PrivateShmSizeMb: 256,
                MemoryHighMb: 640, MemoryMaxMb: 896, CpuQuotaPercent: 250, TasksMax: 256), ct);
            await using var cdp = new CdpPipeClient(Path.Combine(bridge, "cdp.sock"));
            await cdp.InitializeAsync(1280, 720, "about:blank", _ => { }, () => { }, ct);
            return await cdp.VerifyAsync(channel, plan, ct);
        }
        finally
        {
            await _sandboxClient.DeleteUnitAsync(id, CancellationToken.None);
        }
    }
}
