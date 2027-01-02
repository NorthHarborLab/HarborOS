namespace MistyBerry.Agent.Server;

/// <summary>
/// 在系统共享工作区之上维护项目设置和工作树关系
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 串行保护涉及系统目录和本地项目版本的短时写入
    /// </summary>
    private static readonly SemaphoreSlim ProjectGate = new(1, 1);

    /// <summary>
    /// 从系统读取当前可用的共享根目录
    /// </summary>
    /// <param name="id">工作区标识</param>
    /// <returns>受内核授权的工作区</returns>
    private async Task<MistyBerrySdkSharedWorkspace> Resolve(string id) =>
        (await sdk.ListSharedWorkspacesAsync(ct)).Items.FirstOrDefault(w => w.Id == id) ?? throw new KeyNotFoundException();

    /// <summary>
    /// 合并本地设置和系统根目录
    /// </summary>
    /// <param name="w">共享工作区</param>
    /// <returns>项目快照</returns>
    private JsonObject Project(MistyBerrySdkSharedWorkspace w)
    {
        var p = db.Find(owner, "project", w.Id) ?? new JsonObject
        {
            ["defaultEngine"] = "codex", ["defaultModel"] = null, ["defaultMode"] = "plan",
            ["defaultEffort"] = "medium", ["version"] = 0, ["apiKeySecretReference"] = null
        };
        p["id"] = w.Id;
        p["name"] = w.Name;
        p["rootPath"] = w.RootPath;
        p["ownerAccountId"] = w.OwnerAccountId;
        p["createdAt"] = DateTimeOffset.FromUnixTimeMilliseconds(w.CreatedAtMs).ToString("O");
        p["updatedAt"] = DateTimeOffset.FromUnixTimeMilliseconds(w.UpdatedAtMs).ToString("O");
        return p;
    }

    /// <summary>
    /// 将共享根目录映射为编辑器和会话使用的工作树
    /// </summary>
    /// <param name="w">共享工作区</param>
    /// <returns>工作树信息</returns>
    private JsonObject Workspace(MistyBerrySdkSharedWorkspace w)
    {
        var tree = db.Find(owner, "worktree", w.Id);
        return new JsonObject
        {
            ["id"] = w.Id, ["projectId"] = tree?.Str("projectId") ?? w.Id,
            ["name"] = w.Name, ["worktreePath"] = w.RootPath, ["branchName"] = tree?.Str("branchName") ?? "",
            ["existsOnDisk"] = Directory.Exists(w.RootPath), ["isPrimary"] = tree is null, ["createdAt"] = DateTimeOffset.FromUnixTimeMilliseconds(w.CreatedAtMs).ToString("O")
        };
    }

    /// <summary>
    /// 向文件管理返回当前账号的共享开发目录或本应用创建的独立工作树
    /// </summary>
    /// <param name="worktreesOnly">是否限制为已登记的分支工作树</param>
    /// <returns>不含会话与项目设置的目录清单</returns>
    internal async Task<JsonArray> LibraryRootsAsync(bool worktreesOnly)
    {
        var trees = worktreesOnly ? db.List(owner, "worktree").Select(item => item.Str("id")).ToHashSet() : null;
        var roots = new JsonArray();
        foreach (var workspace in (await sdk.ListSharedWorkspacesAsync(ct)).Items)
        {
            if (workspace.OwnerAccountId == owner && (trees is null || trees.Contains(workspace.Id)))
            {
                roots.Add((JsonNode)new JsonObject { ["id"] = workspace.Id, ["root"] = workspace.RootPath });
            }
        }
        return roots;
    }

    /// <summary>
    /// 以系统实时目录为准列出项目
    /// </summary>
    /// <returns>项目列表</returns>
    public async Task<JsonArray> Projects()
    {
        var list = (await sdk.ListSharedWorkspacesAsync(ct)).Items;
        var trees = db.List(owner, "worktree");
        var sessions = db.List(owner, "session").ToLookup(s => s.Str("projectId"));
        return new JsonArray(list.Where(w => !trees.Any(t => t.Str("id") == w.Id && list.Any(p => p.Id == t.Str("projectId"))))
            .Select(w =>
            {
                var project = Project(w);
                project["sessionCount"] = sessions[w.Id].Count(s => !s.Flag("archived"));
                project["activeCount"] = sessions[w.Id].Count(s => s.Str("status") is "running" or "waiting-approval");
                project["workspacesCount"] = 1 + trees.Count(t => t.Str("projectId") == w.Id && list.Any(x => x.Id == t.Str("id")));
                return project;
            }).OrderByDescending(p => p.Flag("pinned")).ToArray());
    }

    /// <summary>
    /// 从系统同步工作区并按项目筛选
    /// </summary>
    /// <param name="project">可选项目标识</param>
    /// <returns>工作区列表</returns>
    public async Task<JsonArray> Workspaces(string project) =>
        new((await sdk.ListSharedWorkspacesAsync(ct)).Items.Select(Workspace)
            .Where(w => project == "" || w.Str("projectId") == project || w.Str("id") == project)
            .OrderByDescending(w => w.Flag("isPrimary")).ToArray());

    /// <summary>
    /// 注册共享根目录并保存独立的模型首选项
    /// </summary>
    /// <param name="input">项目属性</param>
    /// <param name="id">编辑时的原项目标识</param>
    /// <returns>当前项目</returns>
    public async Task<JsonObject> Register(JsonObject input, string? id = null)
    {
        await ProjectGate.WaitAsync(ct);
        try
        {
            return await SaveProject(input, id);
        }
        finally
        {
            ProjectGate.Release();
        }
    }

    /// <summary>
    /// 在更新系统目录前核实项目版本, 同一根目录不能通过重复创建覆盖
    /// </summary>
    /// <param name="input">项目名称和引擎偏好</param>
    /// <param name="id">待编辑的项目编号</param>
    /// <returns>保存后的项目</returns>
    private async Task<JsonObject> SaveProject(JsonObject input, string? id)
    {
        if (input.Need("name").Trim().Length > 120 || input.Str("defaultEngine", "codex") != "custom" &&
            !MistyBerry.AiRuntime.LocalProfile.IsWorkspaceEngine(input.Str("defaultEngine", "codex")) ||
            input.Str("defaultEngine") == "custom" && input.Str("defaultApiMode") is not ("direct" or "assistant") ||
            input.Str("defaultMode", "plan") is not ("plan" or "accept-edits" or "default" or "auto" or "sandbox"))
        {
            throw new ArgumentException();
        }
        var original = id is null ? null : await Resolve(id);
        var root = input.Str("rootPath", original?.RootPath ?? "");
        if (!Path.IsPathFullyQualified(root) || root == "/" || root.Split('/').Contains(".."))
        {
            throw new ArgumentException();
        }
        if (original is not null)
        {
            var version = Project(original).Num("version");
            Check(original.RootPath == root && input.Num("version", -1) == version && db.Find(owner, "worktree", original.Id) is null);
        }
        else
        {
            var known = (await sdk.ListSharedWorkspacesAsync(ct)).Items.FirstOrDefault(item =>
                Path.TrimEndingDirectorySeparator(item.RootPath) == Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));
            Check(known is null || db.Find(owner, "project", known.Id) is null && db.Find(owner, "worktree", known.Id) is null);
        }
        var w = await sdk.RegisterSharedWorkspaceAsync(new(root, input.Need("name").Trim()), ct);
        return db.Atomic(() =>
        {
            var project = Project(w);
            Check(id is null ? project.Num("version") == 0 : w.Id == id && input.Num("version", -1) == project.Num("version"));
            foreach (var key in new[] { "defaultEngine", "defaultModel", "defaultEffort", "defaultMode", "apiKeySecretReference", "gitAuthMode", "gitSshKeyName", "gitSecretReference" })
            {
                if (input.ContainsKey(key))
                {
                    project[key] = input[key]?.DeepClone();
                }
            }
            if (input.ContainsKey("defaultEngine"))
            {
                project["defaultApiMode"] = input.Str("defaultEngine") == "custom" ? input.Need("defaultApiMode") : null;
            }
            project["version"] = project.Num("version") + 1;
            return db.Save(owner, "project", w.Id, project);
        });
    }

    /// <summary>
    /// 创建分支工作树并向系统登记对应目录
    /// </summary>
    /// <param name="input">项目和分支信息</param>
    /// <returns>新工作区</returns>
    public async Task<JsonObject> CreateWorkspace(JsonObject input)
    {
        var project = await Resolve(input.Need("projectId"));
        var branch = RefName(input.Need("branchName"));
        var path = project.RootPath.TrimEnd('/') + "-agent-" + NewId[..10];
        await Git(project, "worktree", "add", "-b", branch, path, RefName(input.Str("baseRef", "HEAD")));
        var w = await sdk.RegisterSharedWorkspaceAsync(new(path, input.Str("name", branch)), ct);
        db.Save(owner, "worktree", w.Id, new JsonObject { ["id"] = w.Id, ["projectId"] = project.Id, ["branchName"] = branch });
        return Workspace(w);
    }

    /// <summary>
    /// 注销共享目录或移除本应用创建的干净工作树
    /// </summary>
    /// <param name="id">工作区标识</param>
    /// <param name="primary">是否删除项目登记</param>
    /// <returns>删除结果</returns>
    public async Task<JsonObject> RemoveWorkspace(string id, bool primary)
    {
        var w = await Resolve(id);
        Check(!db.List(owner, "session").Any(s => s.Str("workspaceId") == id && s.Str("status") is "running" or "waiting-approval"));
        Check(!db.List(owner, "session").Any(s => s.Str("workspaceId") == id && Pending(s.Need("id"))["items"] is JsonArray { Count: > 0 }));
        if (!primary)
        {
            var project = await Resolve(Get("worktree", id).Need("projectId"));
            await Git(project, "worktree", "remove", "--", w.RootPath);
        }
        else
        {
            Check(db.Find(owner, "worktree", id) is null && !db.List(owner, "worktree").Any(t => t.Str("projectId") == id));
        }
        await sdk.DeleteSharedWorkspaceAsync(id, ct);
        db.Delete(owner, "verification", id);
        db.Delete(owner, primary ? "project" : "worktree", id);
        return new JsonObject { ["deleted"] = true, ["id"] = id };
    }

    /// <summary>
    /// 按 Runtime 定义列出平台, 单引擎查询只读取选定目录和实际协议
    /// </summary>
    /// <param name="workspaceId">可选的工作区标识用于发现工作区级技能</param>
    /// <param name="engine">可选的目标引擎</param>
    /// <param name="refresh">是否忽略当日缓存强制重新探测</param>
    /// <returns>总览或模型目录</returns>
    public async Task<JsonObject> Engines(string workspaceId, string engine, bool refresh = false)
    {
        var platforms = MistyBerry.AiRuntime.LocalProfile.Engines().OfType<JsonObject>()
            .ToDictionary(item => item.Need("id"), StringComparer.Ordinal);
        if (MistyBerry.AiRuntime.LocalProfile.IsWorkspaceEngine(engine))
        {
            var rootPath = string.IsNullOrWhiteSpace(workspaceId) ? null : (await Resolve(workspaceId)).RootPath;
            var discovered = await sdk.DiscoverAiCliEngineAsync(new(engine, rootPath, refresh), ct);
            return new JsonObject
            {
                ["engine"] = discovered.Engine,
                ["runtime"] = platforms[engine].DeepClone(),
                ["protocol"] = discovered.Protocol,
                ["sessionOperations"] = Strings(discovered.SessionOperations?.ToArray() ?? []),
                ["accountType"] = discovered.AccountType,
                ["loginRequired"] = discovered.LoginRequired,
                ["modes"] = Strings(discovered.Modes.ToArray()),
                ["commands"] = new JsonArray(discovered.Commands.Select(cmd => (JsonNode)new JsonObject
                {
                    ["name"] = cmd.Name,
                    ["description"] = cmd.Description,
                    ["inputHint"] = cmd.InputHint,
                    ["scope"] = cmd.Scope,
                }).ToArray()),
                ["quotas"] = new JsonArray(discovered.Quotas.Select(q => (JsonNode)new JsonObject
                {
                    ["label"] = q.Label,
                    ["remainingPercent"] = q.RemainingPercent,
                    ["resetsAt"] = q.ResetsAt,
                }).ToArray()),
                ["warnings"] = Strings(discovered.Warnings.ToArray()),
                ["capturedAt"] = discovered.CapturedAt,
                ["models"] = new JsonArray(discovered.Models.Select(m => (JsonNode)new JsonObject
                {
                    ["id"] = m.Id,
                    ["name"] = m.DisplayName,
                    ["isDefault"] = m.IsDefault,
                    ["efforts"] = Strings(m.Efforts.ToArray()),
                    ["defaultEffort"] = m.DefaultEffort,
                    ["inputs"] = Strings(m.InputModalities.ToArray()),
                    ["serviceTiers"] = Strings(m.ServiceTiers.ToArray()),
                    ["workspaceTools"] = false,
                }).ToArray()),
            };
        }
        if (engine is not ("" or "custom"))
        {
            throw new ArgumentException();
        }
        IReadOnlyList<MistyBerrySdkAiModelInfo> models;
        try
        {
            models = (await sdk.ListAiModelsAsync(ct)).Items;
        }
        catch (MistyBerrySdkException ex) when (engine == "" && ex.StatusCode is 403 or 404 or 503)
        {
            models = [];
        }

        var api = platforms["api"];
        var features = api["features"]!.AsArray().Select(item => item!.ToString()).ToHashSet();
        var canChat = features.Contains("stream") && features.Contains("explicitMessages");
        var canUseTools = features.Contains("tools");
        var modes = canUseTools ? Strings("plan", "accept-edits", "sandbox") : Strings("plan");
        if (engine == "custom")
        {
            Check(canChat);
            return new JsonObject
            {
                ["engine"] = engine,
                ["protocol"] = api.Need("protocol"),
                ["runtime"] = api.DeepClone(),
                ["assistantPolicy"] = new JsonObject
                {
                    ["version"] = PolicyVersion, ["systemPrompt"] = CodingPrompt,
                    ["contextChars"] = ContextChars, ["historyTurns"] = HistoryTurns,
                    ["maxCalls"] = MaxCalls, ["maxTools"] = MaxTools,
                    ["maxOutputTokens"] = OutputTokens, ["maxTokensPerCall"] = CallTokens,
                },
                ["modes"] = modes,
                ["commands"] = new JsonArray(),
                ["quotas"] = new JsonArray(),
                ["warnings"] = models.Count > 0 ? new JsonArray() : Strings("engine_unavailable"),
                ["capturedAt"] = Now,
                ["models"] = new JsonArray(models.Select(model => (JsonNode)new JsonObject
                {
                    ["id"] = model.LogicalName,
                    ["name"] = $"{model.LogicalName} · {model.ProviderName} / {model.UpstreamModel}",
                    ["isDefault"] = model.IsDefault,
                    ["efforts"] = new JsonArray(),
                    ["inputs"] = Strings(model.InputModalities?.ToArray() ?? ["text"]),
                    ["serviceTiers"] = new JsonArray(),
                    ["workspaceTools"] = canUseTools,
                }).ToArray()),
            };
        }

        IReadOnlyList<MistyBerrySdkAiCliEngineInfo> cli;
        IReadOnlyList<MistyBerrySdkSecretMetadata> secrets;
        try
        {
            cli = (await sdk.ListAiCliEnginesAsync(refresh, ct)).Items;
        }
        catch (MistyBerrySdkException ex) when (ex.StatusCode is 403 or 404 or 503)
        {
            cli = [];
        }
        try
        {
            secrets = (await sdk.ListSecretsAsync(ct)).Items;
        }
        catch (MistyBerrySdkException)
        {
            secrets = [];
        }
        var catalog = new JsonArray();
        foreach (var (name, platform) in platforms)
        {
            if (name == "api")
            {
                catalog.Add((JsonNode)new JsonObject
                {
                    ["engine"] = "custom", ["displayName"] = "MistyBerry API",
                    ["runtime"] = platform.DeepClone(), ["available"] = canChat && models.Count > 0,
                    ["supportedModes"] = modes, ["supportedEfforts"] = new JsonArray(),
                    ["models"] = Strings(models.Select(model => model.LogicalName)),
                });
                continue;
            }
            var info = cli.FirstOrDefault(item => item.Engine == name);
            catalog.Add((JsonNode)new JsonObject
            {
                ["engine"] = name, ["runtime"] = platform.DeepClone(),
                ["available"] = info?.Available == true,
                ["displayName"] = info?.DisplayName ?? name,
                ["version"] = info?.Version,
                ["executablePath"] = info?.ExecutablePath,
                ["supportedModes"] = Strings(info?.SupportedModes ?? []),
                ["supportedEfforts"] = Strings(info?.SupportedEfforts ?? []),
                ["models"] = Strings("default"),
            });
        }
        return new JsonObject
        {
            ["engines"] = catalog,
            ["hostAgentConnected"] = cli.Count > 0,
            ["secretReferences"] = new JsonArray(secrets.Select(s => (JsonNode)new JsonObject
            {
                ["secretKey"] = s.SecretKey,
                ["name"] = s.Name,
            }).ToArray()),
            ["models"] = JsonSerializer.SerializeToNode(new MistyBerrySdkAiModelListResponse(models), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiModelListResponse)!["items"]?.DeepClone(),
        };
    }

    /// <summary>
    /// 在协作锁内提交带版本条件的文件写入
    /// </summary>
    /// <param name="id">工作区标识</param>
    /// <param name="path">相对文件路径</param>
    /// <param name="text">目标内容</param>
    /// <param name="etag">读取时的版本</param>
    /// <param name="token">取消信号</param>
    /// <param name="createOnly">是否禁止覆盖已有文件</param>
    /// <param name="base64">是否为二进制编码</param>
    /// <returns>写入后的版本</returns>
    private async Task<MistyBerrySdkSharedWorkspaceWriteResponse> Write(string id, string path, string text, string? etag, CancellationToken token, bool createOnly = false, bool base64 = false)
    {
        var lease = await sdk.LockSharedWorkspaceFileAsync(id, new("acquire", path, "mistyberry-agent-" + NewId), token);
        ArgumentException.ThrowIfNullOrWhiteSpace(lease.LockToken);
        try
        {
            if (createOnly)
            {
                try
                {
                    await sdk.ReadSharedWorkspaceFileAsync(id, path, token);
                    throw new MistyBerrySdkException(409, "state_changed", "文件已存在");
                }
                catch (MistyBerrySdkException ex) when (ex.StatusCode == 404)
                {
                    // 在租约内确认目标仍为空
                }
            }
            return await sdk.WriteSharedWorkspaceFileAsync(id, new(path, text, etag, lease.LockToken, base64, CreateParents: true), token);
        }
        finally
        {
            await sdk.ReleaseSharedWorkspaceFileLockAsync(id, path, lease.LockToken, CancellationToken.None);
        }
    }
}
