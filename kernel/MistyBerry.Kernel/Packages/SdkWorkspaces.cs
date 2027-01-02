using MistyBerry.AppSdk;
using MistyBerry.Kernel.Core;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 维护多应用共享项目工作区内的协作文件写锁租约
/// </summary>
internal sealed class WorkspaceLockCoordinator
{
    /// <summary>
    /// 内存活跃租约记录
    /// </summary>
    /// <param name="AppId">持锁应用标识</param>
    /// <param name="OwnerTag">持锁标签</param>
    /// <param name="Token">校验令牌</param>
    /// <param name="ExpiresAtMs">到期毫秒时间戳</param>
    private sealed record Lease(string AppId, string OwnerTag, string Token, long ExpiresAtMs);

    /// <summary>
    /// 锁表 (键为 workspaceId + normalizedRelativePath)
    /// </summary>
    private readonly ConcurrentDictionary<(string WorkspaceId, string Path), Lease> leases = new();

    /// <summary>
    /// 获取当前仍有效的锁快照 (对非持锁方脱敏 Token)
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">规范化相对路径</param>
    /// <param name="callerAppId">请求方应用标识</param>
    /// <returns>有效锁快照或 null</returns>
    internal MistyBerrySdkWorkspaceFileLockInfo? Inspect(string workspaceId, string relativePath, string callerAppId)
    {
        var key = (workspaceId, relativePath);
        if (!leases.TryGetValue(key, out var lease))
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (lease.ExpiresAtMs <= now)
        {
            leases.TryRemove(key, out _);
            return null;
        }

        return new MistyBerrySdkWorkspaceFileLockInfo(
            relativePath,
            lease.AppId,
            lease.OwnerTag,
            lease.ExpiresAtMs,
            lease.AppId == callerAppId ? lease.Token : null);
    }

    /// <summary>
    /// 核验写入操作是否与另一应用持有的活跃租约冲突
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">规范化相对路径</param>
    /// <param name="callerAppId">写入应用标识</param>
    /// <param name="lockToken">提交的锁令牌</param>
    /// <returns>允许写入返回 true</returns>
    internal bool CanWrite(string workspaceId, string relativePath, string callerAppId, string? lockToken)
    {
        var key = (workspaceId, relativePath);
        if (!leases.TryGetValue(key, out var lease))
        {
            return true;
        }

        if (lease.ExpiresAtMs <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
        {
            leases.TryRemove(key, out _);
            return true;
        }

        return lease.AppId == callerAppId && (string.IsNullOrEmpty(lockToken) || lease.Token == lockToken);
    }

    /// <summary>
    /// 尝试获取协作租约锁
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="appId">申请应用</param>
    /// <param name="ownerTag">持有者标签</param>
    /// <param name="ttlSeconds">租约秒数</param>
    /// <returns>是否成功与当前锁信息</returns>
    internal (bool Acquired, MistyBerrySdkWorkspaceFileLockInfo Lock) Acquire(
        string workspaceId,
        string relativePath,
        string appId,
        string ownerTag,
        int ttlSeconds)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var expires = now + Math.Clamp(ttlSeconds, 5, 120) * 1000L;
        var key = (workspaceId, relativePath);
        var token = Guid.NewGuid().ToString("N");
        var added = new Lease(appId, ownerTag, token, expires);

        while (true)
        {
            if (leases.TryGetValue(key, out var existing))
            {
                if (existing.ExpiresAtMs <= now)
                {
                    leases.TryRemove(new KeyValuePair<(string, string), Lease>(key, existing));
                    continue;
                }

                if (existing.AppId == appId && existing.OwnerTag == ownerTag)
                {
                    var renewed = existing with { ExpiresAtMs = expires };
                    if (leases.TryUpdate(key, renewed, existing))
                    {
                        return (true, new MistyBerrySdkWorkspaceFileLockInfo(relativePath, renewed.AppId, renewed.OwnerTag, renewed.ExpiresAtMs, renewed.Token));
                    }

                    continue;
                }

                return (false, new MistyBerrySdkWorkspaceFileLockInfo(relativePath, existing.AppId, existing.OwnerTag, existing.ExpiresAtMs, null));
            }

            if (leases.TryAdd(key, added))
            {
                return (true, new MistyBerrySdkWorkspaceFileLockInfo(relativePath, added.AppId, added.OwnerTag, added.ExpiresAtMs, added.Token));
            }
        }
    }

    /// <summary>
    /// 续租已持有的协作文件锁
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="appId">申请应用</param>
    /// <param name="token">原令牌</param>
    /// <param name="ttlSeconds">续租秒数</param>
    /// <returns>续租结果或 null</returns>
    internal MistyBerrySdkWorkspaceFileLockInfo? Renew(
        string workspaceId,
        string relativePath,
        string appId,
        string? token,
        int ttlSeconds)
    {
        var key = (workspaceId, relativePath);
        if (!leases.TryGetValue(key, out var existing) || existing.AppId != appId || existing.Token != token)
        {
            return null;
        }

        var expires = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + Math.Clamp(ttlSeconds, 5, 120) * 1000L;
        var updated = existing with { ExpiresAtMs = expires };
        if (leases.TryUpdate(key, updated, existing))
        {
            return new MistyBerrySdkWorkspaceFileLockInfo(relativePath, updated.AppId, updated.OwnerTag, updated.ExpiresAtMs, updated.Token);
        }

        return null;
    }

    /// <summary>
    /// 释放已持有的协作文件锁
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="appId">申请应用</param>
    /// <param name="token">持锁令牌</param>
    /// <returns>是否成功释放</returns>
    internal bool Release(string workspaceId, string relativePath, string appId, string? token)
    {
        var key = (workspaceId, relativePath);
        if (!leases.TryGetValue(key, out var existing) || existing.AppId != appId ||
            (!string.IsNullOrEmpty(token) && existing.Token != token))
        {
            return false;
        }

        return leases.TryRemove(new KeyValuePair<(string, string), Lease>(key, existing));
    }
}

/// <summary>
/// 提供多应用共享项目工作区注册表, 乐观并发读写, 协作文件锁, 搜索与实时监听端点
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 共享工作区协作锁协调器
    /// </summary>
    private readonly WorkspaceLockCoordinator workspaceLocks = new();

    /// <summary>
    /// 忽略监听与搜索的高频噪音目录名
    /// </summary>
    private static readonly HashSet<string> IgnoredWorkspaceDirs = new(StringComparer.Ordinal)
    {
        ".git",
        "node_modules",
        "bin",
        "obj",
        "dist",
        ".artifacts",
        ".runtime",
    };

    /// <summary>
    /// 禁止登记为共享工作区的系统敏感根目录前缀
    /// </summary>
    private static readonly string[] ForbiddenWorkspacePrefixes =
    [
        "/proc",
        "/sys",
        "/dev",
        "/boot",
        "/etc/shadow",
        "/root/.ssh",
    ];

    /// <summary>
    /// 读取并验证目标工作区记录的归属权
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>工作区实体或 null</returns>
    private async Task<MistyBerrySdkSharedWorkspace?> ResolveWorkspaceAsync(string workspaceId, HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ws = await opsDb.QuerySingleOrDefaultAsync("""
            SELECT id,name,root_path,owner_account_id,linux_uid,created_at_ms,updated_at_ms
            FROM sdk_workspaces WHERE id=$id
            """, r => new MistyBerrySdkSharedWorkspace(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetInt64(3).ToString(CultureInfo.InvariantCulture),
                r.IsNull(4) ? null : (uint)r.GetInt64(4),
                r.GetInt64(5),
                r.GetInt64(6)),
            p => p.AddWithValue("$id", workspaceId), ctx.RequestAborted).ConfigureAwait(false);
        if (ws is null)
        {
            return null;
        }

        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        if (caller is not null && !caller.IsAdmin && ws.OwnerAccountId != caller.AccountId.ToString(CultureInfo.InvariantCulture))
        {
            throw new UnauthorizedAccessException();
        }

        return ws;
    }

    /// <summary>
    /// 校验工作区相对路径并解析至规范化绝对路径
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="allowEmpty">是否允许空路径表示根</param>
    /// <returns>规范化绝对路径与相对路径元组</returns>
    private static (string FullPath, string NormalizedRelative) ResolveWorkspaceChild(string rootPath, string? relativePath, bool allowEmpty)
    {
        var raw = (relativePath ?? string.Empty).Replace('\\', '/');
        if (raw.Contains('\0') || Path.IsPathRooted(raw))
        {
            throw new UnauthorizedAccessException();
        }

        var parts = raw.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(p => p is "." or "..") || (!allowEmpty && parts.Length == 0))
        {
            throw new UnauthorizedAccessException();
        }

        var normalized = string.Join('/', parts);
        var fullRoot = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar);
        var fullTarget = parts.Length == 0 ? fullRoot : Path.GetFullPath(Path.Combine(fullRoot, normalized));
        if (fullTarget != fullRoot && !fullTarget.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException();
        }

        if (CoreApi.ProtectedDatabase(fullTarget))
        {
            throw new UnauthorizedAccessException();
        }

        return (fullTarget, normalized);
    }

    /// <summary>
    /// 列出当前用户可见的全部共享项目工作区
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>工作区列表响应</returns>
    private async Task<IResult> ListWorkspacesAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        var all = caller is null || caller.IsAdmin;
        var owner = caller?.AccountId ?? 0;
        var items = await opsDb.QueryListAsync("""
            SELECT id,name,root_path,owner_account_id,linux_uid,created_at_ms,updated_at_ms
            FROM sdk_workspaces
            WHERE $all=1 OR owner_account_id=$owner
            ORDER BY updated_at_ms DESC,name ASC
            """, r => new MistyBerrySdkSharedWorkspace(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetInt64(3).ToString(CultureInfo.InvariantCulture),
                r.IsNull(4) ? null : (uint)r.GetInt64(4),
                r.GetInt64(5),
                r.GetInt64(6)),
            p =>
            {
                p.AddWithValue("$all", all ? 1 : 0);
                p.AddWithValue("$owner", owner);
            }, ctx.RequestAborted).ConfigureAwait(false);
        return Results.Json(new MistyBerrySdkSharedWorkspaceListResponse(items), Sdk.MistyBerrySdkSharedWorkspaceListResponse);
    }

    /// <summary>
    /// 幂等注册或更新一个共享项目工作区
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>注册后的工作区元数据</returns>
    private async Task<IResult> RegisterWorkspaceAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var input = await Input(ctx, Sdk.MistyBerrySdkSharedWorkspaceRegisterRequest).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(input.RootPath) || !Path.IsPathFullyQualified(input.RootPath) || input.RootPath.Contains('\0'))
        {
            return Error(ctx, 400, "workspace_invalid_path");
        }

        var full = Path.GetFullPath(input.RootPath).TrimEnd(Path.DirectorySeparatorChar);
        if (string.IsNullOrEmpty(full))
        {
            return Error(ctx, 400, "workspace_invalid_path");
        }

        if (!Directory.Exists(full) || ForbiddenWorkspacePrefixes.Any(p => full == p || full.StartsWith(p + "/", StringComparison.Ordinal))
            || full.StartsWith(Path.GetFullPath(options.SystemDatabaseDirectory), StringComparison.Ordinal))
        {
            return Error(ctx, 403, "workspace_invalid_path");
        }

        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        var owner = caller?.AccountId ?? 0;
        var uid = caller?.LinuxUid;
        var name = string.IsNullOrWhiteSpace(input.Name) ? Path.GetFileName(full) : input.Name.Trim();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var existing = await opsDb.QuerySingleOrDefaultAsync(
            "SELECT id,created_at_ms FROM sdk_workspaces WHERE owner_account_id=$owner AND root_path=$path",
            r => (Id: r.GetString(0), Created: r.GetInt64(1)),
            p =>
            {
                p.AddWithValue("$owner", owner);
                p.AddWithValue("$path", full);
            }, ctx.RequestAborted).ConfigureAwait(false);

        var id = existing.Id ?? "ws-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{owner}:{full}")))[..16];
        var created = existing.Id is null ? now : existing.Created;
        await opsDb.ExecuteWriteAsync("""
            INSERT INTO sdk_workspaces(id,name,root_path,owner_account_id,linux_uid,created_at_ms,updated_at_ms)
            VALUES($id,$name,$path,$owner,$uid,$created,$now)
            ON CONFLICT(owner_account_id,root_path) DO UPDATE SET name=$name,updated_at_ms=$now
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$name", name);
            p.AddWithValue("$path", full);
            p.AddWithValue("$owner", owner);
            p.AddWithValue("$uid", uid.HasValue ? (long)uid.Value : DBNull.Value);
            p.AddWithValue("$created", created);
            p.AddWithValue("$now", now);
        }, ctx.RequestAborted).ConfigureAwait(false);

        return Results.Json(
            new MistyBerrySdkSharedWorkspace(id, name, full, owner.ToString(CultureInfo.InvariantCulture), uid, created, now),
            Sdk.MistyBerrySdkSharedWorkspace);
    }

    /// <summary>
    /// 注销共享工作区记录 (不删除磁盘项目文件)
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>操作结果</returns>
    private async Task<IResult> DeleteWorkspaceAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var id = ctx.Request.RouteValues["workspaceId"]?.ToString() ?? string.Empty;
        var ws = await ResolveWorkspaceAsync(id, ctx, identity).ConfigureAwait(false);
        if (ws is null)
        {
            return Error(ctx, 404, "not_found");
        }

        await opsDb.ExecuteWriteAsync("DELETE FROM sdk_workspaces WHERE id=$id", p => p.AddWithValue("$id", id), ctx.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// 列出共享工作区目录内容
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>目录树响应</returns>
    private async Task<IResult> WorkspaceTreeAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var id = ctx.Request.RouteValues["workspaceId"]?.ToString() ?? string.Empty;
        var ws = await ResolveWorkspaceAsync(id, ctx, identity).ConfigureAwait(false);
        if (ws is null)
        {
            return Error(ctx, 404, "not_found");
        }

        var (full, normalized) = ResolveWorkspaceChild(ws.RootPath, ctx.Request.Query["path"].ToString(), allowEmpty: true);
        if (!Directory.Exists(full))
        {
            return Error(ctx, 404, "not_found");
        }

        var showHidden = string.Equals(ctx.Request.Query["showHidden"], "true", StringComparison.OrdinalIgnoreCase);
        var items = new List<MistyBerrySdkSharedWorkspaceEntry>();
        var truncated = false;
        foreach (var entry in new DirectoryInfo(full).EnumerateFileSystemInfos())
        {
            if (entry.LinkTarget is not null)
            {
                continue;
            }

            if (!showHidden && entry.Name.StartsWith('.') && entry.Name != ".env.example")
            {
                continue;
            }

            if (items.Count >= 2000)
            {
                truncated = true;
                break;
            }

            var rel = string.IsNullOrEmpty(normalized) ? entry.Name : $"{normalized}/{entry.Name}";
            var isDir = entry is DirectoryInfo;
            var size = entry is FileInfo fi ? fi.Length : 0;
            items.Add(new MistyBerrySdkSharedWorkspaceEntry(entry.Name, rel, isDir, size, new DateTimeOffset(entry.LastWriteTimeUtc).ToUnixTimeMilliseconds()));
        }

        items.Sort((a, b) =>
        {
            var dirCmp = b.IsDirectory.CompareTo(a.IsDirectory);
            return dirCmp != 0 ? dirCmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
        return Results.Json(new MistyBerrySdkSharedWorkspaceTreeResponse(id, normalized, items, truncated), Sdk.MistyBerrySdkSharedWorkspaceTreeResponse);
    }

    /// <summary>
    /// 读取共享工作区文件内容并返回 SHA-256 ETag 与协作锁状态
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>文件内容响应</returns>
    private async Task<IResult> WorkspaceReadFileAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var id = ctx.Request.RouteValues["workspaceId"]?.ToString() ?? string.Empty;
        var ws = await ResolveWorkspaceAsync(id, ctx, identity).ConfigureAwait(false);
        if (ws is null)
        {
            return Error(ctx, 404, "not_found");
        }

        var (full, normalized) = ResolveWorkspaceChild(ws.RootPath, ctx.Request.Query["path"].ToString(), allowEmpty: false);
        var info = new FileInfo(full);
        if (!info.Exists || info.LinkTarget is not null)
        {
            return Error(ctx, 404, "not_found");
        }

        if (info.Length > 8 * 1024 * 1024)
        {
            return Error(ctx, 413, "file_too_large");
        }

        var bytes = await File.ReadAllBytesAsync(full, ctx.RequestAborted).ConfigureAwait(false);
        var etag = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var isBinary = bytes.AsSpan(0, Math.Min(bytes.Length, 4096)).Contains((byte)0);
        var content = isBinary ? Convert.ToBase64String(bytes) : Encoding.UTF8.GetString(bytes);
        var lockInfo = workspaceLocks.Inspect(id, normalized, identity.AppId);
        return Results.Json(
            new MistyBerrySdkSharedWorkspaceFileResponse(id, normalized, content, etag, bytes.Length,
                new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds(), isBinary, lockInfo),
            Sdk.MistyBerrySdkSharedWorkspaceFileResponse);
    }

    /// <summary>
    /// 原子写入共享工作区文件并强制执行协作租约锁与 ETag 乐观并发检查
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>写入结果或 409 冲突响应</returns>
    private async Task<IResult> WorkspaceWriteFileAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var id = ctx.Request.RouteValues["workspaceId"]?.ToString() ?? string.Empty;
        var ws = await ResolveWorkspaceAsync(id, ctx, identity).ConfigureAwait(false);
        if (ws is null)
        {
            return Error(ctx, 404, "not_found");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkSharedWorkspaceWriteRequest).ConfigureAwait(false);
        var (full, normalized) = ResolveWorkspaceChild(ws.RootPath, input.RelativePath, allowEmpty: false);
        if (!workspaceLocks.CanWrite(id, normalized, identity.AppId, input.LockToken))
        {
            return Error(ctx, 409, "workspace_file_locked");
        }

        var bytes = input.IsBase64 ? Convert.FromBase64String(input.Content) : Encoding.UTF8.GetBytes(input.Content);
        if (bytes.Length > 8 * 1024 * 1024)
        {
            return Error(ctx, 413, "file_too_large");
        }

        if (File.Exists(full))
        {
            var existingInfo = new FileInfo(full);
            if (existingInfo.LinkTarget is not null)
            {
                return Error(ctx, 403, "path_forbidden");
            }

            if (!string.IsNullOrEmpty(input.ExpectedEtag))
            {
                var currentHash = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(full, ctx.RequestAborted).ConfigureAwait(false)));
                if (!string.Equals(currentHash, input.ExpectedEtag, StringComparison.OrdinalIgnoreCase))
                {
                    return Error(ctx, 409, "workspace_etag_conflict");
                }
            }
        }

        var parent = Path.GetDirectoryName(full)!;
        if (input.CreateParents)
        {
            Directory.CreateDirectory(parent);
        }

        var temp = Path.Combine(parent, ".mistyberry-tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, ctx.RequestAborted).ConfigureAwait(false);
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        var newInfo = new FileInfo(full);
        var newEtag = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return Results.Json(
            new MistyBerrySdkSharedWorkspaceWriteResponse(normalized, newEtag, bytes.Length,
                new DateTimeOffset(newInfo.LastWriteTimeUtc).ToUnixTimeMilliseconds()),
            Sdk.MistyBerrySdkSharedWorkspaceWriteResponse);
    }

    /// <summary>
    /// 执行共享工作区目录/文件创建, 重命名与删除操作
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>操作响应</returns>
    private async Task<IResult> WorkspaceEntryMutateAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var id = ctx.Request.RouteValues["workspaceId"]?.ToString() ?? string.Empty;
        var ws = await ResolveWorkspaceAsync(id, ctx, identity).ConfigureAwait(false);
        if (ws is null)
        {
            return Error(ctx, 404, "not_found");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkSharedWorkspaceEntryRequest).ConfigureAwait(false);
        var (full, normalized) = ResolveWorkspaceChild(ws.RootPath, input.RelativePath, allowEmpty: false);
        if (!workspaceLocks.CanWrite(id, normalized, identity.AppId, input.LockToken))
        {
            return Error(ctx, 409, "workspace_file_locked");
        }

        switch (input.Action)
        {
            case "mkdir":
                Directory.CreateDirectory(full);
                break;
            case "rename":
                var (dest, destRel) = ResolveWorkspaceChild(ws.RootPath, input.NewRelativePath, allowEmpty: false);
                if (!workspaceLocks.CanWrite(id, destRel, identity.AppId, input.LockToken))
                {
                    return Error(ctx, 409, "workspace_file_locked");
                }

                if (Directory.Exists(full))
                {
                    Directory.Move(full, dest);
                }
                else if (File.Exists(full))
                {
                    File.Move(full, dest, overwrite: false);
                }
                else
                {
                    return Error(ctx, 404, "not_found");
                }

                break;
            case "delete":
                if (Directory.Exists(full))
                {
                    Directory.Delete(full, recursive: true);
                }
                else if (File.Exists(full))
                {
                    File.Delete(full);
                }

                break;
            default:
                return Error(ctx, 400, "invalid_request");
        }

        return Results.NoContent();
    }

    /// <summary>
    /// 在共享工作区内执行有界文本/正则搜索
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>搜索命中列表</returns>
    private async Task<IResult> WorkspaceSearchAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var id = ctx.Request.RouteValues["workspaceId"]?.ToString() ?? string.Empty;
        var ws = await ResolveWorkspaceAsync(id, ctx, identity).ConfigureAwait(false);
        if (ws is null)
        {
            return Error(ctx, 404, "not_found");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkSharedWorkspaceSearchRequest).ConfigureAwait(false);
        if (string.IsNullOrEmpty(input.Query))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var (searchRoot, _) = ResolveWorkspaceChild(ws.RootPath, input.SubPath, allowEmpty: true);
        if (!Directory.Exists(searchRoot))
        {
            return Error(ctx, 404, "not_found");
        }

        var maxMatches = Math.Clamp(input.MaxMatches, 1, 500);
        Regex? regex = null;
        if (input.UseRegex)
        {
            var opts = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;
            if (!input.CaseSensitive)
            {
                opts |= RegexOptions.IgnoreCase;
            }

            regex = new Regex(input.Query, opts, TimeSpan.FromMilliseconds(200));
        }

        var cmp = input.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var matches = new List<MistyBerrySdkSharedWorkspaceSearchMatch>();
        var truncated = false;
        var stack = new Stack<string>();
        stack.Push(searchRoot);
        var rootPrefix = Path.GetFullPath(ws.RootPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        while (stack.Count > 0 && !truncated)
        {
            var dir = stack.Pop();
            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(dir).EnumerateFileSystemInfos();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var entry in entries)
            {
                if (entry.LinkTarget is not null)
                {
                    continue;
                }

                if (entry is DirectoryInfo)
                {
                    if (!IgnoredWorkspaceDirs.Contains(entry.Name))
                    {
                        stack.Push(entry.FullName);
                    }

                    continue;
                }

                if (entry is not FileInfo file || file.Length > 1024 * 1024)
                {
                    continue;
                }

                string[] lines;
                try
                {
                    var sample = new byte[Math.Min(512, (int)file.Length)];
                    await using (var fs = file.OpenRead())
                    {
                        _ = await fs.ReadAsync(sample, ctx.RequestAborted).ConfigureAwait(false);
                    }

                    if (sample.AsSpan().Contains((byte)0))
                    {
                        continue;
                    }

                    lines = await File.ReadAllLinesAsync(file.FullName, ctx.RequestAborted).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    continue;
                }

                var rel = file.FullName.StartsWith(rootPrefix, StringComparison.Ordinal)
                    ? file.FullName[rootPrefix.Length..].Replace('\\', '/')
                    : file.Name;

                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    var col = -1;
                    if (regex is not null)
                    {
                        var m = regex.Match(line);
                        if (m.Success)
                        {
                            col = m.Index + 1;
                        }
                    }
                    else
                    {
                        var idx = line.IndexOf(input.Query, cmp);
                        if (idx >= 0)
                        {
                            col = idx + 1;
                        }
                    }

                    if (col > 0)
                    {
                        matches.Add(new MistyBerrySdkSharedWorkspaceSearchMatch(rel, i + 1, col, line.Length > 240 ? line[..240] : line));
                        if (matches.Count >= maxMatches)
                        {
                            truncated = true;
                            break;
                        }
                    }
                }

                if (truncated)
                {
                    break;
                }
            }
        }

        return Results.Json(new MistyBerrySdkSharedWorkspaceSearchResponse(matches, truncated), Sdk.MistyBerrySdkSharedWorkspaceSearchResponse);
    }

    /// <summary>
    /// 申请, 续租或释放共享工作区协作文件写锁
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>锁状态响应</returns>
    private async Task<IResult> WorkspaceLockAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var id = ctx.Request.RouteValues["workspaceId"]?.ToString() ?? string.Empty;
        var ws = await ResolveWorkspaceAsync(id, ctx, identity).ConfigureAwait(false);
        if (ws is null)
        {
            return Error(ctx, 404, "not_found");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkWorkspaceLockRequest).ConfigureAwait(false);
        var (_, normalized) = ResolveWorkspaceChild(ws.RootPath, input.RelativePath, allowEmpty: false);
        switch (input.Action)
        {
            case "acquire":
                var (ok, lockInfo) = workspaceLocks.Acquire(id, normalized, identity.AppId, input.OwnerTag ?? identity.AppId, input.TtlSeconds);
                return Results.Json(lockInfo, Sdk.MistyBerrySdkWorkspaceFileLockInfo, statusCode: ok ? 200 : 409);
            case "renew":
                var renewed = workspaceLocks.Renew(id, normalized, identity.AppId, input.LockToken, input.TtlSeconds);
                return renewed is null ? Error(ctx, 409, "workspace_file_locked")
                    : Results.Json(renewed, Sdk.MistyBerrySdkWorkspaceFileLockInfo);
            case "release":
                workspaceLocks.Release(id, normalized, identity.AppId, input.LockToken);
                return Results.NoContent();
            default:
                return Error(ctx, 400, "invalid_request");
        }
    }

    /// <summary>
    /// 通过 FileSystemWatcher 向 SSE 客户端实时推送工作区变更事件
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>SSE 流响应</returns>
    private async Task<IResult> WorkspaceWatchAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var id = ctx.Request.RouteValues["workspaceId"]?.ToString() ?? string.Empty;
        var ws = await ResolveWorkspaceAsync(id, ctx, identity).ConfigureAwait(false);
        if (ws is null)
        {
            return Error(ctx, 404, "not_found");
        }

        var ct = ctx.RequestAborted;
        var channel = Channel.CreateBounded<MistyBerrySdkWorkspaceWatchEvent>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
        });

        bool ShouldIgnore(string fullPath)
        {
            var rel = Path.GetRelativePath(ws.RootPath, fullPath).Replace('\\', '/');
            var first = rel.Split('/', 2)[0];
            return IgnoredWorkspaceDirs.Contains(first);
        }

        void Enqueue(string changeType, string fullPath)
        {
            if (ShouldIgnore(fullPath))
            {
                return;
            }

            var rel = Path.GetRelativePath(ws.RootPath, fullPath).Replace('\\', '/');
            channel.Writer.TryWrite(new MistyBerrySdkWorkspaceWatchEvent(changeType, rel, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        }

        using var watcher = new FileSystemWatcher(ws.RootPath)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        watcher.Created += (_, e) => Enqueue("created", e.FullPath);
        watcher.Changed += (_, e) => Enqueue("modified", e.FullPath);
        watcher.Deleted += (_, e) => Enqueue("deleted", e.FullPath);
        watcher.Renamed += (_, e) => Enqueue("renamed", e.FullPath);
        watcher.EnableRaisingEvents = true;

        ctx.Response.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
        await ctx.Response.StartAsync(ct).ConfigureAwait(false);

        try
        {
            await foreach (var evt in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                var line = "data: " + JsonSerializer.Serialize(evt, Sdk.MistyBerrySdkWorkspaceWatchEvent) + "\n\n";
                await ctx.Response.WriteAsync(line, ct).ConfigureAwait(false);
                await ctx.Response.Body.FlushAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }

        return Results.Empty;
    }
}
