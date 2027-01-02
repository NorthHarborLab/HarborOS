using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 描述应用请求准备瞬态隔离服务单元专属 IPC 桥接目录的输入载荷
/// </summary>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
public sealed record SdkIsolatedUnitPrepareBridgeRequest(
    string UnitId);

/// <summary>
/// 描述瞬态隔离服务单元专属 IPC 桥接目录准备完成的响应载荷
/// </summary>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
/// <param name="BridgeHostPath">宿主机侧专属桥接目录绝对路径</param>
/// <param name="SandboxMountPath">隔离单元内挂载的读写桥接路径</param>
/// <param name="ReadOnlyMountPath">隔离单元内挂载的只读资源路径</param>
public sealed record SdkIsolatedUnitBridgeResponse(
    string UnitId,
    string BridgeHostPath,
    string SandboxMountPath,
    string ReadOnlyMountPath);

/// <summary>
/// 描述应用请求启动受命名空间与 cgroup v2 约束的瞬态隔离服务单元规格
/// </summary>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
/// <param name="Executable">隔离命名空间内待启动的可执行文件绝对路径</param>
/// <param name="Arguments">传递给可执行文件的参数数组</param>
/// <param name="BridgeSubdir">可选绑定到 /sandbox 的桥接子目录相对路径</param>
/// <param name="ReadOnlyBindSource">可选严格位于当前应用 private_server_dir 内的只读绑定源路径</param>
/// <param name="Environment">可选注入隔离单元的白名单安全环境变量表</param>
/// <param name="PrivateNetwork">是否启用空网络命名空间隔离</param>
/// <param name="AllowInnerUserNamespaceSandbox">是否省略 NoNewPrivileges 以保留内层原生 UserNS 沙箱</param>
/// <param name="PrivateShmSizeMb">私有 /dev/shm 容量兆字节数</param>
/// <param name="MemoryHighMb">cgroup v2 MemoryHigh 节流水位兆字节数</param>
/// <param name="MemoryMaxMb">cgroup v2 MemoryMax 内存硬上限兆字节数</param>
/// <param name="CpuQuotaPercent">cgroup v2 CPUQuota 处理器配额百分比</param>
/// <param name="TasksMax">cgroup v2 TasksMax 进程与线程总数上限</param>
public sealed record SdkIsolatedUnitStartRequest(
    string UnitId,
    string Executable,
    string[]? Arguments = null,
    string? BridgeSubdir = null,
    string? ReadOnlyBindSource = null,
    Dictionary<string, string>? Environment = null,
    bool? PrivateNetwork = null,
    bool? AllowInnerUserNamespaceSandbox = null,
    int? PrivateShmSizeMb = null,
    int? MemoryHighMb = null,
    int? MemoryMaxMb = null,
    int? CpuQuotaPercent = null,
    int? TasksMax = null);

/// <summary>
/// 描述瞬态隔离服务单元启动成功后的运行元数据响应
/// </summary>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
/// <param name="SystemdUnitName">已创建的 systemd 瞬态服务单元名称</param>
/// <param name="BridgeHostPath">宿主机侧专属桥接目录绝对路径</param>
/// <param name="SandboxMountPath">隔离单元内的读写桥接挂载点</param>
/// <param name="ReadOnlyMountPath">隔离单元内的只读资源挂载点</param>
/// <param name="Status">当前规范化运行状态</param>
public sealed record SdkIsolatedUnitStartResponse(
    string UnitId,
    string SystemdUnitName,
    string BridgeHostPath,
    string SandboxMountPath,
    string ReadOnlyMountPath,
    string Status);

/// <summary>
/// 描述停止瞬态隔离服务单元时是否同步删除宿主机桥接目录的请求载荷
/// </summary>
/// <param name="CleanupBridge">为 true 时在停止控制组后递归销毁桥接目录</param>
public sealed record SdkIsolatedUnitStopRequest(
    bool CleanupBridge = false);

/// <summary>
/// 描述瞬态隔离服务单元当前运行状态查询与停止操作的统一响应载荷
/// </summary>
/// <param name="UnitId">16 至 32 位小写十六进制隔离单元标识</param>
/// <param name="Active">单元在 systemd 中是否仍处于运行或激活态</param>
/// <param name="Status">规范化状态值 (running, stopped 或 failed)</param>
public sealed record SdkIsolatedUnitStatusResponse(
    string UnitId,
    bool Active,
    string Status);

/// <summary>
/// 为内核 SDK 瞬态隔离服务单元契约提供零反射 Native AOT JSON 源生成序列化上下文
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(SdkIsolatedUnitPrepareBridgeRequest))]
[JsonSerializable(typeof(SdkIsolatedUnitBridgeResponse))]
[JsonSerializable(typeof(SdkIsolatedUnitStartRequest))]
[JsonSerializable(typeof(SdkIsolatedUnitStartResponse))]
[JsonSerializable(typeof(SdkIsolatedUnitStopRequest))]
[JsonSerializable(typeof(SdkIsolatedUnitStatusResponse))]
internal sealed partial class SdkIsolatedUnitsJsonContext : JsonSerializerContext;

/// <summary>
/// 在内核 SDK 套接字上暴露受 host.sandbox.isolated 能力保护的通用瞬态隔离单元生命周期接口
/// </summary>
public sealed partial class KernelSdkSocketHost
{
        /// <summary>
        /// 保护瞬态隔离服务单元全部 SDK 端点的强制应用能力名称
        /// </summary>
        internal const string IsolatedSandboxCapability = "host.sandbox.isolated";

        /// <summary>
        /// 允许透传给隔离单元的安全环境变量键集合
        /// </summary>
        private static readonly HashSet<string> SafeIsolatedUnitEnvKeys = new(StringComparer.Ordinal)
        {
            "DISPLAY",
            "HOME",
            "LANG",
            "PATH",
            "XDG_RUNTIME_DIR",
        };

        /// <summary>
        /// 跟踪各应用实例当前已创建或正在运行的隔离单元以便在应用停机时自动级联清理
        /// </summary>
        private readonly ConcurrentDictionary<(string AppId, string UnitId), byte> trackedIsolatedUnits = new();

        /// <summary>
        /// 挂载 /sdk/v1/host/isolated-units/* 瞬态隔离服务单元控制路由
        /// </summary>
        /// <param name="routes">受实例令牌保护的 SDK v1 路由组</param>
        private void MapIsolatedUnits(RouteGroupBuilder routes)
        {
            routes.MapPost("/host/isolated-units/prepare-bridge", Handle(IsolatedSandboxCapability, PrepareIsolatedUnitBridgeSdkAsync));
            routes.MapPost("/host/isolated-units/start", Handle(IsolatedSandboxCapability, StartIsolatedUnitSdkAsync));
            routes.MapPost("/host/isolated-units/{unitId}/stop", Handle(IsolatedSandboxCapability, StopIsolatedUnitSdkAsync));
            routes.MapDelete("/host/isolated-units/{unitId}", Handle(IsolatedSandboxCapability, DeleteIsolatedUnitSdkAsync));
            routes.MapGet("/host/isolated-units/{unitId}", Handle(IsolatedSandboxCapability, GetIsolatedUnitStatusSdkAsync));
        }

        /// <summary>
        /// 校验请求参数并委托宿主机守护进程为当前应用准备专属 IPC 桥接目录
        /// </summary>
        /// <param name="ctx">当前 SDK 请求上下文</param>
        /// <param name="identity">经实例令牌认证的应用身份</param>
        /// <returns>桥接目录路径映射 JSON 响应</returns>
        private async Task<IResult> PrepareIsolatedUnitBridgeSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
        {
            var ct = ctx.RequestAborted;
            var input = await Input(ctx, SdkIsolatedUnitsJsonContext.Default.SdkIsolatedUnitPrepareBridgeRequest).ConfigureAwait(false);
            if (!IsValidIsolatedAppId(identity.AppId) || !IsValidIsolatedUnitId(input.UnitId))
            {
                return Error(ctx, 400, "invalid_request");
            }

            var ownerUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
            var bridge = ResolveIsolatedUnitHostBridge();
            var result = await bridge.PrepareIsolatedUnitBridgeAsync(
                new HostIsolatedUnitPrepareBridgePayload(identity.AppId, input.UnitId, ownerUid),
                ct).ConfigureAwait(false);

            trackedIsolatedUnits[(identity.AppId, input.UnitId)] = 1;
            await auditStore.RecordAsync(
                "sdk",
                "isolated_unit.prepare_bridge",
                $"app:{identity.AppId}",
                null,
                input.UnitId,
                "success",
                result.BridgeHostPath,
                "unix",
                ct: ct).ConfigureAwait(false);

            return Results.Json(
                new SdkIsolatedUnitBridgeResponse(
                    result.UnitId,
                    result.BridgeHostPath,
                    result.SandboxMountPath,
                    result.ReadOnlyMountPath),
                SdkIsolatedUnitsJsonContext.Default.SdkIsolatedUnitBridgeResponse);
        }

        /// <summary>
        /// 严格核验只读绑定源位于当前应用 private_server_dir 内后启动瞬态隔离服务单元
        /// </summary>
        /// <param name="ctx">当前 SDK 请求上下文</param>
        /// <param name="identity">经实例令牌认证的应用身份</param>
        /// <returns>已启动的 systemd 瞬态单元运行元数据 JSON 响应</returns>
        private async Task<IResult> StartIsolatedUnitSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
        {
            var ct = ctx.RequestAborted;
            var input = await Input(ctx, SdkIsolatedUnitsJsonContext.Default.SdkIsolatedUnitStartRequest).ConfigureAwait(false);
            if (!IsValidIsolatedAppId(identity.AppId) || !IsValidIsolatedUnitId(input.UnitId))
            {
                return Error(ctx, 400, "invalid_request");
            }

            if (!IsValidIsolatedExecutablePath(input.Executable) ||
                (input.Arguments is not null && (input.Arguments.Length > 256 || input.Arguments.Any(static a => a is null || a.Contains('\0')))))
            {
                return Error(ctx, 400, "invalid_request");
            }

            if (input.Environment is not null)
            {
                if (input.Environment.Count > SafeIsolatedUnitEnvKeys.Count)
                {
                    return Error(ctx, 400, "invalid_request");
                }

                foreach (var (key, value) in input.Environment)
                {
                    if (string.IsNullOrWhiteSpace(key) || !SafeIsolatedUnitEnvKeys.Contains(key) ||
                        value is null || value.Length > 1024 || value.Any(char.IsControl))
                    {
                        return Error(ctx, 400, "invalid_request");
                    }
                }
            }

            var shmMb = input.PrivateShmSizeMb ?? 256;
            var memHighMb = input.MemoryHighMb ?? 640;
            var memMaxMb = input.MemoryMaxMb ?? 896;
            var cpuQuota = input.CpuQuotaPercent ?? 150;
            var tasksMax = input.TasksMax ?? 256;
            if (shmMb is < 16 or > 2048 ||
                memHighMb is < 32 or > 16384 ||
                memMaxMb is < 32 or > 16384 ||
                memMaxMb < memHighMb ||
                cpuQuota is < 10 or > 1600 ||
                tasksMax is < 16 or > 4096)
            {
                return Error(ctx, 400, "invalid_request");
            }

            string? validatedReadOnlySource = null;
            if (!string.IsNullOrWhiteSpace(input.ReadOnlyBindSource))
            {
                validatedReadOnlySource = await ValidateAppPrivateServerReadOnlyBindSourceAsync(
                    identity.AppId,
                    identity.Version,
                    input.ReadOnlyBindSource,
                    ct).ConfigureAwait(false);
                if (validatedReadOnlySource is null)
                {
                    await auditStore.RecordAsync(
                        "sdk",
                        "isolated_unit.start",
                        $"app:{identity.AppId}",
                        null,
                        input.UnitId,
                        "denied",
                        "readonly_bind_outside_private_server_dir",
                        "unix",
                        ct: ct).ConfigureAwait(false);
                    return Error(ctx, 403, "path_forbidden");
                }
            }

            var ownerUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
            var payload = new HostIsolatedUnitStartPayload(
                AppId: identity.AppId,
                UnitId: input.UnitId,
                OwnerUid: ownerUid,
                Executable: input.Executable.Trim(),
                Arguments: input.Arguments ?? [],
                BridgeSubdir: string.IsNullOrWhiteSpace(input.BridgeSubdir) ? null : input.BridgeSubdir.Trim(),
                ReadOnlyBindSource: validatedReadOnlySource,
                Environment: input.Environment,
                PrivateNetwork: input.PrivateNetwork ?? true,
                AllowInnerUserNamespaceSandbox: input.AllowInnerUserNamespaceSandbox ?? true,
                PrivateShmSizeMb: shmMb,
                MemoryHighMb: memHighMb,
                MemoryMaxMb: memMaxMb,
                CpuQuotaPercent: cpuQuota,
                TasksMax: tasksMax);

            var bridge = ResolveIsolatedUnitHostBridge();
            trackedIsolatedUnits[(identity.AppId, input.UnitId)] = 1;
            var started = await bridge.StartIsolatedUnitAsync(payload, ct).ConfigureAwait(false);

            await auditStore.RecordAsync(
                "sdk",
                "isolated_unit.start",
                $"app:{identity.AppId}",
                null,
                input.UnitId,
                "success",
                $"unit={started.SystemdUnitName};net={(payload.PrivateNetwork ? "isolated" : "host")};memMaxMb={memMaxMb}",
                "unix",
                ct: ct).ConfigureAwait(false);

            return Results.Json(
                new SdkIsolatedUnitStartResponse(
                    started.UnitId,
                    started.SystemdUnitName,
                    started.BridgeHostPath,
                    started.SandboxMountPath,
                    started.ReadOnlyMountPath,
                    started.Status),
                SdkIsolatedUnitsJsonContext.Default.SdkIsolatedUnitStartResponse);
        }

        /// <summary>
        /// 停止当前应用拥有的指定瞬态隔离服务单元并按 cleanupBridge 决定是否立即擦除桥接目录
        /// </summary>
        /// <param name="ctx">当前 SDK 请求上下文</param>
        /// <param name="identity">经实例令牌认证的应用身份</param>
        /// <returns>停止后的状态 JSON 响应</returns>
        private async Task<IResult> StopIsolatedUnitSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
        {
            var ct = ctx.RequestAborted;
            var unitId = ctx.Request.RouteValues["unitId"] as string ?? string.Empty;
            if (!IsValidIsolatedAppId(identity.AppId) || !IsValidIsolatedUnitId(unitId))
            {
                return Error(ctx, 400, "invalid_request");
            }

            var cleanupBridge = false;
            if (ctx.Request.ContentLength is null or > 0)
            {
                using var ms = new MemoryStream();
                await ctx.Request.Body.CopyToAsync(ms, ct).ConfigureAwait(false);
                if (ms.Length > 0)
                {
                    var stopReq = JsonSerializer.Deserialize(
                        ms.ToArray(),
                        SdkIsolatedUnitsJsonContext.Default.SdkIsolatedUnitStopRequest)
                        ?? throw new JsonException();
                    cleanupBridge = stopReq.CleanupBridge;
                }
            }

            var ownerUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
            var bridge = ResolveIsolatedUnitHostBridge();
            var stopped = await bridge.StopIsolatedUnitAsync(
                new HostIsolatedUnitStopPayload(identity.AppId, unitId, cleanupBridge, ownerUid),
                ct).ConfigureAwait(false);

            if (cleanupBridge)
            {
                trackedIsolatedUnits.TryRemove((identity.AppId, unitId), out _);
            }

            await auditStore.RecordAsync(
                "sdk",
                "isolated_unit.stop",
                $"app:{identity.AppId}",
                null,
                unitId,
                "success",
                $"cleanup={cleanupBridge}",
                "unix",
                ct: ct).ConfigureAwait(false);

            return Results.Json(
                new SdkIsolatedUnitStatusResponse(stopped.UnitId, stopped.Active, stopped.Status),
                SdkIsolatedUnitsJsonContext.Default.SdkIsolatedUnitStatusResponse);
        }

        /// <summary>
        /// 确保当前应用拥有的指定瞬态隔离服务单元已停止并强制销毁宿主机桥接目录
        /// </summary>
        /// <param name="ctx">当前 SDK 请求上下文</param>
        /// <param name="identity">经实例令牌认证的应用身份</param>
        /// <returns>停止并销毁后的状态 JSON 响应</returns>
        private async Task<IResult> DeleteIsolatedUnitSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
        {
            var ct = ctx.RequestAborted;
            var unitId = ctx.Request.RouteValues["unitId"] as string ?? string.Empty;
            if (!IsValidIsolatedAppId(identity.AppId) || !IsValidIsolatedUnitId(unitId))
            {
                return Error(ctx, 400, "invalid_request");
            }

            var ownerUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
            var bridge = ResolveIsolatedUnitHostBridge();
            var stopped = await bridge.StopIsolatedUnitAsync(
                new HostIsolatedUnitStopPayload(identity.AppId, unitId, CleanupBridge: true, OwnerUid: ownerUid),
                ct).ConfigureAwait(false);

            trackedIsolatedUnits.TryRemove((identity.AppId, unitId), out _);
            await auditStore.RecordAsync(
                "sdk",
                "isolated_unit.delete",
                $"app:{identity.AppId}",
                null,
                unitId,
                "success",
                "cleanup=true",
                "unix",
                ct: ct).ConfigureAwait(false);

            return Results.Json(
                new SdkIsolatedUnitStatusResponse(stopped.UnitId, stopped.Active, stopped.Status),
                SdkIsolatedUnitsJsonContext.Default.SdkIsolatedUnitStatusResponse);
        }

        /// <summary>
        /// 查询当前应用拥有的指定瞬态隔离服务单元实时运行状态
        /// </summary>
        /// <param name="ctx">当前 SDK 请求上下文</param>
        /// <param name="identity">经实例令牌认证的应用身份</param>
        /// <returns>包含存活布尔值与状态字符串的 JSON 响应</returns>
        private async Task<IResult> GetIsolatedUnitStatusSdkAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
        {
            var ct = ctx.RequestAborted;
            var unitId = ctx.Request.RouteValues["unitId"] as string ?? string.Empty;
            if (!IsValidIsolatedAppId(identity.AppId) || !IsValidIsolatedUnitId(unitId))
            {
                return Error(ctx, 400, "invalid_request");
            }

            var bridge = ResolveIsolatedUnitHostBridge();
            var status = await bridge.GetIsolatedUnitStatusAsync(
                new HostIsolatedUnitStatusQuery(identity.AppId, unitId),
                ct).ConfigureAwait(false);

            return Results.Json(
                new SdkIsolatedUnitStatusResponse(status.UnitId, status.Active, status.Status),
                SdkIsolatedUnitsJsonContext.Default.SdkIsolatedUnitStatusResponse);
        }

        /// <summary>
        /// 校验候选只读绑定路径是否严格位于该应用当前激活版本的 private_server_dir 目录树内部且无符号链接逃逸
        /// </summary>
        /// <param name="appId">调用应用标识</param>
        /// <param name="activeVersion">调用应用当前运行版本号</param>
        /// <param name="requestedSource">请求挂载的只读源目录路径</param>
        /// <param name="ct">异步取消令牌</param>
        /// <returns>核验通过的规范化绝对路径, 越界或存在符号链接时返回空值</returns>
        internal async Task<string?> ValidateAppPrivateServerReadOnlyBindSourceAsync(
            string appId,
            string activeVersion,
            string requestedSource,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(requestedSource))
            {
                return null;
            }

            var raw = requestedSource.Trim();
            if (!Path.IsPathFullyQualified(raw) ||
                raw.IndexOfAny(['\\', ':', '\0']) >= 0 ||
                raw.Any(char.IsControl))
            {
                return null;
            }

            var rawSegments = raw.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (rawSegments.Length == 0 || rawSegments.Any(static s => s is "." or ".."))
            {
                return null;
            }

            var privateServerDir = await coreDb.QuerySingleOrDefaultAsync("""
                SELECT v.private_server_dir
                FROM installed_apps i
                JOIN app_versions v ON v.app_id = i.app_id AND v.version = i.active_version
                WHERE i.app_id = $app AND i.active_version = $ver AND i.enabled = 1
                """,
                r => r.GetNullableString(0),
                p =>
                {
                    p.AddWithValue("$app", appId);
                    p.AddWithValue("$ver", activeVersion);
                },
                ct).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(privateServerDir))
            {
                return null;
            }

            var serverRoot = Path.GetFullPath(privateServerDir).TrimEnd(Path.DirectorySeparatorChar);
            var candidate = Path.GetFullPath(raw).TrimEnd(Path.DirectorySeparatorChar);
            if (serverRoot.Length == 0 || !Directory.Exists(serverRoot) || new DirectoryInfo(serverRoot).LinkTarget is not null)
            {
                return null;
            }

            if (!string.Equals(candidate, serverRoot, StringComparison.Ordinal) &&
                !candidate.StartsWith(serverRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                return null;
            }

            if (!Directory.Exists(candidate))
            {
                return null;
            }

            if (string.Equals(candidate, serverRoot, StringComparison.Ordinal))
            {
                return candidate;
            }

            var relative = candidate[(serverRoot.Length + 1)..];
            var walk = serverRoot;
            foreach (var segment in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment is "." or "..")
                {
                    return null;
                }

                walk = Path.Combine(walk, segment);
                var info = new DirectoryInfo(walk);
                if (!info.Exists || info.LinkTarget is not null)
                {
                    return null;
                }
            }

            return candidate;
        }

        /// <summary>
        /// 在应用实例停止时自动回收该应用名下全部残留的瞬态隔离服务单元与宿主机桥接目录
        /// </summary>
        /// <param name="appId">已停止的应用标识</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>清理完成任务</returns>
        internal async Task CleanupIsolatedUnitsForAppAsync(string appId, CancellationToken ct = default)
        {
            if (!IsValidIsolatedAppId(appId))
            {
                return;
            }

            var matchedKeys = trackedIsolatedUnits.Keys
                .Where(k => string.Equals(k.AppId, appId, StringComparison.Ordinal))
                .ToArray();
            if (matchedKeys.Length == 0)
            {
                return;
            }

            foreach (var key in matchedKeys)
            {
                trackedIsolatedUnits.TryRemove(key, out _);
            }

            try
            {
                var bridge = ResolveIsolatedUnitHostBridge();
                _ = await bridge.CleanupAppIsolatedUnitsAsync(
                    new HostIsolatedUnitCleanupAppPayload(appId),
                    ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HostBridgeException or IOException or System.Net.Sockets.SocketException or OperationCanceledException)
            {
                logger.LogDebug(ex, "Isolated unit cleanup skipped or failed on shutdown for {AppId}", appId);
            }
        }

        /// <summary>
        /// 在内核 SDK 套接字宿主停机时批量清理全部已跟踪应用的瞬态隔离服务单元
        /// </summary>
        /// <param name="ct">停机取消令牌</param>
        /// <returns>全部应用清理完成任务</returns>
        private async Task CleanupAllIsolatedUnitsAsync(CancellationToken ct)
        {
            var distinctApps = trackedIsolatedUnits.Keys
                .Select(static k => k.AppId)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            foreach (var appId in distinctApps)
            {
                await CleanupIsolatedUnitsForAppAsync(appId, ct).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 解析用于调用宿主机瞬态隔离服务单元原语的桥接客户端实例
        /// </summary>
        /// <returns>注入的桥接实例或连接到配置套接字的默认客户端</returns>
        private IMistyBerryHostBridge ResolveIsolatedUnitHostBridge()
        {
            if (agent is not null and not UnixSocketHostClient)
            {
                return agent;
            }

            var authToken = (agent as UnixSocketHostClient)?.AuthToken;
            return new UnixSocketHostClient(options.HostAgentSocketPath, TimeSpan.FromSeconds(30), authToken);
        }

        /// <summary>
        /// 校验应用标识符合安全的瞬态单元命名规范
        /// </summary>
        /// <param name="appId">应用标识</param>
        /// <returns>合法时返回 true</returns>
        private static bool IsValidIsolatedAppId(string? appId)
        {
            if (string.IsNullOrWhiteSpace(appId) || appId.Length > 64)
            {
                return false;
            }

            if (!char.IsAsciiLetterLower(appId[0]) && !char.IsAsciiDigit(appId[0]))
            {
                return false;
            }

            if (!char.IsAsciiLetterLower(appId[^1]) && !char.IsAsciiDigit(appId[^1]))
            {
                return false;
            }

            foreach (var ch in appId)
            {
                if (!char.IsAsciiLetterLower(ch) && !char.IsAsciiDigit(ch) && ch != '-')
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 校验隔离单元标识为 16 至 32 位小写十六进制字符串
        /// </summary>
        /// <param name="unitId">单元标识</param>
        /// <returns>合法时返回 true</returns>
        private static bool IsValidIsolatedUnitId(string? unitId)
        {
            if (string.IsNullOrEmpty(unitId) || unitId.Length is < 16 or > 32)
            {
                return false;
            }

            foreach (var ch in unitId)
            {
                if (!char.IsAsciiHexDigitLower(ch))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 校验隔离命名空间内待启动的可执行文件路径语法安全且不含遍历段
        /// </summary>
        /// <param name="executable">待校验的可执行文件路径</param>
        /// <returns>合法绝对路径时返回 true</returns>
        private static bool IsValidIsolatedExecutablePath(string? executable)
        {
            if (string.IsNullOrWhiteSpace(executable))
            {
                return false;
            }

            var trimmed = executable.Trim();
            if (!trimmed.StartsWith('/') || trimmed.IndexOfAny(['\\', '\0']) >= 0 || trimmed.Any(char.IsControl))
            {
                return false;
            }

            var parts = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 && !parts.Any(static p => p is "." or "..");
        }
}
