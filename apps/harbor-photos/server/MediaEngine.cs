using System.Diagnostics;
using System.Text.Json.Nodes;
using Harbor.AppSdk;

namespace Harbor.Photos.Server;

/// <summary>
/// 受文件服务逐片核权的媒体渲染与视频读取, 不接收用户提供的路径或命令
/// </summary>
/// <param name="store">应用私库</param>
/// <param name="sdk">受控服务调用客户端</param>
internal sealed class MediaEngine(PhotoStore store, HarborKernelSdkClient sdk) : BackgroundService
{
    /// <summary>
    /// 限制同时解码的资产数量
    /// </summary>
    private readonly SemaphoreSlim slots = new(2);

    /// <summary>
    /// 单片字节上限与文件服务保持一致
    /// </summary>
    internal const int Chunk = 1048576;

    /// <summary>
    /// 从已绑定的服务引用读取一片或描述
    /// </summary>
    /// <param name="path">已验证的版本或共享标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>受控响应正文</returns>
    private async Task<byte[]> ReadAsync(string path, CancellationToken ct)
    {
        using var reply = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path, ct: ct);
        return await reply.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>
    /// 解析单段或后缀范围, 非法及越界起点返回空
    /// </summary>
    /// <param name="range">浏览器范围头</param>
    /// <param name="size">文件长度</param>
    /// <returns>首尾均包含的字节区间</returns>
    internal static (long Start, long End)? Range(string range, long size)
    {
        if (range.Length == 0)
        {
            return (0, size - 1);
        }
        if (!System.Net.Http.Headers.RangeHeaderValue.TryParse(range, out var parsed) ||
            parsed.Unit != "bytes" || parsed.Ranges.Count != 1)
        {
            return null;
        }
        var piece = parsed.Ranges.Single();
        var start = piece.From ?? Math.Max(0, size - piece.To!.Value);
        var end = piece.From is null ? size - 1 : Math.Min(piece.To ?? size - 1, size - 1);
        return start > end ? null : (start, end);
    }

    /// <summary>
    /// 按浏览器拖动位置逐片读取, 断开或失去访问权立即终止
    /// </summary>
    /// <param name="ctx">当前用户的视频请求</param>
    /// <param name="path">受控来源前缀</param>
    /// <returns>传输任务</returns>
    internal async Task PlayAsync(HttpContext ctx, string path)
    {
        var ct = ctx.RequestAborted;
        var meta = JsonNode.Parse(await ReadAsync(path + "info", ct))!;
        var length = meta["size"]!.GetValue<long>();
        var type = meta["type"]!.ToString();
        if (!type.StartsWith("video/", StringComparison.Ordinal))
        {
            throw new ArgumentException();
        }
        var response = ctx.Response;
        var header = ctx.Request.Headers.Range.ToString();
        response.Headers.AcceptRanges = "bytes";
        response.ContentType = type;
        if (Range(header, length) is not { } part)
        {
            response.StatusCode = 416;
            response.Headers.ContentRange = $"bytes */{length}";
            return;
        }
        if (header.Length != 0)
        {
            response.StatusCode = 206;
            response.Headers.ContentRange = $"bytes {part.Start}-{part.End}/{length}";
        }
        response.ContentLength = part.End - part.Start + 1;
        for (var pos = part.Start; pos <= part.End;)
        {
            var bytes = await ReadAsync(path + (pos / Chunk), ct);
            var offset = (int)(pos % Chunk);
            var take = (int)Math.Min(bytes.Length - offset, part.End - pos + 1);
            if (take <= 0)
            {
                throw new InvalidDataException();
            }
            await response.Body.WriteAsync(bytes.AsMemory(offset, take), ct);
            pos += take;
        }
    }

    /// <summary>
    /// 以固定程序和参数执行有界的管道任务, 不传递应用环境及凭据
    /// </summary>
    /// <param name="tool">程序名称</param>
    /// <param name="args">内部参数</param>
    /// <param name="input">有限的媒体正文</param>
    /// <param name="ct">取消或超时信号</param>
    /// <returns>解码输出或分类结果</returns>
    private static async Task<byte[]> RunAsync(string tool, IEnumerable<string> args, ReadOnlyMemory<byte> input, CancellationToken ct)
    {
        var start = new ProcessStartInfo(tool)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory
        };
        start.Environment.Clear();
        start.Environment["PATH"] = "/usr/bin:/bin";
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException();
        using var stop = ct.Register(() =>
        {
            try
            {
                process.Kill(true);
            }
            catch (InvalidOperationException)
            {
                // 子进程刚好自然结束
            }
        });
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, ct);
        using var output = new MemoryStream();
        var read = process.StandardOutput.BaseStream.CopyToAsync(output, ct);
        try
        {
            await process.StandardInput.BaseStream.WriteAsync(input, ct);
        }
        catch (IOException)
        {
            // 解码器取得视频首帧后可以提前关闭输入
        }
        process.StandardInput.Close();
        await Task.WhenAll(process.WaitForExitAsync(ct), read, errors);
        if (process.ExitCode != 0 || output.Length is 0 or > 16777216)
        {
            throw new InvalidDataException();
        }
        return output.ToArray();
    }

    /// <summary>
    /// 仅从标准输入解码单帧, 强制输入格式并禁止外部资源
    /// </summary>
    /// <param name="bytes">经核验的原件</param>
    /// <param name="type">文件服务给出的媒体类型</param>
    /// <param name="edge">长边像素上限</param>
    /// <param name="pixels">分类时输出像素, 否则输出压缩图</param>
    /// <param name="ct">中止信号</param>
    /// <returns>等比例缩放的首帧</returns>
    internal static Task<byte[]> FrameAsync(ReadOnlyMemory<byte> bytes, string type, int edge, bool pixels, CancellationToken ct)
    {
        var format = type switch
        {
            "video/webm" => "matroska", "video/mp4" or "image/avif" => "mov",
            "image/jpeg" => "jpeg_pipe", "image/png" => "png_pipe", "image/webp" => "webp_pipe",
            "image/gif" => "gif", _ => throw new InvalidDataException()
        };
        return RunAsync("ffmpeg", ["-v","error","-nostdin","-threads","1","-filter_threads","1",
            "-max_alloc","268435456","-protocol_whitelist","pipe","-f",format,"-i","pipe:0","-frames:v","1",
            "-an","-sn","-vf",$"scale='min({edge},iw)':'min({edge},ih)':force_original_aspect_ratio=decrease",
            "-map_metadata","-1","-threads","1","-c:v",pixels ? "ppm" : "mjpeg","-q:v","4","-f","image2pipe","pipe:1"], bytes, ct);
    }

    /// <summary>
    /// 即时查看和低优先级生成共用入口, 缓存命中也重新核验当前权限及版本
    /// </summary>
    /// <param name="path">已验证的文件服务路径</param>
    /// <param name="job">个人版本, 临时共享为空</param>
    /// <param name="hd">生成高清预览</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>压缩图, 仅分析时可为空</returns>
    internal async Task<byte[]?> RenderAsync(string path, RenderJob? job, bool hd, CancellationToken ct)
    {
        var meta = JsonNode.Parse(await ReadAsync(path + "info", ct))!;
        var type = meta["type"]!.ToString();
        var video = type.StartsWith("video/", StringComparison.Ordinal);
        if (job is { Flags: 0 } && await store.CachedAsync(job, hd, ct) is { } hit)
        {
            return hit;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        var token = timeout.Token;
        await slots.WaitAsync(token);
        try
        {
            var size = checked((int)Math.Min(meta["size"]!.GetValue<long>(), video ? 16 * Chunk : 128 * Chunk));
            var bytes = new byte[size];
            for (var pos = 0; pos < size; pos += Chunk)
            {
                var data = await ReadAsync(path + (pos / Chunk), token);
                data.AsSpan(0, Math.Min(Chunk, size - pos)).CopyTo(bytes.AsSpan(pos));
            }
            byte[]? image = null;
            if (job is null || job.Flags == 0 || (job.Flags & 1) != 0)
            {
                image = await FrameAsync(bytes, type, hd ? 1920 : 320, false, token);
            }
            if (job is not null)
            {
                if (!video && (job.Flags & 14) != 0)
                {
                    var args = new List<string> { "--max-old-space-size=384", "analyze.mjs" };
                    if ((job.Flags & 2) != 0)
                    {
                        args.Add("scene");
                    }
                    if ((job.Flags & 4) != 0)
                    {
                        args.Add("place");
                    }
                    if ((job.Flags & 8) != 0)
                    {
                        args.Add("people");
                    }
                    var rgb = await FrameAsync(bytes, type, args.Contains("people") ? 1024 : 96, true, token);
                    var count = Math.Min(bytes.Length, Chunk);
                    var sample = new byte[4 + count + rgb.Length];
                    BitConverter.TryWriteBytes(sample.AsSpan(), count);
                    bytes.AsSpan(0, count).CopyTo(sample.AsSpan(4));
                    rgb.CopyTo(sample, count + 4);
                    var labels = JsonNode.Parse(await RunAsync("node", args, sample, token))!.AsObject();
                    labels["source"] = job.Source;
                    labels["key"] = job.Key;
                    await ReadAsync(path + "info", token);
                    if (!await store.AnalyzeAsync(job.Account, labels, token, job.Flags))
                    {
                        throw new OperationCanceledException();
                    }
                }
                await ReadAsync(path + "info", token);
                await store.SaveRenderAsync(job, image, hd, token);
            }
            else
            {
                await ReadAsync(path + "info", token);
            }
            return image;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidDataException();
        }
        finally
        {
            slots.Release();
        }
    }

    /// <summary>
    /// 使用受限小图授权生成网格预览, 不存储原件
    /// </summary>
    /// <param name="path">已校验的预览地址</param>
    /// <param name="ct">取消信号</param>
    /// <returns>缩略图内容</returns>
    internal async Task<byte[]> SmallAsync(string path, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await slots.WaitAsync(timeout.Token);
        try
        {
            var bytes = await ReadAsync(path, timeout.Token);
            var type = bytes[0] switch { 137 => "image/png", 255 => "image/jpeg", _ => "image/webp" };
            return await FrameAsync(bytes, type, 320, false, timeout.Token);
        }
        finally
        {
            slots.Release();
        }
    }

    /// <summary>
    /// 每次只运行一个版本, 处理长任务期间持续询问调度门控和个人暂停设置
    /// </summary>
    /// <param name="stoppingToken">应用关停信号</param>
    /// <returns>可从数据库进度恢复的循环</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            RenderJob? job = null;
            try
            {
                using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                Task<byte[]?>? pending = null;
                try
                {
                    do
                    {
                        // 按发起时间保守计算许可寿命, 续期失联时也能中断解码器
                        var started = Environment.TickCount64;
                        var permitted = await sdk.RunLowPriorityBatchAsync(async ct =>
                        {
                            var current = await store.NextAsync(ct);
                            var remaining = 750 - (Environment.TickCount64 - started);
                            if (current is null || job is not null && job != current || remaining <= 0)
                            {
                                cancel.Cancel();
                                return;
                            }
                            cancel.CancelAfter((int)remaining);
                            job = current;
                            pending ??= RenderAsync($"media/{current.Source}/{current.Key}-", current, false, cancel.Token);
                        }, stoppingToken);
                        if (!permitted || pending is null || cancel.IsCancellationRequested)
                        {
                            break;
                        }
                    } while (await Task.WhenAny(pending, Task.Delay(450, cancel.Token)) != pending);
                }
                finally
                {
                    if (pending is not null)
                    {
                        if (!pending.IsCompleted)
                        {
                            cancel.Cancel();
                        }
                        await pending;
                    }
                }
                if (pending is null)
                {
                    await Task.Delay(1800, stoppingToken);
                }
            }
            catch (HarborSdkException ex) when (ex.StatusCode == 429)
            {
                await Task.Delay(1200, stoppingToken);
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(900, stoppingToken);
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                if (job is not null)
                {
                    await store.DeferAsync(job, stoppingToken);
                }
                await Task.Delay(200, stoppingToken);
            }
        }
    }
}
