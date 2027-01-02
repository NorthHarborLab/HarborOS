using MistyBerry.Inference;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 分别复用隐私和照片分类模型, 进程只接收限长的内存样本, 不传账号或媒体路径
/// </summary>
/// <param name="directory">已验签应用的模型目录, 默认取当前后端程序目录</param>
/// <param name="shared">与图文推理共享的应用实例预算</param>
internal sealed class PhotoModelWorkers(string? directory = null, CpuInferencePool? shared = null) : IDisposable
{
    /// <summary>
    /// 单个隐私工作器的驻留预留量, 单位 MiB
    /// </summary>
    internal const int PrivacyMiB = 256;

    /// <summary>
    /// 单个分类工作器的驻留预留量, 单位 MiB
    /// </summary>
    internal const int AnalysisMiB = 384;

    /// <summary>
    /// 图文与分类共用宿主可用内存的四分之一作为预算, 至少允许一份图文模型
    /// </summary>
    /// <returns>按当前实例可用内存创建的工作器池</returns>
    internal static CpuInferencePool CreatePool() =>
        new(4, (int)Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (4L * 1024 * 1024),
            ClipModel.MemoryMiB, 1280));

    /// <summary>
    /// 获取当前共享池的真实进程树资源诊断信息
    /// </summary>
    /// <returns>内存预留, 峰值 RSS 及驱逐计数快照</returns>
    internal CpuInferencePoolDiagnostics GetDiagnostics() => pool.GetDiagnostics();

    /// <summary>
    /// 获取由宿主共享的应用级推理与解码进程池
    /// </summary>
    internal CpuInferencePool Pool => pool;

    /// <summary>
    /// 由宿主或独立测试创建的应用级预算
    /// </summary>
    private readonly CpuInferencePool pool = shared ?? CreatePool();

    /// <summary>
    /// 在同一条管道中拒绝乱序或迟到的模型回复
    /// </summary>
    private int sequence;

    /// <summary>
    /// 对一个已缩放的图像帧执行隐私检测
    /// </summary>
    /// <param name="account">已授权账号, 仅用于选择进程</param>
    /// <param name="frame">内存中的 RGB 帧及 PPM 头</param>
    /// <param name="ct">撤权, 抢占或关停信号</param>
    /// <returns>仅含检测分数的对象</returns>
    internal Task<JsonObject> PrivacyAsync(long account, ReadOnlyMemory<byte> frame, CancellationToken ct)
    {
        if (frame.Length > 320 * 320 * 3 + 80)
        {
            throw new InvalidDataException();
        }
        return RunAsync("privacy.mjs", account, 0, frame, ct);
    }

    /// <summary>
    /// 在当前帧的选项范围内提取分类, 拍摄日期及可选人脸特征
    /// </summary>
    /// <param name="account">已授权账号, 不与其他账号共用子进程</param>
    /// <param name="flags">当前启用的场景, 地点及人物位</param>
    /// <param name="ssd">当前人物模型是否选用 SSD</param>
    /// <param name="sample">最多一兆字节元数据和长边不超过 1024 像素的 PPM 帧</param>
    /// <param name="ct">撤权, 抢占或关停信号</param>
    /// <returns>当前样本的独立分析结果</returns>
    internal Task<JsonObject> AnalyzeAsync(long account, int flags, bool ssd, ReadOnlyMemory<byte> sample, CancellationToken ct)
    {
        if (sample.Length > 4 * MediaEngine.Chunk + 128 || flags == 0 || (flags & ~14) != 0 || (ssd && (flags & 8) == 0))
        {
            throw new InvalidDataException();
        }
        return RunAsync("analyze.mjs", account, flags | (ssd ? 16 : 0), sample, ct);
    }

    /// <summary>
    /// 使用小端长度, 序号和选项发送一帧, 验证回复边界及所属请求
    /// </summary>
    /// <param name="worker">独占进程</param>
    /// <param name="flags">模型脚本允许的选项位</param>
    /// <param name="input">单帧样本</param>
    /// <param name="ct">本次任务的超时及抢占信号</param>
    /// <returns>长度与序号通过验证的单条回复</returns>
    private async Task<JsonObject> ExchangeAsync(Process worker, int flags, ReadOnlyMemory<byte> input, CancellationToken ct)
    {
        var number = Interlocked.Increment(ref sequence);
        var header = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(header, input.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), number);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), flags);
        var stdin = worker.StandardInput.BaseStream;
        var stdout = worker.StandardOutput.BaseStream;
        await stdin.WriteAsync(header, ct);
        await stdin.WriteAsync(input, ct);
        await stdin.FlushAsync(ct);
        await stdout.ReadExactlyAsync(header.AsMemory(0, 8), ct);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > 131072 || BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4)) != number)
        {
            throw new InvalidDataException();
        }
        var response = new byte[length];
        await stdout.ReadExactlyAsync(response, ct);
        if (JsonNode.Parse(response) is not JsonObject result ||
            (flags == 0 && result["score"]?.GetValue<double>() is not (>= 0 and <= 1)) ||
            ((flags & 8) != 0 && result["faces"] is not JsonArray { Count: <= 16 }))
        {
            throw new InvalidDataException();
        }
        return result;
    }

    /// <summary>
    /// 在应用预算内领取账号独占的进程, 临时目录仅用于注入隔离测试工作器
    /// </summary>
    /// <param name="script">打包时固定的工作器脚本</param>
    /// <param name="account">已授权账号</param>
    /// <param name="flags">用途与模型参数</param>
    /// <param name="input">有界内存样本</param>
    /// <param name="ct">调用方中止信号</param>
    /// <returns>已匹配序号和结构的单帧结果</returns>
    private async Task<JsonObject> RunAsync(string script, long account, int flags, ReadOnlyMemory<byte> input, CancellationToken ct)
    {
        if (account <= 0 || input.IsEmpty)
        {
            throw new InvalidDataException();
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        var token = deadline.Token;
        var root = directory ?? AppContext.BaseDirectory;
        var queued = MediaMetrics.Time("modelQueueMs");
        try
        {
            var nodePath = MediaEngine.ResolveExecutable("node");
            return await pool.ExecuteAsync(account, script, flags == 0 ? PrivacyMiB : AnalysisMiB, 2,
                () => new ProcessStartInfo(nodePath)
                {
                    WorkingDirectory = root, ArgumentList = { "--max-old-space-size=384", script, "--serve" }
                }, async (worker, reused, pending) =>
                {
                    queued?.Dispose();
                    queued = null;
                    if (directory is null && (flags == 0 || (flags & 8) != 0))
                    {
                        await ModelCatalog.VerifyBuiltInAsync(root, flags == 0 ? "privacy" : (flags & 16) == 0 ? "tiny" : "ssd", pending, worker);
                    }
                    MediaMetrics.Model(reused, 2);
                    using var timing = MediaMetrics.Time("inferenceMs");
                    return await ExchangeAsync(worker, flags, input, pending);
                }, token);
        }
        finally
        {
            queued?.Dispose();
        }
    }

    /// <summary>
    /// 仅释放实例独占的预算, 共享池由宿主关闭
    /// </summary>
    public void Dispose()
    {
        if (shared is null)
        {
            pool.Dispose();
        }
    }
}
