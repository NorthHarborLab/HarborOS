using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Docker.Server;

/// <summary>
/// 统一处理日志快照和持续跟踪的原始字节流
/// </summary>
internal static class Logs
{
    /// <summary>
    /// 按查询参数生成有界日志快照
    /// </summary>
    /// <param name="sdk">内核能力客户端</param>
    /// <param name="id">资源标识</param>
    /// <param name="query">查询条件</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>最近的容器日志</returns>
    internal static async Task<JsonObject> Snapshot(IMistyBerryKernelSdkClient sdk, string id, IQueryCollection query, CancellationToken ct)
    {
        var items = new JsonArray();
        var size = 0;
        var truncated = false;
        await foreach (var item in Read(sdk, id, query, false, ct))
        {
            size += item.Text("message").Length;
            if (size > 512000 || items.Count == 1000)
            {
                truncated = true;
                break;
            }
            items.Add((JsonNode)item);
        }
        return new JsonObject { ["containerId"] = id, ["items"] = items, ["truncated"] = truncated };
    }

    /// <summary>
    /// 通过服务器推送事件传递实时输出
    /// </summary>
    /// <param name="sdk">内核能力客户端</param>
    /// <param name="id">资源标识</param>
    /// <param name="ctx">请求上下文</param>
    /// <returns>跟踪任务</returns>
    internal static async Task Follow(IMistyBerryKernelSdkClient sdk, string id, HttpContext ctx)
    {
        var ct = ctx.RequestAborted;
        ctx.Response.ContentType = "text/event-stream";
        ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
        await ctx.Response.WriteAsync(": connected\n\n", ct);
        await ctx.Response.Body.FlushAsync(ct);
        await foreach (var item in Read(sdk, id, ctx.Request.Query, true, ct))
        {
            var text = JsonSerializer.Serialize(item, DockerJson.Default.JsonObject);
            await ctx.Response.WriteAsync($"data: {text}\n\n", ct);
            await ctx.Response.Body.FlushAsync(ct);
        }
        await ctx.Response.WriteAsync("event: end\ndata: {}\n\n", ct);
    }

    /// <summary>
    /// 通过内核流式代理读取指定容器并筛选日志
    /// </summary>
    /// <param name="sdk">内核能力客户端</param>
    /// <param name="id">资源标识</param>
    /// <param name="query">查询条件</param>
    /// <param name="follow">是否持续跟踪</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>日志条目流</returns>
    private static async IAsyncEnumerable<JsonObject> Read(IMistyBerryKernelSdkClient sdk, string id, IQueryCollection query,
        bool follow, [EnumeratorCancellation] CancellationToken ct)
    {
        var tail = int.TryParse(query["tail"], out var n) ? Math.Clamp(n, 1, 1000) : 200;
        var since = int.TryParse(query["sinceSeconds"], out var seconds) && seconds > 0
            ? Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - seconds) : 0;
        var search = query["search"].ToString();
        var path = $"/containers/{id}/logs?stdout=1&stderr=1&timestamps=1&tail={tail}&since={since}&follow={(follow ? 1 : 0)}";
        using (var response = await sdk.OpenDockerStreamAsync(new("GET", path), ct))
        {
            await using (var stream = await response.Content.ReadAsStreamAsync(ct))
            {
                await foreach (var (channel, line) in Lines(stream, ct))
                {
                    var split = line.IndexOf(' ');
                    var dated = split > 0 && DateTimeOffset.TryParse(line.AsSpan(0, split), out _);
                    var message = dated ? line[(split + 1)..] : line;
                    if (message.Contains(search, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return new JsonObject
                        {
                            ["timestamp"] = dated && query["timestamps"] != "false" ? line[..split] : null,
                            ["message"] = message, ["stream"] = channel
                        };
                    }
                }
            }
        }
    }

    /// <summary>
    /// 解析 Docker 多路复用帧或无帧头的终端输出
    /// </summary>
    /// <param name="stream">数据流</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>标准输出与错误输出的逐行内容</returns>
    private static async IAsyncEnumerable<(string, string)> Lines(Stream stream, [EnumeratorCancellation] CancellationToken ct)
    {
        var header = new byte[8];
        var count = await stream.ReadAsync(header.AsMemory(0, 1), ct);
        if (count == 0)
        {
            yield break;
        }
        if (header[0] is not (1 or 2))
        {
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                var prefix = (char)header[0] + "";
                while (await reader.ReadLineAsync(ct) is { } line)
                {
                    yield return ("stdout", prefix + line);
                    prefix = "";
                }
            }
            yield break;
        }
        do
        {
            await stream.ReadExactlyAsync(header.AsMemory(1), ct);
            var length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4));
            if (length is < 0 or > 4194304 || header[0] is not (1 or 2))
            {
                throw new InvalidDataException();
            }
            var bytes = new byte[length];
            await stream.ReadExactlyAsync(bytes, ct);
            using (var reader = new StringReader(Encoding.UTF8.GetString(bytes)))
            {
                while (reader.ReadLine() is { } line)
                {
                    yield return (header[0] == 2 ? "stderr" : "stdout", line);
                }
            }
        }
        while (await stream.ReadAsync(header.AsMemory(0, 1), ct) > 0);
    }
}
