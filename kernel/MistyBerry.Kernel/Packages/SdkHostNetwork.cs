using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.HostBridge.Network;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Core;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 在内核 SDK 本地套接字上暴露受 host.network 能力, 零隐式身份与短时 Sudo 约束的宿主机网卡与 WireGuard 受控网关
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 保护全部宿主机网卡管理, 路由诊断与 WireGuard 虚拟组网 SDK 端点的能力标识
    /// </summary>
    internal const string HostNetworkCapability = "host.network";

    /// <summary>
    /// 挂载 /sdk/v1/host/net/* 宿主机物理网卡配置, 防失联回滚, WireGuard 组网与系统包恢复路由
    /// </summary>
    /// <param name="routes">受应用实例令牌保护的 SDK v1 路由组</param>
    private void MapHostNetworkSdk(RouteGroupBuilder routes)
    {
        routes.MapGet("/host/net/snapshot", Handle(HostNetworkCapability, GetHostNetworkSnapshotSdkAsync));
        routes.MapPost("/host/net/keygen", Handle(HostNetworkCapability, GenerateHostWireGuardKeyPairSdkAsync));
        routes.MapPost("/host/net/nic/apply", Handle(HostNetworkCapability, ApplyHostNicSdkAsync));
        routes.MapPost("/host/net/wg/apply", Handle(HostNetworkCapability, ApplyHostWireGuardSdkAsync));
        routes.MapPost("/host/net/wg/down", Handle(HostNetworkCapability, BringDownHostWireGuardSdkAsync));
        routes.MapPost("/host/net/rollback/confirm", Handle(HostNetworkCapability, ConfirmHostNetworkRollbackSdkAsync));
        routes.MapPost("/host/net/rollback/revert", Handle(HostNetworkCapability, RevertHostNetworkRollbackSdkAsync));
        routes.MapPost("/host/net/diagnose", Handle(HostNetworkCapability, DiagnoseHostNetworkSdkAsync));
        routes.MapPost("/host/net/reconcile", Handle(HostNetworkCapability, ReconcileHostWireGuardSdkAsync));
    }

    /// <summary>
    /// 采样宿主机实时网卡, 路由表, DNS 与挂起回滚状态, 仅放行有效在途调用方或受保护系统包
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="identity">经实例令牌认证的应用身份</param>
    /// <returns>宿主机完整网络快照 JSON 响应或 403 拒绝响应</returns>
    private async Task<IResult> GetHostNetworkSnapshotSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var headers = ctx.Request.Headers;
        var hasExplicitIdentityHeader = headers.ContainsKey(MistyBerryAppHost.HeaderTraceId) ||
            headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken);
        var caller = supervisor.ResolveCaller(identity.AppId, headers);
        if (caller is null && (hasExplicitIdentityHeader || !SystemPackageWhitelist.IsSystemPackage(identity.AppId)))
        {
            return HostNetworkError(
                ctx,
                403,
                "caller_required",
                "需要有效的在途认证用户上下文",
                "An active authenticated caller context is required");
        }

        var clientIp = ctx.Request.Query["clientIp"].ToString();
        HostNetSnapshotQuery? query = string.IsNullOrWhiteSpace(clientIp)
            ? null
            : new HostNetSnapshotQuery(ClientIp: clientIp.Trim());

        try
        {
            var snapshot = await ResolveHostNetworkBridge().GetNetworkSnapshotAsync(query, ctx.RequestAborted)
                .ConfigureAwait(false);
            return Results.Json(snapshot, HostNetworkSdkJsonContext.Default.HostNetSnapshot);
        }
        catch (HostBridgeException ex)
        {
            return MapHostNetworkBridgeException(ctx, ex);
        }
    }

    /// <summary>
    /// 强制核验在途管理员与 Sudo 短时提权后请求生成或推导 WireGuard X25519 密钥对
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="identity">经实例令牌认证的应用身份</param>
    /// <returns>生成的 X25519 密钥对与预共享密钥响应, 未提权时返回 403</returns>
    private async Task<IResult> GenerateHostWireGuardKeyPairSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        if (!TryRequireInFlightAdminSudo(ctx, identity.AppId, out var caller))
        {
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.wg.keygen",
                identity.AppId,
                caller,
                identity.AppId,
                "denied",
                "sudo_elevation_required",
                ct).ConfigureAwait(false);
            return Error(ctx, 403, "sudo_elevation_required");
        }

        var input = await ReadOptionalHostNetworkBodyAsync(
                ctx,
                HostNetworkSdkJsonContext.Default.HostWireGuardKeygenRequest)
            .ConfigureAwait(false) ?? new HostWireGuardKeygenRequest();

        try
        {
            var keyPair = await ResolveHostNetworkBridge().GenerateWireGuardKeyPairAsync(input, ct).ConfigureAwait(false);
            return Results.Json(keyPair, HostNetworkSdkJsonContext.Default.HostWireGuardKeyPair);
        }
        catch (HostBridgeException ex)
        {
            return MapHostNetworkBridgeException(ctx, ex);
        }
    }

    /// <summary>
    /// 强制核验在途管理员与 Sudo 提权后应用宿主机物理网卡持久化配置并写入防篡改审计记录
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="identity">经实例令牌认证的应用身份</param>
    /// <returns>应用后的网络快照与可选 30 秒回滚令牌响应</returns>
    private async Task<IResult> ApplyHostNicSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        if (!TryRequireInFlightAdminSudo(ctx, identity.AppId, out var caller))
        {
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.nic.apply",
                identity.AppId,
                caller,
                identity.AppId,
                "denied",
                "sudo_elevation_required",
                ct).ConfigureAwait(false);
            return Error(ctx, 403, "sudo_elevation_required");
        }

        var input = await Input(ctx, HostNetworkSdkJsonContext.Default.HostNetNicApplyRequest).ConfigureAwait(false);
        var targetIface = string.IsNullOrWhiteSpace(input.InterfaceName) ? "unknown" : input.InterfaceName.Trim();
        var auditDetail = $"up={input.IsUp};ipv4={input.Ipv4Mode};ipv6={input.Ipv6Mode};confirm={input.RequireConfirm}";

        try
        {
            var result = await ResolveHostNetworkBridge(timeoutSeconds: 45).ApplyNicAsync(input, ct).ConfigureAwait(false);
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.nic.apply",
                identity.AppId,
                caller,
                targetIface,
                "success",
                auditDetail,
                ct).ConfigureAwait(false);
            return Results.Json(result, HostNetworkSdkJsonContext.Default.HostNetApplyResult);
        }
        catch (HostBridgeException ex)
        {
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.nic.apply",
                identity.AppId,
                caller,
                targetIface,
                "failed",
                $"{ex.ErrorCode}:{auditDetail}",
                ct).ConfigureAwait(false);
            return MapHostNetworkBridgeException(ctx, ex);
        }
    }

    /// <summary>
    /// 强制核验在途管理员与 Sudo 提权后创建或热同步 WireGuard 虚拟网卡并记录脱敏审计日志
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="identity">经实例令牌认证的应用身份</param>
    /// <returns>同步后的宿主机网络快照与可选回滚令牌响应</returns>
    private async Task<IResult> ApplyHostWireGuardSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        if (!TryRequireInFlightAdminSudo(ctx, identity.AppId, out var caller))
        {
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.wg.apply",
                identity.AppId,
                caller,
                identity.AppId,
                "denied",
                "sudo_elevation_required",
                ct).ConfigureAwait(false);
            return Error(ctx, 403, "sudo_elevation_required");
        }

        var input = await Input(ctx, HostNetworkSdkJsonContext.Default.HostWireGuardApplyRequest).ConfigureAwait(false);
        var targetIface = string.IsNullOrWhiteSpace(input.InterfaceName) ? "wg" : input.InterfaceName.Trim();
        var peerCount = input.Peers?.Length ?? 0;
        var auditDetail =
            $"peers={peerCount};nat={input.EnableNatMasquerade};lanFwd={input.AllowLanForwarding};table={input.TableMode};confirm={input.RequireConfirm}";

        try
        {
            var result = await ResolveHostNetworkBridge(timeoutSeconds: 45).ApplyWireGuardAsync(input, ct).ConfigureAwait(false);
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.wg.apply",
                identity.AppId,
                caller,
                targetIface,
                "success",
                auditDetail,
                ct).ConfigureAwait(false);
            return Results.Json(result, HostNetworkSdkJsonContext.Default.HostNetApplyResult);
        }
        catch (HostBridgeException ex)
        {
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.wg.apply",
                identity.AppId,
                caller,
                targetIface,
                "failed",
                $"{ex.ErrorCode}:{auditDetail}",
                ct).ConfigureAwait(false);
            return MapHostNetworkBridgeException(ctx, ex);
        }
    }

    /// <summary>
    /// 强制核验在途管理员与 Sudo 提权后拆除指定 WireGuard 虚拟网卡及其专属策略路由和防火墙规则
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="identity">经实例令牌认证的应用身份</param>
    /// <returns>拆除完成后的宿主机网络快照响应</returns>
    private async Task<IResult> BringDownHostWireGuardSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        if (!TryRequireInFlightAdminSudo(ctx, identity.AppId, out var caller))
        {
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.wg.down",
                identity.AppId,
                caller,
                identity.AppId,
                "denied",
                "sudo_elevation_required",
                ct).ConfigureAwait(false);
            return Error(ctx, 403, "sudo_elevation_required");
        }

        var input = await Input(ctx, HostNetworkSdkJsonContext.Default.HostWireGuardDownRequest).ConfigureAwait(false);
        var targetIface = string.IsNullOrWhiteSpace(input.InterfaceName) ? "wg" : input.InterfaceName.Trim();

        try
        {
            var result = await ResolveHostNetworkBridge().BringDownWireGuardAsync(input, ct).ConfigureAwait(false);
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.wg.down",
                identity.AppId,
                caller,
                targetIface,
                "success",
                "wireguard_interface_removed",
                ct).ConfigureAwait(false);
            return Results.Json(result, HostNetworkSdkJsonContext.Default.HostNetApplyResult);
        }
        catch (HostBridgeException ex)
        {
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.wg.down",
                identity.AppId,
                caller,
                targetIface,
                "failed",
                ex.ErrorCode,
                ct).ConfigureAwait(false);
            return MapHostNetworkBridgeException(ctx, ex);
        }
    }

    /// <summary>
    /// 强制核验在途管理员身份后确认保留当前 30 秒倒计时窗口内的网络配置变更
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="identity">经实例令牌认证的应用身份</param>
    /// <returns>确认保留后的最新宿主机网络快照响应</returns>
    private async Task<IResult> ConfirmHostNetworkRollbackSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var caller = ResolveInFlightCaller(ctx, identity.AppId);
        if (caller is not { IsAdmin: true })
        {
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.rollback.confirm",
                identity.AppId,
                caller,
                identity.AppId,
                "denied",
                "admin_required",
                ct).ConfigureAwait(false);
            return HostNetworkError(
                ctx,
                403,
                "admin_required",
                "需要有效的在途管理员会话",
                "An active administrator session is required");
        }

        var input = await Input(ctx, HostNetworkSdkJsonContext.Default.HostNetRollbackTokenPayload).ConfigureAwait(false);
        try
        {
            var result = await ResolveHostNetworkBridge().ConfirmNetworkRollbackAsync(input, ct).ConfigureAwait(false);
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.rollback.confirm",
                identity.AppId,
                caller,
                "pending_rollback",
                "success",
                "network_change_confirmed",
                ct).ConfigureAwait(false);
            return Results.Json(result, HostNetworkSdkJsonContext.Default.HostNetApplyResult);
        }
        catch (HostBridgeException ex)
        {
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.rollback.confirm",
                identity.AppId,
                caller,
                "pending_rollback",
                "failed",
                ex.ErrorCode,
                ct).ConfigureAwait(false);
            return MapHostNetworkBridgeException(ctx, ex);
        }
    }

    /// <summary>
    /// 强制核验在途管理员身份后立即回滚挂起的网络配置变更并恢复持久化文件与运行时状态
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="identity">经实例令牌认证的应用身份</param>
    /// <returns>回滚完成后的最新宿主机网络快照响应</returns>
    private async Task<IResult> RevertHostNetworkRollbackSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var caller = ResolveInFlightCaller(ctx, identity.AppId);
        if (caller is not { IsAdmin: true })
        {
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.rollback.revert",
                identity.AppId,
                caller,
                identity.AppId,
                "denied",
                "admin_required",
                ct).ConfigureAwait(false);
            return HostNetworkError(
                ctx,
                403,
                "admin_required",
                "需要有效的在途管理员会话",
                "An active administrator session is required");
        }

        var input = await ReadOptionalHostNetworkBodyAsync(
                ctx,
                HostNetworkSdkJsonContext.Default.HostNetRollbackTokenPayload)
            .ConfigureAwait(false) ?? new HostNetRollbackTokenPayload();

        try
        {
            var result = await ResolveHostNetworkBridge(timeoutSeconds: 45).RevertNetworkRollbackAsync(input, ct).ConfigureAwait(false);
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.rollback.revert",
                identity.AppId,
                caller,
                "pending_rollback",
                "success",
                "network_change_reverted",
                ct).ConfigureAwait(false);
            return Results.Json(result, HostNetworkSdkJsonContext.Default.HostNetApplyResult);
        }
        catch (HostBridgeException ex)
        {
            await RecordHostNetworkAuditAsync(
                "sdk",
                "host.net.rollback.revert",
                identity.AppId,
                caller,
                "pending_rollback",
                "failed",
                ex.ErrorCode,
                ct).ConfigureAwait(false);
            return MapHostNetworkBridgeException(ctx, ex);
        }
    }

    /// <summary>
    /// 强制核验有效在途调用方身份后转发受控 ICMP Ping 或 TCP 端口连通测速请求
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="identity">经实例令牌认证的应用身份</param>
    /// <returns>连通性诊断输出与延迟结果响应</returns>
    private async Task<IResult> DiagnoseHostNetworkSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var caller = ResolveInFlightCaller(ctx, identity.AppId);
        if (caller is null)
        {
            return HostNetworkError(
                ctx,
                403,
                "caller_required",
                "需要有效的在途认证用户上下文",
                "An active authenticated caller context is required");
        }

        var input = await Input(ctx, HostNetworkSdkJsonContext.Default.HostNetDiagnoseRequest).ConfigureAwait(false);
        var timeoutSec = Math.Clamp(input.TimeoutSeconds, 1, 15);
        try
        {
            var result = await ResolveHostNetworkBridge(timeoutSeconds: timeoutSec + 10)
                .DiagnoseNetworkAsync(input, ctx.RequestAborted)
                .ConfigureAwait(false);
            return Results.Json(result, HostNetworkSdkJsonContext.Default.HostNetDiagnoseResult);
        }
        catch (HostBridgeException ex)
        {
            return MapHostNetworkBridgeException(ctx, ex);
        }
    }

    /// <summary>
    /// 供受保护系统软件包在开机或守护进程重启后以无确认模式幂等恢复 WireGuard 虚拟网卡状态并写入系统审计
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="identity">经实例令牌认证的应用身份</param>
    /// <returns>对账恢复计数与最新网络快照响应, 非系统包调用时返回 403</returns>
    private async Task<IResult> ReconcileHostWireGuardSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        if (!SystemPackageWhitelist.IsSystemPackage(identity.AppId))
        {
            await auditStore.RecordAsync(
                "system",
                "host.net.reconcile",
                $"app:{identity.AppId}",
                null,
                identity.AppId,
                "denied",
                "system_package_only",
                "unix",
                ct: ct).ConfigureAwait(false);
            return HostNetworkError(
                ctx,
                403,
                "system_package_only",
                "该状态恢复端点仅限受保护系统软件包调用",
                "This reconciliation endpoint is restricted to protected system packages");
        }

        var input = await Input(ctx, HostNetworkSdkJsonContext.Default.HostWireGuardReconcileRequest).ConfigureAwait(false);
        var upSpecs = input.UpInterfaces ?? [];
        var upNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spec in upSpecs)
        {
            if (spec is null || string.IsNullOrWhiteSpace(spec.InterfaceName) || string.IsNullOrWhiteSpace(spec.PrivateKey))
            {
                return Error(ctx, 400, "invalid_request");
            }

            upNames.Add(spec.InterfaceName.Trim());
        }

        var downNames = new List<string>();
        var seenDown = new HashSet<string>(StringComparer.Ordinal);
        if (input.DownInterfaceNames is not null)
        {
            foreach (var rawName in input.DownInterfaceNames)
            {
                if (string.IsNullOrWhiteSpace(rawName))
                {
                    continue;
                }

                var trimmed = rawName.Trim();
                if (!upNames.Contains(trimmed) && seenDown.Add(trimmed))
                {
                    downNames.Add(trimmed);
                }
            }
        }

        var bridge = ResolveHostNetworkBridge(timeoutSeconds: 60);
        HostNetSnapshot? latestSnapshot = null;
        var appliedCount = 0;
        var removedCount = 0;

        try
        {
            foreach (var downName in downNames)
            {
                var downResult = await bridge.BringDownWireGuardAsync(new HostWireGuardDownRequest(downName), ct)
                    .ConfigureAwait(false);
                latestSnapshot = downResult.Snapshot;
                removedCount++;
            }

            foreach (var upSpec in upSpecs)
            {
                var forcedNoConfirm = upSpec with
                {
                    InterfaceName = upSpec.InterfaceName.Trim(),
                    RequireConfirm = false,
                };
                var upResult = await bridge.ApplyWireGuardAsync(forcedNoConfirm, ct).ConfigureAwait(false);
                latestSnapshot = upResult.Snapshot;
                appliedCount++;
            }

            latestSnapshot ??= await bridge.GetNetworkSnapshotAsync(query: null, ct).ConfigureAwait(false);

            await auditStore.RecordAsync(
                "system",
                "host.net.reconcile",
                $"app:{identity.AppId}",
                null,
                identity.AppId,
                "success",
                $"up={appliedCount};down={removedCount}",
                "unix",
                ct: ct).ConfigureAwait(false);

            return Results.Json(
                new HostWireGuardReconcileResponse(appliedCount, removedCount, latestSnapshot),
                HostNetworkSdkJsonContext.Default.HostWireGuardReconcileResponse);
        }
        catch (HostBridgeException ex)
        {
            await auditStore.RecordAsync(
                "system",
                "host.net.reconcile",
                $"app:{identity.AppId}",
                null,
                identity.AppId,
                "failed",
                $"{ex.ErrorCode};up={appliedCount};down={removedCount}",
                "unix",
                ct: ct).ConfigureAwait(false);
            return MapHostNetworkBridgeException(ctx, ex);
        }
    }

    /// <summary>
    /// 严格按在途单次请求链路解析交互式调用方身份, 拒绝隐式身份回退与受托后台任务令牌
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="appId">经实例令牌认证的应用标识</param>
    /// <returns>有效在途调用方身份, 缺失或含后台委托头时返回 null</returns>
    private MistyBerryCallerIdentity? ResolveInFlightCaller(HttpContext ctx, string appId)
    {
        var headers = ctx.Request.Headers;
        if (headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken))
        {
            return null;
        }

        var trace = headers[MistyBerryAppHost.HeaderTraceId];
        if (trace.Count != 1 || string.IsNullOrWhiteSpace(trace[0]))
        {
            return null;
        }

        return supervisor.Caller(appId, trace[0]);
    }

    /// <summary>
    /// 核验当前请求具备有效的在途管理员身份且处于 Sudo 短时提权激活窗口内
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="appId">经实例令牌认证的应用标识</param>
    /// <param name="caller">输出解析到的在途调用方身份以便审计记录关联账号</param>
    /// <returns>同时满足在途认证, 管理员权限与 SudoActive 时返回 true</returns>
    private bool TryRequireInFlightAdminSudo(
        HttpContext ctx,
        string appId,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MistyBerryCallerIdentity? caller)
    {
        caller = ResolveInFlightCaller(ctx, appId);
        return caller is { IsAdmin: true, SudoActive: true };
    }

    /// <summary>
    /// 解析用于宿主机网络管理原语调用的桥接客户端实例, 保留单测注入桥接并为真实套接字设置匹配超时
    /// </summary>
    /// <param name="timeoutSeconds">套接字单次 RPC 超时秒数</param>
    /// <returns>可用的宿主机桥接客户端</returns>
    private IMistyBerryHostBridge ResolveHostNetworkBridge(int timeoutSeconds = 35)
    {
        if (agent is not null and not UnixSocketHostClient)
        {
            return agent;
        }

        var authToken = (agent as UnixSocketHostClient)?.AuthToken;
        return new UnixSocketHostClient(options.HostAgentSocketPath, TimeSpan.FromSeconds(timeoutSeconds), authToken);
    }

    /// <summary>
    /// 读取可选的 JSON 请求体并在空流或纯空白请求体时安全返回空值而非抛出反序列化异常
    /// </summary>
    /// <typeparam name="T">目标契约引用类型</typeparam>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="typeInfo">源生成 JSON 类型元数据</param>
    /// <returns>反序列化得到的对象或 null</returns>
    private static async Task<T?> ReadOptionalHostNetworkBodyAsync<T>(HttpContext ctx, JsonTypeInfo<T> typeInfo)
        where T : class
    {
        if (ctx.Request.ContentLength == 0)
        {
            return null;
        }

        using var ms = new MemoryStream();
        await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted).ConfigureAwait(false);
        if (ms.Length == 0)
        {
            return null;
        }

        var span = ms.GetBuffer().AsSpan(0, (int)ms.Length);
        var hasNonWhitespace = false;
        foreach (var b in span)
        {
            if (b is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
            {
                hasNonWhitespace = true;
                break;
            }
        }

        if (!hasNonWhitespace)
        {
            return null;
        }

        ms.Position = 0;
        return await JsonSerializer.DeserializeAsync(ms, typeInfo, ctx.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>
    /// 向按月分片防篡改审计库写入宿主机网络受控网关调用日志, 绝不记录任何密钥字段
    /// </summary>
    /// <param name="category">审计分类</param>
    /// <param name="action">动作名称</param>
    /// <param name="appId">调用应用标识</param>
    /// <param name="caller">可选在途调用方身份</param>
    /// <param name="target">操作目标网卡或应用标识</param>
    /// <param name="outcome">执行结果 (success, failed 或 denied)</param>
    /// <param name="detail">已脱敏的结构化摘要明细</param>
    /// <param name="ct">异步取消令牌</param>
    /// <returns>异步审计写入任务</returns>
    private Task RecordHostNetworkAuditAsync(
        string category,
        string action,
        string appId,
        MistyBerryCallerIdentity? caller,
        string target,
        string outcome,
        string detail,
        CancellationToken ct)
    {
        var actorName = caller is not null ? $"{caller.Username} ({appId})" : $"app:{appId}";
        var accountId = caller is { AccountId: > 0 } ? (long?)caller.AccountId : null;
        return auditStore.RecordAsync(
            category,
            action,
            actorName,
            accountId,
            target,
            outcome,
            detail,
            "unix",
            ct: ct);
    }

    /// <summary>
    /// 按请求语言偏好构造宿主机网络 SDK 端点的结构化双语错误响应
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="status">HTTP 状态码</param>
    /// <param name="code">稳定机器错误码</param>
    /// <param name="zhMessage">简体中文错误说明</param>
    /// <param name="enMessage">英文错误说明</param>
    /// <returns>JSON 错误响应结果</returns>
    private static IResult HostNetworkError(
        HttpContext ctx,
        int status,
        string code,
        string zhMessage,
        string enMessage)
    {
        var message = KernelLocalizer.Locale(ctx) == "en-US" ? enMessage : zhMessage;
        return Results.Json(
            new MistyBerrySdkErrorResponse(code, message),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse,
            statusCode: status);
    }

    /// <summary>
    /// 将底层 HostBridgeException 转换为保留精确状态码, 业务错误码与中英双语提示的 SDK 错误响应
    /// </summary>
    /// <param name="ctx">当前 SDK HTTP 请求上下文</param>
    /// <param name="ex">宿主机桥接异常</param>
    /// <returns>结构化 JSON 错误响应</returns>
    private static IResult MapHostNetworkBridgeException(HttpContext ctx, HostBridgeException ex)
    {
        var status = ex.StatusCode is >= 400 and <= 599 ? ex.StatusCode : 502;
        var isEnglish = KernelLocalizer.Locale(ctx) == "en-US";
        string message;
        if (!isEnglish && !string.IsNullOrWhiteSpace(ex.Message))
        {
            message = ex.Message;
        }
        else
        {
            message = ex.ErrorCode switch
            {
                "network_anti_lockout_blocked" => isEnglish
                    ? "Operation blocked by anti-lockout protection to prevent losing management access"
                    : "防失联保护已拦截该操作, 禁止关闭或切断当前唯一管理网卡",
                "interface_not_found" => isEnglish
                    ? "Target network interface was not found on host"
                    : "宿主机不存在目标网络接口",
                "interface_not_wireguard" => isEnglish
                    ? "Target interface already exists and is not a WireGuard virtual interface"
                    : "目标接口已存在且并非 WireGuard 虚拟网卡, 严禁覆盖",
                "network_pending_rollback_active" => isEnglish
                    ? "Another network change is awaiting confirmation; confirm or revert it first"
                    : "当前已有待确认的网络变更, 请先确认保留或回滚",
                "network_no_pending_rollback" => isEnglish
                    ? "No pending network rollback session is active"
                    : "当前没有待确认的网络变更或已超时自动回滚",
                "network_rollback_token_required" or "network_rollback_token_mismatch" => isEnglish
                    ? "Invalid or mismatched network rollback confirmation token"
                    : "网络回滚确认令牌无效或不匹配",
                "invalid_wireguard_private_key" => isEnglish
                    ? "Invalid WireGuard private key; expected a 32-byte Base64 key"
                    : "WireGuard 私钥格式无效, 必须为 32 字节 Base64 字符串",
                "host_agent_required" or "host_bridge_unavailable" => isEnglish
                    ? "Privileged MistyBerry HostAgent connection is required for host network changes"
                    : "修改宿主机网络配置需要连接特权守护进程 MistyBerry.HostAgent",
                _ => isEnglish
                    ? "Host network operation failed: " + ex.ErrorCode
                    : (string.IsNullOrWhiteSpace(ex.Message) ? "宿主机网络操作失败" : ex.Message),
            };
        }

        return Results.Json(
            new MistyBerrySdkErrorResponse(ex.ErrorCode, message),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse,
            statusCode: status);
    }
}
