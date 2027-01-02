using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.HostBridge.Network;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Core;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证宿主机网卡持久化配置, 防自锁死保护, 30 秒超时自动回滚, WireGuard 纯标准输入组网以及内核 SDK 网关鉴权与恢复闭环
/// </summary>
public sealed class HostNetworkAndWireGuardTests : IDisposable
{
    /// <summary>
    /// 当前测试实例独占的临时工作目录根路径
    /// </summary>
    private readonly string _tempRoot = Directory.CreateTempSubdirectory("mb-net-").FullName;

    /// <summary>
    /// 清理当前测试实例在磁盘上创建的临时目录树
    /// </summary>
    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 验证 SystemPackageWhitelist 已将 host-network 注册为受保护系统包并具备准确的双语回退元数据与专属图标
    /// </summary>
    [Fact]
    public void SystemPackageWhitelistRegistersHostNetworkProtectedPackage()
    {
        Assert.True(SystemPackageWhitelist.IsSystemPackage("host-network"));
        Assert.Contains("host-network", SystemPackageWhitelist.AllowedIds);

        var zh = SystemPackageWhitelist.FindLegacyFallback("host-network", "zh-CN");
        var en = SystemPackageWhitelist.FindLegacyFallback("host-network", "en-US");
        Assert.NotNull(zh);
        Assert.NotNull(en);

        Assert.Equal("网卡管理", zh.Name);
        Assert.Equal("MistyBerry NIC", en.Name);
        Assert.Equal("mistyberry:host-network", zh.Icon);
        Assert.Equal("host", zh.Category);
        Assert.Equal(1280, zh.DefaultSize.Width);
        Assert.Equal(800, zh.DefaultSize.Height);
        Assert.Equal(860, zh.MinSize.Width);
        Assert.Equal(540, zh.MinSize.Height);
    }

    /// <summary>
    /// 验证纯 C# RFC 7748 X25519 标量乘法官方向量, 随机密钥对钳位生成, 私钥确定性推导公钥与非法密钥拦截
    /// </summary>
    [Fact]
    public void WireGuardCryptoMatchesRfc7748VectorAndDerivesKeyPairsDeterministically()
    {
        var aliceScalar = Convert.FromHexString("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
        var bobPoint = Convert.FromHexString("de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f");
        var expectedShared = Convert.FromHexString("4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742");

        Span<byte> shared = stackalloc byte[WireGuardCrypto.KeySizeBytes];
        WireGuardCrypto.ScalarMult(shared, aliceScalar, bobPoint);
        Assert.Equal(expectedShared, shared.ToArray());

        var aliceBasePointPub = Convert.FromHexString("8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a");
        var derivedPub = WireGuardCrypto.DerivePublicKey(Convert.ToBase64String(aliceScalar));
        Assert.Equal(Convert.ToBase64String(aliceBasePointPub), derivedPub);

        var generated = WireGuardCrypto.GenerateOrDeriveKeyPair();
        Assert.True(WireGuardCrypto.IsValidBase64Key(generated.PrivateKey));
        Assert.True(WireGuardCrypto.IsValidBase64Key(generated.PublicKey));
        Assert.True(WireGuardCrypto.IsValidBase64Key(generated.PresharedKey));
        Assert.Equal(generated.PublicKey, WireGuardCrypto.DerivePublicKey(generated.PrivateKey));

        var redrived = WireGuardCrypto.GenerateOrDeriveKeyPair(generated.PrivateKey);
        Assert.Equal(generated.PrivateKey, redrived.PrivateKey);
        Assert.Equal(generated.PublicKey, redrived.PublicKey);

        var privBytes = Convert.FromBase64String(generated.PrivateKey);
        Assert.Equal(0, privBytes[0] & 7);
        Assert.Equal(0, privBytes[31] & 128);
        Assert.Equal(64, privBytes[31] & 64);

        var invalidEx = Assert.Throws<HostBridgeException>(() => WireGuardCrypto.DerivePublicKey("not-a-valid-wg-key"));
        Assert.Equal(400, invalidEx.StatusCode);
        Assert.Equal("invalid_wireguard_private_key", invalidEx.ErrorCode);
    }

    /// <summary>
    /// 验证 NetworkManager, systemd-networkd, netplan (0600 权限) 与 ifupdown 四类宿主机持久化网络后端的配置生成与手动回滚恢复
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task FourLinuxPersistenceBackendsGenerateConfigsSyncRuntimeAndRevertCleanly()
    {
        // 1. NetworkManager 后端验证
        {
            var nmEnv = InMemoryHostNetworkEnvironment.CreateWithBackend("network-manager");
            await using var coordinator = new HostNetworkRollbackCoordinator(
                nmEnv,
                overrideRollbackDelay: TimeSpan.FromSeconds(10));

            var snap = await coordinator.GetSnapshotAsync();
            Assert.Equal("network-manager", snap.PrimaryPersistenceBackend);

            var applyReq = new HostNetNicApplyRequest(
                InterfaceName: "eth1",
                IsUp: true,
                Mtu: 1420,
                Ipv4Mode: "static",
                StaticIpv4Cidrs: ["10.20.0.10/24"],
                GatewayIpv4: "10.20.0.1",
                Ipv6Mode: "disabled",
                DnsServers: ["1.1.1.1", "8.8.8.8"],
                RequireConfirm: true);

            var applied = await coordinator.ApplyNicAsync(applyReq);
            Assert.NotNull(applied.PendingRollback);
            Assert.Contains(
                nmEnv.Commands,
                static c => c.Command == "nmcli" && c.Arguments.Contains("modify") && c.Arguments.Contains("10.20.0.10/24"));
            Assert.Contains(
                nmEnv.Commands,
                static c => c.Command == "nmcli" && c.Arguments.Contains("up"));

            var reverted = await coordinator.RevertRollbackAsync(
                new HostNetRollbackTokenPayload(applied.PendingRollback.RollbackToken));
            Assert.Null(reverted.PendingRollback);
            Assert.True(
                nmEnv.Commands.Count(static c => c.Command == "nmcli" && c.Arguments.Contains("modify")) >= 2);
        }

        // 2. systemd-networkd 后端验证
        {
            var ndEnv = InMemoryHostNetworkEnvironment.CreateWithBackend("systemd-networkd");
            const string unitPath = "/etc/systemd/network/90-mistyberry-eth1.network";
            await using var coordinator = new HostNetworkRollbackCoordinator(
                ndEnv,
                overrideRollbackDelay: TimeSpan.FromSeconds(10));

            var applied = await coordinator.ApplyNicAsync(new HostNetNicApplyRequest(
                InterfaceName: "eth1",
                IsUp: true,
                Mtu: 1400,
                Ipv4Mode: "static",
                StaticIpv4Cidrs: ["10.30.0.10/24"],
                GatewayIpv4: "10.30.0.1",
                Ipv6Mode: "static",
                StaticIpv6Cidrs: ["fd00:30::10/64"],
                GatewayIpv6: "fd00:30::1",
                DnsServers: ["8.8.8.8"],
                RequireConfirm: true));

            Assert.True(ndEnv.FileExists(unitPath));
            var unitText = ndEnv.ReadAllText(unitPath);
            Assert.Contains("Name=eth1", unitText, StringComparison.Ordinal);
            Assert.Contains("MTUBytes=1400", unitText, StringComparison.Ordinal);
            Assert.Contains("Address=10.30.0.10/24", unitText, StringComparison.Ordinal);
            Assert.Contains("Gateway=10.30.0.1", unitText, StringComparison.Ordinal);
            Assert.Contains("Address=fd00:30::10/64", unitText, StringComparison.Ordinal);
            Assert.Contains("DNS=8.8.8.8", unitText, StringComparison.Ordinal);
            Assert.Contains(ndEnv.Commands, static c => c.Command == "networkctl" && c.Arguments.Contains("reload"));
            Assert.Contains(ndEnv.Commands, static c => c.Command == "networkctl" && c.Arguments.Contains("reconfigure"));

            var reverted = await coordinator.RevertRollbackAsync(
                new HostNetRollbackTokenPayload(applied.PendingRollback!.RollbackToken));
            Assert.Null(reverted.PendingRollback);
            Assert.False(ndEnv.FileExists(unitPath));
        }

        // 3. Netplan 后端验证 (严格 0600 权限 + generate/apply + 回滚删除)
        {
            var npEnv = InMemoryHostNetworkEnvironment.CreateWithBackend("netplan");
            const string yamlPath = "/etc/netplan/90-mistyberry-eth1.yaml";
            await using var coordinator = new HostNetworkRollbackCoordinator(
                npEnv,
                overrideRollbackDelay: TimeSpan.FromSeconds(10));

            var applied = await coordinator.ApplyNicAsync(new HostNetNicApplyRequest(
                InterfaceName: "eth1",
                IsUp: true,
                Mtu: 1450,
                Ipv4Mode: "static",
                StaticIpv4Cidrs: ["10.40.0.10/24"],
                GatewayIpv4: "10.40.0.1",
                Ipv6Mode: "auto",
                DnsServers: ["1.0.0.1"],
                RequireConfirm: true));

            Assert.True(npEnv.FileExists(yamlPath));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, npEnv.GetFileMode(yamlPath));
            var yamlText = npEnv.ReadAllText(yamlPath);
            Assert.Contains("version: 2", yamlText, StringComparison.Ordinal);
            Assert.Contains("eth1:", yamlText, StringComparison.Ordinal);
            Assert.Contains("\"10.40.0.10/24\"", yamlText, StringComparison.Ordinal);
            Assert.Contains("via: \"10.40.0.1\"", yamlText, StringComparison.Ordinal);
            Assert.Contains("\"1.0.0.1\"", yamlText, StringComparison.Ordinal);
            Assert.Contains(npEnv.Commands, static c => c.Command == "netplan" && c.Arguments.Contains("generate"));
            Assert.Contains(npEnv.Commands, static c => c.Command == "netplan" && c.Arguments.Contains("apply"));

            var reverted = await coordinator.RevertRollbackAsync(
                new HostNetRollbackTokenPayload(applied.PendingRollback!.RollbackToken));
            Assert.Null(reverted.PendingRollback);
            Assert.False(npEnv.FileExists(yamlPath));
        }

        // 4. ifupdown 后端验证 (主文件自动补齐 source + drop-in 生成 + 回滚原样还原)
        {
            var ifEnv = InMemoryHostNetworkEnvironment.CreateWithBackend("ifupdown");
            const string mainInterfaces = "/etc/network/interfaces";
            const string dropInPath = "/etc/network/interfaces.d/mistyberry-eth1.cfg";
            var originalMain = ifEnv.ReadAllText(mainInterfaces);

            await using var coordinator = new HostNetworkRollbackCoordinator(
                ifEnv,
                overrideRollbackDelay: TimeSpan.FromSeconds(10));

            var applied = await coordinator.ApplyNicAsync(new HostNetNicApplyRequest(
                InterfaceName: "eth1",
                IsUp: true,
                Ipv4Mode: "static",
                StaticIpv4Cidrs: ["10.50.0.10/24"],
                GatewayIpv4: "10.50.0.1",
                Ipv6Mode: "auto",
                DnsServers: ["9.9.9.9"],
                RequireConfirm: true));

            Assert.True(ifEnv.FileExists(dropInPath));
            Assert.Contains("source /etc/network/interfaces.d/*", ifEnv.ReadAllText(mainInterfaces), StringComparison.Ordinal);
            var cfgText = ifEnv.ReadAllText(dropInPath);
            Assert.Contains("iface eth1 inet static", cfgText, StringComparison.Ordinal);
            Assert.Contains("address 10.50.0.10/24", cfgText, StringComparison.Ordinal);
            Assert.Contains("gateway 10.50.0.1", cfgText, StringComparison.Ordinal);
            Assert.Contains("dns-nameservers 9.9.9.9", cfgText, StringComparison.Ordinal);

            var eth1AfterApply = applied.Snapshot.Interfaces.Single(static i => i.Name == "eth1");
            Assert.Contains("10.50.0.10/24", eth1AfterApply.Ipv4Addresses);

            var reverted = await coordinator.RevertRollbackAsync(
                new HostNetRollbackTokenPayload(applied.PendingRollback!.RollbackToken));
            Assert.Null(reverted.PendingRollback);
            Assert.False(ifEnv.FileExists(dropInPath));
            Assert.Equal(originalMain, ifEnv.ReadAllText(mainInterfaces));
            var eth1AfterRevert = reverted.Snapshot.Interfaces.Single(static i => i.Name == "eth1");
            Assert.Equal(["10.0.1.10/24"], eth1AfterRevert.Ipv4Addresses);
        }
    }

    /// <summary>
    /// 验证防自锁死预检拦截关闭唯一物理管理网卡, 以及 30 秒死人开关超时未确认自动回滚持久化配置与运行时地址
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task CoordinatorBlocksSoleManagementShutdownAndAutoRollbacksWhenUnconfirmed()
    {
        var env = InMemoryHostNetworkEnvironment.CreateWithBackend("netplan");
        const string yamlPath = "/etc/netplan/90-mistyberry-eth1.yaml";

        await using var coordinator = new HostNetworkRollbackCoordinator(
            env,
            overrideRollbackDelay: TimeSpan.FromMilliseconds(90));

        // 1. 尝试关闭承载默认网关与管理客户端路由的唯一管理网卡 eth0 必须被防自锁死拦截
        var lockoutEx = await Assert.ThrowsAsync<HostBridgeException>(() => coordinator.ApplyNicAsync(
            new HostNetNicApplyRequest(
                InterfaceName: "eth0",
                IsUp: false,
                Ipv4Mode: "dhcp",
                ClientIp: "192.168.1.55",
                ManagementPorts: [22, 81, 82, 83],
                RequireConfirm: true)));
        Assert.Equal("network_anti_lockout_blocked", lockoutEx.ErrorCode);

        var snapAfterBlocked = await coordinator.GetSnapshotAsync();
        Assert.True(snapAfterBlocked.Interfaces.Single(static i => i.Name == "eth0").IsUp);

        // 2. 应用带确认保护的网卡变更后不确认, 超时自动恢复原文件与原 IP
        var applied = await coordinator.ApplyNicAsync(new HostNetNicApplyRequest(
            InterfaceName: "eth1",
            IsUp: true,
            Ipv4Mode: "static",
            StaticIpv4Cidrs: ["172.16.88.10/24"],
            GatewayIpv4: "172.16.88.1",
            RequireConfirm: true));
        Assert.NotNull(applied.PendingRollback);
        Assert.True(env.FileExists(yamlPath));

        var deadline = DateTime.UtcNow.AddSeconds(3);
        HostNetSnapshot? postTimeout = null;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
            postTimeout = await coordinator.GetSnapshotAsync();
            if (postTimeout.PendingRollback is null)
            {
                break;
            }
        }

        Assert.NotNull(postTimeout);
        Assert.Null(postTimeout.PendingRollback);
        Assert.False(env.FileExists(yamlPath));

        // 3. 在窗口内调用 ConfirmRollbackAsync 则保留新配置且超时后不再回滚
        var secondApply = await coordinator.ApplyNicAsync(new HostNetNicApplyRequest(
            InterfaceName: "eth1",
            IsUp: true,
            Ipv4Mode: "static",
            StaticIpv4Cidrs: ["172.16.99.10/24"],
            RequireConfirm: true));
        Assert.NotNull(secondApply.PendingRollback);

        var confirmed = await coordinator.ConfirmRollbackAsync(
            new HostNetRollbackTokenPayload(secondApply.PendingRollback.RollbackToken));
        Assert.Null(confirmed.PendingRollback);

        await Task.Delay(180);
        Assert.True(env.FileExists(yamlPath));
        Assert.Contains("172.16.99.10/24", env.ReadAllText(yamlPath), StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证 WireGuard 私钥与预共享密钥 100% 经进程 stdin 喂入, 零命令行与磁盘明文泄露, 拒绝覆盖物理网卡并正确维护策略路由与独立自定义链
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task WireGuardFeedsSecretsExclusivelyViaStdinInstallsPolicyRoutingAndCleansUpChains()
    {
        var env = InMemoryHostNetworkEnvironment.CreateWithBackend("systemd-networkd");
        await using var coordinator = new HostNetworkRollbackCoordinator(env);

        var serverKeys = WireGuardCrypto.GenerateOrDeriveKeyPair();
        var peerKeys = WireGuardCrypto.GenerateOrDeriveKeyPair();

        // 禁止非法接口名或覆盖已有非 wireguard 物理网卡
        await Assert.ThrowsAsync<HostBridgeException>(() => coordinator.ApplyWireGuardAsync(
            new HostWireGuardApplyRequest(InterfaceName: "eth0", PrivateKey: serverKeys.PrivateKey)));

        env.AddSimulatedInterface("wg-phys", kind: "physical", isUp: true, ipv4Cidrs: ["10.9.9.2/24"]);
        var conflictEx = await Assert.ThrowsAsync<HostBridgeException>(() => coordinator.ApplyWireGuardAsync(
            new HostWireGuardApplyRequest(InterfaceName: "wg-phys", PrivateKey: serverKeys.PrivateKey)));
        Assert.Equal("interface_not_wireguard", conflictEx.ErrorCode);

        // 应用含全局路由 0.0.0.0/0, NAT 伪装与局域网转发的 wg0 隧道
        var wgReq = new HostWireGuardApplyRequest(
            InterfaceName: "wg0",
            PrivateKey: serverKeys.PrivateKey,
            ListenPort: 51820,
            Addresses: ["10.66.66.1/24"],
            Mtu: 1420,
            Peers:
            [
                new HostWireGuardPeerSpec(
                    PublicKey: peerKeys.PublicKey,
                    PresharedKey: peerKeys.PresharedKey,
                    Endpoint: "203.0.113.25:51820",
                    AllowedIps: ["0.0.0.0/0"],
                    PersistentKeepaliveSec: 25),
            ],
            EnableNatMasquerade: true,
            NatOutInterface: "eth0",
            AllowLanForwarding: true,
            TableMode: "auto",
            ClientIp: "192.168.1.55",
            RequireConfirm: false);

        var applied = await coordinator.ApplyWireGuardAsync(wgReq);
        var wgSnap = applied.Snapshot.Interfaces.Single(static i => i.Name == "wg0");
        Assert.Equal("wireguard", wgSnap.Kind);
        Assert.True(wgSnap.IsUp);
        Assert.NotNull(wgSnap.WireGuard);
        Assert.Equal(serverKeys.PublicKey, wgSnap.WireGuard.PublicKey);
        Assert.Equal(51820, wgSnap.WireGuard.ListenPort);
        Assert.Equal("0xca6c", wgSnap.WireGuard.FwMark);
        var peerSnap = Assert.Single(wgSnap.WireGuard.Peers);
        Assert.Equal(peerKeys.PublicKey, peerSnap.PublicKey);
        Assert.True(peerSnap.HasPresharedKey);

        // 安全红线核验 1: 任何外部进程命令行参数中绝不出现私钥或预共享密钥明文
        foreach (var cmd in env.Commands)
        {
            foreach (var arg in cmd.Arguments)
            {
                Assert.DoesNotContain(serverKeys.PrivateKey, arg, StringComparison.Ordinal);
                Assert.DoesNotContain(peerKeys.PresharedKey, arg, StringComparison.Ordinal);
            }
        }

        // 安全红线核验 2: /etc/wireguard 目录下零明文落盘
        Assert.Empty(env.GetFiles("/etc/wireguard", "*"));

        // 安全红线核验 3: wg syncconf wg0 /dev/stdin 严格通过 stdin 接收密钥与 FwMark
        var syncconf = Assert.Single(
            env.Commands,
            static c => c.Command == "wg" && c.Arguments.Length >= 3 && c.Arguments[0] == "syncconf" && c.Arguments[2] == "/dev/stdin");
        Assert.NotNull(syncconf.StdinText);
        Assert.Contains($"PrivateKey = {serverKeys.PrivateKey}", syncconf.StdinText, StringComparison.Ordinal);
        Assert.Contains($"PresharedKey = {peerKeys.PresharedKey}", syncconf.StdinText, StringComparison.Ordinal);
        Assert.Contains("FwMark = 0xca6c", syncconf.StdinText, StringComparison.Ordinal);

        // 策略路由表 51820, 管理网卡原路回包保护与独立 MISTYBERRY-WG-* 自定义链验证
        Assert.Contains(
            env.Commands,
            static c => c.Command == "ip" && c.Arguments.Contains("51820") && c.Arguments.Contains("0xca6c"));
        Assert.Contains(
            env.Commands,
            static c => c.Command == "ip" && c.Arguments.Contains("rule") && c.Arguments.Contains("32600"));
        Assert.Contains(
            env.Commands,
            static c => c.Command == "iptables" && c.Arguments.Contains(HostWireGuardManager.ForwardChainName));
        Assert.Contains(
            env.Commands,
            static c => c.Command == "iptables" && c.Arguments.Contains(HostWireGuardManager.NatChainName));

        // 拆除 wg0 后虚拟接口, 策略路由与规则均被清理
        var afterDown = await coordinator.BringDownWireGuardAsync(new HostWireGuardDownRequest("wg0"));
        Assert.DoesNotContain(afterDown.Snapshot.Interfaces, static i => i.Name == "wg0");
        Assert.Contains(
            env.Commands,
            static c => c.Command == "ip" && c.Arguments.SequenceEqual(["link", "del", "dev", "wg0"]));
    }

    /// <summary>
    /// 验证 KernelSdkSocketHost /sdk/v1/host/net/* 端点的能力校验, Zero Ambient Authority, Sudo 提权拦截, 防篡改审计与系统包 reconcile 幂等恢复
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task KernelSdkHostNetworkEnforcesCapabilitySudoZeroAmbientAuthorityAndSystemReconcile()
    {
        var caseDir = Path.Combine(_tempRoot, "kernel-sdk-net");
        var dataDir = Path.Combine(caseDir, "data");
        var webRoot = Path.Combine(caseDir, "www");
        var sysPkgs = Path.Combine(caseDir, "sys");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(sysPkgs);

        var fakeEnv = InMemoryHostNetworkEnvironment.CreateWithBackend("netplan");
        await using var coordinator = new HostNetworkRollbackCoordinator(
            fakeEnv,
            overrideRollbackDelay: TimeSpan.FromSeconds(15));
        var bridge = new InProcessNetworkHostBridge(coordinator);

        await using var app = await KernelApplication.BuildInitializedAsync(
            [],
            opts =>
            {
                opts.DataDirectory = dataDir;
                opts.WebRootDirectory = webRoot;
                opts.SystemPackagesDirectory = sysPkgs;
                opts.AutoSyncLinuxUsersOnStartup = false;
            },
            bindKestrelPorts: false,
            configureBuilder: builder =>
            {
                builder.Services.AddSingleton<IMistyBerryHostBridge>(bridge);
            });

        var opts = app.Services.GetRequiredService<KernelOptions>();
        var coreDb = app.Services.GetRequiredService<SqliteDatabase>();
        var supervisor = app.Services.GetRequiredService<AppProcessSupervisor>();
        var auditStore = app.Services.GetRequiredService<RollingAuditStore>();
        var sdkHost = app.Services.GetRequiredService<KernelSdkSocketHost>();
        await sdkHost.StartAsync(CancellationToken.None);

        try
        {
            var ungrantedToken = await RegisterAndStartBackendStubAsync(
                opts,
                coreDb,
                supervisor,
                appId: "plain-note-app",
                capabilities: ["notifications.send"]);

            var thirdPartyToken = await RegisterAndStartBackendStubAsync(
                opts,
                coreDb,
                supervisor,
                appId: "third-party-net-tool",
                capabilities: ["host.network"]);

            var systemNetToken = await RegisterAndStartBackendStubAsync(
                opts,
                coreDb,
                supervisor,
                appId: "host-network",
                capabilities: ["host.network", "secrets.read", "secrets.write", "audit.write", "notifications.send"]);

            // 1. 未获 host.network 能力授权的应用被 403 capability_denied 拒绝
            using (var ungrantedHttp = CreateSdkUnixClient(opts.KernelSdkSocketPath, ungrantedToken))
            {
                using var deniedResp = await ungrantedHttp.GetAsync("http://localhost/sdk/v1/host/net/snapshot");
                Assert.Equal(HttpStatusCode.Forbidden, deniedResp.StatusCode);
                var deniedJson = JsonNode.Parse(await deniedResp.Content.ReadAsStringAsync())!.AsObject();
                Assert.Equal("capability_denied", deniedJson["code"]!.GetValue<string>());
            }

            // 2. Zero Ambient Authority 与 Sudo 提权强制校验 (第三方应用持有 host.network 能力)
            using (var thirdPartyHttp = CreateSdkUnixClient(opts.KernelSdkSocketPath, thirdPartyToken))
            {
                // 无在途身份的第三方应用访问 snapshot 与 diagnose 均被 403 caller_required 拒绝
                using (var noCallerSnap = await thirdPartyHttp.GetAsync("http://localhost/sdk/v1/host/net/snapshot"))
                {
                    Assert.Equal(HttpStatusCode.Forbidden, noCallerSnap.StatusCode);
                    Assert.Equal(
                        "caller_required",
                        JsonNode.Parse(await noCallerSnap.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
                }

                using (var noCallerDiag = await PostSdkJsonAsync(
                    thirdPartyHttp,
                    "/sdk/v1/host/net/diagnose",
                    """{"mode":"ping","target":"1.1.1.1","timeoutSeconds":2}"""))
                {
                    Assert.Equal(HttpStatusCode.Forbidden, noCallerDiag.StatusCode);
                    Assert.Equal(
                        "caller_required",
                        JsonNode.Parse(await noCallerDiag.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
                }

                // 无在途身份调用交互式写端点被 403 sudo_elevation_required 拒绝
                using (var noCallerApply = await PostSdkJsonAsync(
                    thirdPartyHttp,
                    "/sdk/v1/host/net/nic/apply",
                    """{"interfaceName":"eth1","isUp":true,"ipv4Mode":"dhcp"}"""))
                {
                    Assert.Equal(HttpStatusCode.Forbidden, noCallerApply.StatusCode);
                    Assert.Equal(
                        "sudo_elevation_required",
                        JsonNode.Parse(await noCallerApply.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
                }

                // 普通非管理员用户 (即使伪造 SudoActive=true) 调用写端点被 403 sudo_elevation_required 拒绝
                var regularUser = new MistyBerryCallerIdentity(102, "bob", 1001, IsAdmin: false, SudoActive: true, TraceId: "");
                await supervisor.WithCallerAsync("third-party-net-tool", regularUser, async scoped =>
                {
                    using var resp = await PostSdkJsonAsync(
                        thirdPartyHttp,
                        "/sdk/v1/host/net/keygen",
                        "{}",
                        scoped.TraceId);
                    Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                    Assert.Equal(
                        "sudo_elevation_required",
                        JsonNode.Parse(await resp.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());

                    using var confirmDenied = await PostSdkJsonAsync(
                        thirdPartyHttp,
                        "/sdk/v1/host/net/rollback/confirm",
                        """{"rollbackToken":"tok"}""",
                        scoped.TraceId);
                    Assert.Equal(HttpStatusCode.Forbidden, confirmDenied.StatusCode);
                    Assert.Equal(
                        "admin_required",
                        JsonNode.Parse(await confirmDenied.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
                });

                // 管理员但未激活 Sudo (SudoActive = false) 调用 keygen / nic/apply / wg/apply / wg/down 全部返回 403 sudo_elevation_required
                var unElevatedAdmin = new MistyBerryCallerIdentity(1, "admin", 1000, IsAdmin: true, SudoActive: false, TraceId: "");
                await supervisor.WithCallerAsync("third-party-net-tool", unElevatedAdmin, async scoped =>
                {
                    foreach (var (endpoint, body) in new (string Endpoint, string Body)[]
                             {
                                 ("/sdk/v1/host/net/keygen", "{}"),
                                 ("/sdk/v1/host/net/nic/apply", """{"interfaceName":"eth1","isUp":true,"ipv4Mode":"dhcp"}"""),
                                 ("/sdk/v1/host/net/wg/apply", """{"interfaceName":"wg0","privateKey":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="}"""),
                                 ("/sdk/v1/host/net/wg/down", """{"interfaceName":"wg0"}"""),
                             })
                    {
                        using var resp = await PostSdkJsonAsync(thirdPartyHttp, endpoint, body, scoped.TraceId);
                        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
                        Assert.Equal(
                            "sudo_elevation_required",
                            JsonNode.Parse(await resp.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
                    }
                });

                // 后台委托任务令牌 (RegisterDelegatedCaller 自动剥离 Sudo) 调用交互式写端点同样被 403 拒绝
                var elevatedSource = new MistyBerryCallerIdentity(1, "admin", 1000, IsAdmin: true, SudoActive: true, TraceId: "");
                supervisor.RegisterDelegatedCaller("third-party-net-tool", "delegated-net-task-1", elevatedSource, TimeSpan.FromMinutes(5));
                using (var delegatedReq = new HttpRequestMessage(HttpMethod.Post, "http://localhost/sdk/v1/host/net/nic/apply")
                {
                    Content = new StringContent("""{"interfaceName":"eth1","isUp":true,"ipv4Mode":"dhcp"}""", Encoding.UTF8, "application/json"),
                })
                {
                    delegatedReq.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, "delegated-net-task-1");
                    using var delegatedResp = await thirdPartyHttp.SendAsync(delegatedReq);
                    Assert.Equal(HttpStatusCode.Forbidden, delegatedResp.StatusCode);
                    Assert.Equal(
                        "sudo_elevation_required",
                        JsonNode.Parse(await delegatedResp.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
                }

                // 非系统包调用 /sdk/v1/host/net/reconcile 必须被 403 system_package_only 严格拦截
                using (var thirdPartyReconcile = await PostSdkJsonAsync(
                    thirdPartyHttp,
                    "/sdk/v1/host/net/reconcile",
                    """{"upInterfaces":[],"downInterfaceNames":["wg0"]}"""))
                {
                    Assert.Equal(HttpStatusCode.Forbidden, thirdPartyReconcile.StatusCode);
                    Assert.Equal(
                        "system_package_only",
                        JsonNode.Parse(await thirdPartyReconcile.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
                }
            }

            // 3. 受保护系统包 host-network 完整交互链路 + Sudo 授权通过 + 开机无用户会话 reconcile 恢复
            using (var sysHttp = CreateSdkUnixClient(opts.KernelSdkSocketPath, systemNetToken))
            {
                // 系统包常驻进程无在途调用方也可安全采样 snapshot
                using (var daemonSnapResp = await sysHttp.GetAsync("http://localhost/sdk/v1/host/net/snapshot"))
                {
                    Assert.Equal(HttpStatusCode.OK, daemonSnapResp.StatusCode);
                    var snapObj = JsonNode.Parse(await daemonSnapResp.Content.ReadAsStringAsync())!.AsObject();
                    Assert.Equal("netplan", snapObj["primaryPersistenceBackend"]!.GetValue<string>());
                }

                var sudoAdmin = new MistyBerryCallerIdentity(1, "admin", 1000, IsAdmin: true, SudoActive: true, TraceId: "");
                string? generatedPrivKey = null;
                string? generatedPubKey = null;
                string? rollbackToken = null;

                await supervisor.WithCallerAsync("host-network", sudoAdmin, async scoped =>
                {
                    // keygen 成功返回 32 字节 Base64 密钥对
                    using var keyResp = await PostSdkJsonAsync(sysHttp, "/sdk/v1/host/net/keygen", "{}", scoped.TraceId);
                    Assert.Equal(HttpStatusCode.OK, keyResp.StatusCode);
                    var keyJson = JsonNode.Parse(await keyResp.Content.ReadAsStringAsync())!.AsObject();
                    generatedPrivKey = keyJson["privateKey"]!.GetValue<string>();
                    generatedPubKey = keyJson["publicKey"]!.GetValue<string>();
                    Assert.True(WireGuardCrypto.IsValidBase64Key(generatedPrivKey));
                    Assert.Equal(generatedPubKey, WireGuardCrypto.DerivePublicKey(generatedPrivKey));

                    // nic/apply 触发 30 秒回滚令牌
                    using var nicResp = await PostSdkJsonAsync(
                        sysHttp,
                        "/sdk/v1/host/net/nic/apply",
                        """{"interfaceName":"eth1","isUp":true,"ipv4Mode":"static","staticIpv4Cidrs":["10.77.0.10/24"],"gatewayIpv4":"10.77.0.1","requireConfirm":true}""",
                        scoped.TraceId);
                    Assert.Equal(HttpStatusCode.OK, nicResp.StatusCode);
                    var nicJson = JsonNode.Parse(await nicResp.Content.ReadAsStringAsync())!.AsObject();
                    rollbackToken = nicJson["pendingRollback"]!["rollbackToken"]!.GetValue<string>();
                    Assert.False(string.IsNullOrWhiteSpace(rollbackToken));

                    // diagnose 在途用户成功探测
                    using var diagResp = await PostSdkJsonAsync(
                        sysHttp,
                        "/sdk/v1/host/net/diagnose",
                        """{"mode":"ping","target":"10.77.0.1","interfaceName":"eth1","timeoutSeconds":2}""",
                        scoped.TraceId);
                    Assert.Equal(HttpStatusCode.OK, diagResp.StatusCode);
                    var diagJson = JsonNode.Parse(await diagResp.Content.ReadAsStringAsync())!.AsObject();
                    Assert.True(diagJson["ok"]!.GetValue<bool>());
                });

                // 即使短时 Sudo 已过期 (SudoActive = false), 在途管理员仍可完成 30 秒窗口内的 rollback/confirm
                var adminNoSudo = sudoAdmin with { SudoActive = false };
                await supervisor.WithCallerAsync("host-network", adminNoSudo, async scoped =>
                {
                    using var confirmResp = await PostSdkJsonAsync(
                        sysHttp,
                        "/sdk/v1/host/net/rollback/confirm",
                        $$"""{"rollbackToken":"{{rollbackToken}}"}""",
                        scoped.TraceId);
                    Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);
                    var confirmJson = JsonNode.Parse(await confirmResp.Content.ReadAsStringAsync())!.AsObject();
                    Assert.Null(confirmJson["pendingRollback"]);
                });

                // 模拟宿主机/服务重启后 host-network 守护进程调用 POST /sdk/v1/host/net/reconcile
                fakeEnv.AddSimulatedInterface("wg9", kind: "wireguard", isUp: true, ipv4Cidrs: ["10.99.99.1/24"]);
                var peerPair = WireGuardCrypto.GenerateOrDeriveKeyPair();
                var peerSpecNode = new JsonObject
                {
                    ["publicKey"] = peerPair.PublicKey,
                    ["presharedKey"] = peerPair.PresharedKey,
                    ["allowedIps"] = new JsonArray((JsonNode?)"10.66.66.2/32"),
                    ["persistentKeepaliveSec"] = 25,
                };
                var upInterfaceNode = new JsonObject
                {
                    ["interfaceName"] = "wg0",
                    ["privateKey"] = generatedPrivKey,
                    ["listenPort"] = 51820,
                    ["addresses"] = new JsonArray((JsonNode?)"10.66.66.1/24"),
                    ["enableNatMasquerade"] = true,
                    ["allowLanForwarding"] = true,
                    ["requireConfirm"] = true,
                    ["peers"] = new JsonArray((JsonNode?)peerSpecNode),
                };
                var reconcileBody = (new JsonObject
                {
                    ["upInterfaces"] = new JsonArray((JsonNode?)upInterfaceNode),
                    ["downInterfaceNames"] = new JsonArray((JsonNode?)"wg9"),
                }).ToJsonString();

                using (var reconcileResp = await PostSdkJsonAsync(sysHttp, "/sdk/v1/host/net/reconcile", reconcileBody))
                {
                    Assert.Equal(HttpStatusCode.OK, reconcileResp.StatusCode);
                    var recJson = JsonNode.Parse(await reconcileResp.Content.ReadAsStringAsync())!.AsObject();
                    Assert.Equal(1, recJson["appliedCount"]!.GetValue<int>());
                    Assert.Equal(1, recJson["removedCount"]!.GetValue<int>());

                    // reconcile 强制以 requireConfirm = false 执行, 绝不留下无人点击的 30 秒回滚死锁
                    var recSnap = recJson["snapshot"]!.AsObject();
                    Assert.Null(recSnap["pendingRollback"]);

                    var ifaces = recSnap["interfaces"]!.AsArray()
                        .Select(static n => n!["name"]!.GetValue<string>())
                        .ToArray();
                    Assert.Contains("wg0", ifaces);
                    Assert.DoesNotContain("wg9", ifaces);
                }

                // 核查按月分片审计库已记录系统级 host.net.reconcile 与交互式 nic/apply, 且绝不含任何私钥明文
                var currentMonth = DateTimeOffset.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                var chainVerify = await auditStore.VerifyChainAsync(currentMonth);
                Assert.True(chainVerify.IsValid);

                var systemAudits = await auditStore.Query(
                    month: currentMonth,
                    category: "system",
                    search: "host.net.reconcile",
                    limit: 50,
                    ct: CancellationToken.None,
                    kind: "system");
                Assert.Contains(
                    systemAudits.Items,
                    static e => e.Action == "host.net.reconcile" && e.Outcome == "success" && e.ActorUsername == "app:host-network");
                Assert.Contains(
                    systemAudits.Items,
                    static e => e.Action == "host.net.reconcile" && e.Outcome == "denied" && e.ActorUsername == "app:third-party-net-tool");

                var allAudits = await auditStore.Query(
                    month: currentMonth,
                    category: string.Empty,
                    search: string.Empty,
                    limit: 100,
                    ct: CancellationToken.None);
                Assert.Contains(
                    allAudits.Items,
                    static e => e.Action == "host.net.nic.apply" && e.Outcome == "success" && e.Target == "eth1");
                foreach (var entry in allAudits.Items)
                {
                    Assert.DoesNotContain(generatedPrivKey!, entry.Detail, StringComparison.Ordinal);
                    Assert.DoesNotContain(peerPair.PresharedKey, entry.Detail, StringComparison.Ordinal);
                }
            }
        }
        finally
        {
            await sdkHost.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// 在测试数据库中注册并启动一个监听私有 Unix 域套接字的轻量后端存根进程以换取真实应用实例令牌
    /// </summary>
    /// <param name="opts">内核配置</param>
    /// <param name="coreDb">核心 SQLite 数据库</param>
    /// <param name="supervisor">应用进程监管器</param>
    /// <param name="appId">测试应用标识</param>
    /// <param name="capabilities">授予该应用的 SDK 能力数组</param>
    /// <returns>由 AppProcessSupervisor 签发的 64 位实例 Bearer 令牌</returns>
    private static async Task<string> RegisterAndStartBackendStubAsync(
        KernelOptions opts,
        SqliteDatabase coreDb,
        AppProcessSupervisor supervisor,
        string appId,
        string[] capabilities)
    {
        var publicDir = Path.Combine(opts.PublicPackagesDirectory, appId, "1.0.0");
        var serverRoot = Path.Combine(opts.PrivateAppsDirectory, appId, "1.0.0", "server");
        var ridDir = Path.Combine(serverRoot, "linux-x64");
        Directory.CreateDirectory(publicDir);
        Directory.CreateDirectory(ridDir);
        await File.WriteAllTextAsync(Path.Combine(publicDir, "index.html"), "<!doctype html><title>stub</title>");

        var stubPath = Path.Combine(ridDir, "net-stub.py");
        await File.WriteAllTextAsync(
            stubPath,
            """
            #!/usr/bin/env python3
            import os, signal, socket
            sock_path = os.environ["MISTYBERRY_APP_SOCKET"]
            token_file = os.path.join(os.environ["MISTYBERRY_APP_DATA_DIR"], "token.txt")
            with open(token_file, "w", encoding="utf-8") as f:
                f.write(os.environ["MISTYBERRY_APP_INSTANCE_TOKEN"])
            if os.path.exists(sock_path):
                os.unlink(sock_path)
            srv = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
            srv.bind(sock_path)
            srv.listen(4)
            srv.settimeout(0.2)
            running = True
            def stop_handler(_s, _f):
                global running
                running = False
            signal.signal(signal.SIGTERM, stop_handler)
            while running:
                try:
                    conn, _ = srv.accept()
                    conn.close()
                except socket.timeout:
                    pass
            srv.close()
            """);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(stubPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var manifest = new MistyBerryPackageManifest(
            SchemaVersion: 1,
            Id: appId,
            Name: appId,
            Description: "Host network test stub",
            Version: "1.0.0",
            Icon: "mistyberry:host-network",
            WebEntry: "index.html",
            DefaultSize: new MistyBerryWindowSize(1280, 800),
            MinSize: new MistyBerryWindowSize(860, 540),
            Capabilities: capabilities,
            Backend: new MistyBerryAppBackendSpec("net-stub.py", IdleTimeoutSeconds: 300, Headless: true),
            Headless: true);
        var manifestJson = JsonSerializer.Serialize(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await coreDb.ExecuteWriteAsync(
            """
            INSERT INTO installed_apps(app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms)
            VALUES($id, $id, '1.0.0', 1, 1, 'test-pub', $manifest, $now, $now);
            INSERT INTO app_versions(app_id, version, public_web_dir, private_server_dir, manifest_json, installed_at_ms)
            VALUES($id, '1.0.0', $pub, $srv, $manifest, $now);
            """,
            p =>
            {
                p.AddWithValue("$id", appId);
                p.AddWithValue("$manifest", manifestJson);
                p.AddWithValue("$pub", publicDir);
                p.AddWithValue("$srv", serverRoot);
                p.AddWithValue("$now", now);
            });

        foreach (var cap in capabilities)
        {
            await coreDb.ExecuteWriteAsync(
                "INSERT INTO app_capability_grants(app_id, capability, approved_by, approved_at_ms) VALUES($id, $cap, 1, $now);",
                p =>
                {
                    p.AddWithValue("$id", appId);
                    p.AddWithValue("$cap", cap);
                    p.AddWithValue("$now", now);
                });
        }

        var session = await supervisor.EnsureRunningAsync(appId);
        return (await File.ReadAllTextAsync(Path.Combine(session.DataDirectory, "token.txt"))).Trim();
    }

    /// <summary>
    /// 创建直连内核 SDK Unix 域套接字并附带应用实例 Bearer 令牌的 HTTP 客户端
    /// </summary>
    /// <param name="socketPath">kernel-sdk.sock 绝对路径</param>
    /// <param name="instanceToken">应用实例令牌</param>
    /// <returns>绑定 Unix 套接字的 HttpClient</returns>
    private static HttpClient CreateSdkUnixClient(string socketPath, string instanceToken)
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            UseProxy = false,
            ConnectCallback = async (_, ct) =>
            {
                var sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await sock.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct);
                    return new NetworkStream(sock, ownsSocket: true);
                }
                catch
                {
                    sock.Dispose();
                    throw;
                }
            },
        };
        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", instanceToken);
        return client;
    }

    /// <summary>
    /// 向内核 SDK 套接字发送可选携带在途 X-MistyBerry-Trace-Id 头的 JSON POST 请求
    /// </summary>
    /// <param name="client">SDK HTTP 客户端</param>
    /// <param name="path">以 /sdk/v1 开头的路径</param>
    /// <param name="jsonBody">UTF-8 JSON 请求体</param>
    /// <param name="traceId">可选在途请求链路标识</param>
    /// <returns>HTTP 响应对象</returns>
    private static Task<HttpResponseMessage> PostSdkJsonAsync(
        HttpClient client,
        string path,
        string jsonBody,
        string? traceId = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "http://localhost" + path)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(traceId))
        {
            req.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderTraceId, traceId);
        }

        return client.SendAsync(req);
    }

    /// <summary>
    /// 将宿主机网络原语 RPC 请求经零反射 JSON 往返分发至内存 HostNetworkRollbackCoordinator 的测试桥接实现
    /// </summary>
    /// <param name="coordinator">被测网络与回滚协调器实例</param>
    private sealed class InProcessNetworkHostBridge(HostNetworkRollbackCoordinator coordinator) : IMistyBerryHostBridge
    {
        /// <summary>
        /// 报告测试桥接始终在线可用
        /// </summary>
        public bool IsSocketPresent => true;

        /// <summary>
        /// 返回模拟的特权守护进程健康状态
        /// </summary>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>守护进程状态快照</returns>
        public Task<HostAgentStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new HostAgentStatus("test", Environment.ProcessId, 0, "Linux-Test", 1000));

        /// <summary>
        /// 严格通过 HostBridgeJsonContext 源生成元数据执行 host.net.* RPC 序列化与分发
        /// </summary>
        /// <typeparam name="TResult">响应契约类型</typeparam>
        /// <param name="operation">RPC 操作名</param>
        /// <param name="payloadJson">序列化后的输入载荷</param>
        /// <param name="resultTypeInfo">源生成返回类型元数据</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>反序列化后的强类型结果</returns>
        public async Task<TResult> InvokeAsync<TResult>(
            string operation,
            string? payloadJson,
            JsonTypeInfo<TResult> resultTypeInfo,
            CancellationToken cancellationToken = default)
        {
            var json = HostBridgeJsonContext.Default;
            string responseJson;
            switch (operation)
            {
                case "host.net.snapshot":
                {
                    var query = string.IsNullOrWhiteSpace(payloadJson)
                        ? new HostNetSnapshotQuery()
                        : JsonSerializer.Deserialize(payloadJson, json.HostNetSnapshotQuery);
                    var res = await coordinator.GetSnapshotAsync(query, cancellationToken);
                    responseJson = JsonSerializer.Serialize(res, json.HostNetSnapshot);
                    break;
                }
                case "host.net.nic.apply":
                {
                    var req = JsonSerializer.Deserialize(payloadJson ?? "{}", json.HostNetNicApplyRequest)!;
                    var res = await coordinator.ApplyNicAsync(req, cancellationToken);
                    responseJson = JsonSerializer.Serialize(res, json.HostNetApplyResult);
                    break;
                }
                case "host.net.rollback.confirm":
                {
                    var req = JsonSerializer.Deserialize(payloadJson ?? "{}", json.HostNetRollbackTokenPayload)!;
                    var res = await coordinator.ConfirmRollbackAsync(req, cancellationToken);
                    responseJson = JsonSerializer.Serialize(res, json.HostNetApplyResult);
                    break;
                }
                case "host.net.rollback.revert":
                {
                    var req = string.IsNullOrWhiteSpace(payloadJson)
                        ? new HostNetRollbackTokenPayload()
                        : JsonSerializer.Deserialize(payloadJson, json.HostNetRollbackTokenPayload);
                    var res = await coordinator.RevertRollbackAsync(req, cancellationToken);
                    responseJson = JsonSerializer.Serialize(res, json.HostNetApplyResult);
                    break;
                }
                case "host.net.wg.keygen":
                {
                    var req = string.IsNullOrWhiteSpace(payloadJson)
                        ? new HostWireGuardKeygenRequest()
                        : JsonSerializer.Deserialize(payloadJson, json.HostWireGuardKeygenRequest);
                    var res = coordinator.GenerateWireGuardKeyPair(req);
                    responseJson = JsonSerializer.Serialize(res, json.HostWireGuardKeyPair);
                    break;
                }
                case "host.net.wg.apply":
                {
                    var req = JsonSerializer.Deserialize(payloadJson ?? "{}", json.HostWireGuardApplyRequest)!;
                    var res = await coordinator.ApplyWireGuardAsync(req, cancellationToken);
                    responseJson = JsonSerializer.Serialize(res, json.HostNetApplyResult);
                    break;
                }
                case "host.net.wg.down":
                {
                    var req = JsonSerializer.Deserialize(payloadJson ?? "{}", json.HostWireGuardDownRequest)!;
                    var res = await coordinator.BringDownWireGuardAsync(req, cancellationToken);
                    responseJson = JsonSerializer.Serialize(res, json.HostNetApplyResult);
                    break;
                }
                case "host.net.diagnose":
                {
                    var req = JsonSerializer.Deserialize(payloadJson ?? "{}", json.HostNetDiagnoseRequest)!;
                    var res = await coordinator.DiagnoseAsync(req, cancellationToken);
                    responseJson = JsonSerializer.Serialize(res, json.HostNetDiagnoseResult);
                    break;
                }
                default:
                    throw new HostBridgeException(404, "host_operation_unknown", operation);
            }

            return JsonSerializer.Deserialize(responseJson, resultTypeInfo)!;
        }
    }

    /// <summary>
    /// 记录离线网络沙箱中捕获的单次外部命令名称, 参数列表与标准输入管道文本
    /// </summary>
    /// <param name="Command">外部工具短名称</param>
    /// <param name="Arguments">独立命令行参数数组</param>
    /// <param name="StdinText">经标准输入传入的文本或空值</param>
    private sealed record CapturedNetCommand(
        string Command,
        string[] Arguments,
        string? StdinText);

    /// <summary>
    /// 保存内存沙箱中模拟网络接口的可变链路状态, 地址列表与 WireGuard 内核态快照
    /// </summary>
    private sealed class SimulatedNicState
    {
        /// <summary>
        /// 获取或设置接口名称
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// 获取或设置接口种类标识 (physical, loopback 或 wireguard)
        /// </summary>
        public required string Kind { get; set; }

        /// <summary>
        /// 获取或设置链路是否启用
        /// </summary>
        public bool IsUp { get; set; } = true;

        /// <summary>
        /// 获取或设置接口 MTU
        /// </summary>
        public int Mtu { get; set; } = 1500;

        /// <summary>
        /// 获取或设置接口 MAC 地址
        /// </summary>
        public string MacAddress { get; set; } = "52:54:00:12:34:56";

        /// <summary>
        /// 获取绑定的 IPv4 CIDR 集合
        /// </summary>
        public List<string> Ipv4Cidrs { get; } = [];

        /// <summary>
        /// 获取绑定的 IPv6 CIDR 集合
        /// </summary>
        public List<string> Ipv6Cidrs { get; } = [];

        /// <summary>
        /// 获取或设置 WireGuard 公钥
        /// </summary>
        public string WgPublicKey { get; set; } = string.Empty;

        /// <summary>
        /// 获取或设置 WireGuard 监听 UDP 端口
        /// </summary>
        public int WgListenPort { get; set; }

        /// <summary>
        /// 获取或设置 WireGuard FwMark 十六进制字符串
        /// </summary>
        public string? WgFwMark { get; set; }

        /// <summary>
        /// 获取当前加载的 WireGuard 对端元组列表
        /// </summary>
        public List<(string PublicKey, bool HasPsk, string? Endpoint, string[] AllowedIps, int Keepalive)> WgPeers { get; } = [];
    }

    /// <summary>
    /// 模拟 Linux 宿主机网络配置文件系统, 权限位, iproute2 JSON 输出与 WireGuard 内核转储的内存测试环境
    /// </summary>
    private sealed class InMemoryHostNetworkEnvironment : IHostNetworkEnvironment
    {
        /// <summary>
        /// 保护内存文件表, 路由表与接口表并发读写的同步锁
        /// </summary>
        private readonly object _sync = new();

        /// <summary>
        /// 内存虚拟文件表 (路径 -> 内容与 POSIX 权限位)
        /// </summary>
        private readonly Dictionary<string, (string Content, UnixFileMode Mode)> _files = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存虚拟目录集合
        /// </summary>
        private readonly HashSet<string> _directories = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存符号链接映射表
        /// </summary>
        private readonly Dictionary<string, string> _symlinks = new(StringComparer.Ordinal);

        /// <summary>
        /// 当前模拟环境中已安装可用的外部命令集合
        /// </summary>
        private readonly HashSet<string> _availableCommands = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存模拟网卡字典
        /// </summary>
        private readonly Dictionary<string, SimulatedNicState> _interfaces = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存模拟 IPv4 主路由表默认网关映射 (接口名 -> 网关 IP)
        /// </summary>
        private readonly Dictionary<string, string> _defaultGatewaysV4 = new(StringComparer.Ordinal);

        /// <summary>
        /// 按调用顺序保存的全部外部命令审计队列
        /// </summary>
        private readonly ConcurrentQueue<CapturedNetCommand> _commands = new();

        /// <summary>
        /// 当前是否模拟 NetworkManager 守护进程处于 running 状态
        /// </summary>
        private bool _nmRunning;

        /// <summary>
        /// 获取迄今捕获的全部命令执行记录快照
        /// </summary>
        public IReadOnlyList<CapturedNetCommand> Commands => _commands.ToArray();

        /// <summary>
        /// 构造预置了管理网卡 eth0 与业务网卡 eth1 的指定持久化后端离线测试环境
        /// </summary>
        /// <param name="backend">目标后端标识 (network-manager, systemd-networkd, netplan 或 ifupdown)</param>
        /// <returns>初始化完成的内存网络测试环境</returns>
        public static InMemoryHostNetworkEnvironment CreateWithBackend(string backend)
        {
            var env = new InMemoryHostNetworkEnvironment();
            env._availableCommands.UnionWith(["ip", "wg", "iptables", "ip6tables", "sysctl", "ping", "resolvectl"]);
            env._directories.Add("/sys/class/net");
            env.WriteAllText("/etc/resolv.conf", "nameserver 1.1.1.1\n", UnixFileMode.UserRead | UnixFileMode.UserWrite);

            env.AddSimulatedInterface("lo", kind: "loopback", isUp: true, ipv4Cidrs: ["127.0.0.1/8"]);
            env.AddSimulatedInterface("eth0", kind: "physical", isUp: true, ipv4Cidrs: ["192.168.1.10/24"], mac: "52:54:00:00:00:01");
            env.AddSimulatedInterface("eth1", kind: "physical", isUp: true, ipv4Cidrs: ["10.0.1.10/24"], mac: "52:54:00:00:00:02");
            env._defaultGatewaysV4["eth0"] = "192.168.1.1";

            switch (backend)
            {
                case "network-manager":
                    env._availableCommands.Add("nmcli");
                    env._nmRunning = true;
                    env._directories.Add("/etc/NetworkManager");
                    env._directories.Add("/etc/NetworkManager/system-connections");
                    break;
                case "systemd-networkd":
                    env._availableCommands.Add("networkctl");
                    env._directories.Add("/etc/systemd/network");
                    env.WriteAllText(
                        "/etc/systemd/network/10-eth0.network",
                        "[Match]\nName=eth0\n[Network]\nDHCP=yes\n",
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    break;
                case "netplan":
                    env._availableCommands.Add("netplan");
                    env._directories.Add("/etc/netplan");
                    env.WriteAllText(
                        "/etc/netplan/01-netcfg.yaml",
                        "network:\n  version: 2\n  ethernets:\n    eth0:\n      dhcp4: true\n",
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    break;
                case "ifupdown":
                    env._availableCommands.Add("ifup");
                    env._directories.Add("/etc/network/interfaces.d");
                    env.WriteAllText(
                        "/etc/network/interfaces",
                        "auto lo\niface lo inet loopback\nauto eth0\niface eth0 inet dhcp\n",
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    break;
            }

            return env;
        }

        /// <summary>
        /// 向内存沙箱注册一块模拟网络接口并同步建立对应的 sysfs 目录结构
        /// </summary>
        /// <param name="name">接口名</param>
        /// <param name="kind">接口类型</param>
        /// <param name="isUp">是否启用</param>
        /// <param name="ipv4Cidrs">初始 IPv4 CIDR 数组</param>
        /// <param name="mac">可选 MAC 地址</param>
        public void AddSimulatedInterface(
            string name,
            string kind,
            bool isUp,
            string[] ipv4Cidrs,
            string mac = "52:54:00:aa:bb:cc")
        {
            lock (_sync)
            {
                var nic = new SimulatedNicState
                {
                    Name = name,
                    Kind = kind,
                    IsUp = isUp,
                    MacAddress = kind is "wireguard" or "loopback" ? string.Empty : mac,
                };
                nic.Ipv4Cidrs.AddRange(ipv4Cidrs);
                _interfaces[name] = nic;

                var sysDir = $"/sys/class/net/{name}";
                _directories.Add("/sys/class/net");
                _directories.Add(sysDir);
                if (string.Equals(kind, "physical", StringComparison.Ordinal))
                {
                    _directories.Add($"{sysDir}/device");
                    _symlinks[sysDir] = $"/sys/devices/pci0000:00/0000:00:03.0/net/{name}";
                }
                else
                {
                    _symlinks[sysDir] = $"/sys/devices/virtual/net/{name}";
                }
            }
        }

        /// <summary>
        /// 在测试环境中始终模拟具备 root 特权
        /// </summary>
        /// <returns>恒为 true</returns>
        public bool HasPrivilege() => true;

        /// <summary>
        /// 判断指定网络工具在当前模拟后端中是否可用
        /// </summary>
        /// <param name="commandName">命令短名称</param>
        /// <returns>可用时返回 true</returns>
        public bool CommandExists(string commandName)
        {
            lock (_sync)
            {
                return _availableCommands.Contains(commandName);
            }
        }

        /// <summary>
        /// 判断内存文件表中是否存在指定路径
        /// </summary>
        /// <param name="path">文件绝对路径</param>
        /// <returns>存在时返回 true</returns>
        public bool FileExists(string path)
        {
            lock (_sync)
            {
                return _files.ContainsKey(NormalizePath(path));
            }
        }

        /// <summary>
        /// 判断内存目录集合中是否存在指定目录
        /// </summary>
        /// <param name="path">目录绝对路径</param>
        /// <returns>存在时返回 true</returns>
        public bool DirectoryExists(string path)
        {
            lock (_sync)
            {
                return _directories.Contains(NormalizePath(path));
            }
        }

        /// <summary>
        /// 列出指定父目录下的全部直接子目录完整路径
        /// </summary>
        /// <param name="path">父目录路径</param>
        /// <returns>排序后的子目录数组</returns>
        public string[] GetDirectories(string path)
        {
            var parent = NormalizePath(path);
            var prefix = parent == "/" ? "/" : parent + "/";
            lock (_sync)
            {
                return _directories
                    .Where(d => d.StartsWith(prefix, StringComparison.Ordinal) && !d[prefix.Length..].Contains('/'))
                    .OrderBy(static d => d, StringComparer.Ordinal)
                    .ToArray();
            }
        }

        /// <summary>
        /// 列出指定父目录下匹配简单后缀模式的全部直接文件完整路径
        /// </summary>
        /// <param name="path">父目录路径</param>
        /// <param name="searchPattern">文件名通配模式如 * 或 *.yaml</param>
        /// <returns>排序后的文件路径数组</returns>
        public string[] GetFiles(string path, string searchPattern = "*")
        {
            var parent = NormalizePath(path);
            var prefix = parent == "/" ? "/" : parent + "/";
            var suffix = searchPattern.StartsWith("*.", StringComparison.Ordinal) ? searchPattern[1..] : null;
            lock (_sync)
            {
                return _files.Keys
                    .Where(f => f.StartsWith(prefix, StringComparison.Ordinal) && !f[prefix.Length..].Contains('/'))
                    .Where(f => suffix is null || f.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(static f => f, StringComparer.Ordinal)
                    .ToArray();
            }
        }

        /// <summary>
        /// 读取内存文件的 UTF-8 文本内容
        /// </summary>
        /// <param name="path">文件绝对路径</param>
        /// <returns>文件内容</returns>
        public string ReadAllText(string path)
        {
            lock (_sync)
            {
                var norm = NormalizePath(path);
                if (!_files.TryGetValue(norm, out var entry))
                {
                    throw new FileNotFoundException(norm);
                }

                return entry.Content;
            }
        }

        /// <summary>
        /// 读取内存符号链接的目标路径
        /// </summary>
        /// <param name="path">符号链接路径</param>
        /// <returns>目标路径或 null</returns>
        public string? ReadLinkTarget(string path)
        {
            lock (_sync)
            {
                return _symlinks.GetValueOrDefault(NormalizePath(path));
            }
        }

        /// <summary>
        /// 读取内存文件记录的 POSIX 权限位
        /// </summary>
        /// <param name="path">文件绝对路径</param>
        /// <returns>POSIX 权限位或 null</returns>
        public UnixFileMode? GetFileMode(string path)
        {
            lock (_sync)
            {
                return _files.TryGetValue(NormalizePath(path), out var entry) ? entry.Mode : null;
            }
        }

        /// <summary>
        /// 自动创建父级虚拟目录并在内存中保存文件内容与 POSIX 权限位
        /// </summary>
        /// <param name="path">文件绝对路径</param>
        /// <param name="content">文件文本</param>
        /// <param name="fileMode">可选权限位</param>
        public void WriteAllText(string path, string content, UnixFileMode? fileMode = null)
        {
            var norm = NormalizePath(path);
            lock (_sync)
            {
                EnsureParentDirectoriesLocked(norm);
                var effectiveMode = fileMode ?? (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
                _files[norm] = (content, effectiveMode);
            }
        }

        /// <summary>
        /// 从内存文件表中幂等删除指定文件
        /// </summary>
        /// <param name="path">待删除文件路径</param>
        public void DeleteFile(string path)
        {
            lock (_sync)
            {
                _files.Remove(NormalizePath(path));
            }
        }

        /// <summary>
        /// 拦截并模拟 ip, wg, nmcli, networkctl, netplan, iptables 与 ping 命令的行为与内存状态变更
        /// </summary>
        /// <param name="command">命令名称</param>
        /// <param name="args">参数列表</param>
        /// <param name="stdinText">可选标准输入文本</param>
        /// <param name="timeoutMs">超时毫秒数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>模拟命令执行结果</returns>
        public Task<HostNetworkCommandResult> RunCommandAsync(
            string command,
            IReadOnlyList<string> args,
            string? stdinText = null,
            int timeoutMs = 15000,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var argArray = args.ToArray();
            _commands.Enqueue(new CapturedNetCommand(command, argArray, stdinText));

            lock (_sync)
            {
                if (command == "ip")
                {
                    return Task.FromResult(HandleIpCommandLocked(argArray));
                }

                if (command == "wg")
                {
                    return Task.FromResult(HandleWgCommandLocked(argArray, stdinText));
                }

                if (command == "nmcli")
                {
                    return Task.FromResult(HandleNmcliCommandLocked(argArray));
                }

                if (command == "ping")
                {
                    return Task.FromResult(new HostNetworkCommandResult(
                        0,
                        "PING target 56(84) bytes of data.\n3 packets transmitted, 3 received, 0% packet loss\nrtt min/avg/max/mdev = 0.800/1.250/1.700/0.100 ms\n",
                        string.Empty));
                }

                if (command == "resolvectl")
                {
                    return Task.FromResult(new HostNetworkCommandResult(0, "Global: 1.1.1.1\n", string.Empty));
                }

                return Task.FromResult(new HostNetworkCommandResult(0, string.Empty, string.Empty));
            }
        }

        /// <summary>
        /// 模拟 iproute2 的 JSON 查询与链路, 地址, 路由状态修改
        /// </summary>
        /// <param name="args">ip 命令参数数组</param>
        /// <returns>模拟执行输出</returns>
        private HostNetworkCommandResult HandleIpCommandLocked(string[] args)
        {
            // ip -j -d -s link show
            if (args.Contains("-j") && args.Contains("link") && args.Contains("show"))
            {
                var arr = new JsonArray();
                foreach (var nic in _interfaces.Values.OrderBy(static n => n.Name, StringComparer.Ordinal))
                {
                    var flags = new JsonArray();
                    if (nic.IsUp)
                    {
                        flags.Add((JsonNode?)"UP");
                        flags.Add((JsonNode?)"LOWER_UP");
                    }

                    var obj = new JsonObject
                    {
                        ["ifname"] = nic.Name,
                        ["link_type"] = nic.Kind == "loopback" ? "loopback" : (nic.Kind == "wireguard" ? "none" : "ether"),
                        ["operstate"] = nic.IsUp ? "UP" : "DOWN",
                        ["mtu"] = nic.Mtu,
                        ["address"] = nic.MacAddress,
                        ["flags"] = flags,
                    };
                    if (nic.Kind == "wireguard")
                    {
                        obj["linkinfo"] = new JsonObject { ["info_kind"] = "wireguard" };
                    }

                    arr.Add((JsonNode?)obj);
                }

                return new HostNetworkCommandResult(0, arr.ToJsonString(), string.Empty);
            }

            // ip -j addr show
            if (args.Contains("-j") && args.Contains("addr") && args.Contains("show"))
            {
                var arr = new JsonArray();
                foreach (var nic in _interfaces.Values.OrderBy(static n => n.Name, StringComparer.Ordinal))
                {
                    var addrInfo = new JsonArray();
                    foreach (var v4 in nic.Ipv4Cidrs)
                    {
                        var parts = v4.Split('/');
                        addrInfo.Add((JsonNode?)new JsonObject
                        {
                            ["family"] = "inet",
                            ["local"] = parts[0],
                            ["prefixlen"] = int.Parse(parts[1], CultureInfo.InvariantCulture),
                        });
                    }

                    foreach (var v6 in nic.Ipv6Cidrs)
                    {
                        var parts = v6.Split('/');
                        addrInfo.Add((JsonNode?)new JsonObject
                        {
                            ["family"] = "inet6",
                            ["local"] = parts[0],
                            ["prefixlen"] = int.Parse(parts[1], CultureInfo.InvariantCulture),
                        });
                    }

                    arr.Add((JsonNode?)new JsonObject
                    {
                        ["ifname"] = nic.Name,
                        ["addr_info"] = addrInfo,
                    });
                }

                return new HostNetworkCommandResult(0, arr.ToJsonString(), string.Empty);
            }

            // ip [-6] -j route show ...
            if (args.Contains("-j") && args.Contains("route") && args.Contains("show"))
            {
                var isV6 = args.Contains("-6");
                var arr = new JsonArray();
                if (!isV6)
                {
                    foreach (var (dev, gw) in _defaultGatewaysV4)
                    {
                        if (_interfaces.ContainsKey(dev))
                        {
                            arr.Add((JsonNode?)new JsonObject
                            {
                                ["dst"] = "default",
                                ["gateway"] = gw,
                                ["dev"] = dev,
                                ["protocol"] = "static",
                                ["metric"] = 100,
                                ["scope"] = "global",
                                ["table"] = "main",
                            });
                        }
                    }
                }

                return new HostNetworkCommandResult(0, arr.ToJsonString(), string.Empty);
            }

            // ip link add dev <name> type wireguard
            if (args is ["link", "add", "dev", var addDev, "type", "wireguard"])
            {
                AddSimulatedInterface(addDev, kind: "wireguard", isUp: false, ipv4Cidrs: []);
                return new HostNetworkCommandResult(0, string.Empty, string.Empty);
            }

            // ip link del dev <name>
            if (args is ["link", "del", "dev", var delDev])
            {
                _interfaces.Remove(delDev);
                _directories.Remove($"/sys/class/net/{delDev}");
                _symlinks.Remove($"/sys/class/net/{delDev}");
                _defaultGatewaysV4.Remove(delDev);
                return new HostNetworkCommandResult(0, string.Empty, string.Empty);
            }

            // ip link set dev <name> up/down/mtu
            if (args.Length >= 5 && args[0] == "link" && args[1] == "set" && args[2] == "dev")
            {
                var target = args[3];
                if (_interfaces.TryGetValue(target, out var nic))
                {
                    if (args[4] == "up")
                    {
                        nic.IsUp = true;
                    }
                    else if (args[4] == "down")
                    {
                        nic.IsUp = false;
                    }
                    else if (args[4] == "mtu" && args.Length >= 6 && int.TryParse(args[5], out var mtuVal))
                    {
                        nic.Mtu = mtuVal;
                    }
                }

                return new HostNetworkCommandResult(0, string.Empty, string.Empty);
            }

            // ip addr flush dev <name>
            if (args is ["addr", "flush", "dev", var flushDev])
            {
                if (_interfaces.TryGetValue(flushDev, out var flushNic))
                {
                    flushNic.Ipv4Cidrs.Clear();
                    flushNic.Ipv6Cidrs.Clear();
                }

                return new HostNetworkCommandResult(0, string.Empty, string.Empty);
            }

            // ip [-6] addr replace/del <cidr> dev <name>
            var isAddrV6 = args.Length > 0 && args[0] == "-6";
            var addrOffset = isAddrV6 ? 1 : 0;
            if (args.Length >= addrOffset + 5 && args[addrOffset] == "addr" && args[addrOffset + 3] == "dev")
            {
                var verb = args[addrOffset + 1];
                var cidr = args[addrOffset + 2];
                var dev = args[addrOffset + 4];
                if (_interfaces.TryGetValue(dev, out var nic))
                {
                    var list = isAddrV6 ? nic.Ipv6Cidrs : nic.Ipv4Cidrs;
                    if (verb is "replace" or "add")
                    {
                        if (!list.Contains(cidr, StringComparer.Ordinal))
                        {
                            list.Add(cidr);
                        }
                    }
                    else if (verb == "del")
                    {
                        list.Remove(cidr);
                    }
                }

                return new HostNetworkCommandResult(0, string.Empty, string.Empty);
            }

            // ip route replace default via <gw> dev <name>
            if (args is ["route", "replace", "default", "via", var gwIp, "dev", var gwDev])
            {
                _defaultGatewaysV4[gwDev] = gwIp;
                return new HostNetworkCommandResult(0, string.Empty, string.Empty);
            }

            return new HostNetworkCommandResult(0, string.Empty, string.Empty);
        }

        /// <summary>
        /// 模拟 wg show all dump 与 wg syncconf / setconf 标准输入配置解析
        /// </summary>
        /// <param name="args">wg 命令参数数组</param>
        /// <param name="stdinText">标准输入中的 wg 配置文本</param>
        /// <returns>模拟执行输出</returns>
        private HostNetworkCommandResult HandleWgCommandLocked(string[] args, string? stdinText)
        {
            if (args is ["show", "all", "dump"])
            {
                var sb = new StringBuilder();
                foreach (var nic in _interfaces.Values.Where(static n => n.Kind == "wireguard"))
                {
                    var fw = string.IsNullOrEmpty(nic.WgFwMark) ? "off" : nic.WgFwMark;
                    var pub = string.IsNullOrEmpty(nic.WgPublicKey) ? "(none)" : nic.WgPublicKey;
                    sb.Append(nic.Name).Append('\t')
                        .Append("(redacted)").Append('\t')
                        .Append(pub).Append('\t')
                        .Append(nic.WgListenPort.ToString(CultureInfo.InvariantCulture)).Append('\t')
                        .Append(fw).Append('\n');

                    foreach (var p in nic.WgPeers)
                    {
                        var pskCol = p.HasPsk ? "REDACTED_PSK" : "(none)";
                        var epCol = string.IsNullOrEmpty(p.Endpoint) ? "(none)" : p.Endpoint;
                        var allowedCol = p.AllowedIps.Length == 0 ? "(none)" : string.Join(',', p.AllowedIps);
                        var kaCol = p.Keepalive > 0 ? p.Keepalive.ToString(CultureInfo.InvariantCulture) : "off";
                        sb.Append(nic.Name).Append('\t')
                            .Append(p.PublicKey).Append('\t')
                            .Append(pskCol).Append('\t')
                            .Append(epCol).Append('\t')
                            .Append(allowedCol).Append('\t')
                            .Append("1700000000\t1024\t2048\t")
                            .Append(kaCol).Append('\n');
                    }
                }

                return new HostNetworkCommandResult(0, sb.ToString(), string.Empty);
            }

            if (args.Length >= 3 && args[0] is "syncconf" or "setconf" && !string.IsNullOrWhiteSpace(stdinText))
            {
                var ifaceName = args[1];
                if (_interfaces.TryGetValue(ifaceName, out var nic) && nic.Kind == "wireguard")
                {
                    ParseWgConfIntoNic(nic, stdinText);
                }

                return new HostNetworkCommandResult(0, string.Empty, string.Empty);
            }

            return new HostNetworkCommandResult(0, string.Empty, string.Empty);
        }

        /// <summary>
        /// 解析通过标准输入传入的 wg syncconf 文本并更新模拟内核态公钥, 监听端口, FwMark 与对端列表
        /// </summary>
        /// <param name="nic">目标模拟 WireGuard 接口</param>
        /// <param name="confText">wg 配置文本</param>
        private static void ParseWgConfIntoNic(SimulatedNicState nic, string confText)
        {
            nic.WgPeers.Clear();
            nic.WgFwMark = null;
            var inPeer = false;
            string? curPub = null;
            var curHasPsk = false;
            string? curEndpoint = null;
            string[] curAllowed = [];
            var curKeepalive = 0;

            void FlushPeer()
            {
                if (inPeer && !string.IsNullOrEmpty(curPub))
                {
                    nic.WgPeers.Add((curPub, curHasPsk, curEndpoint, curAllowed, curKeepalive));
                }

                curPub = null;
                curHasPsk = false;
                curEndpoint = null;
                curAllowed = [];
                curKeepalive = 0;
            }

            foreach (var rawLine in confText.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;
                }

                if (string.Equals(line, "[Interface]", StringComparison.OrdinalIgnoreCase))
                {
                    FlushPeer();
                    inPeer = false;
                    continue;
                }

                if (string.Equals(line, "[Peer]", StringComparison.OrdinalIgnoreCase))
                {
                    FlushPeer();
                    inPeer = true;
                    continue;
                }

                var eq = line.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0)
                {
                    continue;
                }

                var key = line[..eq].Trim();
                var val = line[(eq + 1)..].Trim();
                if (!inPeer)
                {
                    if (string.Equals(key, "PrivateKey", StringComparison.OrdinalIgnoreCase))
                    {
                        nic.WgPublicKey = WireGuardCrypto.DerivePublicKey(val);
                    }
                    else if (string.Equals(key, "ListenPort", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out var lp))
                    {
                        nic.WgListenPort = lp;
                    }
                    else if (string.Equals(key, "FwMark", StringComparison.OrdinalIgnoreCase))
                    {
                        nic.WgFwMark = val;
                    }
                }
                else
                {
                    if (string.Equals(key, "PublicKey", StringComparison.OrdinalIgnoreCase))
                    {
                        curPub = val;
                    }
                    else if (string.Equals(key, "PresharedKey", StringComparison.OrdinalIgnoreCase))
                    {
                        curHasPsk = !string.IsNullOrEmpty(val);
                    }
                    else if (string.Equals(key, "Endpoint", StringComparison.OrdinalIgnoreCase))
                    {
                        curEndpoint = val;
                    }
                    else if (string.Equals(key, "AllowedIPs", StringComparison.OrdinalIgnoreCase))
                    {
                        curAllowed = val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    }
                    else if (string.Equals(key, "PersistentKeepalive", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out var ka))
                    {
                        curKeepalive = ka;
                    }
                }
            }

            FlushPeer();
        }

        /// <summary>
        /// 模拟 nmcli 守护进程状态查询与连接档案列表输出
        /// </summary>
        /// <param name="args">nmcli 命令参数</param>
        /// <returns>模拟输出</returns>
        private HostNetworkCommandResult HandleNmcliCommandLocked(string[] args)
        {
            if (args.Contains("general") && args.Contains("RUNNING"))
            {
                return new HostNetworkCommandResult(0, _nmRunning ? "running\n" : "stopped\n", string.Empty);
            }

            if (args.Contains("device") && args.Contains("status"))
            {
                return new HostNetworkCommandResult(
                    0,
                    "eth0:connected:Wired connection 1\neth1:connected:Wired connection 2\n",
                    string.Empty);
            }

            if (args.Contains("connection") && args.Contains("show"))
            {
                return new HostNetworkCommandResult(
                    0,
                    "Wired connection 1:11111111-1111-1111-1111-111111111111:eth0\nWired connection 2:22222222-2222-2222-2222-222222222222:eth1\n",
                    string.Empty);
            }

            return new HostNetworkCommandResult(0, string.Empty, string.Empty);
        }

        /// <summary>
        /// 规范化虚拟文件系统中的绝对路径并消除尾部多余斜杠
        /// </summary>
        /// <param name="path">输入路径</param>
        /// <returns>规范化路径</returns>
        private static string NormalizePath(string path)
        {
            var trimmed = path.Trim().Replace('\\', '/');
            if (trimmed.Length > 1)
            {
                trimmed = trimmed.TrimEnd('/');
            }

            return trimmed;
        }

        /// <summary>
        /// 在虚拟目录集合中递归登记目标文件的全部祖先目录
        /// </summary>
        /// <param name="normalizedFilePath">规范化文件路径</param>
        private void EnsureParentDirectoriesLocked(string normalizedFilePath)
        {
            var idx = normalizedFilePath.LastIndexOf('/');
            while (idx > 0)
            {
                var dir = normalizedFilePath[..idx];
                _directories.Add(dir);
                idx = dir.LastIndexOf('/');
            }

            _directories.Add("/");
        }
    }
}
