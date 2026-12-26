using Harbor.AppSdk;
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Harbor.Code.Server;

/// <summary>
/// Harbor Code 独立全栈软件后端入口 (对接共享工作区, 协作文件锁, 搜索替换, Git, 解决方案探测与集成终端)
/// </summary>
internal static class Program
{
    /// <summary>
    /// Git 差异文本最大返回字节数
    /// </summary>
    private const int MaxDiffChars = 250000;

    /// <summary>
    /// 启动 Unix 域套接字后端并注册编辑器路由
    /// </summary>
    /// <param name="args">启动参数</param>
    public static void Main(string[] args)
    {
        var builder = HarborAppHost.CreateSlimSocketBuilder(args);
        var dataDir = Environment.GetEnvironmentVariable(HarborAppHost.EnvAppDataDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDir);
        Directory.CreateDirectory(dataDir);
        using var sdk = HarborKernelSdkClient.CreateFromEnvironment();
        var json = CodeJsonContext.Default;
        var sdkJson = HarborAppSdkJsonContext.Default;

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, json);
            options.SerializerOptions.TypeInfoResolverChain.Insert(1, sdkJson);
        });

        var app = builder.Build();
        app.UseWebSockets();
        app.Use(async (ctx, next) =>
        {
            try
            {
                ctx.Features.Set(HarborAppHost.RequireCaller(ctx));
            }
            catch (UnauthorizedAccessException)
            {
                await Results.Json(new CodeErrorDto("caller_required", "请从桌面打开 Harbor Code"), json.CodeErrorDto, statusCode: 401).ExecuteAsync(ctx);
                return;
            }

            try
            {
                await next(ctx);
            }
            catch (HarborSdkException ex)
            {
                await Results.Json(new CodeErrorDto(ex.ErrorCode, ex.Message), json.CodeErrorDto, statusCode: ex.StatusCode).ExecuteAsync(ctx);
            }
            catch (ArgumentException ex)
            {
                await Results.Json(new CodeErrorDto("invalid_request", ex.Message), json.CodeErrorDto, statusCode: 400).ExecuteAsync(ctx);
            }
        });

        async Task<HarborSdkSharedWorkspace> EnsureWorkspaceAsync(string rootPath, CancellationToken ct)
        {
            var normalized = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar);
            var existing = (await sdk.ListSharedWorkspacesAsync(ct).ConfigureAwait(false)).Items
                .FirstOrDefault(w => string.Equals(w.RootPath, normalized, StringComparison.Ordinal));
            if (existing is not null)
            {
                return existing;
            }

            return await sdk.RegisterSharedWorkspaceAsync(new HarborSdkSharedWorkspaceRegisterRequest(normalized, Path.GetFileName(normalized)), ct).ConfigureAwait(false);
        }

        async Task<HarborSdkSharedWorkspace?> FindWorkspaceAsync(string workspaceId, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(workspaceId))
            {
                return null;
            }

            var list = await sdk.ListSharedWorkspacesAsync(ct).ConfigureAwait(false);
            return list.Items.FirstOrDefault(w => w.Id == workspaceId || w.RootPath == workspaceId);
        }

        async Task<string?> TryGitBranchAsync(string rootPath, CancellationToken ct)
        {
            try
            {
                var res = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", ["rev-parse", "--abbrev-ref", "HEAD"], rootPath, 5, true), ct).ConfigureAwait(false);
                return res.ExitCode == 0 ? res.Stdout.Trim() : null;
            }
            catch (HarborSdkException)
            {
                return null;
            }
        }

        async Task<CodeGitStatusDto> ReadGitStatusAsync(HarborSdkSharedWorkspace? ws, CancellationToken ct)
        {
            if (ws is null)
            {
                return new CodeGitStatusDto(null, null, false, null, null, null, null, 0, 0, 0, true, []);
            }

            var branch = await TryGitBranchAsync(ws.RootPath, ct).ConfigureAwait(false);
            if (branch is null)
            {
                return new CodeGitStatusDto(ws.Id, ws.RootPath, false, null, null, null, null, 0, 0, 0, true, []);
            }

            var headRes = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", ["rev-parse", "HEAD"], ws.RootPath, 5, true), ct).ConfigureAwait(false);
            var headOid = headRes.ExitCode == 0 ? headRes.Stdout.Trim() : null;
            var res = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", ["status", "--porcelain=v1"], ws.RootPath, 10, true), ct).ConfigureAwait(false);
            var files = new List<CodeGitFileStatusDto>();
            foreach (var raw in res.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw.Length < 4)
                {
                    continue;
                }

                var indexCh = raw[0];
                var worktreeCh = raw[1];
                var pathPart = raw[3..].Trim();
                string? originalPath = null;
                var arrowIdx = pathPart.IndexOf(" -> ", StringComparison.Ordinal);
                if (arrowIdx >= 0)
                {
                    originalPath = pathPart[..arrowIdx].Trim();
                    pathPart = pathPart[(arrowIdx + 4)..].Trim();
                }

                var untracked = indexCh == '?' && worktreeCh == '?';
                var conflicted = indexCh == 'U' || worktreeCh == 'U' || (indexCh == 'A' && worktreeCh == 'A') || (indexCh == 'D' && worktreeCh == 'D');
                var staged = !untracked && indexCh != ' ';
                var unstaged = !untracked && worktreeCh != ' ';
                files.Add(new CodeGitFileStatusDto(
                    pathPart,
                    originalPath,
                    indexCh.ToString(),
                    worktreeCh.ToString(),
                    staged,
                    unstaged,
                    untracked,
                    conflicted));
            }

            return new CodeGitStatusDto(ws.Id, ws.RootPath, true, branch, branch, null, headOid, 0, 0, 0, files.Count == 0, files.ToArray());
        }

        app.MapGet("/status", (RequestDelegate)(async ctx =>
        {
            var caller = ctx.Features.Get<HarborCallerIdentity>()!;
            var list = await sdk.ListSharedWorkspacesAsync(ctx.RequestAborted);
            await Results.Json(new CodeStatusResponse(caller.Username, Environment.ProcessId, list.Items.Count), json.CodeStatusResponse).ExecuteAsync(ctx);
        }));

        app.MapGet("/workspaces", (RequestDelegate)(async ctx =>
        {
            var list = await sdk.ListSharedWorkspacesAsync(ctx.RequestAborted);
            var items = new List<CodeWorkspaceItemDto>(list.Items.Count);
            foreach (var ws in list.Items)
            {
                var branch = await TryGitBranchAsync(ws.RootPath, ctx.RequestAborted);
                items.Add(new CodeWorkspaceItemDto(ws.Id, ws.Name, ws.Id, ws.Name, ws.RootPath, branch, true));
            }

            await Results.Json(new CodeWorkspaceListDto(true, items.ToArray(), items.Count), json.CodeWorkspaceListDto).ExecuteAsync(ctx);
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
            var branch = await TryGitBranchAsync(ws.RootPath, ctx.RequestAborted);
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
            var branch = string.IsNullOrEmpty(relPath) ? await TryGitBranchAsync(ws.RootPath, ctx.RequestAborted) : null;
            var entries = tree.Items.Select(item => new CodeTreeEntryDto(
                item.Name,
                item.RelativePath,
                item.IsDirectory ? "directory" : "file",
                item.SizeBytes,
                DateTimeOffset.FromUnixTimeMilliseconds(item.ModifiedAtMs).ToString("O", CultureInfo.InvariantCulture),
                null,
                item.Name.StartsWith('.'),
                item.IsDirectory)).ToArray();
            await Results.Json(new CodeTreeResultDto(ws.RootPath, tree.RelativePath, branch, entries), json.CodeTreeResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/file", (RequestDelegate)(async ctx =>
        {
            var rootPath = ctx.Request.Query["rootPath"].ToString();
            var relPath = ctx.Request.Query["relativePath"].ToString();
            var ws = await EnsureWorkspaceAsync(rootPath, ctx.RequestAborted);
            var file = await sdk.ReadSharedWorkspaceFileAsync(ws.Id, relPath, ctx.RequestAborted);
            var lineEnding = file.Content.Contains("\r\n", StringComparison.Ordinal) ? "crlf" : "lf";
            var lockedByOther = file.Lock is not null && file.Lock.HolderAppId != "harbor-code";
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
                null,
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
                new HarborSdkSharedWorkspaceWriteRequest(input.RelativePath, content, input.ExpectedEtag, CreateParents: true),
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
            var head = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", ["show", $"HEAD:{relPath}"], ws.RootPath, 10, true), ctx.RequestAborted);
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
                await sdk.MutateSharedWorkspaceEntryAsync(ws.Id, new HarborSdkSharedWorkspaceEntryRequest("mkdir", input.RelativePath), ctx.RequestAborted);
            }
            else
            {
                await sdk.WriteSharedWorkspaceFileAsync(ws.Id, new HarborSdkSharedWorkspaceWriteRequest(input.RelativePath, input.InitialContent ?? string.Empty, CreateParents: true), ctx.RequestAborted);
            }

            await Results.Json(new CodeEntryMutationDto(input.RelativePath, input.Kind), json.CodeEntryMutationDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/entries/rename", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeRenameEntryRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("重命名请求为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            await sdk.MutateSharedWorkspaceEntryAsync(ws.Id, new HarborSdkSharedWorkspaceEntryRequest("rename", input.FromRelativePath, input.ToRelativePath), ctx.RequestAborted);
            await Results.Json(new CodeEntryMutationDto(input.ToRelativePath, "file"), json.CodeEntryMutationDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/entries/delete", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeDeleteEntryRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("删除请求为空");
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            await sdk.MutateSharedWorkspaceEntryAsync(ws.Id, new HarborSdkSharedWorkspaceEntryRequest("delete", input.RelativePath), ctx.RequestAborted);
            await Results.Json(new CodeDeleteResultDto(true, input.RelativePath), json.CodeDeleteResultDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/search", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.CodeSearchRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("搜索参数为空");
            var watch = Stopwatch.StartNew();
            var ws = await EnsureWorkspaceAsync(input.RootPath, ctx.RequestAborted);
            var res = await sdk.SearchSharedWorkspaceAsync(ws.Id, new HarborSdkSharedWorkspaceSearchRequest(input.Query, input.IsRegex, input.CaseSensitive, MaxMatches: Math.Clamp(input.MaxResults, 1, 500)), ctx.RequestAborted);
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
            var targets = input.RelativePaths ?? (await sdk.SearchSharedWorkspaceAsync(ws.Id, new HarborSdkSharedWorkspaceSearchRequest(input.Query, false, input.CaseSensitive, MaxMatches: 300), ctx.RequestAborted))
                .Matches.Select(m => m.RelativePath).Distinct(StringComparer.Ordinal).ToArray();
            var modified = new List<string>();
            var totalCount = 0;
            var cmp = input.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            foreach (var rel in targets)
            {
                var lockInfo = await sdk.LockSharedWorkspaceFileAsync(ws.Id, new HarborSdkWorkspaceLockRequest("acquire", rel, "harbor-code-replace", TtlSeconds: 30), ctx.RequestAborted);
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
                        await sdk.WriteSharedWorkspaceFileAsync(ws.Id, new HarborSdkSharedWorkspaceWriteRequest(rel, replaced, file.Etag, lockInfo.LockToken), ctx.RequestAborted);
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
                var cat = new System.Text.Json.Nodes.JsonObject
                {
                    ["engine"] = discovered.Engine,
                    ["protocol"] = discovered.Protocol,
                    ["accountType"] = discovered.AccountType,
                    ["loginRequired"] = discovered.LoginRequired,
                    ["modes"] = new System.Text.Json.Nodes.JsonArray(discovered.Modes.Select(x => (System.Text.Json.Nodes.JsonNode)System.Text.Json.Nodes.JsonValue.Create(x)!).ToArray()),
                    ["commands"] = new System.Text.Json.Nodes.JsonArray(discovered.Commands.Select(c => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                    {
                        ["name"] = c.Name,
                        ["description"] = c.Description,
                        ["inputHint"] = c.InputHint,
                        ["scope"] = c.Scope,
                    }).ToArray()),
                    ["quotas"] = new System.Text.Json.Nodes.JsonArray(discovered.Quotas.Select(q => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                    {
                        ["label"] = q.Label,
                        ["remainingPercent"] = q.RemainingPercent,
                        ["resetsAt"] = q.ResetsAt,
                    }).ToArray()),
                    ["warnings"] = new System.Text.Json.Nodes.JsonArray(discovered.Warnings.Select(x => (System.Text.Json.Nodes.JsonNode)System.Text.Json.Nodes.JsonValue.Create(x)!).ToArray()),
                    ["capturedAt"] = discovered.CapturedAt,
                    ["models"] = new System.Text.Json.Nodes.JsonArray(discovered.Models.Select(m => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                    {
                        ["id"] = m.Id,
                        ["name"] = m.DisplayName,
                        ["isDefault"] = m.IsDefault,
                        ["efforts"] = new System.Text.Json.Nodes.JsonArray(m.Efforts.Select(x => (System.Text.Json.Nodes.JsonNode)System.Text.Json.Nodes.JsonValue.Create(x)!).ToArray()),
                        ["defaultEffort"] = m.DefaultEffort,
                        ["inputs"] = new System.Text.Json.Nodes.JsonArray(m.InputModalities.Select(x => (System.Text.Json.Nodes.JsonNode)System.Text.Json.Nodes.JsonValue.Create(x)!).ToArray()),
                        ["serviceTiers"] = new System.Text.Json.Nodes.JsonArray(m.ServiceTiers.Select(x => (System.Text.Json.Nodes.JsonNode)System.Text.Json.Nodes.JsonValue.Create(x)!).ToArray()),
                    }).ToArray()),
                };
                await Results.Json(cat, json.JsonObject).ExecuteAsync(ctx);
                return;
            }

            if (engine == "custom")
            {
                var cat = new System.Text.Json.Nodes.JsonObject
                {
                    ["engine"] = "custom",
                    ["protocol"] = "harbor-ai",
                    ["accountType"] = null,
                    ["modes"] = new System.Text.Json.Nodes.JsonArray("plan", "accept-edits"),
                    ["commands"] = new System.Text.Json.Nodes.JsonArray(),
                    ["quotas"] = new System.Text.Json.Nodes.JsonArray(),
                    ["warnings"] = models.Count > 0 ? new System.Text.Json.Nodes.JsonArray() : new System.Text.Json.Nodes.JsonArray("engine_unavailable"),
                    ["capturedAt"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                    ["models"] = new System.Text.Json.Nodes.JsonArray(models.Select(m => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                    {
                        ["id"] = m.LogicalName,
                        ["name"] = m.LogicalName,
                        ["isDefault"] = m.IsDefault,
                        ["efforts"] = new System.Text.Json.Nodes.JsonArray(),
                        ["defaultEffort"] = null,
                        ["inputs"] = new System.Text.Json.Nodes.JsonArray("text"),
                        ["serviceTiers"] = new System.Text.Json.Nodes.JsonArray(),
                    }).ToArray()),
                };
                await Results.Json(cat, json.JsonObject).ExecuteAsync(ctx);
                return;
            }

            var list = new System.Text.Json.Nodes.JsonArray();
            foreach (var item in cli)
            {
                list.Add((System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                {
                    ["engine"] = item.Engine,
                    ["available"] = item.Available,
                    ["displayName"] = item.DisplayName,
                    ["version"] = item.Version,
                    ["executablePath"] = item.ExecutablePath,
                });
            }

            await Results.Json(new System.Text.Json.Nodes.JsonObject
            {
                ["engines"] = list,
                ["hostAgentConnected"] = cli.Count > 0,
            }, json.JsonObject).ExecuteAsync(ctx);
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
                    new HarborSdkAiChatRequest(Prompt: prompt, ModelLogicalName: string.IsNullOrWhiteSpace(model) ? null : model),
                    ctx.RequestAborted);
                await Results.Json(new CodeCommitDraftResultDto(engine, reply.ModelLogicalName, reply.Reply.Trim()), json.CodeCommitDraftResultDto).ExecuteAsync(ctx);
                return;
            }

            var selectedEngine = engine is "agy" or "codex" ? engine : "codex";
            var completed = await sdk.CompleteAiCliTextAsync(
                new HarborSdkAiCliCompleteRequest(selectedEngine, string.IsNullOrWhiteSpace(model) ? "default" : model, prompt, "harbor-code.commit-draft"),
                ctx.RequestAborted);
            await Results.Json(new CodeCommitDraftResultDto(completed.Engine, completed.Model, completed.Text), json.CodeCommitDraftResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/git/status", (RequestDelegate)(async ctx =>
        {
            var wsId = ctx.Request.Query["workspaceId"].ToString();
            var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted);
            var status = await ReadGitStatusAsync(ws, ctx.RequestAborted);
            await Results.Json(status, json.CodeGitStatusDto).ExecuteAsync(ctx);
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

            var argsList = new List<string> { "diff" };
            if (staged)
            {
                argsList.Add("--cached");
            }

            if (!string.IsNullOrWhiteSpace(path))
            {
                argsList.Add("--");
                argsList.Add(path);
            }

            var res = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", argsList, ws.RootPath, 15, true), ctx.RequestAborted);
            var raw = res.Stdout;
            var truncated = raw.Length > MaxDiffChars;
            var diffText = truncated ? raw[..MaxDiffChars] : raw;
            await Results.Json(new CodeGitDiffDto(ws.Id, string.IsNullOrWhiteSpace(path) ? null : path, staged, diffText, truncated), json.CodeGitDiffDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/stage", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var wsId = GetStringProperty(body.RootElement, "workspaceId");
            var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted) ?? throw new ArgumentException("工作区不存在");
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : default;
            var unstage = GetBoolProperty(inp, "unstage");
            var all = GetBoolProperty(inp, "all");
            var paths = GetStringArrayProperty(inp, "paths");

            var argsList = unstage
                ? new List<string> { "reset", "HEAD", "--" }
                : new List<string> { "add" };
            if (unstage)
            {
                if (paths.Count > 0)
                {
                    argsList.AddRange(paths);
                }
            }
            else if (all || paths.Count == 0)
            {
                argsList.Add("-A");
            }
            else
            {
                argsList.Add("--");
                argsList.AddRange(paths);
            }

            var res = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", argsList, ws.RootPath, 15, true), ctx.RequestAborted);
            if (res.ExitCode != 0)
            {
                throw new ArgumentException(string.IsNullOrWhiteSpace(res.Stderr) ? "Git 暂存操作失败" : res.Stderr.Trim());
            }

            await Results.Json(await ReadGitStatusAsync(ws, ctx.RequestAborted), json.CodeGitStatusDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/discard", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var wsId = GetStringProperty(body.RootElement, "workspaceId");
            var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted) ?? throw new ArgumentException("工作区不存在");
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : default;
            var all = GetBoolProperty(inp, "all");
            var includeUntracked = GetBoolProperty(inp, "includeUntracked");
            var paths = GetStringArrayProperty(inp, "paths");

            if (all || paths.Count == 0)
            {
                await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", ["checkout", "--", "."], ws.RootPath, 15, true), ctx.RequestAborted);
                if (includeUntracked)
                {
                    await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", ["clean", "-fd"], ws.RootPath, 15, true), ctx.RequestAborted);
                }
            }
            else
            {
                var argsList = new List<string> { "checkout", "--" };
                argsList.AddRange(paths);
                await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", argsList, ws.RootPath, 15, true), ctx.RequestAborted);
            }

            await Results.Json(await ReadGitStatusAsync(ws, ctx.RequestAborted), json.CodeGitStatusDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/commit", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var wsId = GetStringProperty(body.RootElement, "workspaceId");
            var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted) ?? throw new ArgumentException("工作区不存在");
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : default;
            var message = GetStringProperty(inp, "message").Trim();
            var stageAll = GetBoolProperty(inp, "stageAll");
            if (string.IsNullOrWhiteSpace(message))
            {
                throw new ArgumentException("提交说明不能为空");
            }

            if (stageAll)
            {
                await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", ["add", "-A"], ws.RootPath, 15, true), ctx.RequestAborted);
            }

            var commitRes = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", ["commit", "-m", message], ws.RootPath, 20, true), ctx.RequestAborted);
            if (commitRes.ExitCode != 0)
            {
                throw new ArgumentException(string.IsNullOrWhiteSpace(commitRes.Stderr) ? commitRes.Stdout.Trim() : commitRes.Stderr.Trim());
            }

            var shaRes = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", ["rev-parse", "HEAD"], ws.RootPath, 5, true), ctx.RequestAborted);
            var branch = await TryGitBranchAsync(ws.RootPath, ctx.RequestAborted);
            var sha = shaRes.ExitCode == 0 ? shaRes.Stdout.Trim() : string.Empty;
            await TryAuditAsync(sdk, "git.commit", $"{ws.Name}@{sha}", ctx.RequestAborted);
            await Results.Json(new CodeGitCommitResultDto(ws.Id, sha, branch, branch, message), json.CodeGitCommitResultDto).ExecuteAsync(ctx);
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

            var res = await sdk.ExecHostCommandAsync(
                new HarborSdkHostExecRequest("git", ["for-each-ref", "--format=%(refname:short)|%(HEAD)|%(objectname:short)|%(upstream:short)", "refs/heads"], ws.RootPath, 10, true),
                ctx.RequestAborted);
            string? current = null;
            var items = new List<CodeGitBranchItemDto>();
            foreach (var line in res.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split('|');
                if (parts.Length < 3)
                {
                    continue;
                }

                var name = parts[0].Trim();
                var isCurrent = parts[1].Trim() == "*";
                var shortHash = parts[2].Trim();
                var upstream = parts.Length > 3 && !string.IsNullOrWhiteSpace(parts[3]) ? parts[3].Trim() : null;
                if (isCurrent)
                {
                    current = name;
                }

                items.Add(new CodeGitBranchItemDto(name, isCurrent, false, upstream, shortHash, isCurrent ? ws.RootPath : null));
            }

            await Results.Json(new CodeGitBranchListDto(current, items.ToArray()), json.CodeGitBranchListDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/log", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var wsId = GetStringProperty(body.RootElement, "workspaceId");
            var limit = 50;
            if (body.RootElement.TryGetProperty("limit", out var limEl) && limEl.ValueKind == JsonValueKind.Number && limEl.TryGetInt32(out var parsedLim))
            {
                limit = Math.Clamp(parsedLim, 1, 300);
            }

            var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted);
            if (ws is null)
            {
                await Results.Json(new CodeGitLogResultDto(null, null, 0, 0, []), json.CodeGitLogResultDto).ExecuteAsync(ctx);
                return;
            }

            var branch = await TryGitBranchAsync(ws.RootPath, ctx.RequestAborted);
            var format = "%H%x1f%h%x1f%P%x1f%an%x1f%ae%x1f%ad%x1f%D%x1f%s";
            var res = await sdk.ExecHostCommandAsync(
                new HarborSdkHostExecRequest("git", ["log", $"-n{limit}", "--date=iso-strict", $"--pretty=format:{format}"], ws.RootPath, 15, true),
                ctx.RequestAborted);
            var items = new List<CodeGitCommitItemDto>();
            foreach (var line in res.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var cols = line.Split('\x1f');
                if (cols.Length < 8)
                {
                    continue;
                }

                var parents = cols[2].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var refs = cols[6].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                items.Add(new CodeGitCommitItemDto(cols[0], cols[1], parents, cols[3], cols[4], cols[5], cols[7], refs));
            }

            await Results.Json(new CodeGitLogResultDto(branch, null, 0, 0, items.ToArray()), json.CodeGitLogResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/git/commit-detail", (RequestDelegate)(async ctx =>
        {
            var wsId = ctx.Request.Query["workspaceId"].ToString();
            var sha = ctx.Request.Query["sha"].ToString();
            var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted) ?? throw new ArgumentException("工作区不存在");
            if (string.IsNullOrWhiteSpace(sha))
            {
                throw new ArgumentException("提交哈希为空");
            }

            var meta = await sdk.ExecHostCommandAsync(
                new HarborSdkHostExecRequest("git", ["show", "--no-patch", "--date=iso-strict", "--pretty=format:%H%x1f%h%x1f%P%x1f%an%x1f%ae%x1f%ad%x1f%s%x1f%b", sha], ws.RootPath, 10, true),
                ctx.RequestAborted);
            var cols = meta.Stdout.Split('\x1f');
            var filesRes = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", ["diff-tree", "--no-commit-id", "--name-only", "-r", sha], ws.RootPath, 10, true), ctx.RequestAborted);
            var diffRes = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", ["show", "--stat", "--patch", sha], ws.RootPath, 15, true), ctx.RequestAborted);
            var diffTruncated = diffRes.Stdout.Length > MaxDiffChars;
            var detail = new CodeGitCommitDetailDto(
                cols.Length > 0 ? cols[0] : sha,
                cols.Length > 1 ? cols[1] : sha,
                cols.Length > 2 ? cols[2].Split(' ', StringSplitOptions.RemoveEmptyEntries) : [],
                cols.Length > 3 ? cols[3] : string.Empty,
                cols.Length > 4 ? cols[4] : string.Empty,
                cols.Length > 5 ? cols[5] : string.Empty,
                cols.Length > 6 ? cols[6] : string.Empty,
                cols.Length > 7 ? cols[7].Trim() : string.Empty,
                filesRes.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries),
                diffTruncated ? diffRes.Stdout[..MaxDiffChars] : diffRes.Stdout,
                diffTruncated);
            await Results.Json(detail, json.CodeGitCommitDetailDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/git/checkout", (RequestDelegate)(async ctx =>
        {
            using var body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            var wsId = GetStringProperty(body.RootElement, "workspaceId");
            var inp = body.RootElement.TryGetProperty("input", out var inputEl) ? inputEl : default;
            var branchName = GetStringProperty(inp, "branch");
            var createNew = GetBoolProperty(inp, "createNew");
            var ws = await FindWorkspaceAsync(wsId, ctx.RequestAborted);
            if (ws is null || string.IsNullOrWhiteSpace(branchName))
            {
                throw new ArgumentException("无效分支切换参数");
            }

            var argsList = createNew
                ? new List<string> { "checkout", "-b", branchName }
                : new List<string> { "checkout", branchName };
            var res = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("git", argsList, ws.RootPath, 15, true), ctx.RequestAborted);
            if (res.ExitCode != 0)
            {
                throw new ArgumentException(string.IsNullOrWhiteSpace(res.Stderr) ? "分支切换失败" : res.Stderr.Trim());
            }

            await Results.Json(await ReadGitStatusAsync(ws, ctx.RequestAborted), json.CodeGitStatusDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/solution/inspect", (RequestDelegate)(async ctx =>
        {
            var rootPath = ctx.Request.Query["rootPath"].ToString();
            var ws = await EnsureWorkspaceAsync(rootPath, ctx.RequestAborted);
            var solutions = new List<CodeSolutionFileDto>();
            var projects = new List<CodeSolutionProjectDto>();
            string? dotnetVersion = null;
            try
            {
                var dv = await sdk.ExecHostCommandAsync(new HarborSdkHostExecRequest("dotnet", ["--version"], ws.RootPath, 5, true), ctx.RequestAborted);
                if (dv.ExitCode == 0)
                {
                    dotnetVersion = dv.Stdout.Trim();
                }
            }
            catch (HarborSdkException)
            {
            }

            if (Directory.Exists(ws.RootPath))
            {
                foreach (var file in EnumerateSolutionEntries(ws.RootPath, 3))
                {
                    var rel = Path.GetRelativePath(ws.RootPath, file).Replace('\\', '/');
                    var ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext is ".slnx" or ".sln")
                    {
                        solutions.Add(new CodeSolutionFileDto(Path.GetFileName(file), rel, ext.TrimStart('.'), []));
                    }
                    else if (ext == ".csproj")
                    {
                        projects.Add(new CodeSolutionProjectDto(
                            Path.GetFileNameWithoutExtension(file),
                            rel,
                            null,
                            "Microsoft.NET.Sdk",
                            string.Empty,
                            "Library",
                            rel.Contains("Tests", StringComparison.OrdinalIgnoreCase),
                            [],
                            []));
                    }
                }
            }

            await Results.Json(new CodeSolutionInspectResultDto(ws.RootPath, dotnetVersion, solutions.ToArray(), projects.ToArray()), json.CodeSolutionInspectResultDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/terminal/ws", (RequestDelegate)(async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                await Results.Json(new CodeErrorDto("websocket_required", "需要 WebSocket 连接"), json.CodeErrorDto, statusCode: 400).ExecuteAsync(ctx);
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
                new HarborSdkHostPtyOpenRequest(shell, null, workDir, cols, rows, true),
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
            catch (HarborSdkException ex)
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

        app.MapGet("/lsp/servers", (RequestDelegate)(async ctx =>
        {
            var servers = new[]
            {
                ProbeTool("typescript", "TypeScript Language Server", ["typescript", "javascript"], "typescript-language-server"),
                ProbeTool("pyright", "Pyright Language Server", ["python"], "pyright-langserver"),
                ProbeTool("clangd", "clangd", ["c", "cpp"], "clangd"),
                ProbeTool("csharp", "C# Language Server", ["csharp"], "csharp-ls"),
            };
            await Results.Json(new CodeLspServerListDto(servers), json.CodeLspServerListDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/dap/adapters", (RequestDelegate)(async ctx =>
            await Results.Json(new CodeEmptyListDto([]), json.CodeEmptyListDto).ExecuteAsync(ctx)));
        app.MapGet("/git/remotes", (RequestDelegate)(async ctx =>
            await Results.Json(new CodeEmptyListDto([]), json.CodeEmptyListDto).ExecuteAsync(ctx)));
        app.MapGet("/git/stashes", (RequestDelegate)(async ctx =>
            await Results.Json(new CodeEmptyListDto([]), json.CodeEmptyListDto).ExecuteAsync(ctx)));
        app.MapGet("/ssh/keys", (RequestDelegate)(async ctx =>
            await Results.Json(new CodeEmptyListDto([]), json.CodeEmptyListDto).ExecuteAsync(ctx)));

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
    /// 按有限深度扫描工作区下的解决方案与 C# 工程文件
    /// </summary>
    /// <param name="rootPath">根目录绝对路径</param>
    /// <param name="maxDepth">最大扫描深度</param>
    /// <returns>匹配文件路径集合</returns>
    private static List<string> EnumerateSolutionEntries(string rootPath, int maxDepth)
    {
        var results = new List<string>();
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((rootPath, 0));
        while (queue.Count > 0 && results.Count < 200)
        {
            var (dir, depth) = queue.Dequeue();
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    var ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext is ".slnx" or ".sln" or ".csproj")
                    {
                        results.Add(file);
                    }
                }

                if (depth < maxDepth)
                {
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                    {
                        var name = Path.GetFileName(sub);
                        if (name is ".git" or "node_modules" or "bin" or "obj" or "dist" or "stage")
                        {
                            continue;
                        }

                        queue.Enqueue((sub, depth + 1));
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (IOException)
            {
            }
        }

        return results;
    }

    /// <summary>
    /// 探测本机 PATH 是否安装指定语言服务器二进制
    /// </summary>
    /// <param name="id">服务标识</param>
    /// <param name="name">显示名称</param>
    /// <param name="languages">支持的语言标识</param>
    /// <param name="binary">可执行文件名</param>
    /// <returns>探测条目</returns>
    private static CodeLspServerItemDto ProbeTool(string id, string name, string[] languages, string binary)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            var full = Path.Combine(dir, binary);
            if (File.Exists(full))
            {
                return new CodeLspServerItemDto(id, name, languages, true, full);
            }
        }

        return new CodeLspServerItemDto(id, name, languages, false, null);
    }

    /// <summary>
    /// 根据扩展名映射 Monaco 语法语言标识
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <returns>语言标识符</returns>
    private static string DetectLanguage(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".ts" or ".tsx" => "typescript",
            ".js" or ".jsx" or ".mjs" or ".cjs" => "javascript",
            ".vue" or ".html" => "html",
            ".css" => "css",
            ".scss" => "scss",
            ".json" or ".jsonc" => "json",
            ".cs" => "csharp",
            ".md" => "markdown",
            ".yaml" or ".yml" => "yaml",
            ".xml" or ".csproj" or ".slnx" => "xml",
            ".sql" => "sql",
            ".sh" => "shell",
            ".py" => "python",
            ".go" => "go",
            ".rs" => "rust",
            _ => "plaintext",
        };

    /// <summary>
    /// 尽力写入系统审计记录
    /// </summary>
    /// <param name="sdk">内核 SDK 客户端</param>
    /// <param name="action">操作名</param>
    /// <param name="target">目标描述</param>
    /// <param name="ct">取消信号</param>
    /// <returns>异步任务</returns>
    private static async Task TryAuditAsync(HarborKernelSdkClient sdk, string action, string target, CancellationToken ct)
    {
        try
        {
            await sdk.WriteAuditAsync(new HarborSdkAuditWriteRequest("dev.editor", action, target, "success", "harbor-code"), ct).ConfigureAwait(false);
        }
        catch (HarborSdkException)
        {
        }
    }
}
