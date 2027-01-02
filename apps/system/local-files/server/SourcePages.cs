namespace MistyBerry.Files.Server;

/// <summary>
/// 将大目录变更拆分为有限响应, 续页时以当前授权和可见性重新解析指纹
/// </summary>
internal sealed partial class HostLocalFileExecutor
{
    /// <summary>
    /// 仅在进程内短时保存尚未交付的指纹, 过期时从上次提交的游标重新请求
    /// </summary>
    /// <param name="Grant">已核验的委托代次</param>
    /// <param name="Volume">授权根物理标识</param>
    /// <param name="Cursor">所有分片完成后才能采用的增量游标</param>
    /// <param name="Files">尚未交付的文件指纹</param>
    /// <param name="Removed">尚未交付的移除项, 全量快照为空引用</param>
    /// <param name="Expiry">过期的单调毫秒时间</param>
    private sealed record PendingPage(string Grant, string? Volume, string? Cursor, Queue<string> Files,
        Queue<string>? Removed, long Expiry);

    /// <summary>
    /// 单次消费的分页票据, 总量受控且不包含原始路径或文件内容
    /// </summary>
    private static readonly Dictionary<string, PendingPage> Pages = new();

    /// <summary>
    /// 一个目录响应的最大传输预算以字节估算, 给内核复核缓冲保留余量
    /// </summary>
    private const int PageBudget = 5500000;

    /// <summary>
    /// 返回首页, 超过传输预算时只保留未交付项的指纹
    /// </summary>
    /// <param name="grant">委托代次</param>
    /// <param name="data">通过隐私过滤的快照或增量</param>
    /// <param name="volume">目录物理标识或空</param>
    /// <returns>首个响应及可选续页票据</returns>
    internal static JsonObject FirstPage(string grant, JsonObject data, string? volume)
    {
        var files = data["files"]!.AsArray();
        var removed = data["removed"]?.AsArray();
        var page = new PendingPage(grant, volume, data["cursor"]?.ToString(), new Queue<string>(),
            removed is null ? null : new Queue<string>(), Environment.TickCount64 + 60000);
        var cost = 0;
        var size = 0;
        foreach (var row in files)
        {
            cost += 320 + row!["path"]!.GetValue<string>().Length * 6;
            if (cost <= PageBudget)
            {
                size++;
            }
            else
            {
                page.Files.Enqueue(row["key"]?.ToString() ?? FileIndex.Fingerprint(row));
            }
        }
        if (removed is not null)
        {
            var available = Math.Max(0, PageBudget - cost) / 68;
            foreach (var key in removed.Skip(available))
            {
                page.Removed!.Enqueue(key!.ToString());
            }
        }
        if (page.Files.Count == 0 && page.Removed is not { Count: > 0 })
        {
            data["volume"] = volume;
            return data;
        }
        var subset = new JsonArray([.. files.Take(size).Select(file => file!.DeepClone())]);
        var deleted = removed is null ? null :
            new JsonArray([.. removed.Take(removed.Count - page.Removed!.Count).Select(key => key!.DeepClone())]);
        return PageResponse(page, subset, deleted);
    }

    /// <summary>
    /// 读取并作废当前页票据, 对照最新目录规则验证文件, 任一变化均取消本次对账
    /// </summary>
    /// <param name="root">授权目录</param>
    /// <param name="grant">已核验的委托代次</param>
    /// <param name="ticket">不透明的续页票据</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>下一页变更集合</returns>
    internal JsonObject ContinuePage(string root, string grant, string ticket, CancellationToken ct)
    {
        PendingPage page;
        lock (Pages)
        {
            if (!Pages.TryGetValue(ticket, out var pending) || pending.Grant != grant || pending.Expiry <= Environment.TickCount64)
            {
                throw new FileFault(409, "source_page_expired", "扫描游标失效, 请重新对账");
            }
            page = pending;
            Pages.Remove(ticket);
        }
        var files = new JsonArray();
        var budget = PageBudget;
        var rules = new Dictionary<string, GitIgnoreMatcher>(StringComparer.Ordinal);
        while (budget > 32768 && page.Files.TryDequeue(out var key))
        {
            var row = ResolveVersion(root, key, ct, rules)
                ?? throw new FileFault(409, "source_page_changed", "目录已变化, 请重新对账");
            row["key"] = key;
            budget -= 320 + row["path"]!.GetValue<string>().Length * 6;
            files.Add((JsonNode)row);
        }
        JsonArray? deleted = null;
        if (page.Removed is not null)
        {
            deleted = [];
            while (budget > 68 && page.Removed.TryDequeue(out var key))
            {
                deleted.Add((JsonNode)key);
                budget -= 68;
            }
        }
        return PageResponse(page, files, deleted);
    }

    /// <summary>
    /// 尚有未交付记录时发放新票据, 只有最后一页才交付检查点
    /// </summary>
    /// <param name="page">剩余指纹及委托</param>
    /// <param name="files">本页文件</param>
    /// <param name="deleted">本页移除指纹或空引用</param>
    /// <returns>供内核复核并转交的有界清单</returns>
    private static JsonObject PageResponse(PendingPage page, JsonArray files, JsonArray? deleted)
    {
        var result = new JsonObject { ["files"] = files, ["removed"] = deleted, ["volume"] = page.Volume };
        if (page.Files.Count == 0 && page.Removed is not { Count: > 0 })
        {
            result["cursor"] = page.Cursor;
            return result;
        }
        var ticket = "p" + Guid.NewGuid().ToString("N");
        lock (Pages)
        {
            foreach (var key in Pages.Where(item => item.Value.Expiry <= Environment.TickCount64).Select(item => item.Key).ToArray())
            {
                Pages.Remove(key);
            }
            while (Pages.Count >= 16 || Pages.Values.Sum(p => p.Files.Count + (p.Removed?.Count ?? 0))
                + page.Files.Count + (page.Removed?.Count ?? 0) > 1048576)
            {
                Pages.Remove(Pages.Keys.First());
            }
            Pages.Add(ticket, page);
        }
        result["nextPage"] = ticket;
        return result;
    }
}
