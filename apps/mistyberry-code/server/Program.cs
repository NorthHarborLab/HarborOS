using MistyBerry.AppSdk;
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MistyBerry.Code.Server;

/// <summary>
/// MistyBerry Code 独立全栈软件后端入口 (对接共享工作区, 文件锁, 全文检索, 解决方案, Git, LSP/DAP 调试与运行流)
/// </summary>
internal static class Program
{
    /// <summary>
    /// 依据网关转发的语言偏好选择用户提示, 机器错误码保持不变
    /// </summary>
    /// <param name="ctx">当前独立应用的请求上下文</param>
    /// <param name="zh">默认中文提示</param>
    /// <param name="en">英文提示</param>
    /// <returns>与首选语言匹配的错误消息</returns>
    internal static string Localize(HttpContext ctx, string zh, string en)
    {
        var choices = ctx.Request.GetTypedHeaders().AcceptLanguage;
        if (choices is null)
        {
            return zh;
        }

        // 保留等权语言的原始顺序, 忽略显式拒绝或当前软件不支持的区域
        foreach (var choice in choices.Where(item => item.Quality is null or > 0)
                     .OrderByDescending(item => item.Quality ?? 1))
        {
            var language = choice.Value.ToString().Split('-')[0];
            if (language.Equals("en", StringComparison.OrdinalIgnoreCase))
            {
                return en;
            }

            if (language.Equals("zh", StringComparison.OrdinalIgnoreCase))
            {
                return zh;
            }
        }

        return zh;
    }

    /// <summary>
    /// 启动 Unix 域套接字或本地回环开发后端并注册编辑器全部路由
    /// </summary>
    /// <param name="args">启动参数</param>
    public static void Main(string[] args)
    {
        var json = CodeJsonContext.Default;
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppSocket)))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppDataDir));
            ArgumentException.ThrowIfNullOrWhiteSpace(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvInstanceToken));
        }

        builder.AddMistyBerryApp(json);
        var runTargets = new RunTargetService();

        using var app = builder.Build();
        var sdk = app.Services.GetRequiredService<IMistyBerryKernelSdkClient>();
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(25),
        });
        // 网关提取身份, 在进入任何路由前用原有的双语错误契约拒绝匿名请求
        app.UseMistyBerryGateway(new MistyBerryGatewayOptions { EnableWebSockets = false, RequireCallerByDefault = false });
        app.Use(async (ctx, next) =>
        {
            if (ctx.Features.Get<MistyBerryCallerIdentity>() is null)
            {
                await Results.Json(new CodeErrorDto("caller_required", Localize(ctx, "请从桌面打开 MistyBerry Code", "Open MistyBerry Code from the desktop")), json.CodeErrorDto, statusCode: 401).ExecuteAsync(ctx);
                return;
            }

            try
            {
                await next(ctx);
            }
            catch (MistyBerrySdkException ex)
            {
                await Results.Json(new CodeErrorDto(ex.ErrorCode, Localize(ctx, "应用操作失败, 请检查授权和连接", "Application operation failed")), json.CodeErrorDto, statusCode: ex.StatusCode).ExecuteAsync(ctx);
            }
            catch (ArgumentException)
            {
                await Results.Json(new CodeErrorDto("invalid_request", Localize(ctx, "请求参数无效", "Invalid request")), json.CodeErrorDto, statusCode: 400).ExecuteAsync(ctx);
            }
            catch (FileNotFoundException)
            {
                await Results.Json(new CodeErrorDto("not_found", Localize(ctx, "未找到请求的文件", "Requested file not found")), json.CodeErrorDto, statusCode: 404).ExecuteAsync(ctx);
            }
            catch (InvalidOperationException)
            {
                await Results.Json(new CodeErrorDto("operation_failed", Localize(ctx, "操作失败, 请刷新后重试", "Operation failed")), json.CodeErrorDto, statusCode: 409).ExecuteAsync(ctx);
            }
        });

        async Task<MistyBerrySdkSharedWorkspace> EnsureWorkspaceAsync(string rootPath, CancellationToken ct)
        {
            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
            var existing = (await sdk.ListSharedWorkspacesAsync(ct).ConfigureAwait(false)).Items
                .FirstOrDefault(w => string.Equals(w.RootPath, normalized, StringComparison.Ordinal));
            if (existing is not null)
            {
                return existing;
            }

            return await sdk.RegisterSharedWorkspaceAsync(new MistyBerrySdkSharedWorkspaceRegisterRequest(normalized, Path.GetFileName(normalized)), ct).ConfigureAwait(false);
        }

        async Task<MistyBerrySdkSharedWorkspace?> FindWorkspaceAsync(string workspaceId, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(workspaceId))
            {
                return null;
            }

            var list = await sdk.ListSharedWorkspacesAsync(ct).ConfigureAwait(false);
            return list.Items.FirstOrDefault(w => w.Id == workspaceId || w.RootPath == workspaceId);
        }

        async Task<MistyBerrySdkSharedWorkspace> RequireWorkspaceAsync(string workspaceId, CancellationToken ct)
        {
            var ws = await FindWorkspaceAsync(workspaceId, ct).ConfigureAwait(false);
            if (ws is not null)
            {
                return ws;
            }

            if (Path.IsPathFullyQualified(workspaceId) && Directory.Exists(workspaceId))
            {
                return await EnsureWorkspaceAsync(workspaceId, ct).ConfigureAwait(false);
            }

            throw new ArgumentException("工作区不存在");
        }

        async Task<(MistyBerrySdkSharedWorkspace? Workspace, string Path)> ResolveGitFileAsync(HttpContext ctx)
        {
            var query = ctx.Request.Query;
            var path = query["path"].ToString();
            var safePath = GitService.ValidateRelativeGitPath(string.IsNullOrWhiteSpace(path) ? query["relativePath"].ToString() : path);
            var workspaceId = query["workspaceId"].ToString();
            var rootPath = query["rootPath"].ToString();
            var ct = ctx.RequestAborted;
            if (!string.IsNullOrWhiteSpace(workspaceId))
            {
                var matched = await FindWorkspaceAsync(workspaceId, ct).ConfigureAwait(false);
                if (matched is not null)
                {
                    return (matched, safePath);
                }

                if (Path.IsPathFullyQualified(workspaceId) && Directory.Exists(workspaceId))
                {
                    rootPath = workspaceId;
                }
            }

            if (!string.IsNullOrWhiteSpace(rootPath))
            {
                if (!Path.IsPathFullyQualified(rootPath))
                {
                    throw new ArgumentException("工作区根路径必须为绝对路径");
                }

                if (Directory.Exists(rootPath))
                {
                    return (await EnsureWorkspaceAsync(rootPath, ct).ConfigureAwait(false), safePath);
                }
            }

            return (null, safePath);
        }

        app.MapGet("/status", (RequestDelegate)(async ctx =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var list = await sdk.ListSharedWorkspacesAsync(ctx.RequestAborted);
            await Results.Json(new CodeStatusResponse(caller.Username, Environment.ProcessId, list.Items.Count), json.CodeStatusResponse).ExecuteAsync(ctx);
        }));

        app.MapGet("/libraries/development/roots", (RequestDelegate)(async ctx =>
        {
            var caller = ctx.GetMistyBerryCaller();
            if (caller.AccountId <= 0 || !ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderTraceId))
            {
                ctx.Response.StatusCode = 403;
                return;
            }

            ctx.Response.Headers.CacheControl = "no-store";
            var owner = caller.AccountId.ToString(CultureInfo.InvariantCulture);
            var list = await sdk.ListSharedWorkspacesAsync(ctx.RequestAborted).ConfigureAwait(false);
            var roots = new JsonArray();
            foreach (var workspace in list.Items)
            {
                if (workspace.OwnerAccountId == owner)
                {
                    roots.Add((JsonNode)new JsonObject { ["id"] = workspace.Id, ["root"] = workspace.RootPath });
                }
            }

            await Results.Json(roots, json.JsonArray).ExecuteAsync(ctx);
        }));

        app.MapGet("/workspaces", (RequestDelegate)(async ctx =>
        {
            var list = await sdk.ListSharedWorkspacesAsync(ctx.RequestAborted);
            var items = new List<CodeWorkspaceItemDto>(list.Items.Count);
            foreach (var ws in list.Items)
            {
                var branch = await GitService.TryGetCurrentBranchAsync(ws.RootPath, ctx.RequestAborted);
                items.Add(new CodeWorkspaceItemDto(ws.Id, ws.Name, ws.Id, ws.Name, ws.RootPath, branch, true));
            }

            await Results.Json(new CodeWorkspaceListDto(true, items.ToArray(), items.Count), json.CodeWorkspaceListDto).ExecuteAsync(ctx);
        }));

        app.MapDelete("/workspaces", (RequestDelegate)(async ctx =>
        {
            var target = ctx.Request.Query["workspaceId"].ToString();
            if (string.IsNullOrWhiteSpace(target))
            {
                target = ctx.Request.Query["rootPath"].ToString();
            }

            if (string.IsNullOrWhiteSpace(target))
            {
                throw new ArgumentException("缺少工作区标识或路径");
            }

            var result = await WorkspaceFileService.DeleteWorkspaceAsync(sdk, target, ctx.RequestAborted);
            await TryAuditAsync(sdk, "workspace.delete", result.RootPath, ctx.RequestAborted);
            await Results.Json(result, json.CodeDeleteWorkspaceResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/projects", (RequestDelegate)(async ctx =>
        {
            var list = await sdk.ListSharedWorkspacesAsync(ctx.RequestAborted);
            var items = list.Items.Select(w => new CodeWorkspaceItemDto(w.Id, w.Name, w.Id, w.Name, w.RootPath, null, true)).ToArray();
            await Results.Json(new CodeWorkspaceListDto(true, items, items.Length), json.CodeWorkspaceListDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/inspect", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeInspectRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("路径为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            var branch = await GitService.TryGetCurrentBranchAsync(ws.RootPath, ctx.RequestAborted);
            var result = new CodeInspectResultDto(ws.RootPath, ws.Name, branch is not null, branch, true, ws.Id, ws.Id);
            await Results.Json(result, json.CodeInspectResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/tree", (RequestDelegate)(async ctx =>
        {
            var rootPath = ctx.Request.Query["rootPath"].ToString();
            var relPath = ctx.Request.Query["relativePath"].ToString();
            var showHidden = string.Equals(ctx.Request.Query["includeIgnored"], "true", StringComparison.OrdinalIgnoreCase);
            var ws = await EnsureWorkspaceAsync(rootPath, ctx.RequestAborted);
            var tree = await sdk.GetSharedWorkspaceTreeAsync(ws.Id, relPath, showHidden, ctx.RequestAborted);
            var branch = string.IsNullOrEmpty(relPath) ? await GitService.TryGetCurrentBranchAsync(ws.RootPath, ctx.RequestAborted) : null;
            var (gitStatuses, gitIgnored) = await GitService.GetTreeGitMetadataAsync(ws.RootPath, relPath, ctx.RequestAborted);
            var entries = tree.Items.Select(item =>
            {
                var normalized = item.RelativePath.Replace('\\', '/').TrimEnd('/');
                var isIgnored = item.Name.StartsWith('.') || IsGitIgnoredPath(normalized, gitIgnored);
                var gitStatus = isIgnored
                    ? null
                    : (gitStatuses.TryGetValue(normalized, out var badge) ? badge : null);
                return new CodeTreeEntryDto(
                    item.Name,
                    item.RelativePath,
                    item.IsDirectory ? "directory" : "file",
                    item.SizeBytes,
                    DateTimeOffset.FromUnixTimeMilliseconds(item.ModifiedAtMs).ToString("O", CultureInfo.InvariantCulture),
                    gitStatus,
                    isIgnored,
                    item.IsDirectory);
            }).ToArray();
            await Results.Json(new CodeTreeResultDto(ws.RootPath, tree.RelativePath, branch, entries), json.CodeTreeResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/file", (RequestDelegate)(async ctx =>
        {
            var rootPath = ctx.Request.Query["rootPath"].ToString();
            var relPath = ctx.Request.Query["relativePath"].ToString();
            var ws = await EnsureWorkspaceAsync(rootPath, ctx.RequestAborted);
            var file = await sdk.ReadSharedWorkspaceFileAsync(ws.Id, relPath, ctx.RequestAborted);
            var gitStatus = await GitService.GetFileGitStatusAsync(ws.RootPath, file.RelativePath, ctx.RequestAborted);
            var lineEnding = file.Content.Contains("\r\n", StringComparison.Ordinal) ? "crlf" : "lf";
            var lockedByOther = file.Lock is not null && file.Lock.HolderAppId != "mistyberry-code";
            await Results.Json(new CodeFileDto(
                ws.RootPath,
                file.RelativePath,
                Path.GetFileName(file.RelativePath),
                DetectLanguage(file.RelativePath),
                file.IsBinary ? string.Empty : file.Content,
                file.Etag,
                lineEnding,
                file.SizeBytes,
                file.IsBinary,
                false,
                lockedByOther,
                gitStatus,
                DateTimeOffset.FromUnixTimeMilliseconds(file.ModifiedAtMs).ToString("O", CultureInfo.InvariantCulture)), json.CodeFileDto).ExecuteAsync(ctx);
        }));

        app.MapPut("/file", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeWriteFileRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("写入参数为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            var content = input.LineEnding == "crlf"
                ? input.Content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal)
                : input.Content;
            var written = await sdk.WriteSharedWorkspaceFileAsync(
                ws.Id,
                new MistyBerrySdkSharedWorkspaceWriteRequest(input.RelativePath, content, input.ExpectedEtag, CreateParents: true),
                ctx.RequestAborted);
            await TryAuditAsync(sdk, "file.write", $"{ws.Name}/{written.RelativePath}", ctx.RequestAborted);
            await Results.Json(new CodeWriteFileResultDto(
                written.RelativePath,
                written.Etag,
                written.SizeBytes,
                DateTimeOffset.FromUnixTimeMilliseconds(written.ModifiedAtMs).ToString("O", CultureInfo.InvariantCulture)), json.CodeWriteFileResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/diff", (RequestDelegate)(async ctx =>
        {
            var rootPath = ctx.Request.Query["rootPath"].ToString();
            var relPath = ctx.Request.Query["relativePath"].ToString();
            var ws = await EnsureWorkspaceAsync(rootPath, ctx.RequestAborted);
            var file = await sdk.ReadSharedWorkspaceFileAsync(ws.Id, relPath, ctx.RequestAborted);
            var head = await HostProcessRunner.RunAsync("git", ["show", $"HEAD:{relPath}"], ws.RootPath, TimeSpan.FromSeconds(10), ct: ctx.RequestAborted);
            await Results.Json(new CodeFileDiffDto(
                relPath,
                DetectLanguage(relPath),
                head.ExitCode == 0,
                head.ExitCode == 0 ? head.Stdout : string.Empty,
                file.IsBinary ? string.Empty : file.Content,
                file.Etag), json.CodeFileDiffDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/entries/create", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeCreateEntryRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("创建请求为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            if (input.Kind == "directory")
            {
                await sdk.MutateSharedWorkspaceEntryAsync(ws.Id, new MistyBerrySdkSharedWorkspaceEntryRequest("mkdir", input.RelativePath), ctx.RequestAborted);
            }
            else
            {
                await sdk.WriteSharedWorkspaceFileAsync(ws.Id, new MistyBerrySdkSharedWorkspaceWriteRequest(input.RelativePath, input.InitialContent ?? string.Empty, CreateParents: true), ctx.RequestAborted);
            }

            await Results.Json(new CodeEntryMutationDto(input.RelativePath, input.Kind), json.CodeEntryMutationDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/entries/rename", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeRenameEntryRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("重命名请求为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            await sdk.MutateSharedWorkspaceEntryAsync(ws.Id, new MistyBerrySdkSharedWorkspaceEntryRequest("rename", input.FromRelativePath, input.ToRelativePath), ctx.RequestAborted);
            await Results.Json(new CodeEntryMutationDto(input.ToRelativePath, "file"), json.CodeEntryMutationDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/entries/delete", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeDeleteEntryRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("删除请求为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            await sdk.MutateSharedWorkspaceEntryAsync(ws.Id, new MistyBerrySdkSharedWorkspaceEntryRequest("delete", input.RelativePath), ctx.RequestAborted);
            await Results.Json(new CodeDeleteResultDto(true, input.RelativePath), json.CodeDeleteResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/upload", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeUploadFileRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("上传请求为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            var result = await WorkspaceFileService.UploadFileAsync(sdk, ws, input, ctx.RequestAborted);
            await Results.Json(result, json.CodeUploadFileResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/copy-from-host", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeCopyFromHostRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("复制请求为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            var result = await WorkspaceFileService.CopyFromHostAsync(sdk, ws, input, ctx.RequestAborted);
            await Results.Json(result, json.CodeCopyFromHostResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/search", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeSearchRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("搜索参数为空");
            var watch = Stopwatch.StartNew();
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            var res = await sdk.SearchSharedWorkspaceAsync(ws.Id, new MistyBerrySdkSharedWorkspaceSearchRequest(input.Query, input.IsRegex, input.CaseSensitive, MaxMatches: Math.Clamp(input.MaxResults, 1, 500)), ctx.RequestAborted);
            var groups = res.Matches.GroupBy(m => m.RelativePath, StringComparer.Ordinal)
                .Select(g => new CodeSearchFileMatchDto(
                    g.Key,
                    DetectLanguage(g.Key),
                    g.Select(m => new CodeSearchLineMatchDto(m.Line, m.Column, Math.Max(1, input.Query.Length), m.Preview)).ToArray()))
                .ToArray();
            await Results.Json(new CodeSearchResultDto(input.Query, groups.Length, res.Matches.Count, res.Truncated, watch.ElapsedMilliseconds, groups), json.CodeSearchResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/replace", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeReplaceRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("替换参数为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            var targets = input.RelativePaths ?? (await sdk.SearchSharedWorkspaceAsync(ws.Id, new MistyBerrySdkSharedWorkspaceSearchRequest(input.Query, false, input.CaseSensitive, MaxMatches: 300), ctx.RequestAborted))
                .Matches.Select(m => m.RelativePath).Distinct(StringComparer.Ordinal).ToArray();
            var modified = new List<string>();
            var totalCount = 0;
            var cmp = input.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            foreach (var rel in targets)
            {
                var lockInfo = await sdk.LockSharedWorkspaceFileAsync(ws.Id, new MistyBerrySdkWorkspaceLockRequest("acquire", rel, "mistyberry-code-replace", TtlSeconds: 30), ctx.RequestAborted);
                try
                {
                    var file = await sdk.ReadSharedWorkspaceFileAsync(ws.Id, rel, ctx.RequestAborted);
                    if (file.IsBinary)
                    {
                        continue;
                    }

                    var replaced = file.Content.Replace(input.Query, input.Replacement, cmp);
                    if (!string.Equals(replaced, file.Content, StringComparison.Ordinal))
                    {
                        await sdk.WriteSharedWorkspaceFileAsync(ws.Id, new MistyBerrySdkSharedWorkspaceWriteRequest(rel, replaced, file.Etag, lockInfo.LockToken), ctx.RequestAborted);
                        modified.Add(rel);
                        totalCount++;
                    }
                }
                finally
                {
                    await sdk.ReleaseSharedWorkspaceFileLockAsync(ws.Id, rel, lockInfo.LockToken, ctx.RequestAborted);
                }
            }

            await Results.Json(new CodeReplaceResultDto(modified.Count, totalCount, modified.ToArray()), json.CodeReplaceResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/engines", (RequestDelegate)(async ctx =>
        {
            var wsId = ctx.Request.Query["workspaceId"].ToString();
            var engine = ctx.Request.Query["engine"].ToString();
            var refresh = string.Equals(ctx.Request.Query["refresh"], "true", StringComparison.OrdinalIgnoreCase);

            var cli = (await sdk.ListAiCliEnginesAsync(refresh, ctx.RequestAborted)).Items;
            var models = (await sdk.ListAiModelsAsync(ctx.RequestAborted)).Items;

            if (engine is "agy" or "codex")
            {
                var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted);
                var discovered = await sdk.DiscoverAiCliEngineAsync(new(engine, ws?.RootPath, refresh), ctx.RequestAborted);
                var cat = new JsonObject
                {
                    ["engine"] = discovered.Engine,
                    ["protocol"] = discovered.Protocol,
                    ["accountType"] = discovered.AccountType,
                    ["loginRequired"] = discovered.LoginRequired,
                    ["modes"] = new JsonArray(discovered.Modes.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
                    ["commands"] = new JsonArray(discovered.Commands.Select(c => (JsonNode)new JsonObject
                    {
                        ["name"] = c.Name,
                        ["description"] = c.Description,
                        ["inputHint"] = c.InputHint,
                        ["scope"] = c.Scope,
                    }).ToArray()),
                    ["quotas"] = new JsonArray(discovered.Quotas.Select(q => (JsonNode)new JsonObject
                    {
                        ["label"] = q.Label,
                        ["remainingPercent"] = q.RemainingPercent,
                        ["resetsAt"] = q.ResetsAt,
                    }).ToArray()),
                    ["warnings"] = new JsonArray(discovered.Warnings.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
                    ["capturedAt"] = discovered.CapturedAt,
                    ["models"] = new JsonArray(discovered.Models.Select(m => (JsonNode)new JsonObject
                    {
                        ["id"] = m.Id,
                        ["name"] = m.DisplayName,
                        ["isDefault"] = m.IsDefault,
                        ["efforts"] = new JsonArray(m.Efforts.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
                        ["defaultEffort"] = m.DefaultEffort,
                        ["inputs"] = new JsonArray(m.InputModalities.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
                        ["serviceTiers"] = new JsonArray(m.ServiceTiers.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
                    }).ToArray()),
                };
                await Results.Json(cat, json.JsonObject).ExecuteAsync(ctx);
                return;
            }

            if (engine == "custom")
            {
                var cat = new JsonObject
                {
                    ["engine"] = "custom",
                    ["protocol"] = "mistyberry-ai",
                    ["accountType"] = null,
                    ["modes"] = new JsonArray("plan", "accept-edits"),
                    ["commands"] = new JsonArray(),
                    ["quotas"] = new JsonArray(),
                    ["warnings"] = models.Count > 0 ? new JsonArray() : new JsonArray("engine_unavailable"),
                    ["capturedAt"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                    ["models"] = new JsonArray(models.Select(m => (JsonNode)new JsonObject
                    {
                        ["id"] = m.LogicalName,
                        ["name"] = m.LogicalName,
                        ["isDefault"] = m.IsDefault,
                        ["efforts"] = new JsonArray(),
                        ["defaultEffort"] = null,
                        ["inputs"] = new JsonArray("text"),
                        ["serviceTiers"] = new JsonArray(),
                    }).ToArray()),
                };
                await Results.Json(cat, json.JsonObject).ExecuteAsync(ctx);
                return;
            }

            var list = new JsonArray();
            foreach (var item in cli)
            {
                list.Add((JsonNode)new JsonObject
                {
                    ["engine"] = item.Engine,
                    ["available"] = item.Available,
                    ["displayName"] = item.DisplayName,
                    ["version"] = item.Version,
                    ["executablePath"] = item.ExecutablePath,
                });
            }

            await Results.Json(new JsonObject
            {
                ["engines"] = list,
                ["hostAgentConnected"] = cli.Count > 0,
            }, json.JsonObject).ExecuteAsync(ctx);
        }));

        app.MapGet("/git/status", (RequestDelegate)(async ctx =>
        {
            var wsId = ctx.Request.Query["workspaceId"].ToString();
            var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted);
            if (ws is null)
            {
                await Results.Json(new CodeGitStatusDto(null, null, false, null, null, null, null, 0, 0, 0, true, []), json.CodeGitStatusDto).ExecuteAsync(ctx);
                return;
            }

            await Results.Json(await GitService.GetStatusAsync(ws.Id, ws.RootPath, ctx.RequestAborted), json.CodeGitStatusDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/git/diff", (RequestDelegate)(async ctx =>
        {
            var wsId = ctx.Request.Query["workspaceId"].ToString();
            var path = ctx.Request.Query["path"].ToString();
            var staged = string.Equals(ctx.Request.Query["staged"], "true", StringComparison.OrdinalIgnoreCase);
            var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted);
            if (ws is null)
            {
                await Results.Json(new CodeGitDiffDto(null, string.IsNullOrWhiteSpace(path) ? null : path, staged, string.Empty, false), json.CodeGitDiffDto).ExecuteAsync(ctx);
                return;
            }

            await Results.Json(await GitService.GetDiffAsync(ws.Id, ws.RootPath, path, staged, ctx.RequestAborted), json.CodeGitDiffDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/git/blame", (RequestDelegate)(async ctx =>
        {
            var (ws, safePath) = await ResolveGitFileAsync(ctx);
            if (ws is null)
            {
                await Results.Json(new CodeGitBlameResultDto(safePath, false, []), json.CodeGitBlameResultDto).ExecuteAsync(ctx);
                return;
            }

            await Results.Json(await GitService.GetBlameAsync(ws.RootPath, safePath, ctx.RequestAborted), json.CodeGitBlameResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/git/head-content", (RequestDelegate)(async ctx =>
        {
            var (ws, safePath) = await ResolveGitFileAsync(ctx);
            if (ws is null)
            {
                await Results.Json(new CodeGitHeadContentDto(safePath, false, false, string.Empty), json.CodeGitHeadContentDto).ExecuteAsync(ctx);
                return;
            }

            await Results.Json(await GitService.GetHeadContentAsync(ws.RootPath, safePath, ctx.RequestAborted), json.CodeGitHeadContentDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/stage", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var res = await GitService.StageAsync(ws.Id, ws.RootPath, GetBoolProperty(inp, "unstage"), GetBoolProperty(inp, "all"), GetStringArrayProperty(inp, "paths"), ctx.RequestAborted);
            await Results.Json(res, json.CodeGitStatusDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/discard", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var res = await GitService.DiscardAsync(ws.Id, ws.RootPath, GetBoolProperty(inp, "all"), GetBoolProperty(inp, "includeUntracked"), GetStringArrayProperty(inp, "paths"), ctx.RequestAborted);
            await Results.Json(res, json.CodeGitStatusDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/commit", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var res = await GitService.CommitAsync(ws.Id, ws.RootPath, GetStringProperty(inp, "message"), GetBoolProperty(inp, "stageAll"), ctx.RequestAborted);
            await TryAuditAsync(sdk, "git.commit", $"{ws.Name}@{res.CommitSha}", ctx.RequestAborted);
            await Results.Json(res, json.CodeGitCommitResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/commit-draft", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var engine = GetStringProperty(inp, "engine");
            var model = GetStringProperty(inp, "model");
            var prompt = GetStringProperty(inp, "prompt");
            if (string.IsNullOrWhiteSpace(prompt))
            {
                throw new ArgumentException("提交草稿提示词为空");
            }

            if (engine == "custom")
            {
                var reply = await sdk.ChatCompletionAsync(
                    new MistyBerrySdkAiChatRequest(Prompt: prompt, ModelLogicalName: string.IsNullOrWhiteSpace(model) ? null : model),
                    ctx.RequestAborted);
                await Results.Json(new CodeCommitDraftResultDto(engine, reply.ModelLogicalName, reply.Reply.Trim('\r', '\n')), json.CodeCommitDraftResultDto).ExecuteAsync(ctx);
                return;
            }

            var selectedEngine = engine is "agy" or "codex" ? engine : "codex";
            var completed = await sdk.CompleteAiCliTextAsync(
                new MistyBerrySdkAiCliCompleteRequest(selectedEngine, string.IsNullOrWhiteSpace(model) ? "default" : model, prompt, "mistyberry-code.commit-draft"),
                ctx.RequestAborted);
            await Results.Json(new CodeCommitDraftResultDto(completed.Engine, completed.Model, completed.Text), json.CodeCommitDraftResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/git/branches", (RequestDelegate)(async ctx =>
        {
            var wsId = ctx.Request.Query["workspaceId"].ToString();
            var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted);
            if (ws is null)
            {
                await Results.Json(new CodeGitBranchListDto(null, []), json.CodeGitBranchListDto).ExecuteAsync(ctx);
                return;
            }

            await Results.Json(await GitService.GetBranchesAsync(ws.RootPath, ctx.RequestAborted), json.CodeGitBranchListDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/log", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await FindWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            if (ws is null)
            {
                await Results.Json(new CodeGitLogResultDto(null, null, 0, 0, []), json.CodeGitLogResultDto).ExecuteAsync(ctx);
                return;
            }

            var limit = GetIntProperty(body.RootElement, "limit", 150);
            await Results.Json(await GitService.GetLogAsync(ws.RootPath, limit, ctx.RequestAborted), json.CodeGitLogResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/git/commit-detail", (RequestDelegate)(async ctx =>
        {
            var ws = await RequireWorkspaceAsync(ctx.Request.Query["workspaceId"].ToString(), ctx.RequestAborted);
            var sha = ctx.Request.Query["sha"].ToString();
            await Results.Json(await GitService.GetCommitDetailAsync(ws.RootPath, sha, ctx.RequestAborted), json.CodeGitCommitDetailDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/git/compare", (RequestDelegate)(async ctx =>
        {
            var ws = await RequireWorkspaceAsync(ctx.Request.Query["workspaceId"].ToString(), ctx.RequestAborted);
            var baseRef = ctx.Request.Query["baseRef"].ToString();
            var targetRef = ctx.Request.Query["targetRef"].ToString();
            if (string.IsNullOrWhiteSpace(targetRef))
            {
                targetRef = ctx.Request.Query["headRef"].ToString();
            }

            var limit = int.TryParse(ctx.Request.Query["limit"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : 120;
            await Results.Json(await GitService.CompareAsync(ws.RootPath, baseRef, targetRef, limit, ctx.RequestAborted), json.CodeGitCompareResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/checkout", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var branch = GetStringProperty(inp, "branch");
            var createNew = GetBoolProperty(inp, "createNew");
            var startPoint = GetOptionalStringProperty(inp, "startPoint");
            await Results.Json(await GitService.CheckoutAsync(ws.Id, ws.RootPath, branch, createNew, startPoint, ctx.RequestAborted), json.CodeGitStatusDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/branch/delete", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var res = await GitService.DeleteBranchAsync(
                ws.Id,
                ws.RootPath,
                GetStringProperty(inp, "branch"),
                GetBoolProperty(inp, "force"),
                GetBoolProperty(inp, "isRemote"),
                ctx.RequestAborted);
            await Results.Json(res, json.CodeGitBranchOperationResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/branch/rename", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var oldName = GetStringProperty(inp, "oldName");
            if (string.IsNullOrWhiteSpace(oldName))
            {
                oldName = GetStringProperty(inp, "branch");
            }

            var newName = GetStringProperty(inp, "newName");
            if (string.IsNullOrWhiteSpace(newName))
            {
                newName = GetStringProperty(inp, "targetName");
            }

            var res = await GitService.RenameBranchAsync(ws.Id, ws.RootPath, oldName, newName, ctx.RequestAborted);
            await Results.Json(res, json.CodeGitBranchOperationResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/branch/merge", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var branch = GetStringProperty(inp, "branch");
            if (string.IsNullOrWhiteSpace(branch))
            {
                branch = GetStringProperty(inp, "sourceBranch");
            }

            var res = await GitService.MergeBranchAsync(
                ws.Id,
                ws.RootPath,
                branch,
                GetBoolProperty(inp, "noFf"),
                GetBoolProperty(inp, "abort"),
                ctx.RequestAborted);
            await Results.Json(res, json.CodeGitBranchOperationResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/branch/rebase", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var onto = GetOptionalStringProperty(inp, "onto") ?? GetOptionalStringProperty(inp, "branch") ?? GetOptionalStringProperty(inp, "targetBranch");
            var res = await GitService.RebaseBranchAsync(
                ws.Id,
                ws.RootPath,
                onto,
                GetBoolProperty(inp, "abort"),
                GetBoolProperty(inp, "continue") || GetBoolProperty(inp, "continueRebase"),
                ctx.RequestAborted);
            await Results.Json(res, json.CodeGitBranchOperationResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/cherry-pick", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var sha = GetOptionalStringProperty(inp, "commitHash") ?? GetOptionalStringProperty(inp, "sha");
            var res = await GitService.CherryPickAsync(
                ws.Id,
                ws.RootPath,
                sha,
                GetBoolProperty(inp, "abort"),
                GetBoolProperty(inp, "continue") || GetBoolProperty(inp, "continuePick"),
                ctx.RequestAborted);
            await Results.Json(res, json.CodeGitBranchOperationResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/git/remotes", (RequestDelegate)(async ctx =>
        {
            var wsId = ctx.Request.Query["workspaceId"].ToString();
            var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted);
            if (ws is null)
            {
                await Results.Json(new CodeGitRemoteListDto([]), json.CodeGitRemoteListDto).ExecuteAsync(ctx);
                return;
            }

            await Results.Json(await GitService.GetRemotesAsync(ws.RootPath, ctx.RequestAborted), json.CodeGitRemoteListDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/remotes", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var url = GetStringProperty(inp, "fetchUrl");
            if (string.IsNullOrWhiteSpace(url))
            {
                url = GetStringProperty(inp, "url");
            }

            var res = await GitService.SaveRemoteAsync(
                ws.RootPath,
                GetStringProperty(inp, "name"),
                url,
                GetOptionalStringProperty(inp, "pushUrl"),
                ctx.RequestAborted);
            await Results.Json(res, json.CodeGitRemoteListDto).ExecuteAsync(ctx);
        }));

        app.MapDelete("/git/remotes", (RequestDelegate)(async ctx =>
        {
            var ws = await RequireWorkspaceAsync(ctx.Request.Query["workspaceId"].ToString(), ctx.RequestAborted);
            var name = ctx.Request.Query["name"].ToString();
            await Results.Json(await GitService.RemoveRemoteAsync(ws.RootPath, name, ctx.RequestAborted), json.CodeGitRemoteListDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/test-connection", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var remote = GetOptionalStringProperty(inp, "remote") ?? GetOptionalStringProperty(body.RootElement, "remote");
            await Results.Json(await GitService.TestConnectionAsync(ws.RootPath, remote, ctx.RequestAborted), json.CodeGitConnectionTestResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/fetch", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var remote = GetOptionalStringProperty(inp, "remote") ?? GetOptionalStringProperty(body.RootElement, "remote");
            var res = await GitService.FetchAsync(ws.Id, ws.RootPath, remote, GetBoolProperty(inp, "prune"), ctx.RequestAborted);
            await Results.Json(res, json.CodeGitSyncResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/pull", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var res = await GitService.PullAsync(
                ws.Id,
                ws.RootPath,
                GetOptionalStringProperty(inp, "remote"),
                GetOptionalStringProperty(inp, "branch"),
                GetBoolProperty(inp, "rebase"),
                ctx.RequestAborted);
            await Results.Json(res, json.CodeGitSyncResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/push", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var res = await GitService.PushAsync(
                ws.Id,
                ws.RootPath,
                GetOptionalStringProperty(inp, "remote"),
                GetOptionalStringProperty(inp, "branch"),
                GetBoolProperty(inp, "setUpstream"),
                GetBoolProperty(inp, "forceWithLease"),
                ctx.RequestAborted);
            await TryAuditAsync(sdk, "git.push", ws.Name, ctx.RequestAborted);
            await Results.Json(res, json.CodeGitSyncResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/git/stashes", (RequestDelegate)(async ctx =>
        {
            var ws = await FindWorkspaceAsync(ctx.Request.Query["workspaceId"].ToString(), ctx.RequestAborted);
            if (ws is null)
            {
                await Results.Json(new CodeGitStashListDto([]), json.CodeGitStashListDto).ExecuteAsync(ctx);
                return;
            }

            await Results.Json(await GitService.GetStashesAsync(ws.RootPath, ctx.RequestAborted), json.CodeGitStashListDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/stash/push", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var message = GetOptionalStringProperty(inp, "message") ?? GetOptionalStringProperty(body.RootElement, "message");
            await Results.Json(await GitService.StashPushAsync(ws.RootPath, message, GetBoolProperty(inp, "includeUntracked"), ctx.RequestAborted), json.CodeGitStashListDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/stash/apply", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var stashRef = GetOptionalStringProperty(inp, "stashRef") ?? GetOptionalStringProperty(inp, "ref") ?? GetOptionalStringProperty(body.RootElement, "ref");
            await Results.Json(await GitService.StashApplyAsync(ws.RootPath, stashRef, GetBoolProperty(inp, "pop"), ctx.RequestAborted), json.CodeGitStashListDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/stash/drop", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var ws = await RequireWorkspaceAsync(GetStringProperty(body.RootElement, "workspaceId"), ctx.RequestAborted);
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : body.RootElement;
            var stashRef = GetOptionalStringProperty(inp, "stashRef") ?? GetOptionalStringProperty(inp, "ref") ?? GetOptionalStringProperty(body.RootElement, "ref");
            await Results.Json(await GitService.StashDropAsync(ws.RootPath, stashRef, ctx.RequestAborted), json.CodeGitStashListDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/ssh/keys", (RequestDelegate)(async ctx =>
            await Results.Json(await GitService.ListSshKeysAsync(ctx.RequestAborted), json.CodeSshKeyListDto).ExecuteAsync(ctx)));

        app.MapPost("/ssh/keys", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var name = GetStringProperty(body.RootElement, "name");
            var comment = GetOptionalStringProperty(body.RootElement, "comment");
            var keyType = GetOptionalStringProperty(body.RootElement, "algorithm") ?? GetOptionalStringProperty(body.RootElement, "keyType");
            await Results.Json(await GitService.GenerateSshKeyAsync(name, comment, keyType, ctx.RequestAborted), json.CodeSshKeyItemDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/solution/inspect", (RequestDelegate)(async ctx =>
        {
            var ws = await EnsureWorkspaceAsync(ctx.Request.Query["rootPath"].ToString(), ctx.RequestAborted);
            await Results.Json(await SolutionService.InspectAsync(ws.RootPath, ctx.RequestAborted), json.CodeSolutionInspectResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/solution/build", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeSolutionBuildRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("构建参数为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            await Results.Json(await SolutionService.BuildAsync(input with { RootPath = ws.RootPath }, ctx.RequestAborted), json.CodeSolutionBuildResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/solution/test", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeSolutionTestRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("测试参数为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            await Results.Json(await SolutionService.TestAsync(input with { RootPath = ws.RootPath }, ctx.RequestAborted), json.CodeSolutionTestResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/solution/package", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeSolutionPackageRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("包管理参数为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            await Results.Json(await SolutionService.ManagePackageAsync(input with { RootPath = ws.RootPath }, ctx.RequestAborted), json.CodeSolutionMutationResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/solution/reference", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeSolutionReferenceRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("引用管理参数为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            await Results.Json(await SolutionService.ManageReferenceAsync(input with { RootPath = ws.RootPath }, ctx.RequestAborted), json.CodeSolutionMutationResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/run/targets", (RequestDelegate)(async ctx =>
        {
            var ws = await EnsureWorkspaceAsync(ctx.Request.Query["rootPath"].ToString(), ctx.RequestAborted);
            await Results.Json(await runTargets.DiscoverTargetsAsync(ws.RootPath, ctx.RequestAborted), json.CodeRunTargetListDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/run/sessions", (RequestDelegate)(async ctx =>
            await Results.Json(runTargets.ListSessions(), json.CodeRunSessionListDto).ExecuteAsync(ctx)));

        app.MapPost("/run/stop", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeRunStopRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("缺少会话标识");
            var stopped = await runTargets.StopSessionAsync(input.SessionId);
            await Results.Json(new JsonObject { ["stopped"] = stopped }, json.JsonObject).ExecuteAsync(ctx);
        }));

        app.MapGet("/run/ws", (RequestDelegate)(async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                await Results.Json(new CodeErrorDto("websocket_required", Localize(ctx, "需要 WebSocket 连接", "WebSocket connection required")), json.CodeErrorDto, statusCode: 400).ExecuteAsync(ctx);
                return;
            }

            var rootPath = ctx.Request.Query["rootPath"].ToString();
            var targetId = ctx.Request.Query["targetId"].ToString();
            var extraArgs = ctx.Request.Query["extraArgs"].ToString();
            var ws = await EnsureWorkspaceAsync(rootPath, ctx.RequestAborted);
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            await runTargets.RunAndStreamAsync(socket, ws.RootPath, targetId, string.IsNullOrWhiteSpace(extraArgs) ? null : extraArgs, ctx.RequestAborted);
        }));

        app.MapGet("/lsp/servers", (RequestDelegate)(async ctx =>
        {
            var rootPath = ctx.Request.Query["rootPath"].ToString();
            var ws = string.IsNullOrWhiteSpace(rootPath) ? null : await EnsureWorkspaceAsync(rootPath, ctx.RequestAborted);
            await Results.Json(LspGatewayService.ListServers(ws?.RootPath ?? HostProcessRunner.ResolveUserHome()), json.CodeLspServerListDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/lsp/ws", (RequestDelegate)(async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                await Results.Json(new CodeErrorDto("websocket_required", Localize(ctx, "需要 WebSocket 连接", "WebSocket connection required")), json.CodeErrorDto, statusCode: 400).ExecuteAsync(ctx);
                return;
            }

            var rootPath = ctx.Request.Query["rootPath"].ToString();
            var languageId = ctx.Request.Query["languageId"].ToString();
            var ws = await EnsureWorkspaceAsync(rootPath, ctx.RequestAborted);
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            await LspGatewayService.RelayAsync(socket, ws.RootPath, languageId, ctx.RequestAborted);
        }));

        app.MapGet("/dap/adapters", (RequestDelegate)(async ctx =>
        {
            var rootPath = ctx.Request.Query["rootPath"].ToString();
            var ws = string.IsNullOrWhiteSpace(rootPath) ? null : await EnsureWorkspaceAsync(rootPath, ctx.RequestAborted);
            await Results.Json(DapGatewayService.ListAdapters(ws?.RootPath ?? HostProcessRunner.ResolveUserHome()), json.CodeDapAdapterListDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/dap/prepare-dotnet", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodePrepareDotNetDebugRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("调试预构建参数为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            await Results.Json(await DapGatewayService.PrepareDotNetDebugTargetAsync(input with { RootPath = ws.RootPath }, ctx.RequestAborted), json.CodePrepareDotNetDebugResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/dap/ws", (RequestDelegate)(async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                await Results.Json(new CodeErrorDto("websocket_required", Localize(ctx, "需要 WebSocket 连接", "WebSocket connection required")), json.CodeErrorDto, statusCode: 400).ExecuteAsync(ctx);
                return;
            }

            var rootPath = ctx.Request.Query["rootPath"].ToString();
            var adapterId = ctx.Request.Query["adapterId"].ToString();
            var ws = await EnsureWorkspaceAsync(rootPath, ctx.RequestAborted);
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            await DapGatewayService.RelayAsync(socket, ws.RootPath, adapterId, ctx.RequestAborted);
        }));

        app.MapGet("/terminal/ws", (RequestDelegate)(async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                await Results.Json(new CodeErrorDto("websocket_required", Localize(ctx, "需要 WebSocket 连接", "WebSocket connection required")), json.CodeErrorDto, statusCode: 400).ExecuteAsync(ctx);
                return;
            }

            var root = ctx.Request.Query["root"].ToString();
            var cols = int.TryParse(ctx.Request.Query["cols"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCols)
                ? Math.Clamp(parsedCols, 20, 400)
                : 120;
            var rows = int.TryParse(ctx.Request.Query["rows"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedRows)
                ? Math.Clamp(parsedRows, 5, 200)
                : 32;
            var shell = File.Exists("/bin/bash") ? "/bin/bash" : "/bin/sh";
            var workDir = !string.IsNullOrWhiteSpace(root) && Directory.Exists(root) ? root : null;

            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            var pty = await sdk.OpenHostPtyAsync(
                new MistyBerrySdkHostPtyOpenRequest(shell, null, workDir, cols, rows, true),
                ctx.RequestAborted);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            var sendLock = new SemaphoreSlim(1, 1);

            async Task SendFrameAsync(CodeTerminalServerFrameDto frame, CancellationToken ct)
            {
                var payload = JsonSerializer.SerializeToUtf8Bytes(frame, json.CodeTerminalServerFrameDto);
                await sendLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if (ws.State == WebSocketState.Open)
                    {
                        await ws.SendAsync(payload, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                    }
                }
                finally
                {
                    sendLock.Release();
                }
            }

            try
            {
                await SendFrameAsync(new CodeTerminalServerFrameDto("ready"), linkedCts.Token);
                var outputPump = Task.Run(async () =>
                {
                    long cursor = 0;
                    while (!linkedCts.Token.IsCancellationRequested && ws.State == WebSocketState.Open)
                    {
                        var chunk = await sdk.ReadHostPtyOutputAsync(pty.SessionId, cursor, linkedCts.Token).ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(chunk.Data))
                        {
                            await SendFrameAsync(new CodeTerminalServerFrameDto("output", Data: chunk.Data), linkedCts.Token).ConfigureAwait(false);
                        }

                        cursor = chunk.NextOffset;
                        if (chunk.Exited)
                        {
                            await SendFrameAsync(new CodeTerminalServerFrameDto("exit", ExitCode: chunk.ExitCode), linkedCts.Token).ConfigureAwait(false);
                            break;
                        }

                        if (string.IsNullOrEmpty(chunk.Data))
                        {
                            await Task.Delay(35, linkedCts.Token).ConfigureAwait(false);
                        }
                    }
                }, linkedCts.Token);

                var inputPump = Task.Run(async () =>
                {
                    var buffer = new byte[16384];
                    using var frameStream = new MemoryStream();
                    while (!linkedCts.Token.IsCancellationRequested && ws.State == WebSocketState.Open)
                    {
                        frameStream.SetLength(0);
                        WebSocketReceiveResult received;
                        do
                        {
                            received = await ws.ReceiveAsync(buffer, linkedCts.Token).ConfigureAwait(false);
                            if (received.MessageType == WebSocketMessageType.Close)
                            {
                                return;
                            }

                            frameStream.Write(buffer, 0, received.Count);
                        }
                        while (!received.EndOfMessage);

                        if (received.MessageType != WebSocketMessageType.Text)
                        {
                            continue;
                        }

                        using var doc = JsonDocument.Parse(frameStream.ToArray());
                        var type = GetStringProperty(doc.RootElement, "type");
                        if (type == "input")
                        {
                            var data = GetStringProperty(doc.RootElement, "data");
                            if (!string.IsNullOrEmpty(data))
                            {
                                await sdk.WriteHostPtyInputAsync(pty.SessionId, data, linkedCts.Token).ConfigureAwait(false);
                            }
                        }
                        else if (type == "resize")
                        {
                            var nextCols = doc.RootElement.TryGetProperty("cols", out var cEl) && cEl.TryGetInt32(out var nc) ? Math.Clamp(nc, 20, 400) : cols;
                            var nextRows = doc.RootElement.TryGetProperty("rows", out var rEl) && rEl.TryGetInt32(out var nr) ? Math.Clamp(nr, 5, 200) : rows;
                            await sdk.ResizeHostPtyAsync(pty.SessionId, nextCols, nextRows, linkedCts.Token).ConfigureAwait(false);
                        }
                        else if (type == "ping")
                        {
                            var ts = doc.RootElement.TryGetProperty("timestamp", out var tEl) && tEl.TryGetInt64(out var parsedTs) ? parsedTs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                            await SendFrameAsync(new CodeTerminalServerFrameDto("pong", Timestamp: ts), linkedCts.Token).ConfigureAwait(false);
                        }
                    }
                }, linkedCts.Token);

                _ = await Task.WhenAny(outputPump, inputPump).ConfigureAwait(false);
                await linkedCts.CancelAsync().ConfigureAwait(false);
                await Task.WhenAll(outputPump, inputPump).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            catch (OperationCanceledException)
            {
            }
            catch (WebSocketException)
            {
            }
            catch (MistyBerrySdkException ex)
            {
                try
                {
                    await SendFrameAsync(new CodeTerminalServerFrameDto("error", Message: ex.Message), CancellationToken.None);
                }
                catch
                {
                }
            }
            finally
            {
                try
                {
                    await sdk.CloseHostPtyAsync(pty.SessionId, CancellationToken.None);
                }
                catch
                {
                }

                sendLock.Dispose();
            }
        }));

        app.Run();
    }

    /// <summary>
    /// 从 JSON 对象中安全提取字符串属性
    /// </summary>
    /// <param name="element">源 JSON 元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>字符串值或空串</returns>
    private static string GetStringProperty(JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    /// <summary>
    /// 从 JSON 对象中安全提取可选字符串属性
    /// </summary>
    /// <param name="element">源 JSON 元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>非空字符串或 null</returns>
    private static string? GetOptionalStringProperty(JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            var value = prop.GetString();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        return null;
    }

    /// <summary>
    /// 从 JSON 对象中安全提取布尔属性
    /// </summary>
    /// <param name="element">源 JSON 元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>布尔值</returns>
    private static bool GetBoolProperty(JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var prop))
        {
            if (prop.ValueKind == JsonValueKind.True)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 从 JSON 对象中安全提取整数属性
    /// </summary>
    /// <param name="element">源 JSON 元素</param>
    /// <param name="propertyName">属性名</param>
    /// <param name="defaultValue">默认值</param>
    /// <returns>整数值</returns>
    private static int GetIntProperty(JsonElement element, string propertyName, int defaultValue)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.Number &&
            prop.TryGetInt32(out var value))
        {
            return value;
        }

        return defaultValue;
    }

    /// <summary>
    /// 从 JSON 对象中安全提取字符串数组属性
    /// </summary>
    /// <param name="element">源 JSON 元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>非空字符串列表</returns>
    private static List<string> GetStringArrayProperty(JsonElement element, string propertyName)
    {
        var list = new List<string>();
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in prop.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var text = item.GetString();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        list.Add(text);
                    }
                }
            }
        }

        return list;
    }

    /// <summary>
    /// 根据扩展名映射 Monaco 语法语言标识
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <returns>语言标识符</returns>
    private static string DetectLanguage(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".ts" or ".tsx" or ".mts" or ".cts" => "typescript",
            ".js" or ".jsx" or ".mjs" or ".cjs" => "javascript",
            ".vue" or ".html" => "html",
            ".css" => "css",
            ".scss" => "scss",
            ".json" or ".jsonc" => "json",
            ".cs" => "csharp",
            ".md" => "markdown",
            ".yaml" or ".yml" => "yaml",
            ".xml" or ".csproj" or ".slnx" or ".props" => "xml",
            ".sql" => "sql",
            ".sh" => "shell",
            ".py" => "python",
            ".go" => "go",
            ".rs" => "rust",
            ".c" or ".h" => "c",
            ".cpp" or ".hpp" or ".cc" => "cpp",
            ".java" => "java",
            _ => "plaintext",
        };

    /// <summary>
    /// 判断给定相对路径本身或其任一祖先目录是否处于 Git 忽略集合内
    /// </summary>
    /// <param name="normalizedPath">使用正斜杠规范化的相对路径</param>
    /// <param name="ignoredPaths">Git 返回的忽略路径集合</param>
    /// <returns>是否被 Git 忽略</returns>
    private static bool IsGitIgnoredPath(string normalizedPath, HashSet<string> ignoredPaths)
    {
        if (ignoredPaths.Count == 0 || string.IsNullOrEmpty(normalizedPath))
        {
            return false;
        }

        if (ignoredPaths.Contains(normalizedPath))
        {
            return true;
        }

        var slash = normalizedPath.LastIndexOf('/');
        while (slash > 0)
        {
            var ancestor = normalizedPath[..slash];
            if (ignoredPaths.Contains(ancestor))
            {
                return true;
            }

            slash = ancestor.LastIndexOf('/');
        }

        return false;
    }

    /// <summary>
    /// 尽力写入系统审计记录
    /// </summary>
    /// <param name="sdk">内核 SDK 客户端抽象</param>
    /// <param name="action">操作名</param>
    /// <param name="target">目标描述</param>
    /// <param name="ct">取消信号</param>
    /// <returns>异步任务</returns>
    private static async Task TryAuditAsync(IMistyBerryKernelSdkClient sdk, string action, string target, CancellationToken ct)
    {
        try
        {
            await sdk.WriteAuditAsync(new MistyBerrySdkAuditWriteRequest("dev.editor", action, target, "success", "mistyberry-code"), ct).ConfigureAwait(false);
        }
        catch (MistyBerrySdkException)
        {
        }
    }
}
