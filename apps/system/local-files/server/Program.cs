global using System.Text.Json;
global using System.Text.Json.Nodes;
global using MistyBerry.AppSdk;
global using static MistyBerry.Files.Server.HostFileOperationKind;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

[assembly: InternalsVisibleTo("MistyBerry.Files.Server.Tests")]

namespace MistyBerry.Files.Server;

/// <summary>
/// 绑定应用套接字并统一校验网关身份
/// </summary>
internal static class Program
{
    /// <summary>
    /// 应用私有数据路径
    /// </summary>
    internal static readonly string DataDirectory = ResolveDataDirectory();

    /// <summary>
    /// 挂载桶根目录
    /// </summary>
    internal static readonly string BucketDirectory = Path.Combine(DataDirectory, "buckets");

    /// <summary>
    /// 可供监听任务发布事件总线消息的内核 SDK 客户端
    /// </summary>
    internal static IMistyBerryKernelSdkClient? SdkClient { get; private set; }

    /// <summary>
    /// 解析应用私有数据目录, 仅在无内核实例令牌的本地独立开发模式下允许回退临时目录
    /// </summary>
    /// <returns>规范化后的应用私有数据目录绝对路径</returns>
    private static string ResolveDataDirectory()
    {
        var rawDataDir = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppDataDir);
        if (!string.IsNullOrWhiteSpace(rawDataDir))
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(rawDataDir));
        }

        var instanceToken = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvInstanceToken);
        if (!string.IsNullOrWhiteSpace(instanceToken))
        {
            throw new InvalidOperationException("托管模式下缺少环境变量 MISTYBERRY_APP_DATA_DIR");
        }

        var fallbackDir = Path.Combine(Path.GetTempPath(), "mistyberry-local-files-dev-data");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(fallbackDir));
    }

    /// <summary>
    /// 注册原生文件接口并启动零反射应用宿主
    /// </summary>
    /// <param name="args">进程参数</param>
    public static void Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(FilesJson.Default);
        Directory.CreateDirectory(DataDirectory);
        var app = builder.Build();
        SdkClient = app.Services.GetRequiredService<IMistyBerryKernelSdkClient>();
        app.UseMistyBerryGateway(new MistyBerryGatewayOptions
        {
            RequireCallerByDefault = false,
            EnableWebSockets = false
        });
        foreach (var route in new[]
        {
            "POST discovery/query", "POST discovery/reveal",
            "GET sources/snapshot", "POST sources/snapshot", "GET libraries", "GET libraries/{id}", "POST library-reviews/{id}", "GET library-recovery", "GET places", "GET entries", "GET tree", "GET properties", "POST calculate-size", "GET content", "PUT content",
            "POST directories", "POST rename", "POST copy", "POST move", "POST permissions", "POST delete",
            "GET delete-jobs", "GET delete-jobs/{id}", "GET trash", "GET trash/policy", "PUT trash/policy",
            "POST trash/restore", "POST trash/purge", "GET index/status", "POST index/scan", "PUT index/ignore-rules",
            "DELETE index/roots", "GET privacy-exclusions", "POST privacy-exclusions",
            "DELETE privacy-exclusions/{id}", "GET search", "GET index/search", "POST index/sizes",
            "POST uploads", "GET uploads/{id}", "DELETE uploads/{id}", "PUT uploads/{id}/parts/{partNumber}",
            "POST uploads/{id}/complete", "POST download-tickets", "GET download/{ticket}", "POST media-tickets",
            "GET media/{ticket}", "GET archives/entries", "POST archives/compress", "POST archives/extract",
            "GET archives/jobs/{id}", "POST archives/jobs/{id}/cancel", "GET buckets", "GET buckets/list",
            "GET buckets/entries", "GET buckets/tree", "GET buckets/stat", "GET buckets/text", "PUT buckets/text",
            "POST buckets/directories", "POST buckets/uploads", "POST buckets/rename", "POST buckets/delete",
            "POST buckets/copy", "POST buckets/move", "POST buckets/media-tickets", "POST buckets/download-tickets",
            "POST buckets/share-links", "POST buckets/from-local", "POST buckets/to-local", "GET buckets/jobs/{id}",
            "POST buckets/jobs/{id}/cancel"
        })
        {
            var parts = route.Split(' ');
            RequestDelegate handler = ctx => Handle(ctx, parts[1]);
            app.MapMethods("/" + parts[1], [parts[0]], handler);
        }
        try
        {
            app.Run();
        }
        finally
        {
            SdkClient = null;
        }
    }

    /// <summary>
    /// 处理物理隐私盲区规则的查询, 新增与删除请求
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="caller">已认证调用账号</param>
    /// <param name="body">解析后的请求体</param>
    /// <param name="action">隐私盲区路由</param>
    /// <returns>接口响应</returns>
    private static IResult HandlePrivacyExclusion(
        HttpContext ctx,
        MistyBerryCallerIdentity caller,
        JsonObject body,
        string action)
    {
        var home = LinuxAccounts.Home(caller);
        var sudo = (body["sudo"]?.ToString() ?? ctx.Request.Query["sudo"].FirstOrDefault()) is "true" or "1" && caller.SudoActive;
        var executor = new HostLocalFileExecutor(new HostFileOperationRequest
        {
            HomeDirectory = home,
            Operation = List,
            ShowHidden = true,
            Sudo = sudo
        });
        using var index = new FileIndex(caller.AccountId, home, executor, sudo);
        if (action == "privacy-exclusions" && HttpMethods.IsGet(ctx.Request.Method))
        {
            return FileApi.Json(index.ListPrivacyExclusions());
        }
        if (action == "privacy-exclusions" && HttpMethods.IsPost(ctx.Request.Method))
        {
            var rawPath = body["path"]?.ToString() ?? throw new JsonException();
            var reason = body["reason"]?.ToString();
            return FileApi.Json(index.AddPrivacyExclusion(rawPath, reason));
        }
        if (action == "privacy-exclusions/{id}" && HttpMethods.IsDelete(ctx.Request.Method))
        {
            var exclusionId = ctx.Request.RouteValues["id"]?.ToString() ?? throw new JsonException();
            return FileApi.Json(index.RemovePrivacyExclusion(exclusionId));
        }
        throw new JsonException();
    }

    /// <summary>
    /// 解析网关账号并流式返回数据或本地化错误
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="action">路由操作</param>
    /// <returns>响应任务</returns>
    private static async Task Handle(HttpContext ctx, string action)
    {
        var english = ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase);
        try
        {
            var caller = ctx.GetMistyBerryCaller();
            var req = ctx.Request;
            var part = action.Contains("/parts/");
            var raw = part && !req.HasJsonContentType();
            var body = !raw && !HttpMethods.IsGet(req.Method) && (req.ContentLength > 0 || req.Headers.ContainsKey("Transfer-Encoding"))
                ? await JsonSerializer.DeserializeAsync(req.Body, FilesJson.Default.JsonObject, ctx.RequestAborted) ?? throw new JsonException()
                : new JsonObject();

            if (action is "privacy-exclusions" or "privacy-exclusions/{id}")
            {
                var privacyResult = HandlePrivacyExclusion(ctx, caller, body, action);
                await privacyResult.ExecuteAsync(ctx);
                return;
            }

            var previousExclusions = HostLocalFileExecutor.ActivePrivacyExclusions.Value;
            HostLocalFileExecutor.ActivePrivacyExclusions.Value = FileIndex.LoadPrivacyExclusions(caller.AccountId, LinuxAccounts.Home(caller));
            try
            {
                if (action is "libraries" or "libraries/{id}" or "library-reviews/{id}" or "library-recovery")
                {
                    if (caller.AccountId <= 0 || !req.Headers.ContainsKey(MistyBerryAppHost.HeaderTraceId))
                    {
                        throw new UnauthorizedAccessException();
                    }
                    ctx.Response.Headers.CacheControl = "no-store";
                    var library = new FileApi(caller, req, body, english);
                    var page = action switch
                    {
                        "library-reviews/{id}" => await library.ReviewLibraryAsync(SdkClient!, ctx.RequestAborted),
                        "library-recovery" => await library.PendingReviewAsync(SdkClient!, ctx.RequestAborted),
                        _ => await library.LibrariesAsync(SdkClient!, ctx.RequestAborted)
                    };
                    await page.ExecuteAsync(ctx);
                    return;
                }
                if (action is "discovery/query" or "discovery/reveal")
                {
                    ctx.Response.Headers.CacheControl = "no-store";
                    var discovered = FileDiscovery.Handle(caller, req, action, body, ctx.RequestAborted);
                    await FileApi.Json(discovered).ExecuteAsync(ctx);
                    return;
                }
                if (action == "sources/snapshot")
                {
                    var root = req.Headers["X-MistyBerry-Source-Root"].ToString();
                    if (caller.SudoActive || caller.IsAdmin || caller.AccountId <= 0 || string.IsNullOrEmpty(root) ||
                        !Guid.TryParseExact(req.Headers["X-MistyBerry-Source-Generation"], "N", out _))
                    {
                        ctx.Response.StatusCode = 403;
                        return;
                    }
                    var executor = new HostLocalFileExecutor(new HostFileOperationRequest
                    {
                        HomeDirectory = LinuxAccounts.Home(caller),
                        Operation = List,
                        ShowHidden = false
                    });
                    var directory = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(root));
                    if (HttpMethods.IsPost(req.Method))
                    {
                        if (req.Headers.TryGetValue("X-MistyBerry-Source-Preview", out var version))
                        {
                            // 仅内核复核独立单文件写授权后才能同时传入版本头和受控目标
                            var changed = await executor.ReplaceVersionAsync(directory, version.ToString(),
                                body["target"]?.GetValue<string>() ?? throw new JsonException(),
                                body["patch"]?.AsObject() ?? throw new JsonException(), caller.AccountId,
                                caller.LinuxUid ?? throw new UnauthorizedAccessException(), ctx.RequestAborted,
                                body["expires"]?.GetValue<long>() ?? throw new JsonException());
                            ctx.Response.Headers.CacheControl = "no-store";
                            await FileApi.Json(changed).ExecuteAsync(ctx);
                            return;
                        }
                        if (body["keys"] is not JsonArray { Count: <= 256 } keys)
                        {
                            throw new JsonException();
                        }
                        var visible = new JsonArray();
                        foreach (var item in keys)
                        {
                            if (item?.ToString() is { Length: 64 } hash &&
                                executor.ResolveVersion(directory, hash, ctx.RequestAborted) is not null)
                            {
                                visible.Add((JsonNode)hash);
                            }
                        }
                        await FileApi.Json(new JsonObject { ["keys"] = visible }).ExecuteAsync(ctx);
                        return;
                    }
                    if (req.Headers.TryGetValue("X-MistyBerry-Source-Preview", out var key))
                    {
                        var parts = key.ToString().Split('-');
                        var media = parts.Length is 2 or 3
                            ? executor.MediaPart(directory, parts[0], parts[1], ctx.RequestAborted, parts.Length == 3 && parts[2] == "extended")
                            : Results.Bytes(executor.Preview(directory, key.ToString(), ctx.RequestAborted));
                        ctx.Response.Headers.CacheControl = "no-store";
                        ctx.Response.Headers.XContentTypeOptions = "nosniff";
                        await media.ExecuteAsync(ctx);
                        return;
                    }
                    var grant = req.Headers["X-MistyBerry-Source-Generation"].ToString();
                    var cursor = req.Headers["X-MistyBerry-Source-Cursor"].ToString();
                    if (cursor.StartsWith('p'))
                    {
                        var page = executor.ContinuePage(directory, grant, cursor, ctx.RequestAborted);
                        await FileApi.Json(page).ExecuteAsync(ctx);
                        return;
                    }
                    var data = executor.SourceSnapshot(directory, ctx.RequestAborted);
                    var volume = data["volume"]?.ToString();
                    if (!string.IsNullOrEmpty(cursor))
                    {
                        using var index = new FileIndex(caller.AccountId, LinuxAccounts.Home(caller), executor, false);
                        data = index.Changes(grant, cursor, data["files"]!.AsArray(), ctx.RequestAborted);
                    }
                    await FileApi.Json(HostLocalFileExecutor.FirstPage(grant, data, volume)).ExecuteAsync(ctx);
                    return;
                }
                var api = new FileApi(caller, req, body, english);
                if (action is "media/{ticket}" or "download/{ticket}")
                {
                    ctx.Response.Headers.XContentTypeOptions = "nosniff";
                    ctx.Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
                    ctx.Response.Headers.CacheControl = "private, no-store";
                }
                var result = await api.Dispatch(action, raw ? req.Body : null, ctx.RequestAborted);
                await result.ExecuteAsync(ctx);
            }
            finally
            {
                HostLocalFileExecutor.ActivePrivacyExclusions.Value = previousExclusions;
            }
        }
        catch (Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
        {
            var (status, code, zh, en) = ex switch
            {
                MistyBerrySdkException or HttpRequestException when action is "libraries" or "libraries/{id}" or "library-reviews/{id}" or "library-recovery" =>
                    (503, "library_unavailable", "无法访问文件库", "File library unavailable"),
                FileFault f => (f.StatusCode, f.ErrorCode, f.Message, f.ErrorCode switch
                {
                    "library_changed" => "Library changed. Refresh and retry",
                    "library_unavailable" => "File library unavailable",
                    "sudo_elevation_required" => "Sudo elevation required",
                    "file_privacy_excluded" => "Path excluded by privacy blind-zone",
                    "file_changed" => "File changed. Refresh and retry",
                    "file_exists" => "Target already exists",
                    "file_missing" or "not_found" => "Item not found",
                    "upload_incomplete" => "Missing upload parts",
                    _ => f.StatusCode == 403 ? "Access denied" : "File operation failed (" + f.ErrorCode + ")"
                }),
                UnauthorizedAccessException => (403, "access_denied", "拒绝访问", "Access denied"),
                FileNotFoundException or DirectoryNotFoundException => (404, "file_missing", "文件不存在", "File not found"),
                InvalidDataException or EndOfStreamException or JsonException or FormatException or ArgumentException
                    or OverflowException or BadHttpRequestException => (400, "file_invalid", "请求参数或数据无效", "Invalid input"),
                IOException => (409, "file_conflict", "文件操作冲突", "File operation conflict"),
                _ => (500, "file_failed", "文件操作失败", "File operation failed")
            };
            if (status == 500)
            {
                ctx.RequestServices.GetRequiredService<ILogger<FileApi>>().LogError(ex, "文件操作失败 {Action}", action);
            }
            ctx.Response.StatusCode = status;
            await ctx.Response.WriteAsJsonAsync(new MistyBerrySdkErrorResponse(code, english ? en : zh),
                MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
        }
    }
}

/// <summary>
/// 文件接口编译期序列化元数据
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(JsonArray))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(HostFileEntryItem[]))]
[JsonSerializable(typeof(LibraryRoot[]))]
[JsonSerializable(typeof(HostFileOperationResponse))]
internal partial class FilesJson : JsonSerializerContext;
