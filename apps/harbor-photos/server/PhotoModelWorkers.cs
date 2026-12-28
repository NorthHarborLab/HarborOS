using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Harbor.Photos.Server;

/// <summary>
/// 分别复用隐私和照片分类模型, 进程只接收限长的内存样本, 不传账号或媒体路径
/// </summary>
/// <param name="directory">已验签应用的模型目录, 默认取当前后端程序目录</param>
internal sealed class PhotoModelWorkers(string? directory = null) : IDisposable
{
    /// <summary>
    /// 隐私推理会话只接收长边不超过 320 像素的 PPM 帧
    /// </summary>
    private readonly Pool privacy = new(directory ?? AppContext.BaseDirectory, "privacy.mjs");

    /// <summary>
    /// 分类会话按需加载当前账号启用的人脸检测权重
    /// </summary>
    private readonly Pool analysis = new(directory ?? AppContext.BaseDirectory, "analyze.mjs");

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
        return privacy.RunAsync(account, 0, frame, ct);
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
        return analysis.RunAsync(account, flags | (ssd ? 16 : 0), sample, ct);
    }

    /// <summary>
    /// 应用退出时中止推理并关闭两个模型池
    /// </summary>
    public void Dispose()
    {
        privacy.Dispose();
        analysis.Dispose();
    }

    /// <summary>
    /// 每类模型最多同时占用两个进程, 同一进程只允许一条未完成请求
    /// </summary>
    /// <param name="root">随应用部署的只读脚本及权重目录</param>
    /// <param name="script">固定模型入口文件名</param>
    private sealed class Pool(string root, string script) : IDisposable
    {
        /// <summary>
        /// 约束模型权重副本数并让等待者响应调度取消
        /// </summary>
        private readonly SemaphoreSlim slots = new(2, 2);

        /// <summary>
        /// 空闲进程的归属及最后使用的单调毫秒时间, 列表同时保护借还操作
        /// </summary>
        private readonly List<(long Owner, Process Worker, long Used)> idle = [];

        /// <summary>
        /// 关闭模型池时撤销等待者和在途推理
        /// </summary>
        private readonly CancellationTokenSource shutdown = new();

        /// <summary>
        /// 当前池内递增的应答编号, 检出错帧或旧响应
        /// </summary>
        private int sequence;

        /// <summary>
        /// 优先借用同账号进程, 更换账号或临近两分钟空闲退出时重建
        /// </summary>
        /// <param name="account">已授权账号</param>
        /// <returns>当前请求独占的模型进程</returns>
        private Process Rent(long account)
        {
            lock (idle)
            {
                if (idle.Count > 0)
                {
                    var index = Math.Max(0, idle.FindIndex(item => item.Owner == account));
                    var item = idle[index];
                    idle.RemoveAt(index);
                    if (item.Owner == account && !item.Worker.HasExited && Environment.TickCount64 - item.Used < 110000)
                    {
                        return item.Worker;
                    }
                    Stop(item.Worker);
                    item.Worker.Dispose();
                }
            }
            var start = new ProcessStartInfo("node")
            {
                WorkingDirectory = root,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                ArgumentList = { "--max-old-space-size=384", script, "--serve" }
            };
            start.Environment.Clear();
            start.Environment["PATH"] = "/usr/bin:/bin";
            start.Environment["TZ"] = "UTC";
            start.Environment["OMP_THREAD_LIMIT"] = "1";
            var process = Process.Start(start) ?? throw new InvalidDataException();
            try
            {
                process.BeginErrorReadLine();
                return process;
            }
            catch
            {
                Stop(process);
                process.Dispose();
                throw;
            }
        }

        /// <summary>
        /// 终止计算并打断可能阻塞的管道读写, 不复用半帧
        /// </summary>
        /// <param name="worker">当前请求独占的进程或已从池中移除的空闲进程</param>
        private static void Stop(Process worker)
        {
            try
            {
                if (!worker.HasExited)
                {
                    worker.Kill(true);
                }
            }
            catch (InvalidOperationException)
            {
                // 空闲超时或脚本失败已经终止进程。
            }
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
            using var cancellation = ct.Register(() => Stop(worker));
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
        /// 按账号借还会话, 仅在回复完整且任务未取消时归还进程
        /// </summary>
        /// <param name="account">任务所属账号</param>
        /// <param name="flags">当前脚本的受限选项位</param>
        /// <param name="input">不含路径或身份的有界输入</param>
        /// <param name="ct">任务取消信号</param>
        /// <returns>本帧模型回复</returns>
        internal async Task<JsonObject> RunAsync(long account, int flags, ReadOnlyMemory<byte> input, CancellationToken ct)
        {
            if (account <= 0 || input.IsEmpty)
            {
                throw new InvalidDataException();
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, shutdown.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            var token = timeout.Token;
            await slots.WaitAsync(token);
            Process? worker = null;
            try
            {
                token.ThrowIfCancellationRequested();
                worker = Rent(account);
                var result = await ExchangeAsync(worker, flags, input, token);
                lock (idle)
                {
                    token.ThrowIfCancellationRequested();
                    idle.Add((account, worker, Environment.TickCount64));
                    worker = null;
                }
                return result;
            }
            catch (Exception) when (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }
            finally
            {
                if (worker is not null)
                {
                    Stop(worker);
                    worker.Dispose();
                }
                slots.Release();
            }
        }

        /// <summary>
        /// 取消所有在途和待领取的任务并回收空闲进程
        /// </summary>
        public void Dispose()
        {
            lock (idle)
            {
                if (shutdown.IsCancellationRequested)
                {
                    return;
                }
                shutdown.Cancel();
                foreach (var item in idle)
                {
                    Stop(item.Worker);
                    item.Worker.Dispose();
                }
                idle.Clear();
                shutdown.Dispose();
            }
        }
    }
}
