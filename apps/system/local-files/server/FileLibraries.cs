namespace MistyBerry.Files.Server;

/// <summary>
/// 应用库返回的单个前台用户来源, 仅在当前请求内有效
/// </summary>
/// <param name="Id">本次授权代次</param>
/// <param name="Root">真实目录路径</param>
/// <param name="Expires">授权到期的时间戳毫秒数</param>
internal sealed record LibraryRoot(string Id, string Root, long? Expires = null);

/// <summary>
/// 按清单服务动态发现和聚合用户的文件库
/// </summary>
internal sealed partial class FileApi
{
    /// <summary>
    /// 通过服务总线读取单个提供者的当前账号目录, 单个应用不可用时隔离其结果
    /// </summary>
    /// <param name="sdk">内核服务总线客户端</param>
    /// <param name="provider">内核发现的应用库</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>有效来源列表, 不可用时返回空引用</returns>
    private static async Task<LibraryRoot[]?> ReadRootsAsync(IMistyBerryKernelSdkClient sdk, MistyBerrySdkAppServiceInfo provider, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var response = await sdk.InvokeAppServiceAsync(provider.AppId, provider.ServiceId, HttpMethod.Get, "roots", ct: timeout.Token);
            var roots = await response.Content.ReadFromJsonAsync(FilesJson.Default.LibraryRootArray, timeout.Token);
            if (roots is null || roots.Any(r => r is null || string.IsNullOrWhiteSpace(r.Id) ||
                string.IsNullOrWhiteSpace(r.Root) || !Path.IsPathFullyQualified(r.Root) || r.Root.Contains('\0')))
            {
                return null;
            }
            return roots.OrderBy(r => r.Id, StringComparer.Ordinal).ToArray();
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or JsonException or IOException ||
            ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>
    /// 仅发现清单中有效的库标识, 相同标识由多个应用联合提供
    /// </summary>
    /// <param name="services">在途用户可见的服务列表</param>
    /// <returns>按库标识分组并按应用标识稳定排序的提供者</returns>
    internal static ILookup<string, MistyBerrySdkAppServiceInfo> GroupLibraries(IEnumerable<MistyBerrySdkAppServiceInfo> services) =>
        services.Where(s => s.HasBackend && s.RequiredCapability == "service.files.libraries" &&
                s.ServiceId.StartsWith("library-", StringComparison.Ordinal) && s.ServiceId.Length is > 8 and <= 64 &&
                s.ServiceId[8..].All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            .OrderBy(s => s.AppId, StringComparer.Ordinal)
            .DistinctBy(s => (s.AppId, s.ServiceId))
            .ToLookup(s => s.ServiceId[8..], StringComparer.Ordinal);

    /// <summary>
    /// 从清单获取库目录或合并指定库, 返回前再次核对全部参与者的来源代次
    /// </summary>
    /// <param name="sdk">内核服务总线客户端</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>库目录或只读文件分页</returns>
    internal async Task<IResult> LibrariesAsync(IMistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        var libraries = GroupLibraries((await sdk.ListAppServicesAsync(ct)).Items);
        if (id.Length == 0)
        {
            var catalog = new JsonArray();
            foreach (var group in libraries.OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                catalog.Add((JsonNode)new JsonObject { ["key"] = group.Key, ["name"] = group.First().Name });
            }
            return ArrayResult(catalog);
        }
        var providers = libraries[id].ToArray();
        if (providers.Length == 0)
        {
            throw Missing();
        }
        var snapshots = await Task.WhenAll(providers.Select(p => ReadRootsAsync(sdk, p, ct)));
        var failed = snapshots.Count(s => s is null);
        if (failed == snapshots.Length)
        {
            throw new FileFault(503, "library_unavailable", "无法访问文件库");
        }
        var roots = snapshots.SelectMany(s => s ?? []).DistinctBy(r => r.Root, StringComparer.Ordinal).ToArray();
        var executor = new HostLocalFileExecutor(new() { HomeDirectory = home, Operation = List, ShowHidden = false });
        var data = LibraryPage(executor, roots, Value("search") ?? "", Page, Limit, ct);
        var current = await Task.WhenAll(providers.Select((provider, i) =>
            snapshots[i] is { Length: > 0 } ? ReadRootsAsync(sdk, provider, ct) : Task.FromResult(snapshots[i])));
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        for (var i = 0; i < snapshots.Length; i++)
        {
            if (snapshots[i] is { } before && (current[i] is not { } after ||
                !before.SequenceEqual(after) || before.Any(r => r.Expires <= now)))
            {
                throw new FileFault(409, "library_changed", "文件库已变化, 请刷新");
            }
        }
        data["unavailable"] = data["unavailable"]!.GetValue<int>() + failed;
        return Json(data);
    }

    /// <summary>
    /// 排除隐藏项与符号链接, 对失效来源单独计数并保留其他目录的同名项
    /// </summary>
    /// <param name="executor">当前账号的文件执行器</param>
    /// <param name="roots">有效来源清单</param>
    /// <param name="search">文件名过滤条件</param>
    /// <param name="page">从一开始的页码</param>
    /// <param name="limit">单页容量</param>
    /// <param name="ct">取消信号</param>
    /// <returns>按目录优先和真实路径稳定排序的结果</returns>
    internal static JsonObject LibraryPage(HostLocalFileExecutor executor, LibraryRoot[] roots, string search,
        int page, int limit, CancellationToken ct)
    {
        var entries = new List<HostFileEntryItem>();
        var unavailable = 0;
        foreach (var root in roots)
        {
            ct.ThrowIfCancellationRequested();
            var start = entries.Count;
            try
            {
                var path = executor.Check(root.Root, false);
                if (path != root.Root)
                {
                    throw new UnauthorizedAccessException();
                }
                foreach (var item in executor.Children(path))
                {
                    ct.ThrowIfCancellationRequested();
                    if (item.EntryKind is "file" or "directory" && item.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
                    {
                        entries.Add(item);
                    }
                }
            }
            catch (Exception ex) when (ex is FileFault or UnauthorizedAccessException or IOException)
            {
                entries.RemoveRange(start, entries.Count - start);
                unavailable++;
            }
        }
        var items = entries.OrderByDescending(x => x.EntryKind == "directory")
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Path, StringComparer.Ordinal)
            .Skip((page - 1) * limit).Take(limit).ToArray();
        return new JsonObject
        {
            ["items"] = JsonSerializer.SerializeToNode(items, FilesJson.Default.HostFileEntryItemArray),
            ["total"] = entries.Count,
            ["sources"] = roots.Length,
            ["unavailable"] = unavailable
        };
    }
}
