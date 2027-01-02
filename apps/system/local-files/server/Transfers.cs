using System.Collections.Concurrent;
using System.Security.Cryptography;
using static MistyBerry.Files.Server.HostLocalFileExecutor;

namespace MistyBerry.Files.Server;

/// <summary>
/// 实现可恢复分片上传和账号绑定的流票据
/// </summary>
internal sealed partial class FileApi
{
    /// <summary>
    /// 按会话分片串行提交, 避免无限增长的锁表
    /// </summary>
    private static readonly SemaphoreSlim[] UploadGates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    /// <summary>
    /// 当前账号的持久化状态目录
    /// </summary>
    private string StateDirectory => Directory.CreateDirectory(Path.Combine(Program.DataDirectory, "accounts", caller.AccountId.ToString())).FullName;

    /// <summary>
    /// 读取私有状态
    /// </summary>
    /// <param name="path">元数据路径</param>
    /// <returns>保存的对象</returns>
    private static JsonObject Load(string path) =>
        JsonSerializer.Deserialize(File.ReadAllBytes(path), FilesJson.Default.JsonObject) ?? throw new InvalidDataException();

    /// <summary>
    /// 原子保存私有状态
    /// </summary>
    /// <param name="path">元数据路径</param>
    /// <param name="data">待持久化的对象</param>
    private static void Save(string path, JsonObject data)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(data, FilesJson.Default.JsonObject));
            File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// 拒绝绝对路径, 驱动器前缀和父级跳转
    /// </summary>
    /// <param name="root">已校验的目录</param>
    /// <param name="relative">相对路径</param>
    /// <returns>安全子路径</returns>
    private static string ChildPath(string root, string relative)
    {
        if (!Path.IsPathFullyQualified(root) || relative.Length > 4096 || relative.Length >= 2 && relative[1] == ':'
            || relative.Split('/').Any(part => part is "" or "." or ".." || part.IndexOfAny(['\\', '\0']) >= 0))
        {
            throw new JsonException();
        }
        return Path.Combine(root, relative);
    }

    /// <summary>
    /// 在安全目录内逐层创建缺失的文件夹
    /// </summary>
    /// <param name="fs">访问边界</param>
    /// <param name="path">目标目录</param>
    private static void EnsureDirectory(HostLocalFileExecutor fs, string path)
    {
        var missing = new Stack<string>();
        var current = fs.Check(path, false);
        while (true)
        {
            using var node = Existing(current);
            if (node != null)
            {
                if (!node.Directory)
                {
                    throw new UnauthorizedAccessException();
                }
                break;
            }
            missing.Push(fs.Check(current, true));
            current = Path.GetDirectoryName(current) ?? throw new JsonException();
        }
        while (missing.TryPop(out var directory))
        {
            fs.EnsureFolder(directory);
        }
    }

    /// <summary>
    /// 建立空分片文件并记录目标边界
    /// </summary>
    /// <param name="directory">目标目录</param>
    /// <param name="bucket">可选桶根目录</param>
    /// <returns>会话信息</returns>
    private IResult BeginUpload(string directory, string? bucket)
    {
        var fs = Executor(bucket);
        var root = fs.Check(directory, false);
        var target = fs.Check(ChildPath(root, Value("relativePath") ?? Require("fileName")), true);
        if (bucket == null && FileIndex.IsPathExcluded(target, FileIndex.LoadPrivacyExclusions(caller.AccountId, home)))
        {
            throw new FileFault(403, "file_privacy_excluded", "路径已被隐私盲区排除");
        }
        var length = long.Parse(Require("totalBytes"));
        var chunk = Math.Clamp(Number("chunkSizeBytes", 512 * 1024), 1, 4 * 1024 * 1024);
        var count = length > 0 ? (length - 1) / chunk + 1 : 0;
        if (length < 0 || count > 1000000)
        {
            throw new JsonException();
        }
        using var parent = PinDirectory(root);
        EnsureDirectory(fs, Path.GetDirectoryName(target)!);
        var key = Guid.NewGuid().ToString("N");
        var temp = Path.Combine(StateDirectory, key + ".upload");
        using var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
        var state = new JsonObject
        {
            ["sessionId"] = key, ["targetPath"] = target, ["totalBytes"] = length, ["chunkSizeBytes"] = chunk,
            ["totalParts"] = (int)count, ["uploadedParts"] = new JsonArray(), ["expiresAt"] = DateTimeOffset.UtcNow.AddHours(12),
            ["overwrite"] = Flag("overwrite"), ["sudo"] = sudo, ["bucket"] = bucket
        };
        Save(temp + ".json", state);
        return Json(state);
    }

    /// <summary>
    /// 验证分片长度和序号, 按偏移量幂等写入
    /// </summary>
    /// <param name="action">路由操作</param>
    /// <param name="raw">二进制请求流</param>
    /// <param name="ct">取消信号</param>
    /// <returns>会话或提交结果</returns>
    private async Task<IResult> Upload(string action, Stream? raw, CancellationToken ct)
    {
        if (action == "uploads")
        {
            return BeginUpload(Value("directoryPath") ?? home, null);
        }
        if (!Guid.TryParseExact(id, "N", out var key))
        {
            throw Missing();
        }
        var temp = Path.Combine(StateDirectory, key.ToString("N") + ".upload");
        var meta = temp + ".json";
        var gate = UploadGates[(uint)key.GetHashCode() % UploadGates.Length];
        await gate.WaitAsync(ct);
        try
        {
            var state = Load(meta);
            var abort = method == "DELETE";
            var expired = state["expiresAt"]!.GetValue<DateTimeOffset>() <= DateTimeOffset.UtcNow;
            if (abort || expired)
            {
                File.Delete(temp);
                File.Delete(meta);
                if (!abort)
                {
                    throw new FileFault(410, "upload_expired", "上传会话已过期");
                }
                return Json(new() { ["aborted"] = true });
            }
            var bucket = state["bucket"]?.ToString();
            var fs = Executor(bucket, state["sudo"]!.GetValue<bool>());
            var target = fs.Check(state["targetPath"]!.ToString(), true);
            if (method == "GET")
            {
                return Json(state);
            }
            var parts = state["uploadedParts"]!.AsArray();
            var length = state["totalBytes"]!.GetValue<long>();
            var count = state["totalParts"]!.GetValue<int>();
            if (method == "PUT")
            {
                if (partNumber < 1 || partNumber > count)
                {
                    throw new JsonException();
                }
                var chunk = state["chunkSizeBytes"]!.GetValue<int>();
                var offset = (partNumber - 1L) * chunk;
                var size = (int)Math.Min(chunk, length - offset);
                var bytes = raw == null ? Convert.FromBase64String(Require("dataBase64")) : new byte[size];
                if (raw != null)
                {
                    await raw.ReadExactlyAsync(bytes, ct);
                }
                if (bytes.Length != size || raw != null && await raw.ReadAsync(new byte[1], ct) != 0)
                {
                    throw new JsonException();
                }
                await using (var output = new FileStream(temp, FileMode.Open, FileAccess.Write))
                {
                    output.Position = offset;
                    await output.WriteAsync(bytes, ct);
                }
                if (!parts.Any(p => p!.GetValue<int>() == partNumber))
                {
                    parts.Add((JsonNode)partNumber);
                }
                state["partNumber"] = partNumber;
                Save(meta, state);
                return Json(state);
            }
            await using (var input = File.OpenRead(temp))
            {
                if (parts.Count != count || input.Length != length)
                {
                    throw new FileFault(409, "upload_incomplete", "分片不完整");
                }
                await fs.Commit(target, input, state["overwrite"]!.GetValue<bool>(), ct);
            }
            File.Delete(temp);
            File.Delete(meta);
            return Json(bucket == null ? new() { ["targetPath"] = target, ["sizeBytes"] = length }
                : BucketEntry(bucket, fs.Entry(target)));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 短期下载授权快照
    /// </summary>
    /// <param name="Paths">已校验文件</param>
    /// <param name="Root">可选桶根目录</param>
    /// <param name="Sudo">是否需要提权</param>
    /// <param name="Media">是否为媒体</param>
    /// <param name="Zip">是否打包</param>
    /// <param name="Expires">过期时间</param>
    private sealed record Grant(string[] Paths, string? Root, bool Sudo, bool Media, bool Zip, DateTimeOffset Expires);

    /// <summary>
    /// 以账号及随机令牌隔离下载授权
    /// </summary>
    private static readonly ConcurrentDictionary<(long Account, string Token), Grant> Tickets = new();

    /// <summary>
    /// 创建可供范围请求重复兑换的短期授权
    /// </summary>
    /// <param name="media">是否为媒体</param>
    /// <param name="paths">文件列表</param>
    /// <param name="bucket">可选桶边界</param>
    /// <returns>票据及展示信息</returns>
    private IResult Ticket(bool media, string[] paths, string? bucket = null)
    {
        if (paths.Length == 0 || media && paths.Length != 1)
        {
            throw new JsonException();
        }
        var fs = Executor(bucket);
        var privacy = bucket == null ? FileIndex.LoadPrivacyExclusions(caller.AccountId, home) : [];
        var entries = paths.Select(p =>
        {
            var checkedPath = fs.Check(p, false);
            if (bucket == null && FileIndex.IsPathExcluded(checkedPath, privacy))
            {
                throw new FileFault(403, "file_privacy_excluded", "路径已被隐私盲区排除");
            }
            return fs.Entry(checkedPath);
        }).ToArray();
        if (entries.Any(e => e.EntryKind is not ("directory" or "file")))
        {
            throw new UnauthorizedAccessException();
        }
        var first = entries[0];
        var zip = paths.Length > 1 || first.EntryKind == "directory";
        var kind = first.ContentType.Split('/')[0];
        if (media && kind is not ("audio" or "video" or "image"))
        {
            throw new JsonException();
        }
        var now = DateTimeOffset.UtcNow;
        foreach (var old in Tickets.Where(p => p.Value.Expires <= now))
        {
            Tickets.TryRemove(old.Key, out _);
        }
        var ticket = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var expires = now.AddSeconds(Math.Clamp(Number("expiresInSeconds", 900), 1, 900));
        Tickets[(caller.AccountId, ticket)] = new(entries.Select(e => e.Path).ToArray(), bucket, sudo, media, zip, expires);
        var url = (media ? "/media/" : "/download/") + ticket;
        return Json(new()
        {
            ["ticket"] = ticket, ["token"] = ticket, ["url"] = url, ["downloadUrl"] = url, ["name"] = first.Name,
            ["fileName"] = zip ? "files.zip" : first.Name, ["mediaKind"] = kind, ["contentType"] = first.ContentType,
            ["sizeBytes"] = first.SizeBytes, ["size"] = first.SizeBytes.ToString(), ["totalBytes"] = zip ? null : first.SizeBytes.ToString(),
            ["isArchiveStream"] = zip, ["isArchive"] = zip, ["expiresAt"] = expires, ["expiresAtUtc"] = expires
        });
    }

    /// <summary>
    /// 重新校验调用身份, 对单文件启用范围请求
    /// </summary>
    /// <param name="media">是否为媒体</param>
    /// <param name="ct">取消信号</param>
    /// <returns>字节流响应</returns>
    private IResult StreamTicket(bool media, CancellationToken ct)
    {
        if (!Tickets.TryGetValue((caller.AccountId, id), out var grant) || grant.Media != media || grant.Expires <= DateTimeOffset.UtcNow)
        {
            throw Missing();
        }
        var fs = Executor(grant.Root, grant.Sudo);
        if (grant.Root == null)
        {
            var privacy = FileIndex.LoadPrivacyExclusions(caller.AccountId, home);
            if (grant.Paths.Any(p => FileIndex.IsPathExcluded(p, privacy)))
            {
                throw new FileFault(403, "file_privacy_excluded", "路径已被隐私盲区排除");
            }
        }
        if (grant.Zip)
        {
            return Results.Stream(async output => await Pack(fs, output, grant.Paths, "zip", ct), "application/zip", "files.zip");
        }
        var entry = fs.Entry(grant.Paths[0]);
        if (media && entry.ContentType.Split('/')[0] is not ("audio" or "video" or "image"))
        {
            throw new UnauthorizedAccessException();
        }
        return Results.Stream(fs.OpenRead(entry.Path), entry.ContentType, media ? null : entry.Name, enableRangeProcessing: true);
    }
}
