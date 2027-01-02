using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Docker.Server;

/// <summary>
/// 读取 Docker 的可选字段并兼容缺失的统计信息
/// </summary>
internal static class Fields
{
    /// <summary>
    /// 读取文本字段
    /// </summary>
    /// <param name="node">数据节点</param>
    /// <param name="key">字段名</param>
    /// <returns>文本或空串</returns>
    internal static string Text(this JsonNode? node, string key) => node?[key]?.ToString() ?? "";

    /// <summary>
    /// 读取整数指标
    /// </summary>
    /// <param name="node">数据节点</param>
    /// <param name="key">字段名</param>
    /// <returns>可选整数</returns>
    internal static long? Number(this JsonNode? node, string key) =>
        long.TryParse(node.Text(key), out var value) ? value : null;

    /// <summary>
    /// 读取布尔标志
    /// </summary>
    /// <param name="node">数据节点</param>
    /// <param name="key">字段名</param>
    /// <returns>是否显式开启</returns>
    internal static bool Flag(this JsonNode? node, string key) =>
        bool.TryParse(node.Text(key), out var value) && value;

    /// <summary>
    /// 枚举非空数组元素
    /// </summary>
    /// <param name="node">数据节点</param>
    /// <returns>元素序列</returns>
    internal static IEnumerable<JsonNode> Items(this JsonNode? node) =>
        node is JsonArray array ? array.OfType<JsonNode>() : [];
}

/// <summary>
/// 将固定的容器引擎操作映射到内核代理
/// </summary>
/// <param name="sdk">内核能力客户端</param>
internal sealed class Engine(IMistyBerryKernelSdkClient sdk)
{
    /// <summary>
    /// 限制容器和镜像标识为单个安全路径段
    /// </summary>
    /// <param name="id">资源标识</param>
    /// <returns>通过校验的标识</returns>
    internal static string Id(string id)
    {
        if (id.Length is < 1 or > 256 || !char.IsAsciiLetterOrDigit(id[0]) ||
            id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.' or ':')))
        {
            throw new ArgumentException(nameof(id));
        }
        return id;
    }

    /// <summary>
    /// 识别引擎未启动或宿主代理无法连接
    /// </summary>
    /// <param name="error">异常信息</param>
    /// <returns>是否属于离线故障</returns>
    internal static bool Offline(MistyBerrySdkException error) =>
        error.ErrorCode == "docker_unavailable" || error.StatusCode is 502 or 503 or 504;

    /// <summary>
    /// 通过导出的 SDK 转发引擎请求并检查上游状态
    /// </summary>
    /// <param name="path">受控相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="method">请求方法</param>
    /// <param name="body">请求正文</param>
    /// <returns>上游响应节点</returns>
    internal async Task<JsonNode> Proxy(string path, CancellationToken ct, string method = "GET", string? body = null)
    {
        var result = await sdk.ProxyDockerAsync(new(method, path, body), ct);
        if ((result.StatusCode is < 200 or >= 300) && result.StatusCode != 304)
        {
            throw new MistyBerrySdkException(result.StatusCode >= 500 ? 502 : result.StatusCode, "docker_request_failed", path);
        }
        return string.IsNullOrWhiteSpace(result.Body) ? new JsonObject() : JsonNode.Parse(result.Body) ?? new JsonObject();
    }

    /// <summary>
    /// 将离线的清单查询降级为空结果并保留权限错误
    /// </summary>
    /// <param name="path">受控相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>资源数据或空值</returns>
    private async Task<JsonNode?> Optional(string path, CancellationToken ct)
    {
        try
        {
            return await Proxy(path, ct);
        }
        catch (MistyBerrySdkException error) when (Offline(error) || error.StatusCode is 404 or 500)
        {
            return null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>
    /// 获取运行和停止的容器以匹配项目归属
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>原始容器列表</returns>
    internal async Task<JsonArray> Inventory(CancellationToken ct) =>
        await Optional("/containers/json?all=1", ct) as JsonArray ?? [];

    /// <summary>
    /// 汇总引擎状态和资源占用并在离线时保留完整响应结构
    /// </summary>
    /// <param name="caller">网关注入的调用身份</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>引擎概览</returns>
    internal async Task<JsonObject> Overview(MistyBerryCallerIdentity caller, CancellationToken ct)
    {
        JsonNode? info = null;
        var connected = false;
        try
        {
            info = await Proxy("/info", ct);
            connected = true;
        }
        catch (MistyBerrySdkException error) when (Offline(error) || error.StatusCode is 404 or 500)
        {
            connected = error.ErrorCode.StartsWith("docker_", StringComparison.Ordinal);
        }
        catch (Exception error) when (error is HttpRequestException || error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            connected = false;
        }
        var version = info is null ? null : await Optional("/version", ct);
        var disk = info is null ? null : await Optional("/system/df", ct);
        var networks = info is null ? null : await Optional("/networks", ct);
        var volumes = info is null ? null : disk?["Volumes"] ?? (await Optional("/volumes", ct))?["Volumes"];
        var cache = disk?["BuildCache"].Items();
        var writable = disk?["Containers"].Items();
        var images = disk?["Images"].Items();
        var free = cache?.Where(x => !x.Flag("InUse")).Sum(x => x.Number("Size")) +
            (writable?.Where(x => x.Text("State") != "running").Sum(x => x.Number("SizeRw")) ?? 0) +
            (images?.Where(x => x.Number("Containers") == 0)
                .Sum(x => Math.Max(0, (x.Number("Size") ?? 0) - Math.Max(0, x.Number("SharedSize") ?? 0))) ?? 0) +
            volumes.Items().Where(x => x["UsageData"].Number("RefCount") == 0)
                .Sum(x => x["UsageData"].Number("Size"));
        return new JsonObject
        {
            ["engineAvailable"] = info != null, ["available"] = info != null,
            ["hostAgentConnected"] = connected, ["canManage"] = caller.SudoActive,
            ["serverVersion"] = version.Text("Version") is { Length: > 0 } v ? v : info.Text("ServerVersion"),
            ["apiVersion"] = version.Text("ApiVersion"), ["operatingSystem"] = info.Text("OperatingSystem"),
            ["architecture"] = info.Text("Architecture"), ["kernelVersion"] = info.Text("KernelVersion"),
            ["storageDriver"] = info.Text("Driver"), ["cgroupVersion"] = info.Text("CgroupVersion"),
            ["rootDir"] = info.Text("DockerRootDir"), ["cpus"] = info.Number("NCPU"),
            ["memoryTotalBytes"] = info.Number("MemTotal"), ["imagesCount"] = info.Number("Images") ?? 0,
            ["containersTotal"] = info.Number("Containers") ?? 0, ["containersRunning"] = info.Number("ContainersRunning") ?? 0,
            ["containersStopped"] = info.Number("ContainersStopped") ?? 0, ["containersPaused"] = info.Number("ContainersPaused") ?? 0,
            ["networksCount"] = networks.Items().Count(), ["volumesCount"] = volumes.Items().Count(),
            ["imagesSizeBytes"] = disk.Number("LayersSize"), ["containersSizeBytes"] = writable?.Sum(x => x.Number("SizeRw")),
            ["volumesSizeBytes"] = disk?["Volumes"].Items().Sum(x => x["UsageData"].Number("Size")),
            ["buildCacheSizeBytes"] = cache?.Sum(x => x.Number("Size")), ["reclaimableBytes"] = free
        };
    }

    /// <summary>
    /// 去除摘要算法前缀并截取至多十二个字符供展示
    /// </summary>
    /// <param name="id">资源标识</param>
    /// <returns>不含摘要算法的前十二个字符</returns>
    private static string Short(string id)
    {
        var value = id.Split(':')[^1];
        return value[..Math.Min(12, value.Length)];
    }

    /// <summary>
    /// 转换引擎创建时间
    /// </summary>
    /// <param name="item">资源条目</param>
    /// <returns>标准时间文本</returns>
    private static string Created(JsonNode item) =>
        DateTimeOffset.FromUnixTimeSeconds(item.Number("Created") ?? 0).ToString("O");

    /// <summary>
    /// 提取项目标签
    /// </summary>
    /// <param name="item">资源条目</param>
    /// <returns>项目名</returns>
    internal static string Project(JsonNode item) => item["Labels"].Text("com.docker.compose.project");

    /// <summary>
    /// 筛选容器并以有限并发采集运行指标
    /// </summary>
    /// <param name="query">查询条件</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已排序清单及总数</returns>
    internal async Task<JsonObject> Containers(IQueryCollection query, CancellationToken ct)
    {
        var all = query["all"].ToString() is not "false" and not "0";
        var raw = await Optional($"/containers/json?all={(all ? 1 : 0)}", ct);
        var search = query["search"].ToString().Trim();
        var items = raw.Items().Select(Container).Where(x =>
            new[] { "id", "name", "image", "composeProject", "composeService" }
                .Any(key => x.Text(key).Contains(search, StringComparison.OrdinalIgnoreCase))).ToArray();
        await Parallel.ForEachAsync(items.Where(x => x.Text("state") == "running"),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, Stats);
        var key = query["sortBy"].ToString() switch
        {
            "cpu" => "cpuPercent", "memory" => "memoryUsageBytes", "created" => "createdAt",
            "state" => "state", _ => "name"
        };
        IEnumerable<JsonObject> sorted = key is "cpuPercent" or "memoryUsageBytes"
            ? items.OrderBy(x => key == "cpuPercent" ? x[key]?.GetValue<double>() : (double?)x.Number(key))
            : items.OrderBy(x => x.Text(key), StringComparer.OrdinalIgnoreCase);
        if (query["sortOrder"] == "desc")
        {
            sorted = sorted.Reverse();
        }
        return new JsonObject { ["engineAvailable"] = raw != null, ["items"] = new JsonArray(sorted.ToArray()), ["total"] = items.Length };
    }

    /// <summary>
    /// 转换容器状态和端口映射
    /// </summary>
    /// <param name="item">资源条目</param>
    /// <returns>桌面容器条目</returns>
    private static JsonObject Container(JsonNode item)
    {
        var id = item.Text("Id");
        var name = item["Names"].Items().FirstOrDefault()?.ToString().TrimStart('/') ?? Short(id);
        var project = Project(item);
        var ports = item["Ports"].Items().Select(x => new JsonObject
        {
            ["ip"] = x.Text("IP"), ["privatePort"] = x.Number("PrivatePort"),
            ["publicPort"] = x.Number("PublicPort"), ["protocol"] = x.Text("Type")
        });
        return new JsonObject
        {
            ["id"] = id, ["shortId"] = Short(id), ["name"] = name, ["image"] = item.Text("Image"),
            ["command"] = item.Text("Command"), ["state"] = item.Text("State"), ["status"] = item.Text("Status"),
            ["createdAt"] = Created(item), ["ports"] = new JsonArray(ports.ToArray()),
            ["composeProject"] = project.Length > 0 ? project : null,
            ["composeService"] = item["Labels"].Text("com.docker.compose.service"),
            ["protected"] = name.StartsWith("mistyberry-", StringComparison.OrdinalIgnoreCase) || project == "mistyberry",
            ["cpuPercent"] = null, ["memoryUsageBytes"] = null, ["memoryLimitBytes"] = null,
            ["memoryPercent"] = null, ["networkRxBytes"] = null, ["networkTxBytes"] = null
        };
    }

    /// <summary>
    /// 计算两次样本间的处理器用量及实际内存和网络计数
    /// </summary>
    /// <param name="item">资源条目</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>统计采集任务</returns>
    private async ValueTask Stats(JsonObject item, CancellationToken ct)
    {
        var data = await Optional($"/containers/{Id(item.Text("id"))}/stats?stream=false", ct);
        if (data is null)
        {
            return;
        }
        var cpu = data["cpu_stats"];
        var prior = data["precpu_stats"];
        var delta = cpu?["cpu_usage"].Number("total_usage") - prior?["cpu_usage"].Number("total_usage");
        var system = cpu.Number("system_cpu_usage") - prior.Number("system_cpu_usage");
        if (system > 0 && delta >= 0)
        {
            item["cpuPercent"] = 100d * delta / system * (cpu.Number("online_cpus") ?? 1);
        }
        var memory = data["memory_stats"];
        var inactive = memory?["stats"].Number("inactive_file") ?? memory?["stats"].Number("total_inactive_file") ?? 0;
        var usage = memory.Number("usage");
        var used = usage > inactive ? usage - inactive : usage;
        var limit = memory.Number("limit");
        item["memoryUsageBytes"] = used;
        item["memoryLimitBytes"] = limit;
        item["memoryPercent"] = limit > 0 ? 100d * used / limit : null;
        if (data["networks"] is JsonObject networks)
        {
            item["networkRxBytes"] = networks.Sum(x => x.Value.Number("rx_bytes"));
            item["networkTxBytes"] = networks.Sum(x => x.Value.Number("tx_bytes"));
        }
    }

    /// <summary>
    /// 查询镜像标签及使用计数
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>镜像清单</returns>
    internal async Task<JsonArray> Images(CancellationToken ct)
    {
        var raw = await Optional("/images/json?all=1", ct);
        var counts = (await Inventory(ct)).Items().ToLookup(x => x.Text("ImageID"));
        return new JsonArray(raw.Items().Select(item =>
        {
            var id = item.Text("Id");
            var tags = item["RepoTags"] as JsonArray ?? [];
            return new JsonObject
            {
                ["id"] = id, ["shortId"] = Short(id), ["repoTags"] = tags.DeepClone(),
                ["repoDigests"] = item["RepoDigests"]?.DeepClone() ?? new JsonArray(),
                ["sizeBytes"] = item.Number("Size"), ["createdAt"] = Created(item),
                ["containersCount"] = counts[id].Count(),
                ["dangling"] = !tags.Items().Any(t => !t.ToString().Contains("<none>"))
            };
        }).ToArray());
    }

    /// <summary>
    /// 查询网络地址和连接的容器数
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>网络清单</returns>
    internal async Task<JsonArray> Networks(CancellationToken ct)
    {
        var raw = await Optional("/networks", ct);
        var connections = (await Inventory(ct)).Items()
            .SelectMany(x => (x["NetworkSettings"]?["Networks"] as JsonObject ?? []).Select(n => n.Value.Text("NetworkID")))
            .ToLookup(x => x);
        return new JsonArray(raw.Items().Select(item =>
        {
            var id = item.Text("Id");
            var name = item.Text("Name");
            var config = item["IPAM"]?["Config"].Items().FirstOrDefault();
            return new JsonObject
            {
                ["id"] = id, ["shortId"] = Short(id), ["name"] = name, ["driver"] = item.Text("Driver"),
                ["scope"] = item.Text("Scope"), ["internal"] = item.Flag("Internal"), ["subnet"] = config.Text("Subnet"),
                ["gateway"] = config.Text("Gateway"), ["containersCount"] = Math.Max(connections[id].Count(),
                    (item["Containers"] as JsonObject)?.Count ?? 0),
                ["createdAt"] = item.Text("Created"), ["builtin"] = name is "host" or "bridge" or "none"
            };
        }).ToArray());
    }

    /// <summary>
    /// 查询数据卷并合并磁盘统计
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>数据卷清单</returns>
    internal async Task<JsonArray> Volumes(CancellationToken ct)
    {
        var raw = await Optional("/volumes", ct);
        var disk = await Optional("/system/df", ct);
        var usage = (disk?["Volumes"]).Items().ToLookup(x => x.Text("Name"));
        return new JsonArray((raw?["Volumes"]).Items().Select(item =>
        {
            var name = item.Text("Name");
            var stats = usage[name].FirstOrDefault()?["UsageData"] ?? item["UsageData"];
            return new JsonObject
            {
                ["name"] = name, ["driver"] = item.Text("Driver"), ["mountpoint"] = item.Text("Mountpoint"),
                ["scope"] = item.Text("Scope"), ["sizeBytes"] = stats.Number("Size"),
                ["containersCount"] = stats.Number("RefCount"), ["createdAt"] = item.Text("CreatedAt")
            };
        }).ToArray());
    }

    /// <summary>
    /// 按白名单控制容器生命周期
    /// </summary>
    /// <param name="id">资源标识</param>
    /// <param name="input">操作参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>操作回执</returns>
    internal async Task<JsonObject> Control(string id, JsonObject input, CancellationToken ct)
    {
        var action = input.Text("action");
        if (action == "remove")
        {
            await Proxy($"/containers/{id}?force={input.Flag("force")}&v={input.Flag("removeVolumes")}", ct, "DELETE");
        }
        else if (action is "start" or "stop" or "restart" or "pause" or "unpause")
        {
            await Proxy($"/containers/{id}/{action}", ct, "POST");
        }
        else
        {
            throw new ArgumentException(nameof(action));
        }
        return new JsonObject { ["id"] = id, ["action"] = action, ["succeeded"] = true };
    }

    /// <summary>
    /// 移除镜像并返回删除详情
    /// </summary>
    /// <param name="id">资源标识</param>
    /// <param name="force">是否强制移除</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>移除结果</returns>
    internal async Task<JsonObject> RemoveImage(string id, bool force, CancellationToken ct)
    {
        var data = await Proxy($"/images/{id}?force={force}", ct, "DELETE");
        return new JsonObject
        {
            ["id"] = id, ["removed"] = true,
            ["deleted"] = new JsonArray(data.Items().Select(x => x["Deleted"]?.DeepClone()).OfType<JsonNode>().ToArray()),
            ["untagged"] = new JsonArray(data.Items().Select(x => x["Untagged"]?.DeepClone()).OfType<JsonNode>().ToArray())
        };
    }

    /// <summary>
    /// 仅清理选定类别的闲置资源并汇总回收字节数
    /// </summary>
    /// <param name="target">操作对象</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>清理统计</returns>
    internal async Task<JsonObject> Prune(string target, CancellationToken ct)
    {
        string[] paths = target switch
        {
            "system" => ["containers", "networks", "images", "build"],
            "build-cache" => ["build"],
            "containers" or "networks" or "images" or "volumes" => [target],
            _ => throw new ArgumentException(nameof(target))
        };
        var deleted = new JsonArray();
        long bytes = 0;
        foreach (var path in paths)
        {
            var suffix = path == "volumes" ? "?all=1" : "";
            var result = await Proxy($"/{path}/prune{suffix}", ct, "POST");
            bytes += result.Number("SpaceReclaimed") ?? 0;
            foreach (var field in result.AsObject().Where(x => x.Key.EndsWith("Deleted", StringComparison.Ordinal)))
            {
                foreach (var entry in field.Value.Items())
                {
                    deleted.Add((JsonNode?)(entry is JsonObject ? entry.Text("Deleted") : entry.ToString()));
                }
            }
        }
        return new JsonObject { ["target"] = target, ["reclaimedBytes"] = bytes, ["deletedCount"] = deleted.Count, ["deletedItems"] = deleted };
    }
}
