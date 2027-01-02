using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.HostBridge;

namespace MistyBerry.HostAgent;

/// <summary>
/// 描述宿主机底层系统命令执行完成后的退出码与标准输出快照
/// </summary>
/// <param name="ExitCode">子进程退出状态码</param>
/// <param name="Stdout">捕获的标准输出文本</param>
/// <param name="Stderr">捕获的标准错误文本</param>
public sealed record HostIsolatedUnitCommandOutput(
    int ExitCode,
    string Stdout,
    string Stderr);

/// <summary>
/// 抽象瞬态隔离服务单元对 systemd-run 与 systemctl 的底层进程执行器以便非特权单测替换
/// </summary>
public interface IHostIsolatedUnitCommandExecutor
{
    /// <summary>
    /// 执行单条外部宿主机控制命令并收集标准输出与错误文本
    /// </summary>
    /// <param name="fileName">目标命令可执行文件绝对路径</param>
    /// <param name="arguments">按顺序传递的参数列表</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>命令退出状态码与输出内容</returns>
    Task<HostIsolatedUnitCommandOutput> ExecuteAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 使用受净化的宿主机子进程环境调用真实系统管理命令的默认执行器
/// </summary>
public sealed class SystemHostIsolatedUnitCommandExecutor : IHostIsolatedUnitCommandExecutor
{
    /// <summary>
    /// 单次外部系统管理命令允许执行的最大秒数上限, 防止管道挂死阻塞守护进程
    /// </summary>
    private const int CommandTimeoutSeconds = 25;

    /// <summary>
    /// 启动目标外部程序并在超时控制下异步读取全部标准输出与标准错误
    /// </summary>
    /// <param name="fileName">目标命令可执行文件绝对路径</param>
    /// <param name="arguments">按顺序传递的参数列表</param>
    /// <param name="cancellationToken">外部取消令牌</param>
    /// <returns>命令退出状态码与输出内容</returns>
    public async Task<HostIsolatedUnitCommandOutput> ExecuteAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(arguments);

        var psi = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        HostEnvironmentSanitizer.Sanitize(psi);
        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)
            ?? throw new HostBridgeException(502, "isolated_unit_command_spawn_failed", $"无法启动宿主机命令: {fileName}");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(CommandTimeoutSeconds));

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            return new HostIsolatedUnitCommandOutput(process.ExitCode, stdout, stderr);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }

            throw new HostBridgeException(504, "isolated_unit_command_timeout", $"宿主机控制命令执行超时: {fileName}");
        }
    }
}

/// <summary>
/// 管理零业务耦合的宿主机 systemd 瞬态隔离服务单元, IPC 桥接目录权限与 cgroup v2 资源边界
/// </summary>
public sealed class HostIsolatedUnitRunner
{
    /// <summary>
    /// 默认位于核心数据与运行时套接字目录之外的宿主机隔离单元桥接根目录
    /// </summary>
    public const string DefaultBridgeRootDirectory = "/run/mistyberry-iso";

    /// <summary>
    /// 隔离单元挂载命名空间内固定的读写 IPC 桥接挂载路径
    /// </summary>
    public const string SandboxMountPath = "/sandbox";

    /// <summary>
    /// 隔离单元挂载命名空间内固定的可选只读资源挂载路径
    /// </summary>
    public const string ReadOnlyMountPath = "/sandbox-ro";

    /// <summary>
    /// 宿主机 systemd-run 可执行文件固定绝对路径
    /// </summary>
    public const string SystemdRunBinaryPath = "/usr/bin/systemd-run";

    /// <summary>
    /// 宿主机 systemctl 可执行文件固定绝对路径
    /// </summary>
    public const string SystemctlBinaryPath = "/usr/bin/systemctl";

    /// <summary>
    /// 隔离单元挂载命名空间中强制黑洞化的宿主机敏感路径集合文本
    /// </summary>
    public const string InaccessibleHostPathsValue = "/var/lib/mistyberry-os /opt/mistyberry /run/mistyberry /etc/ssh";

    /// <summary>
    /// 允许注入瞬态隔离服务单元的安全环境变量名称白名单
    /// </summary>
    private static readonly HashSet<string> AllowedEnvironmentKeys = new(StringComparer.Ordinal)
    {
        "DISPLAY",
        "HOME",
        "LANG",
        "PATH",
        "XDG_RUNTIME_DIR",
    };

    /// <summary>
    /// 供生产环境守护进程直接复用的默认隔离单元运行器单例
    /// </summary>
    public static HostIsolatedUnitRunner Shared { get; } = new();

    /// <summary>
    /// 当前实例管理的宿主机桥接根目录规范化绝对路径
    /// </summary>
    private readonly string _bridgeRootDirectory;

    /// <summary>
    /// 用于执行 systemd-run 与 systemctl 的命令执行器抽象
    /// </summary>
    private readonly IHostIsolatedUnitCommandExecutor _executor;

    /// <summary>
    /// 隔离单元使用的独立无特权 Linux 用户名
    /// </summary>
    private readonly string _unprivilegedUser;

    /// <summary>
    /// 隔离单元使用的独立无特权 Linux 组名
    /// </summary>
    private readonly string _unprivilegedGroup;

    /// <summary>
    /// 记录当前守护进程生命周期内已登记的应用与单元标识及宿主应用 UID
    /// </summary>
    private readonly ConcurrentDictionary<(string AppId, string UnitId), uint> _knownUnits = new();

    /// <summary>
    /// 初始化瞬态隔离服务单元运行器并校验桥接根目录不与核心受保护目录重叠
    /// </summary>
    /// <param name="bridgeRootDirectory">可选自定义宿主机桥接根目录, 默认使用 /run/mistyberry-iso</param>
    /// <param name="commandExecutor">可选命令执行器实现, 默认调用真实宿主机命令</param>
    /// <param name="unprivilegedUser">可选无特权运行用户名, 默认使用 nobody</param>
    /// <param name="unprivilegedGroup">可选无特权运行组名, 默认自动探测 nogroup 或 nobody</param>
    public HostIsolatedUnitRunner(
        string? bridgeRootDirectory = null,
        IHostIsolatedUnitCommandExecutor? commandExecutor = null,
        string? unprivilegedUser = null,
        string? unprivilegedGroup = null)
    {
        var rawRoot = string.IsNullOrWhiteSpace(bridgeRootDirectory) ? DefaultBridgeRootDirectory : bridgeRootDirectory.Trim();
        if (!Path.IsPathFullyQualified(rawRoot))
        {
            throw new ArgumentException("Bridge root directory must be an absolute path.", nameof(bridgeRootDirectory));
        }

        var fullRoot = Path.GetFullPath(rawRoot).TrimEnd(Path.DirectorySeparatorChar);
        if (fullRoot.Length == 0 ||
            IsSameOrUnderDirectory(fullRoot, "/var/lib/mistyberry-os") ||
            IsSameOrUnderDirectory(fullRoot, "/run/mistyberry") ||
            IsSameOrUnderDirectory(fullRoot, "/opt/mistyberry"))
        {
            throw new ArgumentException("Bridge root directory must stay outside MistyBerry core protected directories.", nameof(bridgeRootDirectory));
        }

        _bridgeRootDirectory = fullRoot;
        _executor = commandExecutor ?? new SystemHostIsolatedUnitCommandExecutor();
        _unprivilegedUser = string.IsNullOrWhiteSpace(unprivilegedUser) ? "nobody" : unprivilegedUser.Trim();
        _unprivilegedGroup = string.IsNullOrWhiteSpace(unprivilegedGroup) ? DetectUnprivilegedGroupName() : unprivilegedGroup.Trim();
    }

    /// <summary>
    /// 获取当前运行器使用的宿主机桥接根目录绝对路径
    /// </summary>
    public string BridgeRootDirectory => _bridgeRootDirectory;

    /// <summary>
    /// 判断指定 HostAgent RPC 操作名称是否归属瞬态隔离单元运行器处理
    /// </summary>
    /// <param name="operation">RPC 请求操作名称</param>
    /// <returns>属于 host.isolated-unit.* 协议族时返回 true</returns>
    public static bool CanHandle(string? operation) =>
        operation is "host.isolated-unit.prepare-bridge"
            or "host.isolated-unit.start"
            or "host.isolated-unit.stop"
            or "host.isolated-unit.status"
            or "host.isolated-unit.cleanup-app";

    /// <summary>
    /// 校验应用标识是否符合安全的 systemd 单元命名与目录分段约束
    /// </summary>
    /// <param name="appId">待校验应用标识</param>
    /// <returns>仅包含小写字母, 数字与连字符且首尾合法时返回 true</returns>
    public static bool IsValidAppId(string? appId)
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
    /// 校验隔离单元标识是否为 16 至 32 位小写十六进制字符串
    /// </summary>
    /// <param name="unitId">待校验隔离单元标识</param>
    /// <returns>格式合法时返回 true</returns>
    public static bool IsValidUnitId(string? unitId)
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
    /// 根据已核验的应用标识与单元标识构造确定性的 systemd 瞬态服务单元名
    /// </summary>
    /// <param name="appId">已核验的应用标识</param>
    /// <param name="unitId">已核验的 16 至 32 位小写十六进制单元标识</param>
    /// <returns>形如 mistyberry-iso-app-unit.service 的完整单元名称</returns>
    public static string BuildSystemdUnitName(string appId, string unitId)
    {
        EnsureValidIdentifiers(appId, unitId);
        return $"mistyberry-iso-{appId}-{unitId}.service";
    }

    /// <summary>
    /// 根据隔离单元启动规格生成传递给 systemd-run 的完整零反射命令行参数列表
    /// </summary>
    /// <param name="payload">经参数边界核验的隔离单元启动规格</param>
    /// <param name="systemdUnitName">目标瞬态服务单元完整名称</param>
    /// <param name="bridgeMountSource">宿主机上绑定至 /sandbox 的桥接目录绝对路径</param>
    /// <param name="unprivilegedUser">独立无特权 Linux 用户名</param>
    /// <param name="unprivilegedGroup">独立无特权 Linux 组名</param>
    /// <returns>可直接交由 systemd-run 执行的参数序列</returns>
    public static IReadOnlyList<string> BuildSystemdRunArguments(
        HostIsolatedUnitStartPayload payload,
        string systemdUnitName,
        string bridgeMountSource,
        string unprivilegedUser = "nobody",
        string unprivilegedGroup = "nogroup")
    {
        ArgumentNullException.ThrowIfNull(payload);
        EnsureValidIdentifiers(payload.AppId, payload.UnitId);
        ValidateStartSpec(payload);
        ValidateMountPathForSystemd(bridgeMountSource, "bridgeMountSource");

        var envMap = BuildSanitizedEnvironment(payload.Environment);
        var args = new List<string>(48)
        {
            $"--unit={systemdUnitName}",
            "--service-type=simple",
            "--quiet",
            "-p",
            $"User={unprivilegedUser}",
            "-p",
            $"Group={unprivilegedGroup}",
            "-p",
            "SupplementaryGroups=",
        };

        // 允许内层进程建立原生 UserNS 沙箱时不得设置 NoNewPrivileges=yes 或隐式开启它的 DynamicUser=yes
        if (!payload.AllowInnerUserNamespaceSandbox)
        {
            args.Add("-p");
            args.Add("NoNewPrivileges=yes");
            args.Add("-p");
            args.Add("RestrictSUIDSGID=yes");
        }

        if (payload.PrivateNetwork)
        {
            args.Add("-p");
            args.Add("PrivateNetwork=yes");
        }

        args.Add("-p");
        args.Add("ProtectSystem=strict");
        args.Add("-p");
        args.Add("ProtectHome=tmpfs");
        args.Add("-p");
        args.Add("PrivateTmp=yes");
        args.Add("-p");
        args.Add("PrivateDevices=yes");
        args.Add("-p");
        args.Add($"InaccessiblePaths={InaccessibleHostPathsValue}");
        args.Add("-p");
        args.Add($"TemporaryFileSystem=/dev/shm:rw,nosuid,nodev,noexec,size={payload.PrivateShmSizeMb.ToString(CultureInfo.InvariantCulture)}m");
        args.Add("-p");
        args.Add($"BindPaths={bridgeMountSource}:{SandboxMountPath}");

        if (!string.IsNullOrWhiteSpace(payload.ReadOnlyBindSource))
        {
            var roSource = Path.GetFullPath(payload.ReadOnlyBindSource.Trim()).TrimEnd(Path.DirectorySeparatorChar);
            ValidateMountPathForSystemd(roSource, nameof(payload.ReadOnlyBindSource));
            args.Add("-p");
            args.Add($"BindReadOnlyPaths={roSource}:{ReadOnlyMountPath}");
        }

        args.Add("-p");
        args.Add($"WorkingDirectory={SandboxMountPath}");
        args.Add("-p");
        args.Add("PassEnvironment=");

        foreach (var pair in envMap.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
        {
            args.Add($"--setenv={pair.Key}={pair.Value}");
        }

        args.Add("-p");
        args.Add($"MemoryHigh={payload.MemoryHighMb.ToString(CultureInfo.InvariantCulture)}M");
        args.Add("-p");
        args.Add($"MemoryMax={payload.MemoryMaxMb.ToString(CultureInfo.InvariantCulture)}M");
        args.Add("-p");
        args.Add("MemorySwapMax=0");
        args.Add("-p");
        args.Add($"CPUQuota={payload.CpuQuotaPercent.ToString(CultureInfo.InvariantCulture)}%");
        args.Add("-p");
        args.Add($"TasksMax={payload.TasksMax.ToString(CultureInfo.InvariantCulture)}");
        args.Add("-p");
        args.Add("KillMode=control-group");
        args.Add("--");
        args.Add(payload.Executable.Trim());

        foreach (var item in payload.Arguments)
        {
            args.Add(item);
        }

        return args;
    }

    /// <summary>
    /// 分发并执行单条已通过 HostAgent 对端 UID 与共享令牌鉴权的瞬态隔离单元 RPC 请求
    /// </summary>
    /// <param name="request">RPC 请求信封</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>源生成序列化的 RPC 响应信封</returns>
    public async Task<HostRpcResponse> DispatchAsync(HostRpcRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var json = HostBridgeJsonContext.Default;
        try
        {
            switch (request.Operation)
            {
                case "host.isolated-unit.prepare-bridge":
                {
                    var payload = DeserializePayload(request.PayloadJson, json.HostIsolatedUnitPrepareBridgePayload);
                    var result = PrepareBridge(payload);
                    return SerializeReply(request.RequestId, result, json.HostIsolatedUnitBridgeResult);
                }
                case "host.isolated-unit.start":
                {
                    var payload = DeserializePayload(request.PayloadJson, json.HostIsolatedUnitStartPayload);
                    var result = await StartAsync(payload, cancellationToken).ConfigureAwait(false);
                    return SerializeReply(request.RequestId, result, json.HostIsolatedUnitStartResult);
                }
                case "host.isolated-unit.stop":
                {
                    var payload = DeserializePayload(request.PayloadJson, json.HostIsolatedUnitStopPayload);
                    var result = await StopAsync(payload, cancellationToken).ConfigureAwait(false);
                    return SerializeReply(request.RequestId, result, json.HostIsolatedUnitStatusResult);
                }
                case "host.isolated-unit.status":
                {
                    var query = DeserializePayload(request.PayloadJson, json.HostIsolatedUnitStatusQuery);
                    var result = await GetStatusAsync(query, cancellationToken).ConfigureAwait(false);
                    return SerializeReply(request.RequestId, result, json.HostIsolatedUnitStatusResult);
                }
                case "host.isolated-unit.cleanup-app":
                {
                    var payload = DeserializePayload(request.PayloadJson, json.HostIsolatedUnitCleanupAppPayload);
                    var result = await CleanupAppAsync(payload, cancellationToken).ConfigureAwait(false);
                    return SerializeReply(request.RequestId, result, json.HostIsolatedUnitCleanupAppResult);
                }
                default:
                    return new HostRpcResponse(request.RequestId, false, 404, "host_operation_unknown", "未知的隔离单元操作");
            }
        }
        catch (HostBridgeException ex)
        {
            return new HostRpcResponse(request.RequestId, false, ex.StatusCode, ex.ErrorCode, ex.Message);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return new HostRpcResponse(request.RequestId, false, 400, "validation_failed", ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return new HostRpcResponse(request.RequestId, false, 502, "isolated_unit_io_failed", ex.Message);
        }
    }

    /// <summary>
    /// 在宿主机上创建并配置指定应用与隔离单元专属的 IPC 桥接目录
    /// </summary>
    /// <param name="payload">桥接目录准备请求</param>
    /// <returns>桥接目录路径映射信息</returns>
    public HostIsolatedUnitBridgeResult PrepareBridge(HostIsolatedUnitPrepareBridgePayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        EnsureValidIdentifiers(payload.AppId, payload.UnitId);

        var bridgePath = EnsureBridgeDirectoryHierarchy(payload.AppId, payload.UnitId, payload.OwnerUid);
        _knownUnits[(payload.AppId, payload.UnitId)] = payload.OwnerUid;
        return new HostIsolatedUnitBridgeResult(
            payload.UnitId,
            bridgePath,
            SandboxMountPath,
            ReadOnlyMountPath);
    }

    /// <summary>
    /// 准备桥接目录并通过 systemd-run 启动受命名空间与 cgroup v2 硬约束的瞬态隔离服务单元
    /// </summary>
    /// <param name="payload">隔离服务单元启动规格</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>已启动的瞬态服务单元运行信息</returns>
    public async Task<HostIsolatedUnitStartResult> StartAsync(
        HostIsolatedUnitStartPayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        EnsureValidIdentifiers(payload.AppId, payload.UnitId);
        ValidateStartSpec(payload);

        var bridgeHostPath = EnsureBridgeDirectoryHierarchy(payload.AppId, payload.UnitId, payload.OwnerUid);
        var bridgeMountSource = ResolveBridgeMountSource(bridgeHostPath, payload.BridgeSubdir, payload.OwnerUid);

        if (!string.IsNullOrWhiteSpace(payload.ReadOnlyBindSource))
        {
            var roSource = Path.GetFullPath(payload.ReadOnlyBindSource.Trim()).TrimEnd(Path.DirectorySeparatorChar);
            if (!Directory.Exists(roSource) || new DirectoryInfo(roSource).LinkTarget is not null)
            {
                throw new HostBridgeException(400, "isolated_unit_readonly_source_invalid", "只读绑定源目录不存在或包含符号链接");
            }
        }

        var unitName = BuildSystemdUnitName(payload.AppId, payload.UnitId);
        var systemdArgs = BuildSystemdRunArguments(
            payload,
            unitName,
            bridgeMountSource,
            _unprivilegedUser,
            _unprivilegedGroup);

        _knownUnits[(payload.AppId, payload.UnitId)] = payload.OwnerUid;
        var output = await _executor.ExecuteAsync(SystemdRunBinaryPath, systemdArgs, cancellationToken).ConfigureAwait(false);
        if (output.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(output.Stderr) ? output.Stdout.Trim() : output.Stderr.Trim();
            throw new HostBridgeException(
                502,
                "isolated_unit_start_failed",
                string.IsNullOrEmpty(detail) ? $"启动瞬态隔离服务单元失败 (exit={output.ExitCode})" : detail);
        }

        return new HostIsolatedUnitStartResult(
            payload.UnitId,
            unitName,
            bridgeHostPath,
            SandboxMountPath,
            ReadOnlyMountPath,
            "running");
    }

    /// <summary>
    /// 原子停止指定瞬态隔离服务单元控制组并按请求清理或归还桥接目录权限
    /// </summary>
    /// <param name="payload">停止与清理参数</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>停止后的状态结果</returns>
    public async Task<HostIsolatedUnitStatusResult> StopAsync(
        HostIsolatedUnitStopPayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        EnsureValidIdentifiers(payload.AppId, payload.UnitId);

        var unitName = BuildSystemdUnitName(payload.AppId, payload.UnitId);
        _ = await _executor.ExecuteAsync(SystemctlBinaryPath, ["stop", unitName], cancellationToken).ConfigureAwait(false);
        _ = await _executor.ExecuteAsync(SystemctlBinaryPath, ["reset-failed", unitName], cancellationToken).ConfigureAwait(false);

        var bridgeHostPath = Path.Combine(_bridgeRootDirectory, payload.AppId, payload.UnitId);
        var knownOwnerUid = payload.OwnerUid;
        if (_knownUnits.TryGetValue((payload.AppId, payload.UnitId), out var trackedUid) && knownOwnerUid == 0)
        {
            knownOwnerUid = trackedUid;
        }

        if (payload.CleanupBridge)
        {
            _knownUnits.TryRemove((payload.AppId, payload.UnitId), out _);
            DeleteBridgeDirectorySafely(bridgeHostPath);
        }
        else if (Directory.Exists(bridgeHostPath))
        {
            ReclaimBridgeArtifactsForOwner(bridgeHostPath, knownOwnerUid);
        }

        return new HostIsolatedUnitStatusResult(payload.UnitId, Active: false, Status: "stopped");
    }

    /// <summary>
    /// 通过 systemctl show 查询指定瞬态隔离服务单元的实时运行与失败状态
    /// </summary>
    /// <param name="query">状态查询参数</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>规范化的存活布尔值与状态字符串</returns>
    public async Task<HostIsolatedUnitStatusResult> GetStatusAsync(
        HostIsolatedUnitStatusQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        EnsureValidIdentifiers(query.AppId, query.UnitId);

        var unitName = BuildSystemdUnitName(query.AppId, query.UnitId);
        var output = await _executor.ExecuteAsync(
            SystemctlBinaryPath,
            ["show", "--no-pager", "--property=LoadState,ActiveState,SubState,Result", unitName],
            cancellationToken).ConfigureAwait(false);

        var props = ParseSystemctlShowProperties(output.Stdout);
        var activeState = props.GetValueOrDefault("ActiveState", "inactive");
        var loadState = props.GetValueOrDefault("LoadState", "not-found");
        var resultState = props.GetValueOrDefault("Result", "success");

        if (activeState is "active" or "activating" or "reloading")
        {
            return new HostIsolatedUnitStatusResult(query.UnitId, Active: true, Status: "running");
        }

        if (activeState == "failed" ||
            (loadState != "not-found" && !string.IsNullOrEmpty(resultState) && resultState != "success"))
        {
            return new HostIsolatedUnitStatusResult(query.UnitId, Active: false, Status: "failed");
        }

        return new HostIsolatedUnitStatusResult(query.UnitId, Active: false, Status: "stopped");
    }

    /// <summary>
    /// 批量停止并彻底清理指定应用名下所有已登记或桥接目录中残留的瞬态隔离服务单元
    /// </summary>
    /// <param name="payload">目标应用清理请求</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>已清理的隔离单元数量</returns>
    public async Task<HostIsolatedUnitCleanupAppResult> CleanupAppAsync(
        HostIsolatedUnitCleanupAppPayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (!IsValidAppId(payload.AppId))
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_app_id", "应用标识格式不合法");
        }

        var unitIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in _knownUnits.Keys)
        {
            if (string.Equals(key.AppId, payload.AppId, StringComparison.Ordinal))
            {
                unitIds.Add(key.UnitId);
            }
        }

        var appBridgeDir = Path.Combine(_bridgeRootDirectory, payload.AppId);
        if (Directory.Exists(appBridgeDir) && new DirectoryInfo(appBridgeDir).LinkTarget is null)
        {
            foreach (var entry in Directory.EnumerateDirectories(appBridgeDir))
            {
                var name = Path.GetFileName(entry);
                if (IsValidUnitId(name))
                {
                    unitIds.Add(name);
                }
            }
        }

        var cleaned = 0;
        foreach (var unitId in unitIds)
        {
            await StopAsync(
                new HostIsolatedUnitStopPayload(payload.AppId, unitId, CleanupBridge: true),
                cancellationToken).ConfigureAwait(false);
            cleaned++;
        }

        return new HostIsolatedUnitCleanupAppResult(payload.AppId, cleaned);
    }

    /// <summary>
    /// 校验应用标识与隔离单元标识合法性并在违规时抛出强类型桥接异常
    /// </summary>
    /// <param name="appId">待校验应用标识</param>
    /// <param name="unitId">待校验隔离单元标识</param>
    private static void EnsureValidIdentifiers(string? appId, string? unitId)
    {
        if (!IsValidAppId(appId))
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_app_id", "应用标识仅允许 1-64 位小写字母, 数字与连字符");
        }

        if (!IsValidUnitId(unitId))
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_unit_id", "隔离单元标识必须是 16-32 位小写十六进制字符串");
        }
    }

    /// <summary>
    /// 校验隔离单元启动载荷的可执行程序路径, 参数数组与 cgroup v2 配额范围
    /// </summary>
    /// <param name="payload">待校验的启动规格</param>
    private static void ValidateStartSpec(HostIsolatedUnitStartPayload payload)
    {
        if (string.IsNullOrWhiteSpace(payload.Executable) ||
            !payload.Executable.StartsWith('/') ||
            payload.Executable.IndexOfAny(['\\', '\0']) >= 0 ||
            payload.Executable.Any(char.IsControl))
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_executable", "可执行文件必须是无控制字符的绝对路径");
        }

        var exeSegments = payload.Executable.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (exeSegments.Length == 0 || exeSegments.Any(static s => s is "." or ".."))
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_executable", "可执行文件路径禁止包含相对遍历段");
        }

        if (payload.Arguments is null || payload.Arguments.Length > 256 ||
            payload.Arguments.Any(static a => a is null || a.Contains('\0')))
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_arguments", "命令行参数列表为空引用, 超出上限或包含空字符");
        }

        if (payload.PrivateShmSizeMb is < 16 or > 2048 ||
            payload.MemoryHighMb is < 32 or > 16384 ||
            payload.MemoryMaxMb is < 32 or > 16384 ||
            payload.MemoryMaxMb < payload.MemoryHighMb ||
            payload.CpuQuotaPercent is < 10 or > 1600 ||
            payload.TasksMax is < 16 or > 4096)
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_limits", "隔离单元资源配额超出安全边界");
        }
    }

    /// <summary>
    /// 校验绑定挂载源路径不含破坏 systemd BindPaths 语法的冒号, 空白或控制字符
    /// </summary>
    /// <param name="path">待校验宿主机绝对路径</param>
    /// <param name="paramName">参数名称</param>
    private static void ValidateMountPathForSystemd(string path, string paramName)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            !Path.IsPathFullyQualified(path) ||
            path.IndexOfAny([':', '\\', '\0', ' ', '\t', '\r', '\n']) >= 0 ||
            path.Any(char.IsControl))
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_bind_path", $"绑定路径参数 {paramName} 包含非法字符或不是绝对路径");
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(static s => s is "." or ".."))
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_bind_path", $"绑定路径参数 {paramName} 禁止包含路径遍历段");
        }
    }

    /// <summary>
    /// 构造严格限制在 5 项安全键白名单内的隔离单元环境变量映射表
    /// </summary>
    /// <param name="requested">调用方请求的可选附加环境变量</param>
    /// <returns>净化后的安全环境变量字典</returns>
    private static Dictionary<string, string> BuildSanitizedEnvironment(Dictionary<string, string>? requested)
    {
        var sanitized = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["HOME"] = "/tmp",
            ["LANG"] = "C.UTF-8",
            ["PATH"] = "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin",
        };

        if (requested is null)
        {
            return sanitized;
        }

        if (requested.Count > AllowedEnvironmentKeys.Count)
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_env", "环境变量条目数量超出安全白名单上限");
        }

        foreach (var (key, value) in requested)
        {
            if (string.IsNullOrWhiteSpace(key) || !AllowedEnvironmentKeys.Contains(key))
            {
                throw new HostBridgeException(400, "isolated_unit_invalid_env", $"禁止向隔离单元注入非白名单环境变量: {key}");
            }

            if (value is null || value.Length > 1024 || value.Any(char.IsControl))
            {
                throw new HostBridgeException(400, "isolated_unit_invalid_env", $"环境变量 {key} 取值包含控制字符或超出长度上限");
            }

            sanitized[key] = value;
        }

        return sanitized;
    }

    /// <summary>
    /// 创建并硬化桥接根目录 (0711), 应用级父目录 (0711) 与单实例桥接目录 (2770 双向隔离共享)
    /// </summary>
    /// <param name="appId">已核验的应用标识</param>
    /// <param name="unitId">已核验的单元标识</param>
    /// <param name="ownerUid">宿主机应用后端有效 UID</param>
    /// <returns>单实例专属桥接目录绝对路径</returns>
    private string EnsureBridgeDirectoryHierarchy(string appId, string unitId, uint ownerUid)
    {
        Directory.CreateDirectory(_bridgeRootDirectory);
        if (new DirectoryInfo(_bridgeRootDirectory).LinkTarget is not null)
        {
            throw new HostBridgeException(403, "isolated_unit_symlink_forbidden", "隔离桥接根目录禁止为符号链接");
        }

        var appDir = Path.Combine(_bridgeRootDirectory, appId);
        Directory.CreateDirectory(appDir);
        if (new DirectoryInfo(appDir).LinkTarget is not null)
        {
            throw new HostBridgeException(403, "isolated_unit_symlink_forbidden", "应用级桥接父目录禁止为符号链接");
        }

        var unitDir = Path.Combine(appDir, unitId);
        Directory.CreateDirectory(unitDir);
        if (new DirectoryInfo(unitDir).LinkTarget is not null)
        {
            throw new HostBridgeException(403, "isolated_unit_symlink_forbidden", "单元级桥接目录禁止为符号链接");
        }

        if (OperatingSystem.IsLinux())
        {
            const UnixFileMode traverseOnlyMode =
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

            TrySetUnixDirectoryMode(_bridgeRootDirectory, traverseOnlyMode);
            TrySetUnixDirectoryMode(appDir, traverseOnlyMode);
            ConfigureSharedBridgePermissions(unitDir, ownerUid);
        }

        return unitDir;
    }

    /// <summary>
    /// 校验并准备可选的桥接子目录, 确保其严格位于单实例桥接目录内部且非符号链接
    /// </summary>
    /// <param name="bridgeHostPath">单实例桥接目录绝对路径</param>
    /// <param name="bridgeSubdir">可选相对子路径</param>
    /// <param name="ownerUid">宿主机应用后端有效 UID</param>
    /// <returns>实际挂载到 /sandbox 的宿主机源目录路径</returns>
    private string ResolveBridgeMountSource(string bridgeHostPath, string? bridgeSubdir, uint ownerUid)
    {
        if (string.IsNullOrWhiteSpace(bridgeSubdir))
        {
            return bridgeHostPath;
        }

        var raw = bridgeSubdir.Trim();
        if (Path.IsPathRooted(raw) || raw.IndexOfAny(['\\', ':', '\0']) >= 0 || raw.Any(char.IsControl))
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_bridge_subdir", "桥接子目录必须是安全的相对路径");
        }

        var parts = raw.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(static p => p is "." or ".."))
        {
            throw new HostBridgeException(400, "isolated_unit_invalid_bridge_subdir", "桥接子目录禁止包含相对遍历段");
        }

        var current = bridgeHostPath;
        foreach (var part in parts)
        {
            current = Path.Combine(current, part);
            Directory.CreateDirectory(current);
            if (new DirectoryInfo(current).LinkTarget is not null)
            {
                throw new HostBridgeException(403, "isolated_unit_symlink_forbidden", "桥接子目录禁止包含符号链接");
            }

            if (OperatingSystem.IsLinux())
            {
                ConfigureSharedBridgePermissions(current, ownerUid);
            }
        }

        return current;
    }

    /// <summary>
    /// 为专属桥接目录配置宿主机应用后端 UID 与无特权隔离组共同访问的 2770 权限及可选默认 ACL
    /// </summary>
    /// <param name="directoryPath">待配置权限的桥接目录绝对路径</param>
    /// <param name="ownerUid">宿主机应用后端有效 UID</param>
    private void ConfigureSharedBridgePermissions(string directoryPath, uint ownerUid)
    {
        var isRoot = LinuxPeerCredentials.GetCurrentEffectiveUid() == 0;
        if (isRoot)
        {
            var groupGid = LookupGroupGid(_unprivilegedGroup) ?? 65534u;
            var targetOwner = ownerUid > 0 ? ownerUid : 0u;
            _ = LChown(directoryPath, targetOwner, groupGid);
            // 02770 (rwxrws---): 仅允许应用后端 UID 与无特权隔离单元组读写且新建套接字自动继承隔离组
            _ = Chmod(directoryPath, 0x5F8);
            TryApplyDefaultPosixAcl(directoryPath, targetOwner, groupGid);
        }
        else
        {
            TrySetUnixDirectoryMode(
                directoryPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute);
        }
    }

    /// <summary>
    /// 在宿主机安装了 setfacl 时为桥接目录附加默认双向 POSIX ACL 以便跨 UID 读取新建子文件
    /// </summary>
    /// <param name="directoryPath">桥接目录绝对路径</param>
    /// <param name="ownerUid">宿主机应用后端 UID</param>
    /// <param name="groupGid">无特权隔离单元组 GID</param>
    private static void TryApplyDefaultPosixAcl(string directoryPath, uint ownerUid, uint groupGid)
    {
        const string setfaclPath = "/usr/bin/setfacl";
        if (!File.Exists(setfaclPath))
        {
            return;
        }

        try
        {
            var spec = $"u:{ownerUid.ToString(CultureInfo.InvariantCulture)}:rwx,g:{groupGid.ToString(CultureInfo.InvariantCulture)}:rwx";
            var psi = new ProcessStartInfo(setfaclPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "-m", spec, "-d", "-m", spec, directoryPath },
            };
            HostEnvironmentSanitizer.Sanitize(psi);
            using var proc = Process.Start(psi);
            proc?.WaitForExit(1500);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    /// <summary>
    /// 在停止单元且保留桥接目录时将非符号链接产物所有权归还给应用后端 UID 以便封存读取
    /// </summary>
    /// <param name="bridgeHostPath">单实例桥接目录路径</param>
    /// <param name="ownerUid">宿主机应用后端 UID</param>
    private void ReclaimBridgeArtifactsForOwner(string bridgeHostPath, uint ownerUid)
    {
        if (!OperatingSystem.IsLinux() || LinuxPeerCredentials.GetCurrentEffectiveUid() != 0 || ownerUid == 0)
        {
            return;
        }

        if (new DirectoryInfo(bridgeHostPath).LinkTarget is not null)
        {
            return;
        }

        var groupGid = LookupGroupGid(_unprivilegedGroup) ?? 65534u;
        var pendingDirs = new Stack<string>();
        pendingDirs.Push(bridgeHostPath);
        while (pendingDirs.Count > 0)
        {
            var currentDir = pendingDirs.Pop();
            if (new DirectoryInfo(currentDir).LinkTarget is not null)
            {
                continue;
            }

            _ = LChown(currentDir, ownerUid, groupGid);
            try
            {
                foreach (var entry in new DirectoryInfo(currentDir).EnumerateFileSystemInfos())
                {
                    if (entry.LinkTarget is not null)
                    {
                        continue;
                    }

                    _ = LChown(entry.FullName, ownerUid, groupGid);
                    if (entry is DirectoryInfo subDir)
                    {
                        pendingDirs.Push(subDir.FullName);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// 安全递归删除单实例桥接目录, 先修正只读子目录权限且绝不跟随任何符号链接
    /// </summary>
    /// <param name="bridgeHostPath">待销毁的单实例桥接目录绝对路径</param>
    private static void DeleteBridgeDirectorySafely(string bridgeHostPath)
    {
        if (!Directory.Exists(bridgeHostPath))
        {
            return;
        }

        var rootInfo = new DirectoryInfo(bridgeHostPath);
        if (rootInfo.LinkTarget is not null)
        {
            rootInfo.Delete();
            return;
        }

        if (OperatingSystem.IsLinux())
        {
            var stack = new Stack<DirectoryInfo>();
            stack.Push(rootInfo);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                if (dir.LinkTarget is not null)
                {
                    continue;
                }

                TrySetUnixDirectoryMode(
                    dir.FullName,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                try
                {
                    foreach (var sub in dir.EnumerateDirectories())
                    {
                        if (sub.LinkTarget is null)
                        {
                            stack.Push(sub);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        Directory.Delete(bridgeHostPath, recursive: true);
    }

    /// <summary>
    /// 解析 systemctl show 输出的键值行文本
    /// </summary>
    /// <param name="stdout">标准输出原始文本</param>
    /// <returns>属性名到属性值的字典</returns>
    private static Dictionary<string, string> ParseSystemctlShowProperties(string? stdout)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return map;
        }

        foreach (var rawLine in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.TrimEnd('\r');
            var eq = line.IndexOf('=');
            if (eq > 0)
            {
                map[line[..eq].Trim()] = line[(eq + 1)..].Trim();
            }
        }

        return map;
    }

    /// <summary>
    /// 探测当前 Linux 宿主机 /etc/group 中可用的无特权组名 (优先 nogroup, 回退 nobody)
    /// </summary>
    /// <returns>无特权系统组名称</returns>
    private static string DetectUnprivilegedGroupName()
    {
        if (LookupGroupGid("nogroup").HasValue)
        {
            return "nogroup";
        }

        if (LookupGroupGid("nobody").HasValue)
        {
            return "nobody";
        }

        return "nogroup";
    }

    /// <summary>
    /// 从 /etc/group 只读解析指定系统组名对应的数字 GID
    /// </summary>
    /// <param name="groupName">待查询系统组名</param>
    /// <returns>解析到的数字 GID, 未命中或不可读时返回空值</returns>
    private static uint? LookupGroupGid(string groupName)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(groupName) || !File.Exists("/etc/group"))
        {
            return null;
        }

        try
        {
            foreach (var line in File.ReadLines("/etc/group"))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                {
                    continue;
                }

                var parts = line.Split(':');
                if (parts.Length >= 3 &&
                    string.Equals(parts[0], groupName, StringComparison.Ordinal) &&
                    uint.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var gid))
                {
                    return gid;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    /// <summary>
    /// 判断候选规范化路径是否等于指定父目录或位于其子树之下
    /// </summary>
    /// <param name="candidateFullPath">已规范化无尾斜杠的候选路径</param>
    /// <param name="protectedRoot">受保护父目录绝对路径</param>
    /// <returns>重叠或位于子树内时返回 true</returns>
    private static bool IsSameOrUnderDirectory(string candidateFullPath, string protectedRoot)
    {
        var normalizedRoot = Path.GetFullPath(protectedRoot).TrimEnd(Path.DirectorySeparatorChar);
        return string.Equals(candidateFullPath, normalizedRoot, StringComparison.Ordinal) ||
               candidateFullPath.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>
    /// 尽力设置 Linux 目录的 Unix 权限位, 非特权环境下忽略只读文件系统或非属主权限错误
    /// </summary>
    /// <param name="path">目录路径</param>
    /// <param name="mode">目标权限位</param>
    private static void TrySetUnixDirectoryMode(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, mode);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// 使用源生成 JSON 类型元数据反序列化非空请求载荷
    /// </summary>
    /// <typeparam name="T">目标契约类型</typeparam>
    /// <param name="payloadJson">原始 JSON 文本</param>
    /// <param name="typeInfo">源生成类型信息</param>
    /// <returns>反序列化后的强类型对象</returns>
    private static T DeserializePayload<T>(string? payloadJson, JsonTypeInfo<T> typeInfo) where T : class =>
        JsonSerializer.Deserialize(payloadJson ?? "{}", typeInfo) ?? throw new JsonException("Payload cannot be null.");

    /// <summary>
    /// 将强类型执行结果按源生成 JSON 元数据封装为成功 RPC 响应信封
    /// </summary>
    /// <typeparam name="T">结果契约类型</typeparam>
    /// <param name="requestId">请求追踪标识</param>
    /// <param name="value">结果对象</param>
    /// <param name="typeInfo">源生成类型信息</param>
    /// <returns>状态码为 200 的 RPC 响应信封</returns>
    private static HostRpcResponse SerializeReply<T>(string requestId, T value, JsonTypeInfo<T> typeInfo) =>
        new(requestId, Ok: true, StatusCode: 200, ResultJson: JsonSerializer.Serialize(value, typeInfo));

    /// <summary>
    /// 调用 POSIX lchown 在不跟随符号链接的前提下变更目标路径属主与属组
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="owner">目标 Linux UID</param>
    /// <param name="group">目标 Linux GID</param>
    /// <returns>系统调用返回码 (0 表示成功)</returns>
    [DllImport("libc", EntryPoint = "lchown", SetLastError = true)]
    private static extern int LChown([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint owner, uint group);

    /// <summary>
    /// 调用 POSIX chmod 设置包含 setgid 特殊位在内的完整八进制权限位
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="mode">POSIX mode_t 权限掩码</param>
    /// <returns>系统调用返回码 (0 表示成功)</returns>
    [DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
    private static extern int Chmod([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint mode);
}
