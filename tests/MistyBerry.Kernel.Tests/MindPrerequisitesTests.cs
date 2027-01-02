using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Inference;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.SystemTools;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证主脑前九项基础设施前置能力的核心边界, 限流, 委托, 伴生与洁净室断路机制
/// </summary>
public sealed partial class KernelBusMcpAndSdkTests
{
    /// <summary>
    /// 验证真实进程树采样, 超限驱逐硬上限异常, 短时命令池化以及内核配额模式解析
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task ResourceLimitsAndProcessTreeMonitorEnforceHardCeiling()
    {
        var selfSample = ProcessTreeResourceMonitor.SampleProcessTree(Environment.ProcessId);
        Assert.True(selfSample.TotalRssBytes > 0);
        Assert.True(selfSample.ChildProcessCount >= 0);

        var simulatedRssBytes = 64L * 1024L * 1024L;
        using var pool = new CpuInferencePool(
            maxProcesses: 1,
            memoryMiB: 256,
            hardTreeMemoryLimitMiB: 128,
            treeSamplerOverride: () => new ProcessTreeMemorySample(simulatedRssBytes, 2));

        var okBytes = await pool.ExecuteTransientCommandAsync(
            "decode",
            64,
            1,
            () =>
            {
                var info = new ProcessStartInfo("/bin/sh");
                info.ArgumentList.Add("-c");
                info.ArgumentList.Add("printf 'ok'");
                return info;
            },
            async (process, token) =>
            {
                var text = await process.StandardOutput.ReadToEndAsync(token).ConfigureAwait(false);
                await process.WaitForExitAsync(token).ConfigureAwait(false);
                return Encoding.UTF8.GetBytes(text);
            },
            CancellationToken.None);
        Assert.Equal("ok", Encoding.UTF8.GetString(okBytes));

        simulatedRssBytes = 200L * 1024L * 1024L;
        await Assert.ThrowsAsync<InferenceResourceLimitException>(() =>
            pool.ExecuteTransientCommandAsync(
                "decode",
                64,
                1,
                () => new ProcessStartInfo("/bin/true"),
                (_, _) => Task.FromResult(Array.Empty<byte>()),
                CancellationToken.None));

        var diag = pool.GetDiagnostics();
        Assert.True(diag.OverLimitEvictions >= 1);
        Assert.Equal("tree_rss_limit_exceeded", diag.LastThrottleReason);

        var spec = new MistyBerryAppBackendSpec(
            Entrypoint: "mistyberry-photos-server",
            MaxMemoryMb: 1536,
            CpuQuotaPercent: 200,
            MaxTasks: 96,
            LowPriorityCpuWeight: 25);
        var scopeMode = AppProcessSupervisor.ResolveQuotaEnforcementMode(spec, forceSystemdScope: true);
        Assert.Equal("systemd-cgroup-v2", scopeMode);
        var startInfo = new ProcessStartInfo("/bin/true");
        AppProcessSupervisor.ConfigureResourceQuotaStartInfo(startInfo, "/bin/true", spec, forceSystemdScope: true);
        var joinedArgs = string.Join(' ', startInfo.ArgumentList);
        Assert.Contains("MemorySwapMax=0", joinedArgs, StringComparison.Ordinal);
        Assert.Contains("TasksMax=96", joinedArgs, StringComparison.Ordinal);
        Assert.Contains("CPUWeight=25", joinedArgs, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证 MCP 单层子委托权限收敛, 拒绝递归再委托以及父票据或批次吊销时的即时级联失效
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task McpSubdelegationAttenuatesAndCascadesRevocation()
    {
        var (_, core, secrets, ops, ai, audit, _) = await CreateMigratedStoresAsync("mcp-subdelegate");
        await using var c = core;
        await using var s = secrets;
        await using var o = ops;
        await using var a = ai;
        using var log = audit;

        var tickets = new McpTicketManager(ops, RandomNumberGenerator.GetBytes(32));
        var parentReq = new MistyBerrySdkMcpTicketIssueRequest(
            "batch-mind-1",
            ["host.pulse", "tasks.list"],
            "{}",
            MaxCalls: 6,
            TtlSeconds: 120);
        var parent = await tickets.IssueTicketAsync("mistyberry-mind", 42, parentReq, binding: "mind-trace");

        var dispatch = await tickets.IssueTicketAsync("mistyberry-mind", 42, new MistyBerrySdkMcpTicketIssueRequest(
            "mind-dispatch", ["agent.tasks.create"], """{"purpose":"agent.tasks.create","argumentDigest":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""",
            MaxCalls: 1, TtlSeconds: 60), binding: "mind-trace");
        var denied = await tickets.SubdelegateTicketAsync("mistyberry-mind", 42, "mind-trace", "1.4.0",
            new MistyBerrySdkMcpSubdelegateRequest(dispatch.SignedToken, "mistyberry-agent", ["agent.tasks.create"], "{}", 1, 30));
        Assert.Equal("tool_not_allowed", denied.ErrorCode);

        // 越权扩工具必须拒绝
        var expanded = await tickets.SubdelegateTicketAsync(
            "mistyberry-mind",
            42,
            "mind-trace",
            "1.4.0",
            new MistyBerrySdkMcpSubdelegateRequest(parent.SignedToken, "mistyberry-agent", ["host.pulse", "events.poll"], "{}", 2, 60));
        Assert.Null(expanded.Response);
        Assert.Equal("tool_not_allowed", expanded.ErrorCode);

        // 越界调用额度必须拒绝
        var overBudget = await tickets.SubdelegateTicketAsync(
            "mistyberry-mind",
            42,
            "mind-trace",
            "1.4.0",
            new MistyBerrySdkMcpSubdelegateRequest(parent.SignedToken, "mistyberry-agent", ["host.pulse"], "{}", 10, 60));
        Assert.Null(overBudget.Response);
        Assert.Equal("ticket_budget_exceeded", overBudget.ErrorCode);

        // 合法单层子委托成功
        var sub = await tickets.SubdelegateTicketAsync(
            "mistyberry-mind",
            42,
            "mind-trace",
            "1.4.0",
            new MistyBerrySdkMcpSubdelegateRequest(parent.SignedToken, "mistyberry-agent", ["host.pulse"], "{}", 2, 60));
        Assert.NotNull(sub.Response);
        Assert.Null(sub.ErrorCode);

        var childBinding = McpTicketManager.ComputeSubdelegatedBinding("mistyberry-agent", "1.4.0", 42);
        var inspectChild = await tickets.InspectTicketAsync(
            sub.Response!.SignedToken,
            "mistyberry-agent",
            binding: "transient-trace",
            subdelegatedBinding: childBinding);
        Assert.True(inspectChild.Allowed);

        // 禁止二跳递归子委托
        var secondHop = await tickets.SubdelegateTicketAsync(
            "mistyberry-agent",
            42,
            childBinding,
            "1.0.0",
            new MistyBerrySdkMcpSubdelegateRequest(sub.Response.SignedToken, "local-files", ["host.pulse"], "{}", 1, 30));
        Assert.Null(secondHop.Response);
        Assert.Equal("subdelegation_depth_exceeded", secondHop.ErrorCode);

        // 撤销父票据立即级联吊销子票据
        Assert.True(await tickets.RevokeTicketAsync(parent.TicketId, "mistyberry-mind", callerAccount: 42));
        var afterRevoke = await tickets.InspectTicketAsync(
            sub.Response.SignedToken,
            "mistyberry-agent",
            binding: "transient-trace",
            subdelegatedBinding: childBinding);
        Assert.False(afterRevoke.Allowed);
        Assert.Equal("ticket_revoked", afterRevoke.ErrorCode);
    }

    /// <summary>
    /// 验证主动健康事件监视器按滞回阶梯发布 os.resources.pressure, os.health.storage 与 os.health.governance 事件
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task SystemHealthEventMonitorAppliesHysteresisWithoutSpam()
    {
        var (_, core, secrets, ops, ai, audit, _) = await CreateMigratedStoresAsync("health-monitor");
        await using var c = core;
        await using var s = secrets;
        await using var o = ops;
        await using var a = ai;
        using var log = audit;

        var bus = new KernelEventBus(ops);
        var cpu = 10.0;
        var gate = new TidalExecutionGate(
            new TidalGateOptions(CooldownDuration: TimeSpan.Zero),
            () => (cpu, 45.0));
        var monitor = new SystemHealthEventMonitor(
            gate,
            core,
            ops,
            ai,
            bus,
            NullLogger<SystemHealthEventMonitor>.Instance);

        Assert.Equal(0, await monitor.EvaluateOnceAsync(diskUsedPercentOverride: 50.0));
        Assert.Equal(0, await monitor.EvaluateOnceAsync(diskUsedPercentOverride: 52.0));

        // 触发 CPU 高压与磁盘 86% 警告
        cpu = 95.0;
        Assert.Equal(2, await monitor.EvaluateOnceAsync(diskUsedPercentOverride: 86.0));
        // 磁盘降至 82% (位于滞回区间 80-85%) 不应反复发出 normal 抖动
        Assert.Equal(0, await monitor.EvaluateOnceAsync(diskUsedPercentOverride: 82.0));
        // 降至 78% 且 CPU 恢复后应发布两次恢复事件
        cpu = 10.0;
        Assert.Equal(2, await monitor.EvaluateOnceAsync(diskUsedPercentOverride: 78.0));

        var pressureEvents = await bus.PollAsync("os.resources.pressure", 0, 20);
        var storageEvents = await bus.PollAsync("os.health.storage", 0, 20);
        Assert.Equal(2, pressureEvents.Items.Count);
        Assert.Equal(2, storageEvents.Items.Count);
    }

    /// <summary>
    /// 验证洁净室 MCP 套接字宿主白名单方法过滤与撤票断路器在约 300ms 内中止会话
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task CleanroomMcpHostEnforcesAllowlistAndTripsOnRevocation()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mistyberry-mcp-host-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var fakeBridge = Path.Combine(tempDir, "mistyberry-mcp-bridge");
            await File.WriteAllTextAsync(fakeBridge, "#!/bin/sh\n");
            var revoked = 0;
            var sockDir = Path.Combine(tempDir, "sock");
            await using var session = AiCliCleanroomMcpSession.Start(
                sockDir,
                "mistyberry",
                (req, _) => Task.FromResult(new MistyBerrySdkMcpRpcResponse("2.0", req.Id, Result: new JsonObject { ["ok"] = true })),
                _ => Task.FromResult(Volatile.Read(ref revoked) == 0 ? (true, (string?)null) : (false, "ticket_revoked")),
                CancellationToken.None,
                fakeBridge);

            using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await client.ConnectAsync(new UnixDomainSocketEndPoint(Path.Combine(sockDir, "mcp.sock")));
            await using var stream = new NetworkStream(client, ownsSocket: false);
            using var reader = new StreamReader(stream, Encoding.UTF8, false, 4096, leaveOpen: true);

            // 允许的 initialize 成功
            var initLine = Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":"1","method":"initialize"}""" + "\n");
            await stream.WriteAsync(initLine);
            await stream.FlushAsync();
            var initReply = await reader.ReadLineAsync();
            Assert.NotNull(initReply);
            Assert.Contains("mistyberry-cleanroom-mcp", initReply, StringComparison.Ordinal);

            // 未允许方法被拒绝
            var deniedLine = Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":"2","method":"resources/read"}""" + "\n");
            await stream.WriteAsync(deniedLine);
            await stream.FlushAsync();
            var deniedReply = await reader.ReadLineAsync();
            Assert.NotNull(deniedReply);
            Assert.Contains("method_not_found", deniedReply, StringComparison.Ordinal);

            // 撤票后断路器及时触发
            Volatile.Write(ref revoked, 1);
            var sw = Stopwatch.StartNew();
            while (!session.CircuitBreakerToken.IsCancellationRequested && sw.ElapsedMilliseconds < 2000)
            {
                await Task.Delay(25);
            }

            Assert.True(session.CircuitBreakerToken.IsCancellationRequested);
            Assert.Equal("ticket_revoked", session.TrippedReason);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 验证本地 CPU 文本嵌入引擎的权重 SHA-256 校验, 冷启动 L2 归一化探针及异常错误码
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task LocalTextEmbeddingEngineValidatesHashAndNormalization()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mistyberry-local-embed-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            using var pool = new CpuInferencePool(maxProcesses: 1, memoryMiB: 256, hardTreeMemoryLimitMiB: 512);
            var engine = new LocalTextEmbeddingEngine(pool);

            // 缺失 manifest 返回 local_embedding_model_missing
            var missingEx = await Assert.ThrowsAsync<LocalEmbeddingException>(() =>
                engine.EmbedAsync(tempDir, ["hello"], accountId: 1));
            Assert.Equal("local_embedding_model_missing", missingEx.ErrorCode);

            var weightsPath = Path.Combine(tempDir, "model.bin");
            await File.WriteAllBytesAsync(weightsPath, Encoding.UTF8.GetBytes("mistyberry-test-weights"));
            var weightsHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("mistyberry-test-weights")));

            var workerPath = Path.Combine(tempDir, "worker.sh");
            await File.WriteAllTextAsync(workerPath, """
                #!/bin/sh
                while IFS= read -r line; do
                  echo '{"vectors":[[0.6,0.8]],"tokens":2}'
                done
                """);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(workerPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            // 合法清单与权重哈希通过冷启动自检
            var manifestPath = Path.Combine(tempDir, "manifest.json");
            await File.WriteAllTextAsync(manifestPath,
                $$"""{"modelId":"mini-embed","version":"1.0.0","entrypoint":"worker.sh","weightsFile":"model.bin","weightsSha256":"{{weightsHash}}","dimension":2,"memoryMiB":64}""");

            var (vectors, tokens) = await engine.EmbedAsync(tempDir, ["你好"], accountId: 1);
            Assert.Single(vectors);
            Assert.Equal(2, vectors[0].Length);
            Assert.Equal(2, tokens);

            // 篡改哈希必须失败
            var badDir = Path.Combine(tempDir, "bad");
            Directory.CreateDirectory(badDir);
            File.Copy(weightsPath, Path.Combine(badDir, "model.bin"));
            File.Copy(workerPath, Path.Combine(badDir, "worker.sh"));
            await File.WriteAllTextAsync(Path.Combine(badDir, "manifest.json"),
                $$"""{"modelId":"mini-embed","version":"1.0.0","entrypoint":"worker.sh","weightsFile":"model.bin","weightsSha256":"{{new string('0', 64)}}","dimension":2,"memoryMiB":64}""");
            var hashEx = await Assert.ThrowsAsync<LocalEmbeddingException>(() =>
                engine.EmbedAsync(badDir, ["你好"], accountId: 1));
            Assert.Equal("local_embedding_verification_failed", hashEx.ErrorCode);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
