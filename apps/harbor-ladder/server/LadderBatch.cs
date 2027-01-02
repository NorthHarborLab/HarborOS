using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 接收按稳定标识选择的单批任务, 不允许客户端传入实际探测或订阅地址
/// </summary>
/// <param name="Version">启动本批时的草稿版本</param>
/// <param name="Ids">本批互不重复的节点或订阅标识</param>
internal sealed record LadderBatchRequest(int Version, string[] Ids);

/// <summary>
/// 暴露单项成功值或稳定错误码, 不返回订阅地址或底层诊断
/// </summary>
/// <param name="Id">目标标识</param>
/// <param name="Value">成功时的毫秒数或导入数, 失败时为零</param>
/// <param name="Error">成功时为空字符串</param>
internal sealed record LadderBatchItem(string Id, int Value, string Error = "");

/// <summary>
/// 为后续批次传递最新版本与当前分项结果
/// </summary>
/// <param name="Version">保存后的版本, 全部失败或只读测试时保持原值</param>
/// <param name="Items">按输入顺序返回的结果</param>
internal sealed record LadderBatchReply(int Version, LadderBatchItem[] Items);

/// <summary>
/// 为批量任务生成原生编译所需的序列化上下文
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LadderBatchRequest))]
[JsonSerializable(typeof(LadderBatchReply))]
internal sealed partial class LadderBatchJson : JsonSerializerContext
{
}

/// <summary>
/// 按有限并发执行代理链路测速与订阅刷新, 子任务独立失败且每批至多提交一次草稿
/// </summary>
internal static class LadderBatch
{
    /// <summary>
    /// 在任何外部请求前拒绝过期版本, 重复标识和超出并发上限的批次
    /// </summary>
    /// <param name="input">用户选择的目标</param>
    /// <param name="profile">本次读取的草稿快照</param>
    /// <param name="limit">单次最多请求数</param>
    private static void Validate(LadderBatchRequest input, LadderProfileDocument profile, int limit)
    {
        if (input.Version != profile.Version)
        {
            throw new InvalidOperationException("ladder_conflict");
        }

        if (input.Ids is not { Length: > 0 } || input.Ids.Length > limit ||
            input.Ids.Any(id => !Guid.TryParseExact(id, "N", out _)) || input.Ids.Distinct().Count() != input.Ids.Length)
        {
            throw new ArgumentException("无效批次");
        }
    }

    /// <summary>
    /// 串行探测草稿中可用的实际节点, 旧客户端提交多项时也不并发占用同一出口
    /// </summary>
    /// <param name="input">最多四个节点标识</param>
    /// <param name="profile">用于核对成员资格的草稿</param>
    /// <param name="client">固定连接至核心套接字的客户端</param>
    /// <param name="ct">调用方取消信号</param>
    /// <returns>保留单个失败结果的真实链路延迟</returns>
    internal static async Task<LadderBatchReply> TestAsync(LadderBatchRequest input, LadderProfileDocument profile,
        HttpClient client, CancellationToken ct)
    {
        Validate(input, profile, 4);
        var items = new List<LadderBatchItem>(input.Ids.Length);
        foreach (var id in input.Ids)
        {
            ct.ThrowIfCancellationRequested();
            if (!profile.Nodes.Any(n => n.Id == id && n.Available))
            {
                items.Add(new LadderBatchItem(id, 0, "missing"));
                continue;
            }

            try
            {
                var path = $"http://localhost/proxies/{id}/delay?timeout={LadderNodeHealth.TimeoutMs}" +
                    "&url=" + Uri.EscapeDataString(LadderNodeHealth.TestUrl) + "&expected=204";
                using var reply = await client.GetAsync(path, ct);
                if (reply.StatusCode == HttpStatusCode.NotFound)
                {
                    items.Add(new LadderBatchItem(id, 0, "unpublished"));
                    continue;
                }

                reply.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await reply.Content.ReadAsByteArrayAsync(ct));
                if (doc.RootElement.TryGetProperty("delay", out var value) && value.TryGetInt32(out var delay) && delay > 0)
                {
                    items.Add(new LadderBatchItem(id, delay));
                    continue;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or IOException or OperationCanceledException or JsonException or InvalidOperationException)
            {
                // 内核会在上游超时时返回非成功状态, 其余节点仍需收集独立结果
            }

            items.Add(new LadderBatchItem(id, 0, "unreachable"));
        }

        return new LadderBatchReply(profile.Version, items.ToArray());
    }

    /// <summary>
    /// 并行下载至多三份服务端保存的订阅, 成功项统一合并后在写事务内再次核对版本
    /// </summary>
    /// <param name="input">调用方期望的版本和订阅标识</param>
    /// <param name="store">当前应用的私有草稿存储</param>
    /// <param name="download">受限的订阅下载函数</param>
    /// <param name="ct">中断时不提交未完成的批次</param>
    /// <param name="meteredNodes">已有累计流量记录的节点标识集合, 刷新时保留其历史元数据</param>
    /// <returns>保存版本及每份订阅的独立结果</returns>
    internal static async Task<LadderBatchReply> RefreshAsync(LadderBatchRequest input, LadderStore store,
        Func<string?, CancellationToken, Task<string>> download, CancellationToken ct,
        IReadOnlySet<string>? meteredNodes = null)
    {
        var profile = await store.ReadProfileAsync(ct);
        Validate(input, profile, 3);
        var updates = await Task.WhenAll(input.Ids.Select(async id =>
        {
            var source = profile.Subscriptions.FirstOrDefault(s => s.Id == id);
            if (source?.Url == null)
            {
                return new Update(new LadderBatchItem(id, 0, "missing"), null, []);
            }

            try
            {
                var raw = await download(source.Url, ct);
                var (nodes, skipped) = LadderLogic.ParseNodes(raw, id);
                if (nodes.Length == 0)
                {
                    throw new ArgumentException("无有效节点");
                }

                foreach (var node in nodes)
                {
                    var proxy = LadderPolicyCompiler.CompileNode(LadderMappers.ToEngineNode(node));
                    var auth = node.Protocol is "vless" or "vmess" ? "uuid" : "password";
                    if (string.IsNullOrWhiteSpace(proxy[auth]?.ToString()))
                    {
                        throw new ArgumentException("缺少节点参数");
                    }
                }

                return new Update(new LadderBatchItem(id, nodes.Length), source with
                {
                    Updated = DateTimeOffset.UtcNow.ToString("O"),
                    Report = new LadderImportReportDto(nodes.Length, skipped)
                }, nodes);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is LadderException or HttpRequestException or IOException or OperationCanceledException or ArgumentException
                    or JsonException or FormatException or InvalidOperationException or OverflowException)
            {
                var error = ex is ArgumentException or JsonException or FormatException or InvalidOperationException or OverflowException
                    ? "invalid" : "download";
                return new Update(new LadderBatchItem(id, 0, error), null, []);
            }
        }));

        var next = profile;
        foreach (var update in updates)
        {
            if (update.Source is { } source)
            {
                next = next with
                {
                    Nodes = MergeNodes(next, source.Id, update.Nodes, meteredNodes),
                    Subscriptions = next.Subscriptions.Select(s => s.Id == source.Id ? source : s).ToArray()
                };
            }
        }

        ct.ThrowIfCancellationRequested();
        var saved = ReferenceEquals(next, profile) ? profile : await store.SaveProfileAsync(profile.Version, next, ct,
            onlyChecked: next.Nodes.SequenceEqual(profile.Nodes));
        return new LadderBatchReply(saved.Version, updates.Select(x => x.Result).ToArray());
    }

    /// <summary>
    /// 仅在本次刷新中保存未提交的订阅候选
    /// </summary>
    /// <param name="Result">脱敏后的状态</param>
    /// <param name="Source">失败时为空, 旧订阅不变</param>
    /// <param name="Nodes">解析成功的节点, 仅服务端使用</param>
    private sealed record Update(LadderBatchItem Result, LadderSubscriptionDto? Source, LadderNodeDto[] Nodes);

    /// <summary>
    /// 同一订阅中双方均唯一的原名优先继承标识, 重名时只接受可核对的原链接或端点
    /// </summary>
    /// <param name="profile">包含原节点和当前引用的草稿</param>
    /// <param name="source">本次成功刷新的订阅标识</param>
    /// <param name="incoming">本次解析出的新节点</param>
    /// <param name="meteredNodes">已有累计流量的节点标识集合, 不随订阅下线被自动清理</param>
    /// <returns>保留绑定, 规则, 流量记录与组成员引用的合并结果</returns>
    private static LadderNodeDto[] MergeNodes(LadderProfileDocument profile, string source, LadderNodeDto[] incoming,
        IReadOnlySet<string>? meteredNodes = null)
    {
        var previous = profile.Nodes.Where(x => x.Subscription == source).ToArray();
        var old = previous.ToDictionary(x => x.Id);
        var pending = incoming.ToDictionary(x => x.Id);
        var replacements = new Dictionary<string, LadderNodeDto>();
        var policy = profile.Policy;
        void Match<TKey>(Func<LadderNodeDto, TKey> key, Func<LadderNodeDto, bool>? eligible = null) where TKey : notnull
        {
            // 每轮均以两份完整快照检查唯一性, 避免去掉一个精确命中项后把重名误判成唯一
            var candidates = previous.GroupBy(key).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
            foreach (var group in incoming.GroupBy(key).Where(g => g.Count() == 1))
            {
                var node = group.Single();
                if (pending.ContainsKey(node.Id) && candidates.TryGetValue(group.Key, out var match) &&
                    old.ContainsKey(match.Id) && (eligible == null || eligible(node) && eligible(match)))
                {
                    replacements[match.Id] = node with { Id = match.Id, Alias = match.Alias };
                    old.Remove(match.Id);
                    pending.Remove(node.Id);
                }
            }
        }

        // 锁定的是该订阅中的逻辑节点, IP 和密钥轮换乃至端点互换都不能改写绑定
        Match(x => x.Name, x => !string.IsNullOrWhiteSpace(x.Name));
        Match(x => x.RawUri ?? "", x => !string.IsNullOrEmpty(x.RawUri));
        Match(x => (x.Protocol, x.Name, x.Server, x.Port));
        Match(x => (x.Protocol, x.Server, x.Port));
        var used = policy.Groups.SelectMany(g => g.Members).Concat(policy.Bindings.Select(b => b.Outbound))
            .Concat(policy.Rules.Select(r => r.Outbound)).Concat((policy.DnsPolicy?.Rules ?? []).Select(r => r.Outbound))
            .Append(policy.Settings.Outbound).ToHashSet();
        return profile.Nodes.Where(n => !old.ContainsKey(n.Id) || used.Contains(n.Id) || n.Alias != null ||
                meteredNodes?.Contains(n.Id) == true)
            .Select(n => old.ContainsKey(n.Id) ? n with { Available = false, RawUri = null } : replacements.GetValueOrDefault(n.Id, n))
            .Concat(pending.Values).ToArray();
    }
}
