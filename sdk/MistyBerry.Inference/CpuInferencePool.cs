using System.Diagnostics;
using System.Globalization;

namespace MistyBerry.Inference;

/// <summary>
/// 表示应用进程树物理内存或并发预算达到硬上限时抛出的可恢复异常
/// </summary>
/// <param name="message">触发限流的简短原因说明</param>
public sealed class InferenceResourceLimitException(string message) : Exception(message);

/// <summary>
/// 描述推理与解码共享进程池的实时预算, 真实内存和超限驱逐诊断信息
/// </summary>
/// <param name="ReservedMemoryMiB">当前在途工作器与解码命令预留的标称内存 MiB</param>
/// <param name="HardTreeLimitMiB">整棵应用进程树的物理 RSS 硬上限 MiB</param>
/// <param name="CurrentTreeRssBytes">最近一次采样的进程树真实 RSS 字节数</param>
/// <param name="PeakTreeRssBytes">进程生命周期内观测到的进程树峰值 RSS 字节数</param>
/// <param name="ActiveWorkers">正在执行请求的常驻模型工作器数量</param>
/// <param name="IdleWorkers">保留待复用的空闲常驻模型工作器数量</param>
/// <param name="ActiveTransientCommands">正在运行的短时解码或分析子进程数量</param>
/// <param name="OverLimitEvictions">因达到物理内存硬上限触发的驱逐或拒绝次数</param>
/// <param name="QuotaMode">宿主机生效的资源配额模式标识</param>
/// <param name="LastThrottleReason">最近一次触发限流或驱逐的原因代码</param>
public sealed record CpuInferencePoolDiagnostics(
    int ReservedMemoryMiB,
    int HardTreeLimitMiB,
    long CurrentTreeRssBytes,
    long PeakTreeRssBytes,
    int ActiveWorkers,
    int IdleWorkers,
    int ActiveTransientCommands,
    long OverLimitEvictions,
    string QuotaMode,
    string? LastThrottleReason);

/// <summary>
/// 在应用进程内按模型和账号复用独占工作器并纳管短时解码子进程, 结合真实进程树 RSS 实施硬上限保护
/// </summary>
public sealed class CpuInferencePool : IDisposable
{
    /// <summary>
    /// 一个空闲或独占使用中的模型进程
    /// </summary>
    /// <param name="Account">模型数据所属账号</param>
    /// <param name="Model">包含版本的模型标识</param>
    /// <param name="Memory">预计驻留量, 单位 MiB</param>
    /// <param name="Process">由应用选择的固定入口进程</param>
    private sealed record Session(long Account, string Model, int Memory, Process Process)
    {
        /// <summary>
        /// 归还时的单调时钟, 为空代表尚在使用
        /// </summary>
        internal long? Returned;

        /// <summary>
        /// 在途卸载标记, 归还时必须回收此会话
        /// </summary>
        internal bool Retired;
    }

    /// <summary>
    /// 记录单个在途短时解码或识别命令的资源占用
    /// </summary>
    /// <param name="Category">子进程类别名称</param>
    /// <param name="Memory">预计驻留量 MiB</param>
    private sealed record TransientLease(string Category, int Memory);

    /// <summary>
    /// 所有常驻会话与短时命令租约的同步锁
    /// </summary>
    private readonly List<Session> sessions = [];

    /// <summary>
    /// 当前活跃的短时解码或识别子进程租约列表
    /// </summary>
    private readonly List<TransientLease> transientLeases = [];

    /// <summary>
    /// 应用实例允许的常驻工作器并发上限
    /// </summary>
    private readonly int limit;

    /// <summary>
    /// 所有工作器与短时命令共享的预留预算, 单位 MiB
    /// </summary>
    private readonly int memory;

    /// <summary>
    /// 整棵应用进程树的真实 RSS 硬上限, 单位 MiB
    /// </summary>
    private readonly int hardTreeLimitMiB;

    /// <summary>
    /// 当前宿主机下内核下发的资源配额模式标识
    /// </summary>
    private readonly string quotaMode;

    /// <summary>
    /// 最近一次采样的进程树真实 RSS 字节数
    /// </summary>
    private long currentTreeRssBytes;

    /// <summary>
    /// 历史观测到的进程树峰值 RSS 字节数
    /// </summary>
    private long peakTreeRssBytes;

    /// <summary>
    /// 因物理 RSS 超限而发生的驱逐或拒绝累计次数
    /// </summary>
    private long overLimitEvictions;

    /// <summary>
    /// 最近一次限流或驱逐原因代码
    /// </summary>
    private string? lastThrottleReason;

    /// <summary>
    /// 可选进程树内存采样器 (默认直读 Linux /proc)
    /// </summary>
    private readonly Func<ProcessTreeMemorySample> treeSampler;

    /// <summary>
    /// 通知等待者重新检查空闲槽
    /// </summary>
    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 关停时取消所有等待和在途请求
    /// </summary>
    private readonly CancellationTokenSource shutdown = new();

    /// <summary>
    /// 回收没有后续请求的空闲进程并巡检进程树内存
    /// </summary>
    private readonly Timer timer;

    /// <summary>
    /// 根据宿主可用内存和应用的并发配置建立进程池
    /// </summary>
    /// <param name="maxProcesses">最多驻留的常驻模型进程数</param>
    /// <param name="memoryMiB">全部工作器的内存预留上限</param>
    /// <param name="hardTreeMemoryLimitMiB">可选整棵应用进程树 RSS 硬上限 MiB</param>
    /// <param name="treeSamplerOverride">可选测试采样委托</param>
    public CpuInferencePool(
        int maxProcesses,
        int memoryMiB,
        int? hardTreeMemoryLimitMiB = null,
        Func<ProcessTreeMemorySample>? treeSamplerOverride = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxProcesses, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(memoryMiB, 1);
        limit = maxProcesses;
        memory = memoryMiB;
        hardTreeLimitMiB = ResolveHardTreeLimitMiB(hardTreeMemoryLimitMiB);
        quotaMode = Environment.GetEnvironmentVariable("MISTYBERRY_RESOURCE_QUOTA_MODE") ?? "none";
        treeSampler = treeSamplerOverride ?? (() => ProcessTreeResourceMonitor.SampleProcessTree(Environment.ProcessId));
        timer = new Timer(_ => Trim(), null, 5000, 5000);
    }

    /// <summary>
    /// 解析生效的进程树物理内存硬上限 (优先显式参数, 其次环境变量)
    /// </summary>
    /// <param name="explicitLimit">显式指定硬上限 MiB</param>
    /// <returns>生效的硬上限 MiB, 未配置时返回零表示仅采集真实 RSS 而不强制硬杀</returns>
    private static int ResolveHardTreeLimitMiB(int? explicitLimit)
    {
        if (explicitLimit is > 0)
        {
            return explicitLimit.Value;
        }

        var env = Environment.GetEnvironmentVariable("MISTYBERRY_MAX_MEMORY_MB");
        if (int.TryParse(env, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed >= 64)
        {
            return parsed;
        }

        return 0;
    }

    /// <summary>
    /// 获取当前推理与解码共享池的资源使用和限流诊断快照
    /// </summary>
    /// <returns>包含标称预留, 真实 RSS, 峰值及驱逐计数的快照</returns>
    public CpuInferencePoolDiagnostics GetDiagnostics()
    {
        var sample = CaptureTreeRss();
        lock (sessions)
        {
            var reserved = sessions.Where(s => s.Returned is null).Sum(s => s.Memory) +
                           transientLeases.Sum(t => t.Memory);
            var activeWorkers = sessions.Count(s => s.Returned is null);
            var idleWorkers = sessions.Count - activeWorkers;
            return new CpuInferencePoolDiagnostics(
                reserved,
                hardTreeLimitMiB,
                sample.TotalRssBytes,
                Interlocked.Read(ref peakTreeRssBytes),
                activeWorkers,
                idleWorkers,
                transientLeases.Count,
                Interlocked.Read(ref overLimitEvictions),
                quotaMode,
                Volatile.Read(ref lastThrottleReason));
        }
    }

    /// <summary>
    /// 采集当前进程树物理 RSS 并刷新历史峰值
    /// </summary>
    /// <returns>本次进程树采样快照</returns>
    private ProcessTreeMemorySample CaptureTreeRss()
    {
        var sample = treeSampler();
        Interlocked.Exchange(ref currentTreeRssBytes, sample.TotalRssBytes);
        while (true)
        {
            var observedPeak = Interlocked.Read(ref peakTreeRssBytes);
            if (sample.TotalRssBytes <= observedPeak)
            {
                break;
            }

            if (Interlocked.CompareExchange(ref peakTreeRssBytes, sample.TotalRssBytes, observedPeak) == observedPeak)
            {
                break;
            }
        }

        return sample;
    }

    /// <summary>
    /// 在启动信息上注入低优先级 nice 包装与抑制原生内存膨胀的环境变量
    /// </summary>
    /// <param name="info">待启动的子进程信息</param>
    public static void ConfigureLowPrioritySubprocess(ProcessStartInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        info.UseShellExecute = false;
        info.Environment.Clear();
        info.Environment["PATH"] = "/usr/bin:/bin";
        info.Environment["TZ"] = "UTC";
        info.Environment["OMP_THREAD_LIMIT"] = "1";
        info.Environment["ORT_DISABLE_MEMORY_ARENA"] = "1";
        info.Environment["MALLOC_ARENA_MAX"] = "2";
        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;

        if (OperatingSystem.IsLinux() && File.Exists("/usr/bin/nice") &&
            !string.Equals(info.FileName, "/usr/bin/nice", StringComparison.Ordinal))
        {
            var originalFile = info.FileName;
            var originalArgs = info.ArgumentList.ToArray();
            info.FileName = "/usr/bin/nice";
            info.ArgumentList.Clear();
            info.ArgumentList.Add("-n");
            info.ArgumentList.Add("10");
            info.ArgumentList.Add("--");
            info.ArgumentList.Add(originalFile);
            foreach (var arg in originalArgs)
            {
                info.ArgumentList.Add(arg);
            }
        }
    }

    /// <summary>
    /// 杀掉半帧, 到期或超限工作器, 由会话持有者释放管道
    /// </summary>
    /// <param name="process">独占进程</param>
    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
        catch (InvalidOperationException)
        {
            // 退出可与取消并发
        }
    }

    /// <summary>
    /// 在会话锁内释放进程与对应预算
    /// </summary>
    /// <param name="session">已无借用者的工作器</param>
    private void Remove(Session session)
    {
        sessions.Remove(session);
        Stop(session.Process);
        session.Process.Dispose();
    }

    /// <summary>
    /// 唤醒排队者并为下一批准备独立信号
    /// </summary>
    private void Pulse()
    {
        changed.TrySetResult();
        changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>
    /// 判断空闲时间或进程健康状态是否已经不适合复用
    /// </summary>
    /// <param name="session">待检查的会话</param>
    /// <returns>该会话是否应回收</returns>
    private static bool Expired(Session session) => session.Returned is long at &&
        (Environment.TickCount64 - at >= 110000 || session.Process.HasExited);

    /// <summary>
    /// 计算当前允许触发空闲驱逐的高水位字节阈值 (硬上限的 90%)
    /// </summary>
    /// <returns>高水位字节阈值</returns>
    private long HighWaterBytes() =>
        hardTreeLimitMiB > 0 ? (long)(hardTreeLimitMiB * 1024L * 1024L * 0.90) : long.MaxValue;

    /// <summary>
    /// 计算当前硬上限字节阈值
    /// </summary>
    /// <returns>硬上限字节阈值</returns>
    private long HardLimitBytes() =>
        hardTreeLimitMiB > 0 ? hardTreeLimitMiB * 1024L * 1024L : long.MaxValue;

    /// <summary>
    /// 在会话锁内按需驱逐空闲常驻模型以腾出真实物理内存
    /// </summary>
    /// <param name="sample">当前进程树 RSS 采样</param>
    /// <returns>是否驱逐了至少一个空闲会话</returns>
    private bool EvictIdleForMemory(ProcessTreeMemorySample sample)
    {
        if (sample.TotalRssBytes < HighWaterBytes())
        {
            return false;
        }

        var evicted = false;
        var idle = sessions.Where(s => s.Returned.HasValue).OrderBy(s => s.Returned).ToArray();
        foreach (var victim in idle)
        {
            Remove(victim);
            evicted = true;
            Interlocked.Increment(ref overLimitEvictions);
            Volatile.Write(ref lastThrottleReason, "tree_rss_high_water_evict");
        }

        if (sample.TotalRssBytes >= HardLimitBytes())
        {
            foreach (var active in sessions.Where(s => s.Returned is null))
            {
                active.Retired = true;
            }

            Volatile.Write(ref lastThrottleReason, "tree_rss_limit_exceeded");
        }

        return evicted;
    }

    /// <summary>
    /// 回收已退出或超过空闲期限的进程并在高水位时主动卸载空闲模型
    /// </summary>
    private void Trim()
    {
        var sample = CaptureTreeRss();
        lock (sessions)
        {
            foreach (var session in sessions.Where(Expired).ToArray())
            {
                Remove(session);
            }

            if (EvictIdleForMemory(sample))
            {
                Pulse();
            }
        }
    }

    /// <summary>
    /// 模型停用后释放当前账号的空闲进程, 调用方应先阻止该用途的新请求
    /// </summary>
    /// <param name="account">模型所属账号</param>
    /// <param name="model">完整模型标识</param>
    public void Unload(long account, string model)
    {
        lock (sessions)
        {
            foreach (var session in sessions.Where(s => s.Account == account && s.Model == model).ToArray())
            {
                if (session.Returned.HasValue)
                {
                    Remove(session);
                }
                else
                {
                    session.Retired = true;
                }
            }

            Pulse();
        }
    }

    /// <summary>
    /// 计算当前所有在途常驻模型与短时解码命令的标称预留总和
    /// </summary>
    /// <returns>在途预留 MiB 总数</returns>
    private int ActiveReservedMemoryLocked() =>
        sessions.Where(s => s.Returned is null).Sum(s => s.Memory) +
        transientLeases.Sum(t => t.Memory);

    /// <summary>
    /// 优先复用同账号模型, 无空位或高水位时先淘汰闲置工作器, 保留在途进程
    /// </summary>
    /// <param name="account">已验证的账号</param>
    /// <param name="model">带版本和用途的标识</param>
    /// <param name="cost">单个进程的预计驻留量</param>
    /// <param name="parallel">该模型并发上限</param>
    /// <param name="start">应用提供的受信任固定入口</param>
    /// <param name="ct">申请截止和撤销信号</param>
    /// <returns>独占的工作器和是否复用</returns>
    private async Task<(Session Session, bool Reused)> RentAsync(long account, string model, int cost,
        int parallel, Func<ProcessStartInfo> start, CancellationToken ct)
    {
        while (true)
        {
            var sample = CaptureTreeRss();
            Task wait;
            lock (sessions)
            {
                ct.ThrowIfCancellationRequested();
                var active = sessions.Count(s => s.Returned is null && s.Model == model);
                if (sample.TotalRssBytes >= HardLimitBytes())
                {
                    var freed = EvictIdleForMemory(sample);
                    if (!freed)
                    {
                        Interlocked.Increment(ref overLimitEvictions);
                        Volatile.Write(ref lastThrottleReason, "tree_rss_limit_exceeded");
                        throw new InferenceResourceLimitException("tree_rss_limit_exceeded");
                    }

                    sample = CaptureTreeRss();
                    if (sample.TotalRssBytes >= HardLimitBytes())
                    {
                        Interlocked.Increment(ref overLimitEvictions);
                        Volatile.Write(ref lastThrottleReason, "tree_rss_limit_exceeded");
                        throw new InferenceResourceLimitException("tree_rss_limit_exceeded");
                    }
                }
                else if (sample.TotalRssBytes >= HighWaterBytes())
                {
                    EvictIdleForMemory(sample);
                }

                if (active < parallel && ActiveReservedMemoryLocked() <= memory - cost)
                {
                    var hit = sessions.FirstOrDefault(s => s.Returned.HasValue && s.Account == account &&
                        s.Model == model && s.Memory == cost && !Expired(s));
                    if (hit is not null)
                    {
                        hit.Returned = null;
                        return (hit, true);
                    }

                    while (sessions.Count >= limit || sessions.Sum(s => s.Memory) + transientLeases.Sum(t => t.Memory) > memory - cost ||
                        sessions.Count(s => s.Model == model) >= parallel)
                    {
                        var victim = sessions.Where(s => s.Returned.HasValue)
                            .OrderByDescending(s => s.Model == model).ThenBy(s => s.Returned).FirstOrDefault();
                        if (victim is null)
                        {
                            break;
                        }

                        Remove(victim);
                    }

                    if (sessions.Count < limit && sessions.Sum(s => s.Memory) + transientLeases.Sum(t => t.Memory) <= memory - cost)
                    {
                        var info = start();
                        ConfigureLowPrioritySubprocess(info);
                        var process = Process.Start(info) ?? throw new InvalidOperationException();
                        var result = new Session(account, model, cost, process);
                        sessions.Add(result);
                        try
                        {
                            process.BeginErrorReadLine();
                        }
                        catch
                        {
                            Remove(result);
                            throw;
                        }

                        return (result, false);
                    }
                }

                wait = changed.Task;
            }

            await wait.WaitAsync(ct);
        }
    }

    /// <summary>
    /// 在单个受限常驻子进程内交换一条完整消息, 错误, 取消或超限时放弃会话
    /// </summary>
    /// <typeparam name="T">已验证的回复类型</typeparam>
    /// <param name="account">经应用验证的账号</param>
    /// <param name="model">受信任的模型版本和用途标识</param>
    /// <param name="memoryMiB">预计驻留量, 单位 MiB</param>
    /// <param name="parallel">该模型的最大并发数</param>
    /// <param name="start">创建固定模型命令的工厂</param>
    /// <param name="exchange">与子进程交换一帧并验证结果的协议实现</param>
    /// <param name="ct">带截止时间的调用方取消信号</param>
    /// <returns>通过验证的响应</returns>
    public async Task<T> ExecuteAsync<T>(long account, string model, int memoryMiB, int parallel,
        Func<ProcessStartInfo> start, Func<Process, bool, CancellationToken, Task<T>> exchange, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(account, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentOutOfRangeException.ThrowIfLessThan(parallel, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(memoryMiB, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(memoryMiB, memory);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, shutdown.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var token = timeout.Token;
        var (session, reused) = await RentAsync(account, model, memoryMiB, parallel, start, token);
        var success = false;
        try
        {
            using var cancellation = token.Register(() => Stop(session.Process));
            var response = await exchange(session.Process, reused, token);
            token.ThrowIfCancellationRequested();
            success = true;
            return response;
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
        finally
        {
            var postSample = CaptureTreeRss();
            lock (sessions)
            {
                if (postSample.TotalRssBytes >= HighWaterBytes())
                {
                    EvictIdleForMemory(postSample);
                }

                if (!success || session.Retired || token.IsCancellationRequested || shutdown.IsCancellationRequested ||
                    postSample.TotalRssBytes >= HardLimitBytes())
                {
                    Remove(session);
                }
                else
                {
                    session.Returned = Environment.TickCount64;
                }

                Pulse();
            }
        }
    }

    /// <summary>
    /// 在同一应用级内存硬上限下运行短生命周期解码或识别子进程并自动回收
    /// </summary>
    /// <param name="category">子进程类别名称</param>
    /// <param name="estimatedMemoryMiB">预计驻留量 MiB</param>
    /// <param name="parallelLimit">该类别最大并发数</param>
    /// <param name="start">受信任固定命令构造器</param>
    /// <param name="exchange">读写管道并校验退出状态的实现</param>
    /// <param name="ct">取消与超时信号</param>
    /// <returns>经过校验的子进程输出字节</returns>
    public async Task<byte[]> ExecuteTransientCommandAsync(
        string category,
        int estimatedMemoryMiB,
        int parallelLimit,
        Func<ProcessStartInfo> start,
        Func<Process, CancellationToken, Task<byte[]>> exchange,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentOutOfRangeException.ThrowIfLessThan(estimatedMemoryMiB, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(estimatedMemoryMiB, memory);
        ArgumentOutOfRangeException.ThrowIfLessThan(parallelLimit, 1);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, shutdown.Token);
        var token = timeout.Token;
        TransientLease lease;

        while (true)
        {
            var sample = CaptureTreeRss();
            Task wait;
            lock (sessions)
            {
                token.ThrowIfCancellationRequested();
                if (sample.TotalRssBytes >= HardLimitBytes())
                {
                    var freed = EvictIdleForMemory(sample);
                    if (!freed)
                    {
                        Interlocked.Increment(ref overLimitEvictions);
                        Volatile.Write(ref lastThrottleReason, "tree_rss_limit_exceeded");
                        throw new InferenceResourceLimitException("tree_rss_limit_exceeded");
                    }

                    sample = CaptureTreeRss();
                    if (sample.TotalRssBytes >= HardLimitBytes())
                    {
                        Interlocked.Increment(ref overLimitEvictions);
                        Volatile.Write(ref lastThrottleReason, "tree_rss_limit_exceeded");
                        throw new InferenceResourceLimitException("tree_rss_limit_exceeded");
                    }
                }
                else if (sample.TotalRssBytes >= HighWaterBytes())
                {
                    EvictIdleForMemory(sample);
                }

                var activeCategory = transientLeases.Count(t => string.Equals(t.Category, category, StringComparison.Ordinal));
                if (activeCategory < parallelLimit && ActiveReservedMemoryLocked() <= memory - estimatedMemoryMiB)
                {
                    lease = new TransientLease(category, estimatedMemoryMiB);
                    transientLeases.Add(lease);
                    break;
                }

                wait = changed.Task;
            }

            await wait.WaitAsync(token);
        }

        Process? process = null;
        try
        {
            var info = start();
            ConfigureLowPrioritySubprocess(info);
            process = Process.Start(info) ?? throw new InvalidOperationException();
            using var stop = token.Register(() => Stop(process));
            return await exchange(process, token);
        }
        finally
        {
            if (process is not null)
            {
                Stop(process);
                process.Dispose();
            }

            var postSample = CaptureTreeRss();
            lock (sessions)
            {
                transientLeases.Remove(lease);
                if (postSample.TotalRssBytes >= HighWaterBytes())
                {
                    EvictIdleForMemory(postSample);
                }

                Pulse();
            }
        }
    }

    /// <summary>
    /// 停止接收请求并回收已归还进程, 在途请求负责释放各自会话
    /// </summary>
    public void Dispose()
    {
        timer.Dispose();
        shutdown.Cancel();
        Trim();
        lock (sessions)
        {
            foreach (var session in sessions.Where(s => s.Returned.HasValue).ToArray())
            {
                Remove(session);
            }
        }
    }
}
