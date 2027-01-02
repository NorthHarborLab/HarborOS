using System.Text.Json.Nodes;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 对单个登录用户计算可复核的配置差异, 仅管理已登记所有权的文件和服务项
/// </summary>
internal sealed class SyncPlan
{
    /// <summary>
    /// 本机所有权文件仅保存配置摘要与托管项名称
    /// </summary>
    private const string Registry = ".config/mistyberry-ai-runtime/managed.json";

    /// <summary>
    /// 本次预览涉及的文件及对应内容
    /// </summary>
    private readonly List<(string File, string? Before, string? After)> files = [];

    /// <summary>
    /// 按资源和目标记录实际检查结果, 不包含原文件或凭据
    /// </summary>
    private readonly JsonArray resources = [];

    /// <summary>
    /// 为 DeepSeek 工作区轮次加载已确认的服务, 忽略非托管项并拒绝托管内容漂移
    /// </summary>
    /// <param name="home">由内核按调用者身份解析的主目录</param>
    /// <returns>仅含校验通过的 ACP 服务器列表</returns>
    internal static JsonArray AcpServers(string home)
    {
        const string engine = "deepseek-harness";
        var servers = new JsonArray();
        var registry = UserFiles.Read(Path.Combine(home, Registry));
        if (registry is null)
        {
            return servers;
        }
        var state = Profile.Parse(registry);
        if (state["schema"]?.GetValue<int>() != 1)
        {
            throw new InvalidDataException("unsupported_registry");
        }
        if (state["mcp"]?[engine]?["entries"] is not JsonObject owned || owned.Count == 0)
        {
            return servers;
        }
        var format = EngineDefinition.Resolve(engine).Mcp!;
        var raw = UserFiles.Read(Path.Combine(home, format.Path)) ?? throw new InvalidDataException("acp_config_missing");
        var items = Profile.Parse(raw)["mcpServers"]?.AsObject() ?? throw new InvalidDataException("invalid_acp_config");
        foreach (var (name, digest) in owned)
        {
            if (!Profile.ValidName(name) || items[name] is not JsonObject entry || Profile.Hash(entry.ToJsonString()) != digest?.ToString())
            {
                throw new InvalidDataException("acp_managed_entry_changed");
            }
            Profile.CheckKeys(entry, "url", "command", "args");
            entry["name"] = name;
            format.Validate(entry);
            if (entry.ContainsKey("url"))
            {
                entry["type"] = "http";
                entry["headers"] = new JsonArray();
            }
            else
            {
                entry["env"] = new JsonArray();
            }
            servers.Add(entry.DeepClone());
        }
        return servers;
    }

    /// <summary>
    /// 列出本机已托管资源, 不输出配置内容或摘要
    /// </summary>
    /// <param name="home">当前用户主目录</param>
    /// <returns>技能路径及各引擎的托管服务名</returns>
    internal static JsonObject Inventory(string home)
    {
        var raw = UserFiles.Read(Path.Combine(home, Registry));
        var state = raw is null ? new JsonObject() : Profile.Parse(raw);
        var mcp = new JsonObject();
        foreach (var engine in EngineDefinition.Engines.Where(e => e.Mcp is not null))
        {
            var prior = state["mcp"]?[engine.Id];
            mcp[engine.Id] = prior?["names"]?.DeepClone() ??
                new JsonArray((prior?["entries"]?.AsObject() ?? []).Select(p => (JsonNode)p.Key).ToArray());
        }
        return new JsonObject
        {
            ["mcp"] = mcp,
            ["skills"] = new JsonArray((state["skills"]?.AsObject() ?? []).Select(p => (JsonNode)p.Key).ToArray())
        };
    }

    /// <summary>
    /// 构造同时绑定目标路径, 旧文件和源内容的预览摘要
    /// </summary>
    /// <param name="home">实际登录用户目录</param>
    /// <param name="profile">完整期望状态</param>
    /// <param name="inspect">仅供界面诊断冲突, 禁止提交</param>
    internal SyncPlan(string home, Profile profile, bool inspect = false)
    {
        var registry = Path.Combine(home, Registry);
        var raw = UserFiles.Read(registry);
        var previous = raw is null ? new JsonObject() : Profile.Parse(raw);
        if (raw is not null && (previous["schema"]?.GetValue<int>() != 1 ||
            previous["skills"] is not JsonObject || previous["mcp"] is not JsonObject))
        {
            throw new InvalidDataException("unsupported_registry");
        }
        var skills = new JsonObject();
        var mcp = new JsonObject();
        var owned = previous["skills"]?.AsObject() ?? [];
        foreach (var key in profile.Skills.Keys.Union(owned.Select(p => p.Key)).Order(StringComparer.Ordinal))
        {
            var target = EngineDefinition.Engines.FirstOrDefault(e => e.Skills is not null &&
                key.StartsWith(e.Skills + "/", StringComparison.Ordinal)) ?? throw new InvalidDataException("invalid_owned_skill");
            var root = target.Skills!;
            var parts = key[(root.Length + 1)..].Split('/', 2);
            if (parts.Length != 2 || !Profile.ValidName(parts[0]) ||
                (parts[1] != "SKILL.md" && !Profile.AllowedAsset(parts[1])))
            {
                throw new InvalidDataException("invalid_owned_skill");
            }
            var file = Path.Combine(home, key);
            var before = UserFiles.Read(file);
            var conflict = owned.ContainsKey(key)
                ? before is null || Profile.Hash(before) != owned[key]?.ToString()
                : before is not null || (parts[1] == "SKILL.md" && Directory.Exists(Path.GetDirectoryName(file)) &&
                    Directory.EnumerateFiles(Path.GetDirectoryName(file)!).Any());
            if (conflict && !inspect)
            {
                throw new InvalidDataException("skill_conflict");
            }
            if (profile.Skills.TryGetValue(key, out var after))
            {
                skills[key] = Profile.Hash(after);
            }
            resources.Add((JsonNode)new JsonObject
            {
                ["target"] = target.Id, ["kind"] = "skills", ["name"] = parts[0], ["file"] = parts[1],
                ["authorized"] = after is not null, ["managed"] = owned.ContainsKey(key),
                ["state"] = conflict ? "conflict" : before is null ? "grant" : after is null ? "revoke" : before != after ? "update" : "synced"
            });
            files.Add((file, before, after));
        }
        foreach (var engine in EngineDefinition.Engines)
        {
            if (engine.Mcp is not { } format)
            {
                continue;
            }
            var prior = previous["mcp"]?[engine.Id]?.AsObject();
            if (!profile.Servers.TryGetValue(engine.Id, out var servers) && prior is null)
            {
                continue;
            }
            var file = Path.Combine(home, format.Path);
            var before = UserFiles.Read(file);
            var next = new JsonObject();
            var after = before;
            var conflict = false;
            servers ??= new(StringComparer.Ordinal);
            try
            {
                after = format.Merge(before ?? "", prior ?? [], servers, next);
            }
            catch (InvalidDataException) when (inspect)
            {
                conflict = true;
            }
            var definitions = new JsonObject();
            var names = prior?["names"]?.AsArray().Select(node => node!.ToString()) ??
                (prior?["entries"]?.AsObject() ?? []).Select(entry => entry.Key);
            foreach (var name in servers.Keys.Union(names).Order(StringComparer.Ordinal))
            {
                var managed = names.Contains(name);
                var authorized = servers.TryGetValue(name, out var server);
                var definition = server?.DeepClone().AsObject();
                definition?.Remove("targets");
                var digest = definition is null ? null : Profile.Hash(definition.ToJsonString());
                if (authorized)
                {
                    definitions[name] = digest;
                }
                var changed = prior?["definitions"]?[name]?.ToString() != digest;
                resources.Add((JsonNode)new JsonObject
                {
                    ["target"] = engine.Id, ["kind"] = "mcp", ["name"] = name,
                    ["authorized"] = authorized, ["managed"] = managed,
                    ["state"] = conflict ? "conflict" : !managed ? "grant" : !authorized ? "revoke" : changed ? "update" : "synced"
                });
            }
            next["definitions"] = definitions;
            if (servers?.Count > 0)
            {
                mcp[engine.Id] = next;
            }
            files.Add((file, before, after));
        }
        var state = new JsonObject { ["schema"] = 1, ["skills"] = skills, ["mcp"] = mcp };
        files.Add((registry, raw, raw is null && files.Count == 0 ? null : state.ToJsonString()));
    }

    /// <summary>
    /// 只显示受影响文件, 变更种类和摘要, 不回显凭据与技能正文
    /// </summary>
    /// <returns>申请确认时显示的差异清单</returns>
    internal JsonObject Preview()
    {
        var rows = new JsonArray();
        var evidence = new JsonArray();
        foreach (var (file, before, after) in files)
        {
            var oldHash = before is null ? null : Profile.Hash(before);
            var newHash = after is null ? null : Profile.Hash(after);
            evidence.Add((JsonNode)new JsonArray(file, oldHash, newHash));
            if (before != after)
            {
                rows.Add((JsonNode)new JsonObject
                {
                    ["file"] = file, ["action"] = before is null ? "create" : after is null ? "remove" : "update"
                });
            }
        }
        var blocked = resources.Any(row => row!["state"]!.ToString() == "conflict");
        return new JsonObject
        {
            ["changes"] = blocked ? new JsonArray() : rows, ["resources"] = resources.DeepClone(),
            ["blocked"] = blocked, ["revision"] = blocked ? null : Profile.Hash(evidence.ToJsonString())
        };
    }

    /// <summary>
    /// 重验预览并原子替换各目标, 发生普通写入异常时反向恢复已提交项
    /// </summary>
    /// <param name="revision">用户已复核的预览摘要</param>
    internal void Commit(string revision)
    {
        if (!OperatingSystem.IsLinux() || Preview()["revision"]?.ToString() != revision)
        {
            throw new InvalidOperationException("stale_preview");
        }
        if (files.All(p => p.Before == p.After))
        {
            return;
        }
        var guard = files[^1].File + ".lock";
        UserFiles.Check(guard);
        Directory.CreateDirectory(Path.GetDirectoryName(guard)!, UserFiles.PrivateDirectory);
        using var gate = new FileStream(guard, new FileStreamOptions
        {
            Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None, UnixCreateMode = UserFiles.PrivateFile
        });
        if (files.Any(p => UserFiles.Read(p.File) != p.Before))
        {
            throw new IOException("concurrent_edit");
        }
        var done = new Stack<(string File, string? Before, string? After)>();
        try
        {
            foreach (var item in files.Where(p => p.Before != p.After))
            {
                UserFiles.Replace(item.File, item.Before, item.After);
                done.Push(item);
            }
        }
        catch
        {
            var restored = true;
            foreach (var item in done)
            {
                try
                {
                    UserFiles.Replace(item.File, item.After, item.Before);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    restored = false;
                }
            }
            if (!restored)
            {
                throw new IOException("rollback_conflict");
            }
            throw;
        }
    }
}
