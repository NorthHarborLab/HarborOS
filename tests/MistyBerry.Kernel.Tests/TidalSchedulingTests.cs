using MistyBerry.HostBridge;
using MistyBerry.Kernel.Packages;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 通过测试时钟, 临时压力通道和并发申请校验门控公平及恢复
/// </summary>
public sealed class TidalSchedulingTests
{
    /// <summary>
    /// 无需下一次定时采样即可取消所有在途工作, 现有热保护原因不被前台提示覆盖
    /// </summary>
    /// <param name="samplePressure">先由其他请求发现过温</param>
    /// <returns>在途并发抢占和采样次数断言任务</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForegroundCancelsAllInFlightBeforeNextPoll(bool samplePressure)
    {
        var reads = 0;
        var hot = false;
        var gate = new TidalExecutionGate(new TidalGateOptions(PollInterval: TimeSpan.FromHours(1)),
            telemetryOverride: () =>
            {
                Interlocked.Increment(ref reads);
                return (5, hot ? 95d : 45d);
            }, clock: () => DateTimeOffset.UnixEpoch, lowPower: () => false);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        List<CancellationToken> tokens = [];
        var tasks = Enumerable.Range(0, 4).Select(_ => gate.RunPreemptibleAsync(async ct =>
        {
            tokens.Add(ct);
            await Task.Delay(Timeout.Infinite, ct);
        }, deadline.Token)).ToArray();
        Assert.Equal(4, tokens.Count);
        if (samplePressure)
        {
            hot = true;
            Assert.Equal("thermal_high", gate.SampleNow().Reason);
            Assert.All(tokens, token => Assert.True(token.IsCancellationRequested));
        }
        gate.PrioritizeForeground();
        Assert.All(tokens, token => Assert.True(token.IsCancellationRequested));
        Assert.Equal(samplePressure ? "thermal_high" : "foreground", gate.LastSample!.Reason);
        Assert.Equal(samplePressure ? 5 : 4, reads);
        Assert.All(await Task.WhenAll(tasks), result => Assert.False(result));
    }

    /// <summary>
    /// 调用方主动取消仍保留异常语义, 不被当成系统抢占或阻塞后续任务
    /// </summary>
    /// <returns>验证普通任务退出不会残留前台抑制状态</returns>
    [Fact]
    public async Task CallerCancellationRemainsDistinctFromPreemption()
    {
        var gate = new TidalExecutionGate(telemetryOverride: () => (5, 45), lowPower: () => false);
        using var caller = new CancellationTokenSource();
        var work = gate.RunPreemptibleAsync(token => Task.Delay(Timeout.Infinite, token), caller.Token);
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
        Assert.True(await gate.RunPreemptibleAsync(_ => Task.CompletedTask));
        gate.PrioritizeForeground();
        Assert.Equal("foreground", gate.LastSample!.Reason);
    }

    /// <summary>
    /// 两种浏览器代理入口共用前台交互判定, 常规状态轮询和预取不应持续挤占后台任务
    /// </summary>
    /// <param name="header">浏览器请求头名称</param>
    /// <param name="value">请求头内容</param>
    /// <param name="expected">是否主动请求前台优先</param>
    [Theory]
    [InlineData("Sec-Fetch-Dest", "image", true)]
    [InlineData("Sec-Fetch-Dest", "video", true)]
    [InlineData("Sec-Fetch-Dest", "audio", true)]
    [InlineData("Sec-Fetch-User", "?1", true)]
    [InlineData("Range", "bytes=0-1023", true)]
    [InlineData("Sec-Fetch-Dest", "empty", false)]
    [InlineData("Accept", "application/json", false)]
    public void BrowserPollingDoesNotContinuouslyInterruptBackground(string header, string value, bool expected)
    {
        var request = new DefaultHttpContext().Request;
        request.Method = HttpMethods.Get;
        request.Headers[header] = value;
        Assert.Equal(expected, Core.CoreApi.IsForegroundRequest(request));
        request.Headers["Sec-Purpose"] = "prefetch";
        Assert.False(Core.CoreApi.IsForegroundRequest(request));
        request.Headers.Remove("Sec-Purpose");
        request.Method = HttpMethods.Post;
        Assert.False(Core.CoreApi.IsForegroundRequest(request));
    }

    /// <summary>
    /// 一次前台访问只占用短窗口, 热保护与恢复期都优先于新的前台访问
    /// </summary>
    [Fact]
    public void ForegroundAloneNeverStartsHardwareCooldown()
    {
        var now = DateTimeOffset.UnixEpoch;
        var temperature = 42d;
        var gate = new TidalExecutionGate(telemetryOverride: () => (10, temperature), clock: () => now, lowPower: () => false);
        gate.PrioritizeForeground();
        Assert.True(gate.IsInhibited);
        now = now.AddMilliseconds(749);
        Assert.Equal("foreground", gate.SampleNow().Reason);
        now = now.AddMilliseconds(1);
        Assert.False(gate.SampleNow().Inhibited);
        temperature = 92;
        gate.PrioritizeForeground();
        Assert.Equal("thermal_high", gate.SampleNow().Reason);
        temperature = 45;
        now = now.AddSeconds(1);
        Assert.Equal("cooldown", gate.SampleNow().Reason);
        now = now.AddMilliseconds(4999);
        gate.PrioritizeForeground();
        Assert.Equal("cooldown", gate.SampleNow().Reason);
        now = now.AddMilliseconds(1);
        Assert.Equal("foreground", gate.SampleNow().Reason);
        now = now.AddMilliseconds(749);
        Assert.False(gate.SampleNow().Inhibited);
    }

    /// <summary>
    /// 压力达到恢复线才能开始冷却, 中途反弹应重置计时, 缺少可选通道时不误报
    /// </summary>
    /// <param name="kind">内存或磁盘压力原因</param>
    /// <param name="high">进入阈值</param>
    /// <param name="low">恢复阈值</param>
    [Theory]
    [InlineData("memory_high", 10, 5)]
    [InlineData("io_high", 25, 12.5)]
    public void PressureRecoveryRequiresUninterruptedCooldown(string kind, double high, double low)
    {
        var now = DateTimeOffset.UnixEpoch;
        double? value = null;
        var gate = new TidalExecutionGate(telemetryOverride: () => (12, null), clock: () => now, lowPower: () => false,
            pressure: () => kind == "memory_high" ? (value, null) : (null, value));
        Assert.False(gate.SampleNow().Inhibited);
        value = high;
        Assert.False(gate.SampleNow().Inhibited);
        value += 0.1;
        Assert.Equal(kind, gate.SampleNow().Reason);
        value = low;
        Assert.Equal("cooldown", gate.SampleNow().Reason);
        now = now.AddSeconds(4);
        value += 0.1;
        Assert.Equal(kind, gate.SampleNow().Reason);
        value = low;
        Assert.Equal("cooldown", gate.SampleNow().Reason);
        now = now.AddMilliseconds(4999);
        Assert.True(gate.SampleNow().Inhibited);
        now = now.AddMilliseconds(1);
        Assert.False(gate.SampleNow().Inhibited);
        value = 101;
        Assert.Equal("sensor_fault", gate.SampleNow().Reason);
    }

    /// <summary>
    /// 仅解析部分阻塞的十秒平均值, 并发续期共享采样不能掩盖下个窗口的异常
    /// </summary>
    [Fact]
    public void LinuxPressureReaderHonorsSampleWindowAndMissingChannels()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "stat");
            var pressure = root.CreateSubdirectory("pressure");
            var io = Path.Combine(pressure.FullName, "io");
            var memory = Path.Combine(pressure.FullName, "memory");
            var now = DateTimeOffset.UnixEpoch;
            var gate = new TidalExecutionGate(new TidalGateOptions(ProcStatPath: path, SysRootPath: root.FullName,
                ColdStartSampleWindow: TimeSpan.FromMilliseconds(5), CooldownDuration: TimeSpan.Zero)
                { ShareThermalSample = true }, clock: () => now, lowPower: () => false);
            File.WriteAllText(path, "cpu 10 0 0 90");
            gate.SampleNow();
            now = now.AddMilliseconds(100);
            File.WriteAllText(path, "cpu 20 0 0 180");
            File.WriteAllText(io, "some avg10=1.25 avg60=80.0 total=1200\nfull avg10=0.00\n");
            var initial = gate.SampleNow();
            Assert.Null(initial.MemoryPressurePercent);
            Assert.Equal(1.25, initial.IoPressurePercent);
            Assert.False(initial.Inhibited);
            File.WriteAllText(memory, "some avg10=12.34 avg60=1.0\n");
            now = now.AddMilliseconds(99);
            Assert.False(gate.SampleNow().Inhibited);
            now = now.AddMilliseconds(1);
            File.WriteAllText(path, "cpu 30 0 0 270");
            Assert.Equal("memory_high", gate.SampleNow().Reason);
            now = now.AddMilliseconds(100);
            File.WriteAllText(path, "cpu 40 0 0 360");
            File.WriteAllText(memory, "some avg10=invalid\n");
            Assert.Equal("sensor_fault", gate.SampleNow().Reason);
            var simulated = new TidalExecutionGate(new TidalGateOptions(ProcStatPath: path, SysRootPath: root.FullName),
                telemetryOverride: () => (5, 42));
            var sample = simulated.SampleNow();
            Assert.False(sample.Inhibited);
            Assert.Null(sample.MemoryPressurePercent);
            Assert.Null(sample.IoPressurePercent);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 同一应用的排队申请不能挤占其他应用的轮次, 取消或过量申请不占用后续许可
    /// </summary>
    /// <returns>并发轮转和取消断言任务</returns>
    [Fact]
    public async Task ConcurrentPermitsRotateAcrossAppsAndSkipCancelledWaiters()
    {
        var queue = new BatchPermitQueue();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct = deadline.Token;
        var visits = 0;
        var gate = new TidalExecutionGate(telemetryOverride: () =>
        {
            if (++visits == 1)
            {
                entered.SetResult();
                release.Wait(ct);
            }
            return (visits, null);
        }, lowPower: () => false);
        var first = Task.Run(() => queue.SampleAsync("a", gate, ct), ct);
        await entered.Task.WaitAsync(ct);
        var a = queue.SampleAsync("a", gate, ct);
        using var cancel = new CancellationTokenSource();
        var abandoned = queue.SampleAsync("cancel", gate, cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
        var b = queue.SampleAsync("b", gate, ct);
        var b2 = queue.SampleAsync("b", gate, ct);
        var c = queue.SampleAsync("c", gate, ct);
        var flood = Enumerable.Range(0, 15).Select(_ => queue.SampleAsync("a", gate, ct)).ToArray();
        Assert.Null(await queue.SampleAsync("a", gate, ct));
        release.Set();
        var samples = await Task.WhenAll(first, b, c, a, b2);
        Assert.Equal(new double[] { 1, 2, 3, 4, 5 }, samples.Select(sample => sample!.CpuUtilizationPercent));
        Assert.All(await Task.WhenAll(flood), sample => Assert.NotNull(sample));
        Assert.Equal(21, (await queue.SampleAsync("d", gate, ct))!.CpuUtilizationPercent);
    }
}
