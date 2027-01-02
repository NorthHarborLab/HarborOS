using System.Diagnostics;
using MistyBerry.HostBridge;
using Xunit;
using Xunit.Abstractions;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 在显式启用的隔离测试中测量算力抢占和前台响应
/// </summary>
/// <param name="log">测试日志</param>
public sealed class TidalBenchmarks(ITestOutputHelper log)
{
    /// <summary>
    /// 执行固定长度的单线程计算
    /// </summary>
    /// <returns>防止优化消去的计算结果</returns>
    private static long Compute()
    {
        var total = 0L;
        for (var i = 0; i < 1000000; i++)
        {
            total += (long)i * i % 4093;
        }
        return total;
    }

    /// <summary>
    /// 记录前台任务执行时长
    /// </summary>
    /// <returns>经过的毫秒数</returns>
    internal static double Foreground()
    {
        var start = Stopwatch.GetTimestamp();
        for (var block = 0; block < 10; block++)
        {
            Assert.True(Compute() > 0);
        }
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    /// <summary>
    /// 对照七类压力信号, 记录三十组分位数
    /// </summary>
    /// <param name="kind">压力类型</param>
    /// <returns>测试任务</returns>
    [Theory]
    [InlineData("cpu_high")]
    [InlineData("thermal_high")]
    [InlineData("sensor_fault")]
    [InlineData("foreground")]
    [InlineData("low_power")]
    [InlineData("memory_high")]
    [InlineData("io_high")]
    public async Task MeasurePauseAndRecovery(string kind)
    {
        var idle = new List<double>();
        var busy = new List<double>();
        var stop = new List<double>();
        var exit = new List<double>();
        var resume = new List<double>();
        for (var warm = 0; warm < 8; warm++)
        {
            Foreground();
        }
        for (var i = 0; i < 30; i++)
        {
            var raised = 0;
            var pressureAt = 0L;
            var stoppedAt = 0L;
            var finishedAt = 0L;
            var gate = new TidalExecutionGate(new TidalGateOptions(
                CooldownDuration: TimeSpan.FromMilliseconds(50)),
                () => Volatile.Read(ref raised) == 0 ? (10d, 48d) : kind switch
                {
                    "cpu_high" => (95d, 48d),
                    "thermal_high" => (10d, 95d),
                    "sensor_fault" => (double.NaN, null),
                    _ => (10d, 48d)
                },
                lowPower: () => Volatile.Read(ref raised) != 0 && kind == "low_power",
                pressure: () => Volatile.Read(ref raised) == 0 ? (0, 0) : kind switch
                {
                    "memory_high" => (15, 0),
                    "io_high" => (0, 35),
                    _ => (0, 0)
                });
            idle.Add(Foreground());
            var active = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var run = gate.RunPreemptibleAsync(token => Task.Run(() =>
            {
                token.Register(() => Interlocked.Exchange(ref stoppedAt, Stopwatch.GetTimestamp()));
                active.SetResult();
                while (!token.IsCancellationRequested)
                {
                    Assert.True(Compute() > 0);
                }
                Interlocked.Exchange(ref finishedAt, Stopwatch.GetTimestamp());
            }), deadline.Token);
            await active.Task.WaitAsync(deadline.Token);
            pressureAt = Stopwatch.GetTimestamp();
            Volatile.Write(ref raised, 1);
            if (kind == "foreground")
            {
                gate.PrioritizeForeground();
            }
            busy.Add(Foreground());
            Assert.False(await run);
            Assert.True(gate.IsInhibited);
            Assert.Equal(kind, gate.LastSample!.Reason);
            Assert.True(stoppedAt >= pressureAt);
            stop.Add(Stopwatch.GetElapsedTime(pressureAt, stoppedAt).TotalMilliseconds);
            exit.Add(Stopwatch.GetElapsedTime(pressureAt, finishedAt).TotalMilliseconds);
            Volatile.Write(ref raised, 0);
            var release = Stopwatch.GetTimestamp();
            Assert.True(gate.SampleNow().Inhibited);
            await gate.WaitForIdleWindowAsync(deadline.Token);
            resume.Add(Stopwatch.GetElapsedTime(release).TotalMilliseconds);
            Assert.False(gate.IsInhibited);
        }
        foreach (var (name, samples) in new[] { ("idle", idle), ("foreground", busy), ("stop", stop), ("exit", exit), ("resume", resume) })
        {
            samples.Sort();
            log.WriteLine($"{kind} {name} p50={samples[14]:F3} p95={samples[28]:F3} max={samples[29]:F3} ms");
        }
        using var process = Process.GetCurrentProcess();
        log.WriteLine($"peakRSS={process.PeakWorkingSet64} foregroundRatio={busy[28] / idle[28]:F3}");
        Assert.True(stop[28] <= 1000 && exit[28] <= 2000);
        Assert.True(busy[28] <= idle[28] * 1.1);
    }
}
