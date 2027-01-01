using System.Text.Json.Nodes;

namespace Harbor.AiRuntime;

/// <summary>
/// 对单个登录用户计算可复核的配置差异, 仅管理已登记所有权的文件和服务项
/// </summary>
internal sealed class SyncPlan
{
    /// <summary>
    /// 本机所有权文件仅保存配置摘要与托管项名称
    /// </summary>
    private const string Registry = ".config/harbor-ai-runtime/managed.json";

    /// <summary>
    /// 本次预览涉及的文件及对应内容
    /// </summary>
    private readonly List<(string File, string? Before, string? After)> files = [];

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
    internal SyncPlan(string home, Profile profile)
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
            var root = EngineDefinition.Engines.FirstOrDefault(e => e.Skills is not null &&
                key.StartsWith(e.Skills + "/", StringComparison.Ordinal))?.Skills ?? throw new InvalidDataException("invalid_owned_skill");
            var parts = key[(root.Length + 1)..].Split('/', 2);
            if (parts.Length != 2 || !Profile.ValidName(parts[0]) ||
                (parts[1] != "SKILL.md" && !Profile.AllowedAsset(parts[1])))
            {
                throw new InvalidDataException("invalid_owned_skill");
            }
            var file = Path.Combine(home, key);
            var before = UserFiles.Read(file);
            if (owned.ContainsKey(key)
                ? before is null || Profile.Hash(before) != owned[key]?.ToString()
                : before is not null || (parts[1] == "SKILL.md" && Directory.Exists(Path.GetDirectoryName(file)) &&
                    Directory.EnumerateFiles(Path.GetDirectoryName(file)!).Any()))
            {
                throw new InvalidDataException("skill_conflict");
            }
            if (profile.Skills.TryGetValue(key, out var after))
            {
                skills[key] = Profile.Hash(after);
            }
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
            var after = format.Merge(before ?? "", prior ?? [], servers ?? new(StringComparer.Ordinal), next);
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
        return new JsonObject { ["changes"] = rows, ["revision"] = Profile.Hash(evidence.ToJsonString()) };
    }

    /// <summary>
    /// 重验预览并原子替换各目标, 发生普通写入异常时反向恢复已提交项
    /// </summary>
    /// <param name="revision">用户已复核的预览摘要</param>
    internal void Commit(string revision)
    {
        if (!OperatingSystem.IsLinux() || Preview()["revision"]!.ToString() != revision)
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
