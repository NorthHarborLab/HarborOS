using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.HostAgent;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证潮汐门控迟滞恢复, HostAgent 令牌防绕过, Bubblewrap 洁净室隔离, cgroup 配额, 无头软件包与跨源安全边界
/// </summary>
public sealed class IsolationCgroupAndCleanroomTests
{
    /// <summary>
    /// 节电档位抑制新微批, 退出节电后仍需完整走完冷却期
    /// </summary>
    [Fact]
    public void LowPowerBlocksBackgroundWorkUntilRecovery()
    {
        var lowPower = true;
        var now = DateTimeOffset.UtcNow;
        var gate = new TidalExecutionGate(new TidalGateOptions(CooldownDuration: TimeSpan.FromSeconds(3)),
            telemetryOverride: () => (10, 40), clock: () => now, lowPower: () => lowPower);
        Assert.Equal("low_power", gate.SampleNow().Reason);
        now = now.AddSeconds(30);
        Assert.True(gate.SampleNow().Inhibited);
        lowPower = false;
        Assert.Equal("cooldown", gate.SampleNow().Reason);
        now = now.AddSeconds(3);
        Assert.False(gate.SampleNow().Inhibited);
    }

    /// <summary>
    /// 验证潮汐门控在 CPU 或温度超限时立即抑制, 在迟滞区间与冷却期内持续保持抑制, 并在恢复后退出抑制
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task TidalExecutionGateEnforcesThresholdsHysteresisCooldownAndPreemption()
    {
        var currentCpu = 20.0;
        double? currentTemp = 52.0;
        var now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

        var gate = new TidalExecutionGate(
            new TidalGateOptions(
                CpuInhibitThresholdPercent: 85.0,
                CpuResumeThresholdPercent: 70.0,
                TemperatureInhibitCelsius: 88.0,
                TemperatureResumeCelsius: 78.0,
                CooldownDuration: TimeSpan.FromSeconds(5),
                PollInterval: TimeSpan.FromMilliseconds(10)),
            telemetryOverride: () => (currentCpu, currentTemp),
            clock: () => now);

        var initial = gate.SampleNow();
        Assert.False(initial.Inhibited);
        Assert.Null(initial.Reason);

        currentCpu = 91.2;
        var cpuSpiked = gate.SampleNow();
        Assert.True(cpuSpiked.Inhibited);
        Assert.Equal("cpu_high", cpuSpiked.Reason);

        // 介于 70% 与 85% 之间的迟滞带必须维持抑制
        currentCpu = 78.0;
        now = now.AddSeconds(10);
        var inHysteresis = gate.SampleNow();
        Assert.True(inHysteresis.Inhibited);
        Assert.Equal("cpu_high", inHysteresis.Reason);

        // 降至 70% 以下进入冷却窗口, 未满 5 秒仍应保持抑制
        currentCpu = 55.0;
        var cooldownStart = gate.SampleNow();
        Assert.True(cooldownStart.Inhibited);
        Assert.Equal("cooldown", cooldownStart.Reason);

        now = now.AddSeconds(3);
        var cooldownMid = gate.SampleNow();
        Assert.True(cooldownMid.Inhibited);
        Assert.Equal("cooldown", cooldownMid.Reason);

        now = now.AddSeconds(2);
        var recovered = gate.SampleNow();
        Assert.False(recovered.Inhibited);
        Assert.Null(recovered.Reason);

        // 验证高温立即抑制与冷却恢复
        currentTemp = 92.5;
        var thermalSpiked = gate.SampleNow();
        Assert.True(thermalSpiked.Inhibited);
        Assert.Equal("thermal_high", thermalSpiked.Reason);

        currentTemp = 82.0;
        now = now.AddSeconds(10);
        Assert.True(gate.SampleNow().Inhibited);

        currentTemp = 72.0;
        Assert.True(gate.SampleNow().Inhibited);
        now = now.AddSeconds(6);
        var idle = await gate.WaitForIdleWindowAsync();
        Assert.False(idle.Inhibited);

        // 验证运行中 CPU 突刺触发即时取消令牌抢占
        var sawCancellation = false;
        var completed = await gate.RunPreemptibleAsync(async token =>
        {
            currentCpu = 94.0;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), token);
            }
            catch (OperationCanceledException)
            {
                sawCancellation = true;
                throw;
            }
        });

        Assert.False(completed);
        Assert.True(sawCancellation);
    }

    /// <summary>
    /// 验证直读宿主机 /proc/stat 与 sysfs 的真实潮汐采样无异常且 CPU 读数位于合法区间
    /// </summary>
    [Fact]
    public void TidalExecutionGateDirectLinuxSamplingSucceeds()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var gate = new TidalExecutionGate(new TidalGateOptions(
            ColdStartSampleWindow: TimeSpan.FromMilliseconds(15)));
        var first = gate.SampleNow();
        var second = gate.SampleNow();

        Assert.InRange(first.CpuUtilizationPercent, 0.0, 100.0);
        Assert.InRange(second.CpuUtilizationPercent, 0.0, 100.0);
    }

    /// <summary>
    /// 重放每个窗口先递增十次单忙滴答再更新空闲计数的负载, 密集请求不能造成误暂停或掩盖下一窗口的真实满载
    /// </summary>
    [Fact]
    public void TidalExecutionGateKeepsCpuBaselineAcrossBursts()
    {
        var root = CreateTempDirectory();
        try
        {
            var path = Path.Combine(root, "stat");
            var now = DateTimeOffset.UnixEpoch;
            var gate = new TidalExecutionGate(new TidalGateOptions(ProcStatPath: path, SysRootPath: root,
                ColdStartSampleWindow: TimeSpan.FromMilliseconds(5), CooldownDuration: TimeSpan.Zero),
                clock: () => now, lowPower: () => false);
            File.WriteAllText(path, "cpu 100 0 0 900");
            Assert.Equal("sensor_fault", gate.SampleNow().Reason);
            for (var window = 1; window <= 10; window++)
            {
                var busy = 100 + window * 10;
                var idle = 900 + window * 90;
                now = now.AddMilliseconds(100);
                File.WriteAllText(path, $"cpu {busy} 0 0 {idle}");
                var stable = gate.SampleNow();
                Assert.False(stable.Inhibited);
                Assert.Equal(10, stable.CpuUtilizationPercent);

                // 逐请求切割基线会把下面 100 次差分都读成 100%, 整窗的实际占用仅 10%。
                for (var burst = 1; burst <= 10; burst++)
                {
                    File.WriteAllText(path, $"cpu {busy + burst} 0 0 {idle}");
                    var sample = gate.SampleNow();
                    Assert.False(sample.Inhibited);
                    Assert.Equal(10, sample.CpuUtilizationPercent);
                }
            }

            now = now.AddMilliseconds(100);
            File.WriteAllText(path, "cpu 300 0 0 1800");
            Assert.Equal("cpu_high", gate.SampleNow().Reason);
            now = now.AddMilliseconds(99);
            File.WriteAllText(path, "cpu 300 0 0 1900");
            Assert.Equal("cpu_high", gate.SampleNow().Reason);
            now = now.AddMilliseconds(1);
            Assert.False(gate.SampleNow().Inhibited);
        }
        finally
        {
            DeleteTempDirectory(root);
        }
    }

    /// <summary>
    /// 验证微批只在短窗口内合并物理温度读数, 到期立即识别过热, 节电与前台优先不等待刷新
    /// </summary>
    [Fact]
    public void TidalExecutionGateBoundsSharedThermalSampleAge()
    {
        var root = CreateTempDirectory();
        try
        {
            var path = Path.Combine(root, "stat");
            var chip = Directory.CreateDirectory(Path.Combine(root, "class", "hwmon", "hwmon0"));
            var temp = Path.Combine(chip.FullName, "temp1_input");
            var now = DateTimeOffset.UnixEpoch;
            var saving = false;
            var gate = new TidalExecutionGate(new TidalGateOptions(ProcStatPath: path, SysRootPath: root,
                ColdStartSampleWindow: TimeSpan.FromMilliseconds(5), CooldownDuration: TimeSpan.Zero)
                { ShareThermalSample = true }, clock: () => now, lowPower: () => saving);
            File.WriteAllText(path, "cpu 100 0 0 900");
            File.WriteAllText(temp, "45000");
            gate.SampleNow();
            now = now.AddMilliseconds(100);
            File.WriteAllText(path, "cpu 110 0 0 990");
            Assert.False(gate.SampleNow().Inhibited);
            File.WriteAllText(temp, "90000");
            now = now.AddMilliseconds(99);
            Assert.Equal(45, gate.SampleNow().MaxTemperatureCelsius);
            saving = true;
            Assert.Equal("low_power", gate.SampleNow().Reason);
            saving = false;
            now = now.AddMilliseconds(1);
            File.WriteAllText(path, "cpu 120 0 0 1080");
            Assert.Equal("thermal_high", gate.SampleNow().Reason);
            gate.PrioritizeForeground();
            Assert.Equal("thermal_high", gate.SampleNow().Reason);
        }
        finally
        {
            DeleteTempDirectory(root);
        }
    }

    /// <summary>
    /// 同一 CPU 窗口内修改温度, 节电, 前台信号与内核文件时应立即抑制, 快照应保持 UTC 时间
    /// </summary>
    [Fact]
    public void TidalExecutionGateChecksOtherSignalsWithinCpuWindow()
    {
        var root = CreateTempDirectory();
        try
        {
            var path = Path.Combine(root, "stat");
            var chip = Directory.CreateDirectory(Path.Combine(root, "class", "hwmon", "hwmon0"));
            var temp = Path.Combine(chip.FullName, "temp1_input");
            var now = DateTimeOffset.UnixEpoch;
            var saving = false;
            var gate = new TidalExecutionGate(new TidalGateOptions(ProcStatPath: path, SysRootPath: root,
                ColdStartSampleWindow: TimeSpan.FromMilliseconds(5), CooldownDuration: TimeSpan.Zero),
                clock: () => now, lowPower: () => saving);
            File.WriteAllText(path, "cpu 100 0 0 900");
            gate.SampleNow();
            now = now.AddMilliseconds(100);
            File.WriteAllText(path, "cpu 110 0 0 990");
            Assert.False(gate.SampleNow().Inhibited);
            File.WriteAllText(temp, "90000");
            Assert.Equal("thermal_high", gate.SampleNow().Reason);
            File.WriteAllText(temp, "45000");
            Assert.False(gate.SampleNow().Inhibited);
            saving = true;
            Assert.Equal("low_power", gate.SampleNow().Reason);
            saving = false;
            gate.PrioritizeForeground();
            now = now.AddMilliseconds(10);
            Assert.Equal("foreground", gate.SampleNow().Reason);
            Assert.Equal(now, gate.LastSample!.SampledAtUtc);
            File.WriteAllText(path, "cpu 110 0 invalid 990");
            Assert.Equal("sensor_fault", gate.SampleNow().Reason);
        }
        finally
        {
            DeleteTempDirectory(root);
        }
    }

    /// <summary>
    /// 并发首次采样期间前台仍能登记抢占, 后续请求不得越过首个尚未发布的快照
    /// </summary>
    /// <returns>等待并发采样和前台抢占完成的测试任务</returns>
    [Fact]
    public async Task TidalExecutionGateSerializesSamplingWithoutBlockingForeground()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var sequence = 0;
        var gate = new TidalExecutionGate(telemetryOverride: () =>
        {
            var index = Interlocked.Increment(ref sequence);
            if (index == 1)
            {
                entered.SetResult();
                Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
            }
            return (index, 45);
        }, clock: () => DateTimeOffset.UnixEpoch);
        var first = Task.Run(gate.SampleNow);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var others = Enumerable.Range(0, 3).Select(_ => Task.Run(gate.SampleNow)).ToArray();
        try
        {
            gate.PrioritizeForeground();
            Assert.Null(gate.LastSample);
        }
        finally
        {
            release.Set();
        }
        Assert.Equal("foreground", (await first).Reason);
        Assert.All(await Task.WhenAll(others), sample => Assert.Equal("foreground", sample.Reason));
        Assert.Equal(4, gate.LastSample!.CpuUtilizationPercent);
    }

    /// <summary>
    /// 验证 HostAgent 启用 --auth-token-file 后拒绝同 UID 无令牌或错误令牌请求, 仅放行携带有效共享密钥的调用方
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task HostAgentServerRejectsSameUidUnauthorizedCallerWhenAuthTokenEnabled()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var socketPath = Path.Combine(tempDir, "host-agent.sock");
            var tokenFile = Path.Combine(tempDir, "host-agent.token");

            Assert.Throws<ArgumentNullException>(() => new HostAgentServer(socketPath));
            await using var server = new HostAgentServer(socketPath, allowedUids: null, authTokenFile: tokenFile);
            await server.StartAsync();

            Assert.True(server.RequiresAuthToken);
            Assert.True(File.Exists(tokenFile));
            var tokenText = (await File.ReadAllTextAsync(tokenFile)).Trim();
            Assert.Equal(64, tokenText.Length);

            var unauthenticatedClient = new UnixSocketHostClient(socketPath);
            var missingEx = await Assert.ThrowsAsync<HostBridgeException>(() => unauthenticatedClient.GetStatusAsync());
            Assert.Equal(403, missingEx.StatusCode);
            Assert.Equal("host_auth_token_invalid", missingEx.ErrorCode);

            var wrongTokenClient = new UnixSocketHostClient(socketPath, authToken: "00000000000000000000000000000000");
            var wrongEx = await Assert.ThrowsAsync<HostBridgeException>(() => wrongTokenClient.GetStatusAsync());
            Assert.Equal(403, wrongEx.StatusCode);
            Assert.Equal("host_auth_token_invalid", wrongEx.ErrorCode);

            var authorizedClient = UnixSocketHostClient.CreateFromTokenFile(socketPath, tokenFile);
            var status = await authorizedClient.GetStatusAsync();
            Assert.Equal(HostAgentServer.AgentVersion, status.Version);
            Assert.Equal(Environment.ProcessId, status.Pid);
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 验证 Bubblewrap 洁净室参数构造与真实进程执行隔离 (真实 HOME 不可见, 工作区只读, 显式 MCP 环境变量透传且退出清理临时目录)
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task CleanroomBubblewrapIsolatesRealHomeAndEnforcesReadOnlyWorkspace()
    {
        if (!OperatingSystem.IsLinux() || HostProcessStreamRunner.ResolveBwrapPath() is null)
        {
            return;
        }

        var spec = new HostCleanroomSpec(
            Enabled: true,
            DisableNetwork: true,
            ReadOnlyBinds: null,
            MountEmptyReadOnlyWorkdir: true,
            IsolateTempHome: true,
            WorkdirMountPath: "/workspace",
            ExplicitEnvironment: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["MISTYBERRY_MCP_STDIO_BRIDGE"] = "enabled-test-token",
            });

        var args = HostProcessStreamRunner.BuildCleanroomArguments(
            spec,
            "/bin/sh",
            ["-c", "true"],
            "/tmp/fake-empty",
            "/tmp/fake-home",
            HostEnvironmentSanitizer.DefaultUnixPath);
        Assert.Contains("--unshare-pid", args);
        Assert.Contains("--unshare-net", args);
        Assert.Contains("--clearenv", args);
        Assert.Contains("--die-with-parent", args);
        Assert.Contains("MISTYBERRY_MCP_STDIO_BRIDGE", args);

        var realHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var hostMarkerName = $"mistyberry-home-secret-{Guid.NewGuid():N}.txt";
        var hostMarkerPath = !string.IsNullOrWhiteSpace(realHome) && Directory.Exists(realHome)
            ? Path.Combine(realHome, hostMarkerName)
            : null;
        if (hostMarkerPath is not null)
        {
            await File.WriteAllTextAsync(hostMarkerPath, "DO_NOT_LEAK_HOME");
        }

        var tempDir = CreateTempDirectory();
        try
        {
            var socketPath = Path.Combine(tempDir, "cleanroom-agent.sock");
            await using var server = new HostAgentServer(socketPath, authTokenFile: socketPath + ".token");
            await server.StartAsync();

            var client = UnixSocketHostClient.CreateFromTokenFile(socketPath, server.AuthTokenFile);
            var script = hostMarkerPath is not null
                ? $"printf 'PWD=%s\\nHOME=%s\\nMCP=%s\\n' \"$(pwd)\" \"$HOME\" \"$MISTYBERRY_MCP_STDIO_BRIDGE\"; " +
                  $"if [ -e '{hostMarkerPath}' ]; then echo REAL_HOME_VISIBLE; else echo REAL_HOME_HIDDEN; fi; " +
                  "if touch /workspace/write_probe 2>/dev/null; then echo WORKSPACE_WRITABLE; else echo WORKSPACE_READONLY; fi; " +
                  "if touch \"$HOME/ok.txt\" 2>/dev/null; then echo TEMP_HOME_WRITABLE; else echo TEMP_HOME_FAILED; fi"
                : "printf 'PWD=%s\\nHOME=%s\\nMCP=%s\\n' \"$(pwd)\" \"$HOME\" \"$MISTYBERRY_MCP_STDIO_BRIDGE\"; " +
                  "if [ -d /home ]; then echo REAL_HOME_VISIBLE; else echo REAL_HOME_HIDDEN; fi; " +
                  "if touch /workspace/write_probe 2>/dev/null; then echo WORKSPACE_WRITABLE; else echo WORKSPACE_READONLY; fi; " +
                  "if touch \"$HOME/ok.txt\" 2>/dev/null; then echo TEMP_HOME_WRITABLE; else echo TEMP_HOME_FAILED; fi";

            var execPayload = new HostSdkExecPayload(
                Executable: "/bin/sh",
                Arguments: ["-c", script],
                WorkingDirectory: "/",
                TimeoutSeconds: 15,
                Cleanroom: spec);
            var payloadJson = JsonSerializer.Serialize(execPayload, HostBridgeJsonContext.Default.HostSdkExecPayload);
            var result = await client.InvokeAsync(
                "host.sdk.exec",
                payloadJson,
                HostBridgeJsonContext.Default.HostSdkExecResult);

            Assert.Equal(0, result.ExitCode);
            Assert.Contains("PWD=/workspace", result.Stdout, StringComparison.Ordinal);
            Assert.Contains("HOME=/cleanroom/home", result.Stdout, StringComparison.Ordinal);
            Assert.Contains("MCP=enabled-test-token", result.Stdout, StringComparison.Ordinal);
            Assert.Contains("REAL_HOME_HIDDEN", result.Stdout, StringComparison.Ordinal);
            Assert.Contains("WORKSPACE_READONLY", result.Stdout, StringComparison.Ordinal);
            Assert.Contains("TEMP_HOME_WRITABLE", result.Stdout, StringComparison.Ordinal);

            // 同步验证 AiCliService.RunCommandInCleanroomAsync 真实隔离与 MCP 环境变量透传
            var cliCleanroom = new AiCliCleanroomOptions(
                DisableNetwork: true,
                McpStdioBridgeEnv: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["MISTYBERRY_MCP_BRIDGE_MODE"] = "stdio-only",
                });
            var cliRun = await AiCliService.RunCommandInCleanroomAsync(
                "/bin/sh",
                ["-c", "echo MODE=$MISTYBERRY_MCP_BRIDGE_MODE; echo HOME=$HOME; ls /home 2>&1 || echo NO_REAL_HOME"],
                cliCleanroom,
                TimeSpan.FromSeconds(15));
            Assert.Equal(0, cliRun.ExitCode);
            Assert.Contains("MODE=stdio-only", cliRun.Stdout, StringComparison.Ordinal);
            Assert.Contains("HOME=/cleanroom/home", cliRun.Stdout, StringComparison.Ordinal);
            Assert.Contains("NO_REAL_HOME", cliRun.Stdout, StringComparison.Ordinal);
            Assert.True(AiCliService.EstimateTokenCount("Hello MistyBerry 中文测试") > 4);
        }
        finally
        {
            if (hostMarkerPath is not null && File.Exists(hostMarkerPath))
            {
                File.Delete(hostMarkerPath);
            }

            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 验证用户作用域按内核启动标识隔离, 重启后端不重名且无效标识不会扩大停机清理范围
    /// </summary>
    [Fact]
    public void BackendScopesAreUniqueWithinEachKernelInvocation()
    {
        if (!OperatingSystem.IsLinux() || LinuxPeerCredentials.GetCurrentEffectiveUid() == 0)
        {
            return;
        }

        var spec = new MistyBerryAppBackendSpec("bin", MaxMemoryMb: 128);
        var start = new ProcessStartInfo("/bin/true");
        var id = Guid.NewGuid().ToString("N");
        start.Environment["INVOCATION_ID"] = id;
        AppProcessSupervisor.ConfigureResourceQuotaStartInfo(start, "/bin/true", spec, forceSystemdScope: true);
        var unit = Assert.Single(start.ArgumentList, arg => arg.StartsWith("--unit=", StringComparison.Ordinal));
        Assert.Matches($"^--unit=mistyberry-app-{id}-[0-9a-f]{{32}}[.]scope$", unit);
        Assert.Contains("--property=TimeoutStopSec=3s", start.ArgumentList);
        AppProcessSupervisor.ConfigureResourceQuotaStartInfo(start, "/bin/true", spec, forceSystemdScope: true);
        Assert.DoesNotContain(unit, start.ArgumentList);

        start.Environment["INVOCATION_ID"] = "*";
        AppProcessSupervisor.ConfigureResourceQuotaStartInfo(start, "/bin/true", spec, forceSystemdScope: true);
        Assert.DoesNotContain(start.ArgumentList, arg => arg.StartsWith("--unit=", StringComparison.Ordinal));
        Assert.Contains("--scope", start.ArgumentList);
    }

    /// <summary>
    /// 验证 cgroup v2 参数构建, 子进程凭据环境变量剥离以及 host.process.control 的冻结, 恢复与急停保护机制
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task CgroupQuotaBuilderAndProcessGroupControlWorkSafely()
    {
        var quota = new HostCgroupQuotaSpec(
            MemoryHighMb: 256,
            MemoryMaxMb: 512,
            CpuQuotaPercent: 75,
            TasksMax: 64,
            NiceLevel: 5);
        var scopeArgs = HostProcessStreamRunner.BuildCgroupScopeArguments(quota, asRoot: false, "/bin/true", ["--arg"]);
        Assert.Contains("--user", scopeArgs);
        Assert.Contains("--scope", scopeArgs);
        Assert.Contains("MemoryHigh=256M", scopeArgs);
        Assert.Contains("MemoryMax=512M", scopeArgs);
        Assert.Contains("CPUQuota=75%", scopeArgs);
        Assert.Contains("TasksMax=64", scopeArgs);
        Assert.Contains("Nice=5", scopeArgs);

        var startWithSystemd = new ProcessStartInfo("/opt/app/bin");
        AppProcessSupervisor.ConfigureResourceQuotaStartInfo(
            startWithSystemd,
            "/opt/app/bin",
            new MistyBerryAppBackendSpec("bin", MaxMemoryMb: 256, CpuQuotaPercent: 50),
            forceSystemdScope: true);
        Assert.Equal("/usr/bin/systemd-run", startWithSystemd.FileName);
        Assert.Contains("CPUQuota=50%", startWithSystemd.ArgumentList);
        Assert.Contains("MemoryMax=256M", startWithSystemd.ArgumentList);

        var startFallback = new ProcessStartInfo("/opt/app/bin");
        AppProcessSupervisor.ConfigureResourceQuotaStartInfo(
            startFallback,
            "/opt/app/bin",
            new MistyBerryAppBackendSpec("bin", MaxMemoryMb: 128, CpuQuotaPercent: 50),
            forceSystemdScope: false);
        if (File.Exists("/usr/bin/nice"))
        {
            Assert.Equal("/usr/bin/nice", startFallback.FileName);
            Assert.Contains("-n", startFallback.ArgumentList);
            Assert.Contains("10", startFallback.ArgumentList);
        }

        var envProbe = new ProcessStartInfo("/bin/true");
        envProbe.Environment["MISTYBERRY_HOST_AGENT_AUTH_TOKEN"] = "secret-token";
        envProbe.Environment["MISTYBERRY_HOST_AGENT_AUTH_TOKEN_FILE"] = "/run/mistyberry/host-agent.token";
        envProbe.Environment["MistyBerry__HostAgentAuthTokenFile"] = "/run/mistyberry/host-agent.token";
        envProbe.Environment["CREDENTIALS_DIRECTORY"] = "/run/credentials/mistyberry-kernel.service";
        envProbe.Environment[MistyBerryAppHost.EnvAppSocket] = "/tmp/app.sock";
        AppProcessSupervisor.StripSensitiveKernelEnvironment(envProbe);
        Assert.False(envProbe.Environment.ContainsKey("MISTYBERRY_HOST_AGENT_AUTH_TOKEN"));
        Assert.False(envProbe.Environment.ContainsKey("MISTYBERRY_HOST_AGENT_AUTH_TOKEN_FILE"));
        Assert.False(envProbe.Environment.ContainsKey("MistyBerry__HostAgentAuthTokenFile"));
        Assert.False(envProbe.Environment.ContainsKey("CREDENTIALS_DIRECTORY"));
        Assert.True(envProbe.Environment.ContainsKey(MistyBerryAppHost.EnvAppSocket));

        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var tempDir = CreateTempDirectory();
        Process? sleeper = null;
        try
        {
            var socketPath = Path.Combine(tempDir, "ctrl-agent.sock");
            await using var server = new HostAgentServer(socketPath, authTokenFile: socketPath + ".token");
            await server.StartAsync();

            var client = UnixSocketHostClient.CreateFromTokenFile(socketPath, server.AuthTokenFile);

            // 验证受保护进程 (PID 1 与当前测试进程) 被拒绝
            var protectedPayload = JsonSerializer.Serialize(
                new HostProcessControlPayload(1, "kill-group"),
                HostBridgeJsonContext.Default.HostProcessControlPayload);
            var protectedEx = await Assert.ThrowsAsync<HostBridgeException>(() => client.InvokeAsync(
                "host.process.control",
                protectedPayload,
                HostBridgeJsonContext.Default.HostProcessControlResult));
            Assert.Equal(403, protectedEx.StatusCode);
            Assert.Equal("protected_pid", protectedEx.ErrorCode);

            var selfPayload = JsonSerializer.Serialize(
                new HostProcessControlPayload(Environment.ProcessId, "freeze"),
                HostBridgeJsonContext.Default.HostProcessControlPayload);
            var selfEx = await Assert.ThrowsAsync<HostBridgeException>(() => client.InvokeAsync(
                "host.process.control",
                selfPayload,
                HostBridgeJsonContext.Default.HostProcessControlResult));
            Assert.Equal(403, selfEx.StatusCode);

            var sleeperStart = File.Exists("/usr/bin/setsid")
                ? new ProcessStartInfo("/usr/bin/setsid")
                {
                    UseShellExecute = false,
                    ArgumentList = { "/bin/sleep", "30" },
                }
                : new ProcessStartInfo("/bin/sleep")
                {
                    UseShellExecute = false,
                    ArgumentList = { "30" },
                };
            sleeper = Process.Start(sleeperStart)!;
            await Task.Delay(50);

            var freezePayload = JsonSerializer.Serialize(
                new HostProcessControlPayload(sleeper.Id, "freeze"),
                HostBridgeJsonContext.Default.HostProcessControlPayload);
            var freezeRes = await client.InvokeAsync(
                "host.process.control",
                freezePayload,
                HostBridgeJsonContext.Default.HostProcessControlResult);
            Assert.True(freezeRes.Ok);
            Assert.Equal(19, freezeRes.SignalNumber);

            var resumePayload = JsonSerializer.Serialize(
                new HostProcessControlPayload(sleeper.Id, "resume"),
                HostBridgeJsonContext.Default.HostProcessControlPayload);
            var resumeRes = await client.InvokeAsync(
                "host.process.control",
                resumePayload,
                HostBridgeJsonContext.Default.HostProcessControlResult);
            Assert.True(resumeRes.Ok);
            Assert.Equal(18, resumeRes.SignalNumber);

            var killPayload = JsonSerializer.Serialize(
                new HostProcessControlPayload(sleeper.Id, "kill-group"),
                HostBridgeJsonContext.Default.HostProcessControlPayload);
            var killRes = await client.InvokeAsync(
                "host.process.control",
                killPayload,
                HostBridgeJsonContext.Default.HostProcessControlResult);
            Assert.True(killRes.Ok);
            Assert.Equal(9, killRes.SignalNumber);

            using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await sleeper.WaitForExitAsync(waitCts.Token);
            Assert.True(sleeper.HasExited);
        }
        finally
        {
            if (sleeper is not null)
            {
                try
                {
                    if (!sleeper.HasExited)
                    {
                        sleeper.Kill(entireProcessTree: true);
                    }
                }
                catch (InvalidOperationException)
                {
                }

                sleeper.Dispose();
            }

            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 验证 headless 无头后台服务 .mbpkg 清单校验, 缺后端拒绝以及 InstallSystemSeedAsync 强制 APT 检查与原子暂存
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task HeadlessMbpkgManifestValidationAndAtomicSeedAptCheckWork()
    {
        var (pubPem, privPem) = PackageSigner.GenerateKeyPair();
        var keyId = PackageSigner.ComputeKeyId(pubPem);

        // 1. 合法 headless 后台包 (无 webEntry, 无窗口尺寸, 无 web/ 文件) 应通过结构校验与安装
        const string headlessManifestJson = """
            {
              "schemaVersion": 1,
              "id": "bg-worker-daemon",
              "name": "Background Worker",
              "description": "无界面后台守护服务",
              "version": "1.0.0",
              "icon": "lucide:cpu",
              "headless": true,
              "capabilities": ["events.publish"],
              "backend": {
                "entrypoint": "bg-worker",
                "lifecycle": "daemon",
                "maxMemoryMb": 128,
                "cpuQuotaPercent": 25
              }
            }
            """;
        using var headlessArchive = BuildSignedMbpkgStream(
            headlessManifestJson,
            new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["server/linux-x64/bg-worker"] = Encoding.UTF8.GetBytes("#!/bin/sh\necho ok\n"),
            },
            privPem,
            keyId);

        var (_, _, parsedManifest, isHeadless) = MbpkgPackageInstaller.ParseAndVerifyArchiveStructureWithMetadata(headlessArchive);
        Assert.True(isHeadless);
        Assert.Equal("bg-worker-daemon", parsedManifest.Id);
        Assert.NotNull(parsedManifest.Backend);

        // 2. headless=true 但缺少 backend 应被拒绝
        const string invalidHeadlessNoBackend = """
            {
              "schemaVersion": 1,
              "id": "bad-headless-app",
              "name": "Bad Headless",
              "description": "缺少后端",
              "version": "1.0.0",
              "icon": "lucide:cpu",
              "headless": true,
              "capabilities": []
            }
            """;
        using var badHeadlessArchive = BuildSignedMbpkgStream(
            invalidHeadlessNoBackend,
            new Dictionary<string, byte[]>(StringComparer.Ordinal),
            privPem,
            keyId);
        var badHeadlessEx = Assert.Throws<MbpkgInstallException>(
            () => MbpkgPackageInstaller.ParseAndVerifyArchiveStructureWithMetadata(badHeadlessArchive));
        Assert.Equal("mbpkg_invalid_package", badHeadlessEx.ErrorCode);

        // 3. 普通非 headless 包缺少 webEntry 仍必须被拒绝
        const string invalidGuiMissingWeb = """
            {
              "schemaVersion": 1,
              "id": "bad-gui-app",
              "name": "Bad GUI",
              "description": "缺少前端入口",
              "version": "1.0.0",
              "icon": "lucide:app-window",
              "capabilities": [],
              "backend": { "entrypoint": "worker" }
            }
            """;
        using var badGuiArchive = BuildSignedMbpkgStream(
            invalidGuiMissingWeb,
            new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["server/linux-x64/worker"] = Encoding.UTF8.GetBytes("#!/bin/sh\n"),
            },
            privPem,
            keyId);
        Assert.Throws<MbpkgInstallException>(
            () => MbpkgPackageInstaller.ParseAndVerifyArchiveStructureWithMetadata(badGuiArchive));

        // 4. 在真实微内核实例中验证 headless 安装成功, 以及 InstallSystemSeedAsync 开启 APT 检查时拒绝缺失包并保留已有目录
        var tempDir = CreateTempDirectory();
        try
        {
            await using var app = await KernelApplication.BuildInitializedAsync(
                [],
                opts =>
                {
                    opts.DataDirectory = tempDir;
                },
                bindKestrelPorts: false,
                configureBuilder: b => b.WebHost.UseTestServer());
            await app.StartAsync();

            var coreDb = app.Services.GetRequiredService<SqliteDatabase>();
            await coreDb.ExecuteWriteAsync(
                "INSERT INTO trusted_publishers(key_id, name, public_key_pem, is_builtin, created_at_ms) VALUES($id, 'test-pub', $pem, 0, $now)",
                p =>
                {
                    p.AddWithValue("$id", keyId);
                    p.AddWithValue("$pem", pubPem);
                    p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                });

            var installer = app.Services.GetRequiredService<MbpkgPackageInstaller>();
            headlessArchive.Position = 0;
            var (installed, _, _) = await installer.InstallAsync(
                headlessArchive,
                ["events.publish"],
                autoInstallAptDependencies: false,
                actorAccountId: 1,
                actorUsername: "admin");
            Assert.Equal("bg-worker-daemon", installed.Id);

            var storedManifestJson = await coreDb.QueryScalarStringAsync(
                "SELECT manifest_json FROM installed_apps WHERE app_id = 'bg-worker-daemon'");
            Assert.NotNull(storedManifestJson);
            using (var manifestDoc = System.Text.Json.JsonDocument.Parse(storedManifestJson))
            {
                Assert.True(manifestDoc.RootElement.TryGetProperty("headless", out var headlessProp));
                Assert.True(headlessProp.GetBoolean());
            }

            // 预置一个已存在的安装目录内容以验证 APT 失败时不会被破坏
            var existingSeedDir = Path.Combine(tempDir, "public-packages", "mistyberry-store", "9.9.9");
            Directory.CreateDirectory(existingSeedDir);
            var sentinelFile = Path.Combine(existingSeedDir, "keep-me.txt");
            await File.WriteAllTextAsync(sentinelFile, "intact");

            const string seedWithMissingApt = """
                {
                  "schemaVersion": 1,
                  "id": "mistyberry-store",
                  "name": "MistyBerry Store",
                  "description": "系统软件中心测试包",
                  "version": "9.9.9",
                  "icon": "mistyberry:app-store",
                  "webEntry": "index.html",
                  "defaultSize": { "width": 900, "height": 600 },
                  "minSize": { "width": 600, "height": 400 },
                  "capabilities": [],
                  "aptDependencies": [
                    { "package": "mistyberry-nonexistent-apt-pkg-xyz-999999" }
                  ]
                }
                """;
            using var seedArchive = BuildSignedMbpkgStream(
                seedWithMissingApt,
                new Dictionary<string, byte[]>(StringComparer.Ordinal)
                {
                    ["web/index.html"] = Encoding.UTF8.GetBytes("<h1>store</h1>"),
                },
                privPem,
                keyId);

            var aptEx = await Assert.ThrowsAsync<MbpkgInstallException>(
                () => installer.InstallSystemSeedAsync(seedArchive, checkAptDependencies: true));
            Assert.Equal(424, aptEx.StatusCode);
            Assert.Equal("mbpkg_apt_dependency_unsatisfied", aptEx.ErrorCode);
            Assert.True(File.Exists(sentinelFile));
            Assert.Equal("intact", await File.ReadAllTextAsync(sentinelFile));
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 验证 :81 主管理源对跨端口 (:82/:83), 跨站点与 null Origin 的状态变更与 WebSocket 升级请求执行严格 CSRF 拦截
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task ShellOriginCsrfGuardRejectsCrossPortAndOpaqueOriginsOnMutationsAndWebSockets()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            await using var app = await KernelApplication.BuildInitializedAsync(
                [],
                opts =>
                {
                    opts.DataDirectory = tempDir;
                },
                bindKestrelPorts: false,
                configureBuilder: b => b.WebHost.UseTestServer());
            await app.StartAsync();

            using var client = app.GetTestClient();

            using var noSource = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:81/api/auth/bootstrap");
            noSource.Headers.Referrer = new Uri("http://127.0.0.1:81/");
            using var rejected = await client.SendAsync(noSource);
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);

            foreach (var badOrigin in new[]
                     {
                         "http://127.0.0.1:82",
                         "http://127.0.0.1:83",
                         "http://evil.example:81",
                         "https://127.0.0.1:81",
                         "null",
                     })
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:81/api/auth/bootstrap")
                {
                    Content = new StringContent("""{"username":"root","displayName":"Admin","password":"password1"}""", Encoding.UTF8, "application/json"),
                };
                req.Headers.Add("Origin", badOrigin);
                using var resp = await client.SendAsync(req);
                Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                var body = await resp.Content.ReadAsStringAsync();
                Assert.Contains("csrf_origin_forbidden", body, StringComparison.Ordinal);
            }

            // 验证 WebSocket 升级请求携带 :82 Origin 时被拦截
            using var wsReq = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:81/api/system/terminal/ws");
            wsReq.Headers.Add("Upgrade", "websocket");
            wsReq.Headers.Add("Connection", "Upgrade");
            wsReq.Headers.Add("Origin", "http://127.0.0.1:82");
            using var wsResp = await client.SendAsync(wsReq);
            Assert.Equal(HttpStatusCode.Forbidden, wsResp.StatusCode);

            // 验证跨源安全 GET 请求不被误伤
            using var safeGet = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:81/health/live");
            safeGet.Headers.Add("Origin", "http://127.0.0.1:82");
            using var safeResp = await client.SendAsync(safeGet);
            Assert.Equal(HttpStatusCode.OK, safeResp.StatusCode);

            // 验证同源 :81 POST 正常放行
            using var sameOriginPost = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:81/api/auth/bootstrap")
            {
                Content = new StringContent("""{"username":"root","displayName":"Admin","password":"password1"}""", Encoding.UTF8, "application/json"),
            };
            sameOriginPost.Headers.Add("Origin", "http://127.0.0.1:81");
            using var okResp = await client.SendAsync(sameOriginPost);
            Assert.True(okResp.IsSuccessStatusCode, $"Expected 2xx for same-origin POST, got {(int)okResp.StatusCode}");
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 验证 :83 本地开发预览代理强制剥离入站 Authorization/Cookie 与出站 Set-Cookie, 并支持 WebSocket/HMR 双向中继
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task DevPreviewProxyStripsAuthorizationAndSetCookieAndRelaysWebSocketHmr()
    {
        var tempDir = CreateTempDirectory();
        var upstreamPort = AllocateFreeTcpPort();
        var kernelShellPort = AllocateFreeTcpPort();
        var kernelPkgPort = AllocateFreeTcpPort();
        var kernelPreviewPort = AllocateFreeTcpPort();

        var sawAuthorization = false;
        var sawCookie = false;

        var upstreamBuilder = WebApplication.CreateSlimBuilder();
        upstreamBuilder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, upstreamPort));
        await using var upstreamApp = upstreamBuilder.Build();
        upstreamApp.UseWebSockets();
        upstreamApp.MapGet("/probe", async (HttpContext ctx) =>
        {
            sawAuthorization = ctx.Request.Headers.ContainsKey("Authorization");
            sawCookie = ctx.Request.Headers.ContainsKey("Cookie");
            ctx.Response.Headers.Append("Set-Cookie", "injected_preview=evil; Path=/");
            ctx.Response.ContentType = "text/plain; charset=utf-8";
            await ctx.Response.WriteAsync("upstream-ok", ctx.RequestAborted);
        });
        upstreamApp.Map("/hmr", async (HttpContext ctx) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            var buf = new byte[1024];
            var received = await ws.ReceiveAsync(buf, ctx.RequestAborted);
            var text = Encoding.UTF8.GetString(buf, 0, received.Count);
            var reply = Encoding.UTF8.GetBytes("hmr-ack:" + text);
            await ws.SendAsync(reply, WebSocketMessageType.Text, endOfMessage: true, ctx.RequestAborted);
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", ctx.RequestAborted);
        });

        await upstreamApp.StartAsync();

        try
        {
            await using var kernelApp = await KernelApplication.BuildInitializedAsync(
                [],
                opts =>
                {
                    opts.BindAddress = "127.0.0.1";
                    opts.ShellPort = kernelShellPort;
                    opts.PackagePort = kernelPkgPort;
                    opts.DevPreviewPort = kernelPreviewPort;
                    opts.DataDirectory = tempDir;
                    opts.AutoSyncLinuxUsersOnStartup = false;
                },
                bindKestrelPorts: true);
            await kernelApp.StartAsync();

            var ticketStore = kernelApp.Services.GetRequiredService<OneTimeTicketStore>();
            var ticket = ticketStore.IssueTicket(
                KernelApplication.DevPreviewTicketPurpose,
                $"port={upstreamPort}",
                TimeSpan.FromSeconds(60));

            using var http = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
            using var bootResp = await http.GetAsync(
                $"http://127.0.0.1:{kernelPreviewPort}/_mistyberry/preview/bootstrap?ticket={Uri.EscapeDataString(ticket)}");
            Assert.Equal(HttpStatusCode.NoContent, bootResp.StatusCode);
            Assert.True(bootResp.Headers.TryGetValues("Set-Cookie", out var setCookies));
            var previewCookiePair = setCookies.First().Split(';')[0];

            // 1. 验证 HTTP 转发剥离入站 Authorization/Cookie 以及出站 Set-Cookie
            using var probeReq = new HttpRequestMessage(
                HttpMethod.Get,
                $"http://127.0.0.1:{kernelPreviewPort}/probe");
            probeReq.Headers.Add("Cookie", $"{previewCookiePair}; mistyberry_session=super_secret_cookie");
            probeReq.Headers.Add("Authorization", "Bearer top_secret_bearer_token");
            using var probeResp = await http.SendAsync(probeReq);

            Assert.Equal(HttpStatusCode.OK, probeResp.StatusCode);
            Assert.Equal("upstream-ok", await probeResp.Content.ReadAsStringAsync());
            Assert.False(sawAuthorization, "Upstream dev preview server must NOT receive incoming Authorization header");
            Assert.False(sawCookie, "Upstream dev preview server must NOT receive incoming Cookie header");
            Assert.False(probeResp.Headers.Contains("Set-Cookie"), "Dev preview proxy must strip outgoing Set-Cookie header");

            // 2. 验证 :83 WebSocket / HMR 升级中继
            using var wsClient = new ClientWebSocket();
            wsClient.Options.SetRequestHeader("Cookie", previewCookiePair);
            wsClient.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{kernelPreviewPort}");
            using var missingSource = new ClientWebSocket();
            missingSource.Options.SetRequestHeader("Cookie", previewCookiePair);
            await Assert.ThrowsAsync<WebSocketException>(() => missingSource.ConnectAsync(
                new Uri($"ws://127.0.0.1:{kernelPreviewPort}/hmr"), CancellationToken.None));
            using var wsCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await wsClient.ConnectAsync(new Uri($"ws://127.0.0.1:{kernelPreviewPort}/hmr"), wsCts.Token);
            var pingBytes = Encoding.UTF8.GetBytes("vite-update");
            await wsClient.SendAsync(pingBytes, WebSocketMessageType.Text, endOfMessage: true, wsCts.Token);

            var recvBuf = new byte[1024];
            var recv = await wsClient.ReceiveAsync(recvBuf, wsCts.Token);
            var recvText = Encoding.UTF8.GetString(recvBuf, 0, recv.Count);
            Assert.Equal("hmr-ack:vite-update", recvText);
        }
        finally
        {
            await upstreamApp.StopAsync();
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 验证 :81 应用代理网关放行携带单次 __mistyberry_ticket 的 :82/:83 跨源 WebSocket 与流请求, 并严格拒绝外部伪造 Origin, 缺失票据回退 Cookie 及跨源调用 _stream-ticket
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task AppStreamTicketAllowsPackageAndPreviewOriginsOnLanIpAndRejectsUntrustedOrCookieFallback()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            await using var app = await KernelApplication.BuildInitializedAsync(
                [],
                opts =>
                {
                    opts.DataDirectory = tempDir;
                },
                bindKestrelPorts: false,
                configureBuilder: b => b.WebHost.UseTestServer());
            await app.StartAsync();

            using var client = app.GetTestClient();

            using var bootReq = new HttpRequestMessage(HttpMethod.Post, "http://10.99.0.5:81/api/auth/bootstrap")
            {
                Content = new StringContent("""{"username":"admin","displayName":"Admin","password":"password123"}""", Encoding.UTF8, "application/json"),
            };
            bootReq.Headers.Add("Origin", "http://10.99.0.5:81");
            using var bootResp = await client.SendAsync(bootReq);
            Assert.True(bootResp.IsSuccessStatusCode);
            Assert.True(bootResp.Headers.TryGetValues("Set-Cookie", out var setCookies));
            var sessionCookie = setCookies.First().Split(';')[0];

            var supervisor = app.Services.GetRequiredService<AppProcessSupervisor>();
            var manifest = new MistyBerryPackageManifest(
                SchemaVersion: 1,
                Id: "mistyberry-code",
                Name: "MistyBerry Code",
                Description: "IDE",
                Version: "1.1.0",
                Icon: "mistyberry:code-studio",
                WebEntry: "index.html",
                DefaultSize: new MistyBerryWindowSize(1280, 800),
                MinSize: new MistyBerryWindowSize(800, 600),
                Capabilities: ["workspaces.rw"],
                Backend: new MistyBerryAppBackendSpec("mistyberry-code-server", 300));
            supervisor.DevSessions["mistyberry-code"] = new MistyBerryDevSessionRequest(
                "mistyberry-code",
                5199,
                Path.Combine(tempDir, "missing-mistyberry-code.sock"),
                manifest);

            async Task<string> MintTicketAsync()
            {
                using var mintReq = new HttpRequestMessage(HttpMethod.Post, "http://10.99.0.5:81/api/apps/mistyberry-code/_stream-ticket")
                {
                    Content = new StringContent("""{"path":"/lsp/ws","query":{"rootPath":"/workspace","languageId":"csharp"}}""", Encoding.UTF8, "application/json"),
                };
                mintReq.Headers.Add("Origin", "http://10.99.0.5:81");
                mintReq.Headers.Add("Cookie", sessionCookie);
                using var mintResp = await client.SendAsync(mintReq);
                Assert.Equal(HttpStatusCode.OK, mintResp.StatusCode);
                using var doc = JsonDocument.Parse(await mintResp.Content.ReadAsStringAsync());
                return doc.RootElement.GetProperty("ticket").GetString()!;
            }

            // 1. 不可信外部 Origin (http://evil.example:82) 即使携带有效 __mistyberry_ticket 也必须在 :81 Origin 门禁处拦截返回 403, 且不消耗票据
            var validTicket = await MintTicketAsync();
            foreach (var untrustedOrigin in new[]
                     {
                         "http://evil.example:82",
                         "http://evil.example:81",
                         "https://10.99.0.5:82",
                         "null",
                     })
            {
                using var evilWsReq = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"http://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket={Uri.EscapeDataString(validTicket)}&rootPath=%2Fworkspace&languageId=csharp");
                evilWsReq.Headers.Add("Upgrade", "websocket");
                evilWsReq.Headers.Add("Connection", "Upgrade");
                evilWsReq.Headers.Add("Origin", untrustedOrigin);
                using var evilWsResp = await client.SendAsync(evilWsReq);
                Assert.Equal(HttpStatusCode.Forbidden, evilWsResp.StatusCode);
                Assert.Contains("csrf_origin_forbidden", await evilWsResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

                using var evilGetReq = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"http://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket={Uri.EscapeDataString(validTicket)}&rootPath=%2Fworkspace&languageId=csharp");
                evilGetReq.Headers.Add("Origin", untrustedOrigin);
                using var evilGetResp = await client.SendAsync(evilGetReq);
                Assert.Equal(HttpStatusCode.Forbidden, evilGetResp.StatusCode);
            }

            // 2. 受信任 :82 PackageOrigin 携带同一未消耗 __mistyberry_ticket 的 WebSocket/GET 请求通过 :81 Origin 门禁并进入应用代理验票 (无 UDS 进程时返回 502 而非 403/401)
            using (var allowedPkgWsReq = new HttpRequestMessage(
                       HttpMethod.Get,
                       $"http://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket={Uri.EscapeDataString(validTicket)}&rootPath=%2Fworkspace&languageId=csharp"))
            {
                allowedPkgWsReq.Headers.Add("Upgrade", "websocket");
                allowedPkgWsReq.Headers.Add("Connection", "Upgrade");
                allowedPkgWsReq.Headers.Add("Origin", "http://10.99.0.5:82");
                using var allowedPkgWsResp = await client.SendAsync(allowedPkgWsReq);
                Assert.NotEqual(HttpStatusCode.Forbidden, allowedPkgWsResp.StatusCode);
                Assert.NotEqual(HttpStatusCode.Unauthorized, allowedPkgWsResp.StatusCode);
                Assert.Equal(HttpStatusCode.BadGateway, allowedPkgWsResp.StatusCode);
            }

            // 3. 单次票据重放时返回 401, 即使同时携带有效 :81 Cookie 也绝不回退 Cookie 鉴权
            using (var replayReq = new HttpRequestMessage(
                       HttpMethod.Get,
                       $"http://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket={Uri.EscapeDataString(validTicket)}&rootPath=%2Fworkspace&languageId=csharp"))
            {
                replayReq.Headers.Add("Upgrade", "websocket");
                replayReq.Headers.Add("Connection", "Upgrade");
                replayReq.Headers.Add("Origin", "http://10.99.0.5:82");
                replayReq.Headers.Add("Cookie", sessionCookie);
                using var replayResp = await client.SendAsync(replayReq);
                Assert.Equal(HttpStatusCode.Unauthorized, replayResp.StatusCode);
            }

            // 4. 受信任 :83 DevPreviewOrigin 携带有效票据同样正常通过 :81 Origin 门禁
            var previewTicket = await MintTicketAsync();
            using (var allowedPreviewReq = new HttpRequestMessage(
                       HttpMethod.Get,
                       $"http://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket={Uri.EscapeDataString(previewTicket)}&rootPath=%2Fworkspace&languageId=csharp"))
            {
                allowedPreviewReq.Headers.Add("Upgrade", "websocket");
                allowedPreviewReq.Headers.Add("Connection", "Upgrade");
                allowedPreviewReq.Headers.Add("Origin", "http://10.99.0.5:83");
                using var allowedPreviewResp = await client.SendAsync(allowedPreviewReq);
                Assert.Equal(HttpStatusCode.BadGateway, allowedPreviewResp.StatusCode);
            }

            // 5. :82 跨源请求若缺失票据, 票据为空或跨源伪造调用 _stream-ticket 签发端点, 即使带有效 Cookie 也必须返回 403
            using (var noTicketWs = new HttpRequestMessage(HttpMethod.Get, "http://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws"))
            {
                noTicketWs.Headers.Add("Upgrade", "websocket");
                noTicketWs.Headers.Add("Connection", "Upgrade");
                noTicketWs.Headers.Add("Origin", "http://10.99.0.5:82");
                noTicketWs.Headers.Add("Cookie", sessionCookie);
                using var noTicketResp = await client.SendAsync(noTicketWs);
                Assert.Equal(HttpStatusCode.Forbidden, noTicketResp.StatusCode);
            }

            using (var noTicketGet = new HttpRequestMessage(HttpMethod.Get, "http://10.99.0.5:81/api/apps/mistyberry-code/workspaces"))
            {
                noTicketGet.Headers.Add("Origin", "http://10.99.0.5:82");
                noTicketGet.Headers.Add("Cookie", sessionCookie);
                using var noTicketGetResp = await client.SendAsync(noTicketGet);
                Assert.Equal(HttpStatusCode.Forbidden, noTicketGetResp.StatusCode);
            }

            var extraTicket = await MintTicketAsync();
            using (var crossMintReq = new HttpRequestMessage(
                       HttpMethod.Post,
                       $"http://10.99.0.5:81/api/apps/mistyberry-code/_stream-ticket?__mistyberry_ticket={Uri.EscapeDataString(extraTicket)}")
                   {
                       Content = new StringContent("""{"path":"/terminal/ws"}""", Encoding.UTF8, "application/json"),
                   })
            {
                crossMintReq.Headers.Add("Origin", "http://10.99.0.5:82");
                crossMintReq.Headers.Add("Cookie", sessionCookie);
                using var crossMintResp = await client.SendAsync(crossMintReq);
                Assert.Equal(HttpStatusCode.Forbidden, crossMintResp.StatusCode);
            }

            // 6. 验证 __mistyberry_ticket 禁止用于 POST 等写请求 (:82 跨源返回 403, :81 同源返回 405, 且不消耗票据也不回退 Cookie)
            var methodScopedTicket = await MintTicketAsync();
            using (var crossPostWithTicket = new HttpRequestMessage(
                       HttpMethod.Post,
                       $"http://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket={Uri.EscapeDataString(methodScopedTicket)}")
                   {
                       Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                   })
            {
                crossPostWithTicket.Headers.Add("Origin", "http://10.99.0.5:82");
                crossPostWithTicket.Headers.Add("Cookie", sessionCookie);
                using var crossPostResp = await client.SendAsync(crossPostWithTicket);
                Assert.Equal(HttpStatusCode.Forbidden, crossPostResp.StatusCode);
            }

            using (var sameOriginPostWithTicket = new HttpRequestMessage(
                       HttpMethod.Post,
                       $"http://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket={Uri.EscapeDataString(methodScopedTicket)}")
                   {
                       Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                   })
            {
                sameOriginPostWithTicket.Headers.Add("Origin", "http://10.99.0.5:81");
                sameOriginPostWithTicket.Headers.Add("Cookie", sessionCookie);
                using var sameOriginPostResp = await client.SendAsync(sameOriginPostWithTicket);
                Assert.Equal(HttpStatusCode.MethodNotAllowed, sameOriginPostResp.StatusCode);
            }

            // 7. 验证为 /lsp/ws 签发的票据不可跨子路径用于 /terminal/ws 或 /file, 必须返回 401 且绝不回退 Cookie
            using (var wrongSubPathReq = new HttpRequestMessage(
                       HttpMethod.Get,
                       $"http://10.99.0.5:81/api/apps/mistyberry-code/terminal/ws?__mistyberry_ticket={Uri.EscapeDataString(methodScopedTicket)}"))
            {
                wrongSubPathReq.Headers.Add("Upgrade", "websocket");
                wrongSubPathReq.Headers.Add("Connection", "Upgrade");
                wrongSubPathReq.Headers.Add("Origin", "http://10.99.0.5:82");
                wrongSubPathReq.Headers.Add("Cookie", sessionCookie);
                using var wrongSubPathResp = await client.SendAsync(wrongSubPathReq);
                Assert.Equal(HttpStatusCode.Unauthorized, wrongSubPathResp.StatusCode);
            }

            // 8. 验证 :82 同主机跨端口 no-referrer 场景 (Sec-Fetch-Site: same-site, 无 Origin/Referer): 无票据携带 :81 Cookie 被 403 拦截; 携带有效票据的 GET 下载放行; cross-site 无源头即使带票据也 403 拦截
            using (var sameSiteNoTicketReq = new HttpRequestMessage(HttpMethod.Get, "http://10.99.0.5:81/api/apps/mistyberry-code/workspaces"))
            {
                sameSiteNoTicketReq.Headers.Add("Sec-Fetch-Site", "same-site");
                sameSiteNoTicketReq.Headers.Add("Cookie", sessionCookie);
                using var sameSiteNoTicketResp = await client.SendAsync(sameSiteNoTicketReq);
                Assert.Equal(HttpStatusCode.Forbidden, sameSiteNoTicketResp.StatusCode);
            }

            var downloadScopedTicket = await MintTicketAsync();
            using (var crossSiteHeaderlessTicketReq = new HttpRequestMessage(
                       HttpMethod.Get,
                       $"http://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket={Uri.EscapeDataString(downloadScopedTicket)}"))
            {
                crossSiteHeaderlessTicketReq.Headers.Add("Sec-Fetch-Site", "cross-site");
                using var crossSiteHeaderlessResp = await client.SendAsync(crossSiteHeaderlessTicketReq);
                Assert.Equal(HttpStatusCode.Forbidden, crossSiteHeaderlessResp.StatusCode);
            }

            using (var sameSiteHeaderlessTicketReq = new HttpRequestMessage(
                       HttpMethod.Get,
                       $"http://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket={Uri.EscapeDataString(downloadScopedTicket)}"))
            {
                sameSiteHeaderlessTicketReq.Headers.Add("Sec-Fetch-Site", "same-site");
                using var sameSiteHeaderlessResp = await client.SendAsync(sameSiteHeaderlessTicketReq);
                Assert.Equal(HttpStatusCode.BadGateway, sameSiteHeaderlessResp.StatusCode);
            }

            // 9. 验证纯 HTTP 局域网 IP 无源头请求 (Origin/Referer/Sec-Fetch-Site/X-MistyBerry-Shell/__mistyberry_ticket 全缺失) 携带 :81 Cookie 时默认拒绝 (403); 携带 X-MistyBerry-Shell: 1 或单次票据时正常放行
            using (var lanNoSourceCookieReq = new HttpRequestMessage(HttpMethod.Get, "http://10.99.0.5:81/api/apps/mistyberry-code/workspaces"))
            {
                lanNoSourceCookieReq.Headers.Add("Cookie", sessionCookie);
                using var lanNoSourceCookieResp = await client.SendAsync(lanNoSourceCookieReq);
                Assert.Equal(HttpStatusCode.Forbidden, lanNoSourceCookieResp.StatusCode);
            }

            using (var lanShellHeaderReq = new HttpRequestMessage(HttpMethod.Get, "http://10.99.0.5:81/api/apps/mistyberry-code/workspaces"))
            {
                lanShellHeaderReq.Headers.Add("Cookie", sessionCookie);
                lanShellHeaderReq.Headers.Add("X-MistyBerry-Shell", "1");
                using var lanShellHeaderResp = await client.SendAsync(lanShellHeaderReq);
                Assert.Equal(HttpStatusCode.BadGateway, lanShellHeaderResp.StatusCode);
            }

            var lanHeaderlessTicket = await MintTicketAsync();
            using (var lanHeaderlessDownloadReq = new HttpRequestMessage(
                       HttpMethod.Get,
                       $"http://10.99.0.5:81/api/apps/mistyberry-code/lsp/ws?__mistyberry_ticket={Uri.EscapeDataString(lanHeaderlessTicket)}"))
            {
                using var lanHeaderlessDownloadResp = await client.SendAsync(lanHeaderlessDownloadReq);
                Assert.Equal(HttpStatusCode.BadGateway, lanHeaderlessDownloadResp.StatusCode);
            }

            // 10. 验证无源头携带 :81 Cookie 请求 /api/apps/{appId}/_stream-ticket 及其子路径 (/api/apps/{appId}/_stream-ticket/probe) 同样默认拒绝 (403), 防止通配路由绕过
            using (var headerlessStreamTicketSubpathGet = new HttpRequestMessage(
                       HttpMethod.Get,
                       "http://10.99.0.5:81/api/apps/mistyberry-code/_stream-ticket/probe"))
            {
                headerlessStreamTicketSubpathGet.Headers.Add("Cookie", sessionCookie);
                using var subpathResp = await client.SendAsync(headerlessStreamTicketSubpathGet);
                Assert.Equal(HttpStatusCode.Forbidden, subpathResp.StatusCode);
            }

            using (var headerlessStreamTicketPost = new HttpRequestMessage(
                       HttpMethod.Post,
                       "http://10.99.0.5:81/api/apps/mistyberry-code/_stream-ticket")
                   {
                       Content = new StringContent("""{"path":"/lsp/ws"}""", Encoding.UTF8, "application/json"),
                   })
            {
                headerlessStreamTicketPost.Headers.Add("Cookie", sessionCookie);
                using var postResp = await client.SendAsync(headerlessStreamTicketPost);
                Assert.Equal(HttpStatusCode.Forbidden, postResp.StatusCode);
            }
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 验证真实 Kestrel 与 UDS 后端套接字之间从 :82 沙箱源携带单次 __mistyberry_ticket 升级 WebSocket 101 双向通信并剥离上游票据参数
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task AppStreamTicketUpgradesRealWebSocketFromPackageOriginOverUnixDomainSocket()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var tempDir = CreateTempDirectory();
        var udsPath = Path.Combine(tempDir, "mistyberry-code.sock");
        var shellPort = AllocateFreeTcpPort();
        var pkgPort = AllocateFreeTcpPort();
        var previewPort = AllocateFreeTcpPort();
        var sawTicketInUpstreamQuery = false;
        var upstreamLang = string.Empty;

        var backendBuilder = WebApplication.CreateSlimBuilder();
        backendBuilder.WebHost.ConfigureKestrel(k =>
        {
            k.ListenUnixSocket(udsPath);
        });
        await using var backendApp = backendBuilder.Build();
        backendApp.UseWebSockets();
        backendApp.Map("/lsp/ws", async ctx =>
        {
            sawTicketInUpstreamQuery = ctx.Request.Query.ContainsKey("__mistyberry_ticket");
            upstreamLang = ctx.Request.Query["languageId"].ToString();
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            var buf = new byte[1024];
            var msg = await ws.ReceiveAsync(buf, ctx.RequestAborted);
            var text = Encoding.UTF8.GetString(buf, 0, msg.Count);
            var reply = Encoding.UTF8.GetBytes($"lsp-ready:{upstreamLang}:{text}");
            await ws.SendAsync(reply, WebSocketMessageType.Text, endOfMessage: true, ctx.RequestAborted);
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "ok", ctx.RequestAborted);
        });
        await backendApp.StartAsync();

        try
        {
            await using var kernelApp = await KernelApplication.BuildInitializedAsync(
                [],
                opts =>
                {
                    opts.DataDirectory = tempDir;
                    opts.BindAddress = "127.0.0.1";
                    opts.ShellPort = shellPort;
                    opts.PackagePort = pkgPort;
                    opts.DevPreviewPort = previewPort;
                    opts.HostAgentSocketPath = Path.Combine(tempDir, "no-host-agent.sock");
                    opts.AutoSyncLinuxUsersOnStartup = false;
                },
                bindKestrelPorts: true);
            await kernelApp.StartAsync();

            var supervisor = kernelApp.Services.GetRequiredService<AppProcessSupervisor>();
            var manifest = new MistyBerryPackageManifest(
                SchemaVersion: 1,
                Id: "mistyberry-code",
                Name: "MistyBerry Code",
                Description: "IDE",
                Version: "1.1.0",
                Icon: "mistyberry:code-studio",
                WebEntry: "index.html",
                DefaultSize: new MistyBerryWindowSize(1280, 800),
                MinSize: new MistyBerryWindowSize(800, 600),
                Capabilities: ["workspaces.rw"],
                Backend: new MistyBerryAppBackendSpec("mistyberry-code-server", 300));
            supervisor.DevSessions["mistyberry-code"] = new MistyBerryDevSessionRequest(
                "mistyberry-code",
                5198,
                udsPath,
                manifest);

            using var handler = new HttpClientHandler
            {
                UseCookies = false,
            };
            using var http = new HttpClient(handler);

            using var bootReq = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{shellPort}/api/auth/bootstrap")
            {
                Content = new StringContent("""{"username":"admin","displayName":"Admin","password":"password123"}""", Encoding.UTF8, "application/json"),
            };
            bootReq.Headers.Add("Origin", $"http://127.0.0.1:{shellPort}");
            using var bootResp = await http.SendAsync(bootReq);
            Assert.True(bootResp.IsSuccessStatusCode);
            var sessionCookie = bootResp.Headers.GetValues("Set-Cookie").First().Split(';')[0];

            using var mintReq = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{shellPort}/api/apps/mistyberry-code/_stream-ticket")
            {
                Content = new StringContent("""{"path":"/lsp/ws","query":{"rootPath":"/workspace","languageId":"csharp"}}""", Encoding.UTF8, "application/json"),
            };
            mintReq.Headers.Add("Origin", $"http://127.0.0.1:{shellPort}");
            mintReq.Headers.Add("Cookie", sessionCookie);
            using var mintResp = await http.SendAsync(mintReq);
            Assert.Equal(HttpStatusCode.OK, mintResp.StatusCode);
            using var mintDoc = JsonDocument.Parse(await mintResp.Content.ReadAsStringAsync());
            var wsUrl = mintDoc.RootElement.GetProperty("wsUrl").GetString()!;

            // 1. 伪造 Origin (evil.example) 升级握手被 403 拒绝且不消耗票据
            using (var evilWs = new ClientWebSocket())
            {
                evilWs.Options.SetRequestHeader("Origin", $"http://evil.example:{pkgPort}");
                using var evilCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var ex = await Assert.ThrowsAsync<WebSocketException>(
                    () => evilWs.ConnectAsync(new Uri(wsUrl), evilCts.Token));
                Assert.Contains("403", ex.Message, StringComparison.Ordinal);
            }

            // 2. 受信任 :82 PackageOrigin 真实升级 101 Switching Protocols 并完成 LSP 双向帧收发
            using var pkgWs = new ClientWebSocket();
            pkgWs.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{pkgPort}");
            using var wsCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await pkgWs.ConnectAsync(new Uri(wsUrl), wsCts.Token);
            var initPayload = Encoding.UTF8.GetBytes("initialize");
            await pkgWs.SendAsync(initPayload, WebSocketMessageType.Text, endOfMessage: true, wsCts.Token);

            var recvBuf = new byte[1024];
            var recv = await pkgWs.ReceiveAsync(recvBuf, wsCts.Token);
            Assert.Equal("lsp-ready:csharp:initialize", Encoding.UTF8.GetString(recvBuf, 0, recv.Count));
            Assert.False(sawTicketInUpstreamQuery);
        }
        finally
        {
            await backendApp.StopAsync();
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 使用指定原始清单文本和归档成员构造带有效 ECDSA P-256 签名的 .mbpkg 内存流
    /// </summary>
    /// <param name="manifestJson">manifest.json 原始 UTF-8 文本</param>
    /// <param name="extraFiles">除 manifest.json 与 signature.json 外的归档条目映射</param>
    /// <param name="privateKeyPem">发布者私钥 PEM</param>
    /// <param name="keyId">发布者公钥指纹</param>
    /// <returns>定位在起点的 .mbpkg 内存流</returns>
    private static MemoryStream BuildSignedMbpkgStream(
        string manifestJson,
        IReadOnlyDictionary<string, byte[]> extraFiles,
        string privateKeyPem,
        string keyId)
    {
        var allFiles = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["manifest.json"] = Encoding.UTF8.GetBytes(manifestJson),
        };
        foreach (var pair in extraFiles)
        {
            allFiles[pair.Key] = pair.Value;
        }

        var digests = allFiles
            .Select(kv => new MistyBerryPackageFileDigest(
                kv.Key,
                kv.Value.LongLength,
                Convert.ToHexStringLower(SHA256.HashData(kv.Value))))
            .ToArray();
        var canonicalPayload = MbpkgPackageInstaller.BuildCanonicalDigestPayload(digests);
        var signature = PackageSigner.SignDetached(canonicalPayload, privateKeyPem);
        var sigDoc = new MistyBerryPackageSignature(keyId, "ecdsa-p256-sha256", digests, signature);
        var sigBytes = JsonSerializer.SerializeToUtf8Bytes(sigDoc, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageSignature);

        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var kv in allFiles)
            {
                var entry = zip.CreateEntry(kv.Key, CompressionLevel.Optimal);
                using var es = entry.Open();
                es.Write(kv.Value, 0, kv.Value.Length);
            }

            var sigEntry = zip.CreateEntry("signature.json", CompressionLevel.Optimal);
            using var sigStream = sigEntry.Open();
            sigStream.Write(sigBytes, 0, sigBytes.Length);
        }

        ms.Position = 0;
        return ms;
    }

    /// <summary>
    /// 分配一个当前未被占用的本地回环 TCP 端口
    /// </summary>
    /// <returns>可用端口号</returns>
    private static int AllocateFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>
    /// 创建独立测试临时目录
    /// </summary>
    /// <returns>临时目录完整路径</returns>
    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "mistyberry-iso-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// 递归清理测试临时目录
    /// </summary>
    /// <param name="path">临时目录路径</param>
    private static void DeleteTempDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
