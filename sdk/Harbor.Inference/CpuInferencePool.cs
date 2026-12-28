using System.Diagnostics;

namespace Harbor.Inference;

/// <summary>
/// 在应用进程内按模型和账号复用独占工作器, 按预计驻留量决定是否接收新任务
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
    /// 所有会话及其同步锁
    /// </summary>
    private readonly List<Session> sessions = [];

    /// <summary>
    /// 应用实例允许的工作器并发上限
    /// </summary>
    private readonly int limit;

    /// <summary>
    /// 所有工作器共享的预留预算, 单位 MiB
    /// </summary>
    private readonly int memory;

    /// <summary>
    /// 通知等待者重新检查空闲槽
    /// </summary>
    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 关停时取消所有等待和在途请求
    /// </summary>
    private readonly CancellationTokenSource shutdown = new();

    /// <summary>
    /// 回收没有后续请求的空闲进程
    /// </summary>
    private readonly Timer timer;

    /// <summary>
    /// 根据宿主可用内存和应用的并发配置建立进程池
    /// </summary>
    /// <param name="maxProcesses">最多驻留的进程数</param>
    /// <param name="memoryMiB">全部工作器的内存预留上限</param>
    public CpuInferencePool(int maxProcesses, int memoryMiB)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxProcesses, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(memoryMiB, 1);
        limit = maxProcesses;
        memory = memoryMiB;
        timer = new Timer(_ => Trim(), null, 5000, 5000);
    }

    /// <summary>
    /// 杀掉半帧或到期工作器, 由会话持有者释放管道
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
    /// 回收已退出或超过空闲期限的进程
    /// </summary>
    private void Trim()
    {
        lock (sessions)
        {
            foreach (var session in sessions.Where(Expired).ToArray())
            {
                Remove(session);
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
    /// 优先复用同账号模型, 无空位时先淘汰闲置工作器, 保留在途进程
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
            Task wait;
            lock (sessions)
            {
                ct.ThrowIfCancellationRequested();
                var active = sessions.Count(s => s.Returned is null && s.Model == model);
                if (active < parallel && sessions.Where(s => !s.Returned.HasValue).Sum(s => s.Memory) <= memory - cost)
                {
                    var hit = sessions.FirstOrDefault(s => s.Returned.HasValue && s.Account == account &&
                        s.Model == model && s.Memory == cost && !Expired(s));
                    if (hit is not null)
                    {
                        hit.Returned = null;
                        return (hit, true);
                    }
                    while (sessions.Count >= limit || sessions.Sum(s => s.Memory) > memory - cost ||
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
                    if (sessions.Count < limit && sessions.Sum(s => s.Memory) <= memory - cost)
                    {
                        var info = start();
                        info.UseShellExecute = false;
                        info.Environment.Clear();
                        info.Environment["PATH"] = "/usr/bin:/bin";
                        info.Environment["TZ"] = "UTC";
                        info.Environment["OMP_THREAD_LIMIT"] = "1";
                        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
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
    /// 在单个受限子进程内交换一条完整消息, 错误或取消时放弃会话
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
            lock (sessions)
            {
                if (!success || session.Retired || token.IsCancellationRequested || shutdown.IsCancellationRequested)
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
