using MistyBerry.HostBridge;
using Microsoft.AspNetCore.TestHost;
using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证宿主机 systemd 批量遥测解析, CPU 差分采样与活跃内存汇总接口
/// </summary>
public sealed class HostServicesTelemetryTests : IDisposable
{
    /// <summary>
    /// 隔离测试临时目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("mistyberry-hs-telemetry-").FullName;

    /// <summary>
    /// 用命名管道模拟阻塞的驱动读数, 验证取消采样后摘要请求仍可继续
    /// </summary>
    /// <returns>模拟设备采样任务</returns>
    [Fact]
    public async Task BlockedSensorDoesNotHoldMonitorGateAfterCancellation()
    {
        var chip = Directory.CreateDirectory(Path.Combine(_tempDir, "class", "hwmon", "hwmon0"));
        var path = Path.Combine(chip.FullName, "temp1_input");
        using var fifo = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/mkfifo")
        {
            ArgumentList = { path }
        })!;
        await fifo.WaitForExitAsync();
        Assert.Equal(0, fifo.ExitCode);

        var monitor = new HostResourceMonitor(sysRoot: _tempDir);
        var query = new HostMonitorSnapshotQuery(SummaryOnly: true, IncludeSensors: true);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var stop = new CancellationTokenSource();
        using (var writer = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            var reading = monitor.GetSnapshotAsync(query, cancellationToken: stop.Token);
            while (Directory.EnumerateFiles("/proc/self/fd").Count(file => new FileInfo(file).LinkTarget == path) < 2)
            {
                await Task.Delay(10, deadline.Token);
            }

            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading.WaitAsync(TimeSpan.FromSeconds(2)));
            var summary = await monitor.GetSnapshotAsync(query with { IncludeSensors = false }, cancellationToken: deadline.Token);
            Assert.Null(summary.Sensors);
            writer.Write("42000"u8);
        }
    }

    /// <summary>
    /// 清理临时目录
    /// </summary>
    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 验证批量 systemctl show 解析能够正确提取 PID, 内存, CPU 并过滤哨兵值及回填自启状态
    /// </summary>
    [Fact]
    public void ParseBatchShowOutputExtractsTelemetryAndFiltersSentinels()
    {
        var unitFiles = HostSystemdInspector.ParseUnitFileStates("""
            docker.service enabled enabled
            stopped.service disabled disabled
            """);

        const string sample = """
            Id=docker.service
            Description=Docker Engine
            LoadState=loaded
            ActiveState=active
            SubState=running
            UnitFileState=
            MainPID=2777
            MemoryCurrent=90279936
            CPUUsageNSec=27578180000
            ActiveEnterTimestamp=Sat 2026-12-26 00:00:00 UTC

            Id=stopped.service
            Description=Stopped Unit
            LoadState=loaded
            ActiveState=inactive
            SubState=dead
            UnitFileState=disabled
            MainPID=0
            MemoryCurrent=18446744073709551615
            CPUUsageNSec=[not set]
            ActiveEnterTimestamp=
            """;

        var parsed = HostSystemdInspector.ParseBatchShowOutput(sample, unitFiles);
        Assert.Equal(2, parsed.Count);

        var docker = parsed["docker.service"];
        Assert.Equal(2777, docker.MainPid);
        Assert.Equal(90_279_936L, docker.MemoryCurrentBytes);
        Assert.Equal(27_578_180_000L, docker.CpuUsageNanoseconds);
        Assert.Equal("enabled", docker.UnitFileState);
        Assert.NotNull(docker.ActiveSince);

        var stopped = parsed["stopped.service"];
        Assert.Equal(0, stopped.MainPid);
        Assert.Null(stopped.MemoryCurrentBytes);
        Assert.Null(stopped.CpuUsageNanoseconds);
    }

    /// <summary>
    /// 验证 SystemdCpuSampler 在冷启动预热与二次采样间准确差分计算 CPU 使用率
    /// </summary>
    [Fact]
    public void SystemdCpuSamplerComputesDifferentialPercent()
    {
        var nowTicks = 0L;
        var sampler = new SystemdCpuSampler(() => nowTicks, 1_000_000_000L);

        var warmup = sampler.PrepareFirstPassAndCollectWarmupUnits(
            [new SystemdCpuSampleInput("cron.service", IsActive: true, MainPid: 100, CpuUsageNanoseconds: 1_000_000_000L)],
            nowTicks);
        Assert.Equal(["cron.service"], warmup);

        nowTicks = 200_000_000L;
        var percent = sampler.RecordAndComputePercent("cron.service", 1_050_000_000L, 100, isActive: true, nowTicks);
        Assert.Equal(25.0, percent);

        var idlePercent = sampler.RecordAndComputePercent("idle.service", 0L, 0, isActive: false, nowTicks);
        Assert.Equal(0.0, idlePercent);
    }

    /// <summary>
    /// 验证宿主机服务列表接口返回真实 PID, 内存占用及非零活跃内存汇总
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task ServicesEndpointReturnsTelemetryAndTotalMemory()
    {
        if (!HostSystemdInspector.IsSystemdAvailable())
        {
            return;
        }

        await using var app = await KernelApplication.BuildInitializedAsync(
            [],
            opts =>
            {
                opts.DataDirectory = _tempDir;
                opts.HostAgentSocketPath = Path.Combine(_tempDir, "missing-agent.sock");
            },
            bindKestrelPorts: false,
            configureBuilder: b => b.WebHost.UseTestServer());
        await app.StartAsync();

        var client = app.GetTestClient();
        client.BaseAddress = new Uri("http://localhost:81/api/");
        client.DefaultRequestHeaders.Add("Origin", "http://localhost:81");
        using var bootstrap = await client.PostAsync(
            "auth/bootstrap",
            new StringContent("""{"username":"admin","displayName":"OS Admin","password":"password123"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, bootstrap.StatusCode);
        client.DefaultRequestHeaders.Add("Cookie", Assert.Single(bootstrap.Headers.GetValues("Set-Cookie")).Split(';')[0]);

        using var response = await client.GetAsync("system/host/services");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var totalMemoryBytes = doc.RootElement.GetProperty("totalMemoryBytes").GetInt64();
        var items = doc.RootElement.GetProperty("items");

        Assert.True(items.GetArrayLength() > 0);
        Assert.True(totalMemoryBytes > 0);
        Assert.Contains(items.EnumerateArray(), item =>
            item.GetProperty("mainPid").GetInt32() > 0 &&
            item.GetProperty("memoryCurrentBytes").ValueKind == JsonValueKind.Number &&
            item.GetProperty("memoryCurrentBytes").GetInt64() > 0);
    }
}
