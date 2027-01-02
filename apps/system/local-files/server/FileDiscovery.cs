using System.Text;

namespace MistyBerry.Files.Server;

/// <summary>
/// 对已授权目录执行只读文件匹配, 真实位置只能由文件管理当前账号一次性兑换
/// </summary>
internal static class FileDiscovery
{
    /// <summary>
    /// 短期定位引用, 退出后失效, 不向调用应用透露路径或内部版本
    /// </summary>
    private static readonly Dictionary<string, (long Owner, string Root, string Key, long Until)> reveals = [];

    /// <summary>
    /// 仅信任内核转发时追加的目录头, 兑换入口不能由应用服务代理调用
    /// </summary>
    /// <param name="caller">内核正在验证的前台账号</param>
    /// <param name="request">文件服务请求</param>
    /// <param name="action">已注册的定位或查询入口</param>
    /// <param name="body">固定字段的请求正文</param>
    /// <param name="ct">断线或超时取消信号</param>
    /// <returns>提供方查询摘要或仅供文件管理本人的定位结果</returns>
    internal static JsonObject Handle(MistyBerryCallerIdentity caller, HttpRequest request, string action, JsonObject body,
        CancellationToken ct)
    {
        if (caller.AccountId <= 0 || !request.Headers.ContainsKey(MistyBerryAppHost.HeaderTraceId) || request.QueryString.HasValue)
        {
            throw new UnauthorizedAccessException();
        }
        var executor = new HostLocalFileExecutor(new HostFileOperationRequest
        {
            HomeDirectory = LinuxAccounts.Home(caller), Operation = List, ShowHidden = false
        });
        if (action == "discovery/reveal" && body.Count == 1 && body["reference"]?.GetValue<string>() is { Length: 32 } token)
        {
            return Reveal(executor, caller.AccountId, token, ct);
        }
        var encoded = request.Headers["X-MistyBerry-Source-Root"].ToString();
        if (action != "discovery/query" || caller.IsAdmin || caller.SudoActive || encoded.Length == 0 ||
            !Guid.TryParseExact(request.Headers["X-MistyBerry-Source-Generation"], "N", out _))
        {
            throw new UnauthorizedAccessException();
        }
        return Query(executor, caller.AccountId, Encoding.UTF8.GetString(Convert.FromBase64String(encoded)), body, ct);
    }

    /// <summary>
    /// 文件名匹配遵循现有盲区和忽略规则, 只把版本指纹交给内核用于下一次复核
    /// </summary>
    /// <param name="executor">非提权用户的文件执行器</param>
    /// <param name="owner">目录所属账号</param>
    /// <param name="root">选择器已核对的根目录</param>
    /// <param name="body">内核组装的工具请求</param>
    /// <param name="ct">目录扫描取消信号</param>
    /// <returns>限定到二十项的名称, 单一版本的属性或定位引用</returns>
    internal static JsonObject Query(HostLocalFileExecutor executor, long owner, string root, JsonObject body, CancellationToken ct)
    {
        var action = body["action"]?.GetValue<string>();
        if (action == "files.search" && body["query"]?.GetValue<string>()?.Trim() is { Length: > 0 and <= 120 } query &&
            body["limit"]?.GetValue<int>() is int limit and >= 1 and <= 20 && !query.Any(char.IsControl))
        {
            var items = new JsonArray();
            foreach (var entry in executor.SourceSnapshot(root, ct)["files"]!.AsArray())
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(entry!["path"]!.GetValue<string>());
                if (!name.Contains(query, StringComparison.OrdinalIgnoreCase) || name.Any(char.IsControl))
                {
                    continue;
                }
                var key = FileIndex.Fingerprint(entry);
                if (executor.ResolveVersion(root, key, ct) != null)
                {
                    items.Add((JsonNode)new JsonObject { ["name"] = name, ["key"] = key });
                    if (items.Count == limit)
                    {
                        break;
                    }
                }
            }
            return new JsonObject { ["items"] = items };
        }
        if (body["key"]?.GetValue<string>() is not { Length: 64 } version ||
            executor.ResolveVersion(root, version, ct) is not { } row)
        {
            throw new UnauthorizedAccessException();
        }
        if (action == "files.stat")
        {
            return new JsonObject
            {
                ["name"] = Path.GetFileName(row["path"]!.GetValue<string>()),
                ["size"] = row["size"]!.DeepClone(),
                ["modifiedAtMs"] = (row["modified"]!.GetValue<long>() - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond
            };
        }
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (action != "files.locate" || body["until"]?.GetValue<long>() is not long until || until <= now)
        {
            throw new UnauthorizedAccessException();
        }
        var reference = Guid.NewGuid().ToString("N");
        lock (reveals)
        {
            if (reveals.Count >= 256)
            {
                reveals.Remove(reveals.MinBy(pair => pair.Value.Until).Key);
            }
            reveals.Add(reference, (owner, root, version, Math.Min(until, now + 120000)));
        }
        return new JsonObject { ["reference"] = reference };
    }

    /// <summary>
    /// 在原账号中原子领取定位引用, 复核最新文件版本和盲区后才允许桌面导航
    /// </summary>
    /// <param name="executor">原账号的普通权限执行器</param>
    /// <param name="owner">当前文件管理账号</param>
    /// <param name="token">一次性定位引用</param>
    /// <param name="ct">调用取消信号</param>
    /// <returns>仅交付给文件管理自身的路径</returns>
    internal static JsonObject Reveal(HostLocalFileExecutor executor, long owner, string token, CancellationToken ct)
    {
        (long Owner, string Root, string Key, long Until) item;
        lock (reveals)
        {
            if (!reveals.TryGetValue(token, out item) || item.Owner != owner || !reveals.Remove(token))
            {
                throw new UnauthorizedAccessException();
            }
        }
        if (item.Until <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() ||
            executor.ResolveVersion(item.Root, item.Key, ct) is not { } row ||
            item.Until <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
        {
            throw new UnauthorizedAccessException();
        }
        var path = executor.Check(Path.Combine(item.Root, row["path"]!.GetValue<string>()), false);
        return new JsonObject { ["path"] = path };
    }
}
