using MistyBerry.HostBridge;
using MistyBerry.HostBridge.Firewall;
using MistyBerry.Kernel.Core;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证 MistyBerry FW 目录名称一致性和真实 iptables 多表无损解析及自动回滚协调器
/// </summary>
public sealed class HostFirewallParityTests
{
    /// <summary>
    /// 模拟多表带计数器与 Docker 自定义链的 iptables-save 样本
    /// </summary>
    private const string SampleSave = """
        *mangle
        :PREROUTING ACCEPT [100:2000]
        -A PREROUTING -m conntrack --ctstate RELATED,ESTABLISHED -j ACCEPT
        COMMIT
        *raw
        :PREROUTING ACCEPT [50:1000]
        COMMIT
        *nat
        :PREROUTING ACCEPT [10:600]
        -A POSTROUTING -s 172.17.0.0/16 -j MASQUERADE
        COMMIT
        *filter
        :INPUT ACCEPT [200:40000]
        :FORWARD ACCEPT [10:500]
        :OUTPUT ACCEPT [300:60000]
        :DOCKER - [0:0]
        :DOCKER-USER - [0:0]
        :ts-input - [0:0]
        [12:1024] -A INPUT -j ts-input
        [40:8000] -A INPUT -i lo -j ACCEPT
        [150:32000] -A INPUT -m conntrack --ctstate RELATED,ESTABLISHED -j ACCEPT
        [0:0] -A FORWARD -j DOCKER-USER
        [5:250] -A DOCKER -d 172.17.0.2/32 -j DROP
        COMMIT
        """;

    /// <summary>
    /// 验证系统软件包白名单包含 host-firewall 且中英文回退目录名称统一为 MistyBerry FW
    /// </summary>
    [Fact]
    public void SystemPackageWhitelistUsesMistyBerryFwInBothLocales()
    {
        Assert.True(SystemPackageWhitelist.IsSystemPackage("host-firewall"));
        var zh = SystemPackageWhitelist.FindLegacyFallback("host-firewall", "zh-CN");
        var en = SystemPackageWhitelist.FindLegacyFallback("host-firewall", "en-US");

        Assert.NotNull(zh);
        Assert.NotNull(en);
        Assert.Equal("MistyBerry FW", zh.Name);
        Assert.Equal("MistyBerry FW", en.Name);
    }

    /// <summary>
    /// 验证多表解析无损保留非过滤表与自定义链并正确执行 81/82/83 端口防锁死校验
    /// </summary>
    [Fact]
    public void EngineParsesMultiTableCountersPreservesChainsAndEnforcesAntiLockout()
    {
        var doc = HostIptablesEngine.ParseSaveOutput(SampleSave);
        var state = HostIptablesEngine.BuildStateView(
            doc,
            available: true,
            hostAgentConnected: true,
            detectedSshPorts: [22],
            pendingRollback: new HostFirewallPendingRollback(Active: false));

        Assert.Equal(4, state.Tables.Count);
        Assert.Contains(state.Tables, static t => t.TableName == "mangle");
        Assert.Contains(state.Tables, static t => t.TableName == "raw");
        Assert.Contains(state.Tables, static t => t.TableName == "nat");
        Assert.Contains(state.FilterChains, static c => c.Name == "DOCKER");
        Assert.Contains(state.FilterChains, static c => c.Name == "DOCKER-USER");
        Assert.Contains(state.FilterChains, static c => c.Name == "ts-input");

        var input = state.FilterChains.Single(static c => c.Name == "INPUT");
        Assert.Equal(200, input.PolicyPacketCount);
        Assert.Equal(40000, input.PolicyByteCount);
        Assert.Contains(input.Rules, static r => r.PacketCount == 40 && r.ByteCount == 8000 && r.HumanSummary.Contains("回环"));

        var blocked = HostIptablesEngine.CompileAndValidateChangeSet(
            doc,
            new HostFirewallChangeSetRequest(
                InputPolicy: "DROP",
                InputRules: [],
                Protection: new HostFirewallProtectionContext(SshPorts: [22], ManagementPorts: null)));
        Assert.False(blocked.AntiLockoutPassed);
        Assert.Contains(blocked.LockoutViolations, static v => v.Contains("81"));
        Assert.Contains(blocked.LockoutViolations, static v => v.Contains("82"));
        Assert.Contains(blocked.LockoutViolations, static v => v.Contains("83"));

        var safe = HostIptablesEngine.CompileAndValidateChangeSet(
            doc,
            new HostFirewallChangeSetRequest(
                InputPolicy: "DROP",
                InputRules: [new HostFirewallRuleInput(Chain: "INPUT", Target: "ACCEPT", Protocol: "tcp", DestinationPorts: "443")],
                Protection: new HostFirewallProtectionContext(SshPorts: [22], ManagementPorts: [81, 82, 83]),
                AutoPrependAntiLockoutRules: true));
        Assert.True(safe.AntiLockoutPassed);
        Assert.Contains("*mangle", safe.CompiledRestoreText, StringComparison.Ordinal);
        Assert.Contains("*raw", safe.CompiledRestoreText, StringComparison.Ordinal);
        Assert.Contains("*nat", safe.CompiledRestoreText, StringComparison.Ordinal);
        Assert.Contains("-A DOCKER -d 172.17.0.2/32 -j DROP", safe.CompiledRestoreText, StringComparison.Ordinal);
        Assert.Contains("443", safe.CompiledRestoreText, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证防火墙协调器支持预览, 应用确认, 手动回滚与超时自动回滚
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task CoordinatorSupportsPreviewApplyConfirmRollbackAndAutoTimeout()
    {
        var backend = new FakeFirewallBackend(SampleSave);
        await using var coordinator = new FirewallRollbackCoordinator(
            backend,
            overrideRollbackDelay: TimeSpan.FromMilliseconds(80),
            overrideSshPorts: [22]);

        var state = await coordinator.GetStateAsync(hostAgentConnected: true);
        Assert.True(state.Available);
        Assert.True(state.HostAgentConnected);
        Assert.Equal("iptables", state.Backend);

        var change = new HostFirewallChangeSetRequest(
            InputPolicy: "DROP",
            InputRules: [new HostFirewallRuleInput(Chain: "INPUT", Target: "ACCEPT", Protocol: "tcp", DestinationPorts: "443")],
            Protection: new HostFirewallProtectionContext(SshPorts: [22], ManagementPorts: [81, 82, 83]),
            AutoPrependAntiLockoutRules: true);

        var preview = await coordinator.PreviewAsync(change);
        Assert.True(preview.Valid);
        Assert.True(preview.AntiLockoutPassed);

        var applied = await coordinator.ApplyAsync(change);
        Assert.True(applied.Applied);
        Assert.True(applied.State.PendingRollback.Active);

        var confirmed = await coordinator.ConfirmAsync(applied.RollbackToken);
        Assert.True(confirmed.Success);
        Assert.False(confirmed.State.PendingRollback.Active);
        var confirmedSnapshot = backend.CurrentSnapshot;

        var acceptChange = change with { InputPolicy = "ACCEPT" };
        var appliedSecond = await coordinator.ApplyAsync(acceptChange);
        Assert.Contains(":INPUT ACCEPT", backend.CurrentSnapshot, StringComparison.Ordinal);
        var rolledBack = await coordinator.RollbackAsync(appliedSecond.RollbackToken);
        Assert.True(rolledBack.Success);
        Assert.False(rolledBack.State.PendingRollback.Active);
        Assert.Equal(confirmedSnapshot, backend.CurrentSnapshot);

        _ = await coordinator.ApplyAsync(acceptChange);
        await Task.Delay(TimeSpan.FromMilliseconds(220));
        var afterTimeout = await coordinator.GetStateAsync(hostAgentConnected: true);
        Assert.False(afterTimeout.PendingRollback.Active);
        Assert.Equal(confirmedSnapshot, backend.CurrentSnapshot);
    }

    /// <summary>
    /// 内存仿真防火墙命令后端以便离线验证事务状态机
    /// </summary>
    /// <param name="initialSnapshot">初始 iptables-save 快照</param>
    private sealed class FakeFirewallBackend(string initialSnapshot) : IFirewallCommandBackend
    {
        /// <summary>
        /// 获取或设置当前模拟的规则快照
        /// </summary>
        public string CurrentSnapshot { get; private set; } = initialSnapshot;

        /// <summary>
        /// 始终报告工具可用
        /// </summary>
        /// <returns>恒为真</returns>
        public bool IsAvailable() => true;

        /// <summary>
        /// 始终报告具备特权
        /// </summary>
        /// <returns>恒为真</returns>
        public bool HasPrivilege() => true;

        /// <summary>
        /// 返回当前内存快照
        /// </summary>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>规则快照文本</returns>
        public Task<string> SaveCurrentRulesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CurrentSnapshot);

        /// <summary>
        /// 模拟语法预检成功
        /// </summary>
        /// <param name="restorePayload">待预检快照</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>成功结果</returns>
        public Task<HostOperationResult> TestRestoreAsync(string restorePayload, CancellationToken cancellationToken = default) =>
            Task.FromResult(HostOperationResult.Ok());

        /// <summary>
        /// 更新内存规则快照
        /// </summary>
        /// <param name="restorePayload">待应用快照</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>成功结果</returns>
        public Task<HostOperationResult> ApplyRestoreAsync(string restorePayload, CancellationToken cancellationToken = default)
        {
            CurrentSnapshot = restorePayload;
            return Task.FromResult(HostOperationResult.Ok());
        }
    }
}
