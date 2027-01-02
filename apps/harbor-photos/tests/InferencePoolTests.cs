using System.Diagnostics;
using MistyBerry.Inference;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 通过独立的本机回显进程验证推理池的预算, 账号隔离和工作器生命周期
/// </summary>
public sealed class InferencePoolTests
{
    /// <summary>
    /// 固定使用本机回显程序, 既不下载模型也不访问图库
    /// </summary>
    /// <returns>由共享池接管管道的子进程配置</returns>
    private static ProcessStartInfo Start() => new("/bin/cat");

    /// <summary>
    /// 用唯一输入验证返回内容来自本次请求, 同时记录实际进程和复用标志
    /// </summary>
    /// <param name="worker">本次请求独占的子进程</param>
    /// <param name="reused">进程是否从空闲会话取回</param>
    /// <param name="ct">关停或调用方取消时中断管道读写</param>
    /// <returns>工作器进程号和复用标志</returns>
    private static async Task<(int Pid, bool Reused)> EchoAsync(Process worker, bool reused, CancellationToken ct)
    {
        var frame = Guid.NewGuid().ToString("N");
        await worker.StandardInput.WriteLineAsync(frame.AsMemory(), ct);
        await worker.StandardInput.FlushAsync(ct);
        Assert.Equal(frame, await worker.StandardOutput.ReadLineAsync(ct));
        return (worker.Id, reused);
    }

    /// <summary>
    /// 在指定账号和模型上完成一次回显, 用于核对进程是否存活及复用
    /// </summary>
    /// <param name="pool">当前测试独占的推理池</param>
    /// <param name="account">模拟账号编号</param>
    /// <param name="model">包含用途和版本的模型名</param>
    /// <param name="memory">单个工作器预计占用的 MiB 数</param>
    /// <returns>工作器进程号和复用标志</returns>
    private static Task<(int Pid, bool Reused)> ProbeAsync(CpuInferencePool pool, long account, string model, int memory = 1) =>
        pool.ExecuteAsync(account, model, memory, 2, Start, EchoAsync, default);

    /// <summary>
    /// 等到工作器独占槽位再返回, 由测试控制何时完成管道交换
    /// </summary>
    /// <param name="pool">当前测试独占的推理池</param>
    /// <param name="memory">独占工作器预计占用的 MiB 数</param>
    /// <param name="ct">取消时中断在途工作</param>
    /// <returns>可放行工作器的信号及完整交换任务</returns>
    private static async Task<(TaskCompletionSource Release, Task<(int Pid, bool Reused)> Reply)> HoldAsync(
        CpuInferencePool pool, int memory = 1, CancellationToken ct = default)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reply = pool.ExecuteAsync(1, "active", memory, 1, Start, async (worker, reused, token) =>
        {
            started.SetResult();
            await release.Task.WaitAsync(token);
            return await EchoAsync(worker, reused, token);
        }, ct);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        return (release, reply);
    }

    /// <summary>
    /// 单个模型超额或并发配置无效时拒绝启动, 已在预算内的进程不受影响
    /// </summary>
    /// <returns>超额拒绝与存量工作器复用检查</returns>
    [Fact]
    public async Task InvalidRequestsDoNotStartOrEvictWorkers()
    {
        using var pool = new CpuInferencePool(1, 8);
        var warm = await ProbeAsync(pool, 1, "warm", 8);
        foreach (var (cost, parallel) in new[] { (9, 1), (0, 1), (1, 0) })
        {
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                pool.ExecuteAsync(1, "invalid", cost, parallel, () => throw new InvalidOperationException(), EchoAsync, default));
        }
        Assert.Equal((warm.Pid, true), await ProbeAsync(pool, 1, "warm", 8));
    }

    /// <summary>
    /// 进程槽位充足但预算将被突破时淘汰空闲模型, 保留仍在使用的进程
    /// </summary>
    /// <returns>内存预算和在途进程连续性验证</returns>
    [Fact]
    public async Task BudgetEvictsOnlyTheIdleWorker()
    {
        using var pool = new CpuInferencePool(3, 10);
        var held = await HoldAsync(pool, 6);
        await ProbeAsync(pool, 1, "idle", 4);
        var replacement = await ProbeAsync(pool, 1, "replacement", 4).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(replacement.Reused);
        held.Release.SetResult();
        var original = await held.Reply;
        Assert.Equal((original.Pid, true), await ProbeAsync(pool, 1, "active", 6));
        Assert.False((await ProbeAsync(pool, 1, "idle", 4)).Reused);
    }

    /// <summary>
    /// 当在途预算已不足以容纳新请求时, 取消排队不得导致无意义的空闲模型重载
    /// </summary>
    /// <returns>取消后原空闲进程仍可立即复用的验证任务</returns>
    [Fact]
    public async Task CancelledWaitForMemoryPreservesWarmWorkers()
    {
        using var pool = new CpuInferencePool(3, 10);
        var held = await HoldAsync(pool, 6);
        var warm = await ProbeAsync(pool, 1, "warm", 4);
        using var cancel = new CancellationTokenSource();
        var waiting = pool.ExecuteAsync(1, "large", 8, 1, Start, EchoAsync, cancel.Token);
        Assert.False(waiting.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Equal((warm.Pid, true), await ProbeAsync(pool, 1, "warm", 4));
        held.Release.SetResult();
        await held.Reply;
    }

    /// <summary>
    /// 全局槽位或单模型并发已满时, 另一账号取消等待不会启动进程或打断正在使用的工作器
    /// </summary>
    /// <param name="limit">池中最多允许的进程数</param>
    /// <param name="model">等待者申请的模型标识</param>
    /// <returns>两个独立并发限制下的等待取消验证</returns>
    [Theory]
    [InlineData(1, "other")]
    [InlineData(2, "active")]
    public async Task CancellingWaiterLeavesRunningSessionIntact(int limit, string model)
    {
        using var pool = new CpuInferencePool(limit, 2);
        var held = await HoldAsync(pool);
        using var cancel = new CancellationTokenSource();
        var waiting = pool.ExecuteAsync(2, model, 1, 1, () => throw new InvalidOperationException(), EchoAsync, cancel.Token);
        Assert.False(waiting.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        held.Release.SetResult();
        var first = await held.Reply;
        Assert.Equal((first.Pid, true), await ProbeAsync(pool, 1, "active"));
    }

    /// <summary>
    /// 复用期间子进程异常退出时拒绝残缺响应, 新进程随后可连续服务
    /// </summary>
    /// <returns>真实子进程退出及重新拉起验证</returns>
    [Fact]
    public async Task CrashedWorkerIsReplacedAndThenReused()
    {
        using var pool = new CpuInferencePool(1, 1);
        var original = await ProbeAsync(pool, 1, "model");
        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            pool.ExecuteAsync(1, "model", 1, 1, Start, async (worker, reused, ct) =>
            {
                Assert.True(reused);
                Assert.Equal(original.Pid, worker.Id);
                worker.Kill();
                await worker.WaitForExitAsync(ct);
                return await worker.StandardOutput.ReadLineAsync(ct) ?? throw new EndOfStreamException();
            }, default));
        var next = await ProbeAsync(pool, 1, "model");
        Assert.False(next.Reused);
        Assert.NotEqual(original.Pid, next.Pid);
        Assert.Equal((next.Pid, true), await ProbeAsync(pool, 1, "model"));
    }

    /// <summary>
    /// 子进程在送达完整响应后退出, 下一次申请立即重建且不依赖定时清理
    /// </summary>
    /// <returns>归还会话的健康检查验证</returns>
    [Fact]
    public async Task SuccessfulFinalFrameDoesNotKeepExitedWorkerAlive()
    {
        using var pool = new CpuInferencePool(1, 1);
        var final = await pool.ExecuteAsync(1, "model", 1, 1, Start, async (worker, reused, ct) =>
        {
            var response = await EchoAsync(worker, reused, ct);
            worker.StandardInput.Close();
            await worker.WaitForExitAsync(ct);
            return response;
        }, default);
        var next = await ProbeAsync(pool, 1, "model");
        Assert.False(next.Reused);
        Assert.NotEqual(final.Pid, next.Pid);
    }

    /// <summary>
    /// 同一模型不同账号和同一账号不同版本不得混用进程, 卸载只影响指定账号的指定模型
    /// </summary>
    /// <returns>账号与模型版本的隔离验证</returns>
    [Fact]
    public async Task UnloadIsScopedToExactAccountAndModel()
    {
        using var pool = new CpuInferencePool(3, 3);
        var first = await ProbeAsync(pool, 1, "clip-v1");
        var other = await ProbeAsync(pool, 2, "clip-v1");
        var newer = await ProbeAsync(pool, 1, "clip-v2");
        Assert.NotEqual(first.Pid, other.Pid);
        Assert.NotEqual(first.Pid, newer.Pid);
        pool.Unload(1, "clip-v1");
        Assert.Equal((other.Pid, true), await ProbeAsync(pool, 2, "clip-v1"));
        Assert.Equal((newer.Pid, true), await ProbeAsync(pool, 1, "clip-v2"));
        Assert.False((await ProbeAsync(pool, 1, "clip-v1")).Reused);
    }

    /// <summary>
    /// 运行中卸载允许当前帧完成, 归还后不得继续复用已停用的模型进程
    /// </summary>
    /// <returns>在途卸载后重新启动的验证任务</returns>
    [Fact]
    public async Task UnloadingBusyWorkerRetiresItUponReturn()
    {
        using var pool = new CpuInferencePool(1, 1);
        var held = await HoldAsync(pool);
        pool.Unload(1, "active");
        held.Release.SetResult();
        await held.Reply;
        Assert.False((await ProbeAsync(pool, 1, "active")).Reused);
    }

    /// <summary>
    /// 取消在途交换时回收不完整会话并唤醒等待者, 后续请求获得新工作器
    /// </summary>
    /// <returns>取消释放预算并唤醒等待者的验证任务</returns>
    [Fact]
    public async Task CancelledExchangeFreesCapacityForWaitingRequest()
    {
        using var pool = new CpuInferencePool(1, 1);
        using var cancel = new CancellationTokenSource();
        var held = await HoldAsync(pool, ct: cancel.Token);
        var waiting = ProbeAsync(pool, 1, "active");
        Assert.False(waiting.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => held.Reply);
        Assert.False((await waiting.WaitAsync(TimeSpan.FromSeconds(10))).Reused);
    }

    /// <summary>
    /// 关闭进程池同时取消在途交换和排队请求, 不接受新任务
    /// </summary>
    /// <returns>关闭后所有请求均退出的验证任务</returns>
    [Fact]
    public async Task DisposalCancelsActiveAndQueuedRequests()
    {
        using var pool = new CpuInferencePool(1, 1);
        var held = await HoldAsync(pool);
        var waiting = ProbeAsync(pool, 2, "other");
        Assert.False(waiting.IsCompleted);
        pool.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => held.Reply);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProbeAsync(pool, 1, "active"));
    }
}
