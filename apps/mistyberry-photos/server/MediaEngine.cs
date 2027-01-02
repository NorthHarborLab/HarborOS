using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 受文件服务逐片核权的媒体渲染与视频读取, 不接收用户提供的路径或命令
/// </summary>
/// <param name="store">应用私库</param>
/// <param name="sdk">受控服务调用客户端</param>
/// <param name="clip">按需启动的中文图文模型</param>
/// <param name="models">按账号隔离的隐私与图片分类推理进程</param>
/// <param name="logger">只记录调度失败的异常类型, 不包含路径或账号信息</param>
internal sealed partial class MediaEngine(PhotoStore store, MistyBerryKernelSdkClient sdk, ClipModel clip,
    PhotoModelWorkers models, ILogger<MediaEngine> logger) : BackgroundService
{
    /// <summary>
    /// 从申请开始按毫秒计算许可有效期, 为内核八百毫秒的微批额度保留传输余量
    /// </summary>
    private const int PermitMilliseconds = 750;

    /// <summary>
    /// 前台预览的两个独立解码位置, 后台任务由分派器统一限流
    /// </summary>
    private readonly SemaphoreSlim previewSlots = new(2);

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
        using var timing = MediaMetrics.Time("readMs");
        using var reply = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path, ct: ct);
        var bytes = await reply.Content.ReadAsByteArrayAsync(ct);
        if (path.StartsWith("shared/", StringComparison.Ordinal))
        {
            await GalleryApi.ShareAccessAsync(sdk, store, path.Split('/')[1], ct, false);
        }
        else if (path.Split('/') is ["media", var source, var part] && part.Length > 64)
        {
            await store.RequireOriginalAsync(source, part[..64], ct);
        }
        else if (path.Split('/') is ["preview", var scope, var key])
        {
            await store.RequireOriginalAsync(scope, key, ct);
        }
        return bytes;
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
        store.Metrics.Schedule.Observe(false);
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
    /// 共享推理与解码子进程资源池, 测试或静态解码未注入时使用默认上限
    /// </summary>
    private static MistyBerry.Inference.CpuInferencePool? SharedPool;

    /// <summary>
    /// 将受控工具名解析为可执行文件绝对路径, 兼容低优先级包装后收窄的子进程 PATH
    /// </summary>
    /// <param name="tool">固定的外部程序名称</param>
    /// <returns>已存在的可执行路径或原始程序名称</returns>
    internal static string ResolveExecutable(string tool)
    {
        if (Path.IsPathRooted(tool))
        {
            return tool;
        }
        foreach (var fixedDir in new[] { "/usr/bin", "/bin" })
        {
            var fixedCandidate = Path.Combine(fixedDir, tool);
            if (File.Exists(fixedCandidate))
            {
                return fixedCandidate;
            }
        }
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (Path.IsPathRooted(dir))
                {
                    var candidate = Path.Combine(dir, tool);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }
        return tool;
    }

    /// <summary>
    /// 以固定程序和参数执行有界的管道任务, 纳入应用级进程树预算且不传递凭据
    /// </summary>
    /// <param name="tool">程序名称</param>
    /// <param name="args">内部参数</param>
    /// <param name="input">有限的媒体正文</param>
    /// <param name="ct">取消或超时信号</param>
    /// <returns>解码输出或分类结果</returns>
    private static async Task<byte[]> RunAsync(string tool, IEnumerable<string> args, ReadOnlyMemory<byte> input, CancellationToken ct)
    {
        using var timing = tool is "node" or "tesseract" ? MediaMetrics.Time("inferenceMs") : null;
        var executable = ResolveExecutable(tool);
        var argList = args.ToArray();
        ProcessStartInfo BuildStart()
        {
            var start = new ProcessStartInfo(executable)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory
            };
            start.Environment.Clear();
            start.Environment["OMP_THREAD_LIMIT"] = "1";
            start.Environment["TZ"] = "UTC";
            start.Environment["PATH"] = "/usr/bin:/bin";
            foreach (var arg in argList)
            {
                start.ArgumentList.Add(arg);
            }

            return start;
        }

        async Task<byte[]> Exchange(Process process, CancellationToken token)
        {
            if (tool == "tesseract")
            {
                MediaMetrics.Model(false);
            }

            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            using var output = new MemoryStream();
            var read = process.StandardOutput.BaseStream.CopyToAsync(output, token);
            try
            {
                await process.StandardInput.BaseStream.WriteAsync(input, token);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // 解码器取得视频首帧或提前拒绝非法头后可提前关闭输入管道
            }
            await Task.WhenAll(process.WaitForExitAsync(token), read, errors);
            if (process.ExitCode != 0 || output.Length > 16777216 || output.Length == 0 && tool != "tesseract")
            {
                throw new InvalidDataException();
            }

            return output.ToArray();
        }

        if (SharedPool is { } pool)
        {
            var estimatedMb = tool switch
            {
                "ffmpeg" => 128,
                "tesseract" => 160,
                "node" => 128,
                _ => 64
            };
            return await pool.ExecuteTransientCommandAsync(tool, estimatedMb, tool == "tesseract" ? 1 : 4, BuildStart, Exchange, ct);
        }

        var start = BuildStart();
        MistyBerry.Inference.CpuInferencePool.ConfigureLowPrioritySubprocess(start);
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
        return await Exchange(process, ct);
    }

    /// <summary>
    /// 在相机原始文件中查找可独立解码的预览, 跳过元数据段中的缩略图并优先选取较大画幅
    /// </summary>
    /// <param name="bytes">通过文件服务格式检查的原始字节</param>
    /// <param name="ct">取消信号</param>
    /// <returns>完整的相机内嵌预览, 不含尾随的传感器数据</returns>
    private static ReadOnlyMemory<byte> RawPreview(ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        var raw = bytes.Span;
        if (!raw.StartsWith("II*\0"u8) && !raw.StartsWith("MM\0*"u8))
        {
            throw new InvalidDataException();
        }
        var best = 0L;
        var preview = ReadOnlyMemory<byte>.Empty;
        ReadOnlySpan<byte> start = [255, 216, 255];
        ReadOnlySpan<byte> end = [255, 217];
        var offset = 0;
        for (var count = 0; count < 64 && offset < raw.Length; count++)
        {
            ct.ThrowIfCancellationRequested();
            var index = raw[offset..].IndexOf(start);
            if (index < 0)
            {
                break;
            }
            var image = offset + index;
            offset = image + 2;
            var area = 0L;
            for (var pos = offset; pos <= raw.Length - 4 && raw[pos] == 255;)
            {
                var marker = raw[pos + 1];
                var size = BinaryPrimitives.ReadUInt16BigEndian(raw[(pos + 2)..]);
                if (size < 2 || size > raw.Length - pos - 2)
                {
                    break;
                }
                if (marker is 192 or 193 or 194 && size >= 8 && raw[pos + 4] == 8)
                {
                    area = (long)BinaryPrimitives.ReadUInt16BigEndian(raw[(pos + 5)..]) *
                        BinaryPrimitives.ReadUInt16BigEndian(raw[(pos + 7)..]);
                }
                pos += size + 2;
                if (marker == 218)
                {
                    var payload = raw[pos..].IndexOf(end);
                    if (payload < 0)
                    {
                        break;
                    }
                    offset = pos + payload + 2;
                    if (area > best && area <= 120000000)
                    {
                        best = area;
                        preview = bytes[image..offset];
                    }
                    break;
                }
            }
        }
        return preview.IsEmpty ? throw new InvalidDataException() : preview;
    }

    /// <summary>
    /// 在已允许的 JPEG 和 PNG 之间按固定文件头纠正扩展名误报, 不让解码器自动探测其他协议
    /// </summary>
    /// <param name="bytes">已核验原件的字节</param>
    /// <param name="type">文件服务返回的媒体类型</param>
    /// <returns>白名单内与文件头匹配的类型, 未知时维持原判定</returns>
    private static string ImageType(ReadOnlySpan<byte> bytes, string type) => type switch
    {
        "image/png" when bytes is [0xff, 0xd8, 0xff, ..] => "image/jpeg",
        "image/jpeg" when bytes is [0x89, 0x50, 0x4e, 0x47, 13, 10, 26, 10, ..] => "image/png",
        _ => type
    };

    /// <summary>
    /// 默认通过标准输入解码单帧, 强制输入格式并禁止外部资源
    /// </summary>
    /// <param name="bytes">经核验的原件</param>
    /// <param name="type">文件服务给出的媒体类型</param>
    /// <param name="edge">长边像素上限</param>
    /// <param name="pixels">分类时输出像素, 否则输出压缩图</param>
    /// <param name="ct">中止信号</param>
    /// <param name="square">图文模型是否按清单缩放到固定正方形</param>
    /// <param name="measure">普通预览可选记录同次解码时获得的原图尺寸</param>
    /// <returns>指定格式与尺寸的首帧</returns>
    internal static async Task<byte[]> FrameAsync(ReadOnlyMemory<byte> bytes, string type, int edge, bool pixels, CancellationToken ct,
        bool square = false, PixelCount? measure = null)
    {
        type = ImageType(bytes.Span, type);
        var format = type switch
        {
            "video/webm" or "video/x-matroska" => "matroska", "video/x-msvideo" => "avi",
            "video/mp4" or "image/avif" or "image/heif" or "image/heic" => "mov", "image/tiff" => "tiff_pipe",
            "image/jpeg" or "image/x-raw" => "jpeg_pipe", "image/png" => "png_pipe", "image/webp" => "webp_pipe",
            "image/gif" => "gif", _ => throw new InvalidDataException()
        };
        if (type == "image/x-raw")
        {
            bytes = RawPreview(bytes, ct);
        }
        try
        {
            var frame = await DecodeAsync(bytes, format, null, edge, pixels, ct, square: square, measure: measure);
            measure?.Inspect(bytes.Span, type);
            return frame;
        }
        catch (InvalidDataException) when (type == "image/avif" && OperatingSystem.IsLinux() && bytes.Length is > 0 and <= 128 * Chunk)
        {
            // 一些 AVIF 在图像数据之后才给出索引, 管道无法回退到指定位置。
            ct.ThrowIfCancellationRequested();
            await using var file = AnonymousMedia();
            await file.WriteAsync(bytes, ct);
            await file.FlushAsync(ct);
            try
            {
                return await DecodeAsync(default, format, file, edge, pixels, ct, square: square, measure: measure);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException("avif", ex);
            }
        }
        catch (InvalidDataException) when (type == "image/tiff")
        {
            return await DecodeAsync(RawPreview(bytes, ct), "jpeg_pipe", null, edge, pixels, ct, square: square);
        }
    }

    /// <summary>
    /// 让首帧和可定位的影片共用受限解码器, 按传递函数处理高动态范围, 统一输出八位且方向正确的图像
    /// </summary>
    /// <param name="bytes">已验证的管道输入</param>
    /// <param name="format">内部白名单中的解复用器</param>
    /// <param name="file">尾索引照片或影片使用的匿名文件描述符</param>
    /// <param name="edge">缩略图长边上限</param>
    /// <param name="pixels">是否输出供本地模型使用的三通道像素</param>
    /// <param name="ct">解码停止信号</param>
    /// <param name="seconds">影片定位秒数</param>
    /// <param name="square">是否使用图文模型规定的双三次方形缩放</param>
    /// <param name="measure">复用影片色彩探测得到的帧尺寸</param>
    /// <returns>单帧压缩图或八位像素数据</returns>
    private static async Task<byte[]> DecodeAsync(ReadOnlyMemory<byte> bytes, string format, FileStream? file,
        int edge, bool pixels, CancellationToken ct, double seconds = 0, bool square = false, PixelCount? measure = null)
    {
        using var timing = MediaMetrics.Time("decodeMs");
        if (edge is < 1 or > 4096)
        {
            throw new InvalidDataException();
        }
        ct.ThrowIfCancellationRequested();
        var source = file is null ? "pipe:0" : $"/proc/{Environment.ProcessId}/fd/{file.SafeFileHandle.DangerousGetHandle()}";
        var args = new List<string>
        {
            "-v", "error", "-threads", "1", "-max_alloc", "268435456", "-max_pixels", "120000000",
            "-protocol_whitelist", file is null ? "pipe" : "file", "-f", format
        };
        if (format == "mov")
        {
            args.AddRange(["-enable_drefs", "0", "-use_absolute_path", "0"]);
        }
        if (format == "tiff_pipe")
        {
            // 无法在匿名管道上反向定位目录, 指定完整帧长度以便解码器读取偏移表
            args.AddRange(["-frame_size", bytes.Length.ToString()]);
        }
        var filter = square ? $"scale={edge}:{edge}:flags=bicubic" : $"scale='min({edge},iw)':'min({edge},ih)':force_original_aspect_ratio=decrease";
        if (format is "mov" or "matroska" or "avi")
        {
            var report = await RunAsync("ffprobe", [.. args, "-select_streams", "v:0", "-show_entries",
                "stream=color_transfer,width,height", "-of", "json", "-i", source], bytes, ct);
            var stream = JsonNode.Parse(report)?["streams"]?.AsArray().FirstOrDefault();
            measure?.Set(stream?["width"]?.GetValue<long>() ?? 0, stream?["height"]?.GetValue<long>() ?? 0);
            if (stream?["color_transfer"]?.ToString() is "smpte2084" or "arib-std-b67")
            {
                filter += ",zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709," +
                    "tonemap=tonemap=hable:desat=1,zscale=t=bt709:m=bt709:r=full,format=yuv444p";
            }
        }
        if (seconds > 0)
        {
            args.AddRange(["-ss", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        }
        return await RunAsync("ffmpeg", [.. args, "-nostdin", "-filter_threads", "1", "-autorotate", "-i", source,
            "-map", "0:v:0", "-frames:v", "1", "-an", "-sn", "-vf", filter, "-map_metadata", "-1", "-threads", "1",
            "-pix_fmt", pixels ? "rgb24" : "yuvj444p", "-c:v", pixels ? "ppm" : "mjpeg", "-q:v", "4",
            "-f", "image2pipe", "pipe:1"], bytes, ct);
    }

    /// <summary>
    /// 建立只允许当前账号访问的空文件并先移除目录项, 确保媒体正文不会以具名文件保留
    /// </summary>
    /// <returns>仅在当前解码期间有效的可定位文件</returns>
    private static FileStream AnonymousMedia()
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new InvalidDataException();
        }
        var name = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var file = new FileStream(name, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.Read,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        });
        try
        {
            File.Delete(name);
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 用已核权的头尾分片建立匿名稀疏文件, 使尾部带索引的影片可定位首帧
    /// </summary>
    /// <param name="head">影片前部数据</param>
    /// <param name="length">原件总字节数</param>
    /// <param name="edge">封面最长边</param>
    /// <param name="read">通过文件服务逐次核验版本和授权的分片读取器</param>
    /// <param name="ct">停止读取和解码</param>
    /// <param name="measure">可选返回原始影片帧像素数</param>
    /// <returns>去除元数据的封面</returns>
    internal static async Task<byte[]> MovieCoverAsync(byte[] head, long length, int edge,
        Func<long, CancellationToken, Task<byte[]>> read, CancellationToken ct, PixelCount? measure = null)
    {
        if (!OperatingSystem.IsLinux() || length <= 0 || length > 1L << 40 || head.Length > length ||
            head.Length is 0 or > 16 * Chunk || head.Length < length && head.Length % Chunk != 0)
        {
            throw new InvalidDataException();
        }
        await using var file = AnonymousMedia();
        file.SetLength(length);
        await file.WriteAsync(head, ct);
        var start = Math.Max(head.Length / Chunk, (length - 1) / Chunk - 7);
        for (var index = start; head.Length < length && index * Chunk < length; index++)
        {
            ct.ThrowIfCancellationRequested();
            var chunk = await read(index, ct);
            file.Position = index * Chunk;
            if (chunk.Length != Math.Min(Chunk, length - file.Position))
            {
                throw new InvalidDataException();
            }
            await file.WriteAsync(chunk, ct);
        }
        await file.FlushAsync(ct);
        return await DecodeAsync(default, "mov", file, edge, false, ct, measure: measure);
    }

    /// <summary>
    /// 依据独立用途开关生成相机信息, 视觉指纹及离线中英文文字, 不读取地理或人脸信息
    /// </summary>
    /// <param name="bytes">当前获准照片</param>
    /// <param name="type">验证过的格式</param>
    /// <param name="flags">启用的处理项</param>
    /// <param name="ct">许可被撤销时终止进程</param>
    /// <returns>不含文件路径的结果</returns>
    internal static async Task<JsonObject> InspectAsync(byte[] bytes, string type, int flags, CancellationToken ct)
    {
        var result = new JsonObject();
        if ((flags & 48) != 0)
        {
            var args = new List<string> { "--max-old-space-size=96", "details.mjs" };
            var prefix = 0;
            if ((flags & 16) != 0)
            {
                prefix = Math.Min(Chunk, bytes.Length);
                args.Add("metadata");
            }
            byte[] rgb = [];
            if ((flags & 32) != 0)
            {
                args.Add("visual");
                rgb = await FrameAsync(bytes, type, 64, true, ct);
            }
            var input = new byte[4 + prefix + rgb.Length];
            BitConverter.TryWriteBytes(input.AsSpan(), prefix);
            bytes.AsSpan(0, prefix).CopyTo(input.AsSpan(4));
            rgb.CopyTo(input, prefix + 4);
            result = JsonNode.Parse(await RunAsync("node", args, input, ct))!.AsObject();
        }
        if ((flags & 64) != 0)
        {
            result["ocr"] = SearchText(await RecognizeAsync(bytes, type, ct));
        }
        return result;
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
        var foreground = job is null or { Flags: 0 };
        if (foreground)
        {
            store.Metrics.Schedule.Observe(false);
        }
        var meta = JsonNode.Parse(await ReadAsync(path + "info", ct))!;
        var type = meta["type"]!.ToString();
        if (type == "image/tiff" && Path.GetExtension(meta["name"]?.ToString())?.ToLowerInvariant() is ".arw" or ".cr2" or ".dng" or ".nef")
        {
            type = "image/x-raw";
        }
        var video = type.StartsWith("video/", StringComparison.Ordinal);
        if (job is { Flags: 0 } && await store.CachedAsync(job, hd, ct) is { } hit)
        {
            return hit;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(job?.Flags == 128 ? 300 : 45));
        var token = timeout.Token;
        if (foreground)
        {
            await previewSlots.WaitAsync(token);
        }
        try
        {
            var size = checked((int)Math.Min(meta["size"]!.GetValue<long>(), video ? 16 * Chunk : 128 * Chunk));
            var bytes = new byte[size];
            for (var pos = 0; pos < size; pos += Chunk)
            {
                var data = await ReadAsync(path + (pos / Chunk), token);
                data.AsSpan(0, Math.Min(Chunk, size - pos)).CopyTo(bytes.AsSpan(pos));
            }
            type = ImageType(bytes, type);
            if (job is { Flags: 256 })
            {
                var frame = await FrameAsync(bytes, type, 224, true, token, true);
                var result = await clip.RunAsync(store, job.Account, job.Revision,
                    new JsonObject { ["frame"] = Convert.ToBase64String(frame) }, token);
                await ReadAsync(path + "info", token);
                using var write = MediaMetrics.Time("writeMs");
                MediaMetrics.Commit(await store.SaveSemanticAsync(job, result.Vector, result.Category, token));
                return null;
            }
            if (job is { Flags: 128 })
            {
                await ScanPrivacyAsync(job, path, bytes, type, meta["size"]!.GetValue<long>(), token);
                return null;
            }
            if (job is not null && !video && (job.Flags & 112) != 0)
            {
                var details = await InspectAsync(bytes, type, job.Flags, token);
                await ReadAsync(path + "info", token);
                using var write = MediaMetrics.Time("writeMs");
                MediaMetrics.Commit(await store.SaveDetailsAsync(job, details, token) == 1);
                return null;
            }
            if (job is not null && !video && (job.Flags & 14) != 0)
            {
                var people = (job.Flags & 8) != 0;
                var profile = people ? await store.FaceModelAsync(job.Account, token) : null;
                var rgb = await FrameAsync(bytes, type, people ? 1024 : 96, true, token);
                var count = Math.Min(bytes.Length, Chunk);
                var sample = new byte[4 + count + rgb.Length];
                BinaryPrimitives.WriteInt32LittleEndian(sample, count);
                bytes.AsSpan(0, count).CopyTo(sample.AsSpan(4));
                rgb.CopyTo(sample, count + 4);
                var labels = await models.AnalyzeAsync(job.Account, job.Flags, profile?["detector"]?.ToString() == "ssd", sample, token);
                if (profile is not null)
                {
                    labels["detector"] = profile["detector"]!.DeepClone();
                    labels["revision"] = profile["revision"]!.DeepClone();
                }
                labels["source"] = job.Source;
                labels["key"] = job.Key;
                await ReadAsync(path + "info", token);
                using var write = MediaMetrics.Time("writeMs");
                MediaMetrics.Commit(await store.AnalyzeAsync(job.Account, labels, token, job.Flags));
                return null;
            }
            byte[] image;
            var measure = job is null ? null : new PixelCount();
            try
            {
                image = await FrameAsync(bytes, type, hd ? 1920 : 320, false, token, measure: measure);
            }
            catch (InvalidDataException) when (type == "video/mp4")
            {
                image = await MovieCoverAsync(bytes, meta["size"]!.GetValue<long>(), hd ? 1920 : 320,
                    (index, stop) => ReadAsync(path + index, stop), token, measure);
            }
            await ReadAsync(path + "info", token);
            if (job is not null)
            {
                using var write = MediaMetrics.Time("writeMs");
                MediaMetrics.Commit(await store.SaveRenderAsync(job, image, hd, token, measure?.Value));
            }
            return image;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidDataException();
        }
        finally
        {
            if (foreground)
            {
                previewSlots.Release();
            }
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
        store.Metrics.Schedule.Observe(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await previewSlots.WaitAsync(timeout.Token);
        try
        {
            var bytes = await ReadAsync(path, timeout.Token);
            var type = bytes[0] switch { 137 => "image/png", 255 => "image/jpeg", _ => "image/webp" };
            return await FrameAsync(bytes, type, 320, false, timeout.Token);
        }
        finally
        {
            previewSlots.Release();
        }
    }

    /// <summary>
    /// 单一分派器登记在途版本, 任一任务退出即可补位, 无需等待同批最慢的文件
    /// </summary>
    /// <param name="stoppingToken">应用关停信号</param>
    /// <returns>等待所有子进程停止后退出的调度循环</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        SharedPool = models.Pool;
        store.Metrics.PoolDiagnostics = models.GetDiagnostics;
        var running = new Dictionary<RenderJob, Task>();
        long lastAccount = 0;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                foreach (var entry in running.Where(pair => pair.Value.IsCompleted).ToArray())
                {
                    running.Remove(entry.Key);
                    await entry.Value;
                }
                var schedule = store.Metrics.Schedule;
                var idleDelay = 1800;
                if (running.Count < schedule.Limit)
                {
                    try
                    {
                        var started = Environment.TickCount64;
                        var permitted = await sdk.RunLowPriorityBatchAsync(async ct =>
                        {
                            var batch = await store.NextBatchAsync(running.Keys, lastAccount, ct, schedule.Limit);
                            foreach (var job in batch)
                            {
                                ct.ThrowIfCancellationRequested();
                                if (running.Count >= schedule.Limit || Environment.TickCount64 - started >= PermitMilliseconds)
                                {
                                    break;
                                }
                                running.Add(job, ProcessAsync(job, started, stoppingToken));
                                lastAccount = job.Account;
                            }
                        }, stoppingToken);
                        store.Metrics.Gate(permitted);
                        if (!permitted)
                        {
                            idleDelay = 500;
                        }
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        // 取队列或申请许可失败时不扣减任何文件的重试次数。
                        logger.LogWarning("相册后台任务分派失败 {Reason}", ex.GetType().Name);
                        await Task.Delay(1200, stoppingToken);
                    }
                }
                if (running.Count == 0)
                {
                    await Task.Delay(idleDelay, stoppingToken);
                }
                else if (running.Count == PhotoStore.MaxConcurrency)
                {
                    await Task.WhenAny(running.Values);
                }
                else
                {
                    // 有空位时定期接收新账号任务或调高后的额度。
                    await Task.WhenAny(running.Values.Append(Task.Delay(1200, stoppingToken)));
                }
            }
        }
        finally
        {
            await Task.WhenAll(running.Values);
        }
    }

    /// <summary>
    /// 在独立的算力许可期限内处理一个阶段, 撤权或暂停不影响其他文件的进度
    /// </summary>
    /// <param name="job">已登记的账号和媒体版本</param>
    /// <param name="started">本批次开始申请算力许可时的单调毫秒时钟</param>
    /// <param name="stoppingToken">服务退出信号</param>
    /// <returns>包含解码器回收及失败退避的任务</returns>
    private async Task ProcessAsync(RenderJob job, long started, CancellationToken stoppingToken)
    {
        using var metrics = store.Metrics.Begin(job, started);
        var reason = "leaseExpired";
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var lifetime = PermitMilliseconds - (Environment.TickCount64 - started);
        if (lifetime <= 0)
        {
            metrics.Add(reason);
            metrics.Add("cancelled");
            return;
        }
        cancel.CancelAfter((int)lifetime);
        var pending = RenderAsync($"media/{job.Source}/{job.Key}-", job, false, cancel.Token);
        try
        {
            while (await Task.WhenAny(pending, Task.Delay((int)Math.Max(1, lifetime - 300), cancel.Token)) != pending)
            {
                started = Environment.TickCount64;
                var permitted = false;
                try
                {
                    permitted = await sdk.RunLowPriorityBatchAsync(async ct =>
                    {
                        if (job != await store.NextAsync(ct, job))
                        {
                            reason = "invalidated";
                            cancel.Cancel();
                            return;
                        }
                        lifetime = PermitMilliseconds - (Environment.TickCount64 - started);
                        if (lifetime > 0)
                        {
                            cancel.CancelAfter((int)lifetime);
                        }
                    }, cancel.Token);
                }
                finally
                {
                    var elapsed = Environment.TickCount64 - started;
                    metrics.Renewal(elapsed);
                    if (!stoppingToken.IsCancellationRequested && reason != "invalidated")
                    {
                        store.Metrics.Gate(permitted && lifetime > 0 && !cancel.IsCancellationRequested, elapsed);
                    }
                }
                if (!permitted || lifetime <= 0 || cancel.IsCancellationRequested)
                {
                    if (!permitted && !cancel.IsCancellationRequested)
                    {
                        reason = "permitDenied";
                    }
                    break;
                }
            }
        }
        catch (Exception) when (!stoppingToken.IsCancellationRequested)
        {
            // 门控失联或续期失败时撤销当前解码, 不将基础设施异常计入原件失败。
            if (!cancel.IsCancellationRequested)
            {
                reason = "renewalFailed";
            }
            cancel.Cancel();
        }
        finally
        {
            var cleanup = Stopwatch.GetTimestamp();
            if (!pending.IsCompleted)
            {
                cancel.Cancel();
            }
            try
            {
                await pending;
            }
            catch (Exception) when (cancel.IsCancellationRequested)
            {
                metrics.Add("cancelled");
                metrics.Add(stoppingToken.IsCancellationRequested ? "shutdown" : reason);
                metrics.Add("cancelMs", Stopwatch.GetElapsedTime(cleanup).TotalMilliseconds);
            }
            catch (MistyBerry.Inference.InferenceResourceLimitException)
            {
                // 进程树达到硬内存上限时退让并保留断点, 不计入媒体损坏重试
                store.Metrics.Schedule.Observe(false);
                metrics.Add("resourceLimitPaused");
                using var backoff = MediaMetrics.Time("retryMs");
                await Task.Delay(2000, stoppingToken);
            }
            catch (MistyBerrySdkException ex) when (ex.StatusCode == 429)
            {
                store.Metrics.Schedule.Observe(false);
                metrics.Add("rateLimited");
                using var backoff = MediaMetrics.Time("retryMs");
                await Task.Delay(1200, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                using var backoff = MediaMetrics.Time("retryMs");
                var failure = ex switch
                {
                    MistyBerrySdkException => "access",
                    System.ComponentModel.Win32Exception => "dependency",
                    InvalidDataException { Message: "avif" } => "avif",
                    InvalidDataException => "decode",
                    IOException or Microsoft.Data.Sqlite.SqliteException => "storage",
                    _ => "analysis"
                };
                try
                {
                    if (job == await store.NextAsync(stoppingToken, job))
                    {
                        await store.DeferAsync(job, stoppingToken, failure);
                        metrics.Add("deferred");
                        metrics.Add(failure + "Failures");
                    }
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    // 磁盘不可写时保留进度, 限速等待恢复。
                    await Task.Delay(10000, stoppingToken);
                }
                await Task.Delay(200, stoppingToken);
            }
        }
    }
}
