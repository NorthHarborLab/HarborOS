using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 在前台账号下独立验证备份文件, 从不将归档内容视作访问凭证
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 按来源分批复核当前文件指纹和排除规则, 离线时不放行
    /// </summary>
    /// <param name="sdk">内核服务客户端</param>
    /// <param name="scopes">本次请求有效的目录标识</param>
    /// <param name="items">已校验格式的版本引用</param>
    /// <param name="ct">取消信号</param>
    /// <returns>无法通过当前授权及版本核验的引用数</returns>
    private static async Task<int> UnavailableAsync(MistyBerryKernelSdkClient sdk, JsonObject scopes, JsonArray items, CancellationToken ct)
    {
        var unavailable = items.Count;
        foreach (var group in items.GroupBy(item => item!["scope"]!.GetValue<string>()))
        {
            if (scopes[group.Key]?.GetValue<string>() is not { } source)
            {
                continue;
            }
            foreach (var chunk in group.Chunk(256))
            {
                var keys = new JsonArray([.. chunk.Select(item => item!["key"]!.DeepClone())]);
                using var body = new StringContent(new JsonObject { ["keys"] = keys }.ToJsonString(), Encoding.UTF8, "application/json");
                using var res = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post, $"check/{source}", body, ct: ct);
                var visible = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!["keys"]!.AsArray()
                    .Select(key => key!.GetValue<string>()).ToHashSet();
                unavailable -= keys.Count(key => visible.Contains(key!.GetValue<string>()));
            }
        }
        return unavailable;
    }

    /// <summary>
    /// 只接受当前账号持有且允许读取原件的目录代次, 不接受收件人或访客授权
    /// </summary>
    /// <param name="grants">内核在本次前台调用中返回的授权</param>
    /// <param name="account">当前账号编号</param>
    /// <param name="source">请求中的目录代次</param>
    /// <returns>用于完成时再次比较的授权记录</returns>
    private static JsonNode BackupGrant(JsonArray grants, long account, string source) =>
        grants.FirstOrDefault(g => g?["id"]?.GetValue<string>() == source &&
            g["account"]?.GetValue<long>() == account && g["expires"]?.GetValue<long>() > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() &&
            g["preview"]?.GetValue<bool>() == true && g["media"]?.GetValue<bool>() == true)
            ?? throw new UnauthorizedAccessException();

    /// <summary>
    /// 在同一授权和版本下逐片计算原件摘要, 短片, 超长响应, 版本变化和撤权均不交付结果
    /// </summary>
    /// <param name="account">当前前台账号</param>
    /// <param name="source">目标原件所在目录的授权代次</param>
    /// <param name="key">固定原件版本指纹</param>
    /// <param name="grants">读取当前有效授权的请求</param>
    /// <param name="read">仅通过文件服务获取描述与分片的受控请求</param>
    /// <param name="ct">用户取消或断开时立即停止</param>
    /// <returns>小写十六进制内容摘要与已验证的原件字节数</returns>
    internal static async Task<JsonObject> BackupHashAsync(long account, string source, string key,
        Func<CancellationToken, Task<JsonArray>> grants, Func<string, CancellationToken, Task<HttpResponseMessage>> read,
        CancellationToken ct)
    {
        if (account <= 0)
        {
            throw new UnauthorizedAccessException();
        }
        var prefix = Media(source, key);
        var grant = BackupGrant(await grants(ct), account, source);
        var info = await BackupInfoAsync(prefix, read, ct);
        if (info["size"]?.GetValue<long>() is not { } size || size < 12 ||
            size > ((long)int.MaxValue + 1) * MediaEngine.Chunk || info["type"]?.GetValue<string>() is not { } type ||
            !(type.StartsWith("image/", StringComparison.Ordinal) || type.StartsWith("video/", StringComparison.Ordinal)))
        {
            throw new InvalidDataException();
        }
        if (size > 128L * MediaEngine.Chunk &&
            (!type.StartsWith("video/", StringComparison.Ordinal) || grant["largeVideo"]?.GetValue<bool>() != true))
        {
            throw new UnauthorizedAccessException();
        }
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        for (long position = 0; position < size; position += MediaEngine.Chunk)
        {
            ct.ThrowIfCancellationRequested();
            var part = (position / MediaEngine.Chunk).ToString(System.Globalization.CultureInfo.InvariantCulture);
            using var reply = await read(prefix + part, ct);
            var remaining = Math.Min(MediaEngine.Chunk, size - position);
            if (reply.StatusCode != System.Net.HttpStatusCode.OK || reply.Content.Headers.ContentType?.MediaType != type ||
                reply.Content.Headers.ContentLength is { } length && length != remaining)
            {
                throw new InvalidDataException();
            }
            var stream = await reply.Content.ReadAsStreamAsync(ct);
            int count;
            while ((count = await stream.ReadAsync(buffer, ct)) > 0)
            {
                remaining -= count;
                if (remaining < 0)
                {
                    throw new InvalidDataException();
                }
                hash.AppendData(buffer, 0, count);
            }
            if (remaining != 0)
            {
                throw new InvalidDataException();
            }
        }
        // 文件服务以原版本重新打开节点并检查隐私标记, 内核再确认这一代授权仍属于当前账号
        var final = await BackupInfoAsync(prefix, read, ct);
        if (!JsonNode.DeepEquals(info, final) || !JsonNode.DeepEquals(grant, BackupGrant(await grants(ct), account, source)))
        {
            throw new InvalidDataException();
        }
        ct.ThrowIfCancellationRequested();
        return new JsonObject { ["digest"] = Convert.ToHexStringLower(hash.GetHashAndReset()), ["size"] = size };
    }

    /// <summary>
    /// 从固定媒体前缀读取文件描述, 禁止以正文或局部响应充当原件信息
    /// </summary>
    /// <param name="prefix">仅含授权代次和文件版本的内部前缀</param>
    /// <param name="read">文件服务请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已复核的媒体描述</returns>
    private static async Task<JsonObject> BackupInfoAsync(string prefix,
        Func<string, CancellationToken, Task<HttpResponseMessage>> read, CancellationToken ct)
    {
        using var reply = await read(prefix + "info", ct);
        if (reply.StatusCode != System.Net.HttpStatusCode.OK || reply.Content.Headers.ContentLength > 16384)
        {
            throw new InvalidDataException();
        }
        await reply.Content.LoadIntoBufferAsync(16384, ct);
        return JsonNode.Parse(await reply.Content.ReadAsByteArrayAsync(ct)) as JsonObject ?? throw new InvalidDataException();
    }

    /// <summary>
    /// 注册导出, 预检和明确确认后恢复的入口, 预检结果不代替最终复核
    /// </summary>
    /// <param name="app">相册应用主机</param>
    /// <param name="store">相册私库</param>
    /// <param name="sources">现行授权客户端</param>
    /// <param name="sdk">文件服务调用方</param>
    private static void MapBackup(WebApplication app, PhotoStore store, SourceClient sources, MistyBerryKernelSdkClient sdk)
    {
        app.MapPost("/backup-hash/{source}/{key}", async (HttpContext ctx, string source, string key, CancellationToken ct) =>
        {
            var request = ctx.Request;
            if (request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
                string.IsNullOrWhiteSpace(request.Headers[MistyBerryAppHost.HeaderTraceId]))
            {
                return Results.StatusCode(403);
            }
            if (request.QueryString.HasValue || request.Headers.ContainsKey("Transfer-Encoding") ||
                request.ContentLength > 32 || request.ContentLength > 0 && (await InputAsync(ctx)).Count != 0)
            {
                return Results.BadRequest();
            }
            var result = await BackupHashAsync(Account(ctx), source, key, sources.ListAsync,
                (path, token) => sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path,
                    completionOption: HttpCompletionOption.ResponseHeadersRead, ct: token), ct);
            if (!await store.VisibleAsync(source, key, ct))
            {
                throw new UnauthorizedAccessException();
            }
            return Results.Json(result, PhotoJson.Default.JsonObject);
        });
        app.MapPost("/backup/{operation}", async (HttpContext ctx, string operation, CancellationToken ct) =>
        {
            var account = Account(ctx);
            if (account <= 0 || operation is not ("export" or "preview" or "restore"))
            {
                return Results.BadRequest();
            }
            const int maximum = 16 * 1024 * 1024;
            var grants = await sources.ListAsync(ct);
            var scopes = PhotoStore.BackupScopes(account, grants);
            var export = operation == "export";
            JsonObject data;
            if (export)
            {
                data = await store.ExportBackupAsync(account, scopes, ct);
            }
            else
            {
                if (ctx.Request.ContentLength > maximum)
                {
                    return Results.StatusCode(413);
                }
                if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                {
                    limit.MaxRequestBodySize = Math.Min(limit.MaxRequestBodySize ?? maximum, maximum);
                }
                data = await JsonSerializer.DeserializeAsync(ctx.Request.Body, PhotoJson.Default.JsonObject, ct) ?? throw new JsonException();
            }
            var raw = Encoding.UTF8.GetBytes(data.ToJsonString());
            if (raw.Length > maximum)
            {
                return Results.StatusCode(413);
            }
            try
            {
                PhotoStore.CheckBackup(account, data);
            }
            catch (InvalidOperationException)
            {
                return Results.BadRequest();
            }
            var digest = Convert.ToHexStringLower(SHA256.HashData(raw));
            var restoring = operation == "restore";
            if (restoring && ctx.Request.Query["confirm"] != digest)
            {
                return Results.Conflict();
            }
            var unavailable = await UnavailableAsync(sdk, scopes, data["items"]!.AsArray(), ct);
            if (!JsonNode.DeepEquals(grants, await sources.ListAsync(ct)))
            {
                return Results.Conflict();
            }
            if (export)
            {
                return unavailable > 0 ? Results.Conflict() : Results.Json(data, PhotoJson.Default.JsonObject);
            }
            var report = await store.RestoreBackupAsync(account, data, scopes, unavailable, restoring, ct);
            report["digest"] = digest;
            return Results.Json(report, PhotoJson.Default.JsonObject);
        });
    }
}
