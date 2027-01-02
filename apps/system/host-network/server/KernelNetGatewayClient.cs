using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.AppSdk;

namespace MistyBerry.Network.Server;

/// <summary>
/// 经 MISTYBERRY_KERNEL_SDK_SOCKET Unix 域套接字零反射调用微内核 /sdk/v1/host/net/* 受控网关的客户端
/// </summary>
internal sealed class KernelNetGatewayClient : IDisposable
{
    /// <summary>
    /// 绑定至微内核 SDK Unix 域套接字的专用 HTTP 客户端, 本地独立开发模式下为空
    /// </summary>
    private readonly HttpClient? _http;

    /// <summary>
    /// 当前是否处于微内核托管运行模式
    /// </summary>
    private readonly bool _isKernelHosted;

    /// <summary>
    /// 根据应用运行时环境初始化内核网络受控网关客户端
    /// </summary>
    /// <param name="runtime">当前软件包运行时环境元数据</param>
    public KernelNetGatewayClient(MistyBerryAppRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        _isKernelHosted = runtime.IsKernelHosted;
        if (!_isKernelHosted)
        {
            return;
        }

        var socketPath = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvKernelSdkSocket)
            ?? throw new InvalidOperationException($"托管模式下缺少环境变量 {MistyBerryAppHost.EnvKernelSdkSocket}");
        var instanceToken = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvInstanceToken)
            ?? throw new InvalidOperationException($"托管模式下缺少环境变量 {MistyBerryAppHost.EnvInstanceToken}");

        var fullSocketPath = Path.GetFullPath(socketPath);
        var handler = new SocketsHttpHandler
        {
            ResponseDrainTimeout = TimeSpan.Zero,
            ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(fullSocketPath), ct).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };

        _http = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://mistyberry-kernel-sdk.local"),
            Timeout = TimeSpan.FromSeconds(45),
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", instanceToken);
    }

    /// <summary>
    /// 获取当前是否在微内核托管模式下连接了真实系统能力网关
    /// </summary>
    public bool IsKernelHosted => _isKernelHosted;

    /// <summary>
    /// 调用 GET /sdk/v1/host/net/snapshot 获取宿主机实时网卡, 路由与回滚状态快照
    /// </summary>
    /// <param name="caller">可选在途调用方身份, 用于透传 X-MistyBerry-Trace-Id</param>
    /// <param name="english">是否请求英文错误消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>宿主机网络快照与连接可用标记</returns>
    public async Task<(KernelHostNetSnapshot Snapshot, bool Connected)> GetSnapshotAsync(
        MistyBerryCallerIdentity? caller,
        bool english,
        CancellationToken ct)
    {
        if (!_isKernelHosted || _http is null)
        {
            return (CreateStandaloneFallbackSnapshot(), false);
        }

        var snapshot = await SendAsync(
            HttpMethod.Get,
            "/sdk/v1/host/net/snapshot",
            payload: (object?)null,
            requestTypeInfo: null,
            NetworkJsonContext.Default.KernelHostNetSnapshot,
            caller,
            english,
            ct).ConfigureAwait(false);

        return (snapshot, true);
    }

    /// <summary>
    /// 调用 POST /sdk/v1/host/net/keygen 生成 X25519 密钥对或由已有私钥推导公钥
    /// </summary>
    /// <param name="privateKey">可选已有私钥 Base64</param>
    /// <param name="caller">已通过管理员与短时 Sudo 核验的在途调用方身份</param>
    /// <param name="english">是否请求英文错误消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>X25519 密钥对与预共享密钥</returns>
    public async Task<KernelWireGuardKeyPair> KeygenAsync(
        string? privateKey,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        if (!_isKernelHosted || _http is null)
        {
            if (!string.IsNullOrWhiteSpace(privateKey))
            {
                var normalizedPriv = WireGuardCryptoAndIpam.NormalizeWireGuardKey(
                    privateKey,
                    "invalid_private_key",
                    "WireGuard 私钥格式无效, 必须为 32 字节 Base64",
                    "Invalid WireGuard private key; expected 32-byte Base64");
                var pub = WireGuardCryptoAndIpam.DerivePublicKeyLocal(normalizedPriv);
                var localGen = WireGuardCryptoAndIpam.GenerateKeyPairLocal();
                return new KernelWireGuardKeyPair(normalizedPriv, pub, localGen.PresharedKey);
            }

            return WireGuardCryptoAndIpam.GenerateKeyPairLocal();
        }

        return await SendAsync(
            HttpMethod.Post,
            "/sdk/v1/host/net/keygen",
            new KernelWireGuardKeygenRequest(privateKey),
            NetworkJsonContext.Default.KernelWireGuardKeygenRequest,
            NetworkJsonContext.Default.KernelWireGuardKeyPair,
            caller,
            english,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用 POST /sdk/v1/host/net/nic/apply 应用宿主机物理网卡持久化配置并启动可选 30 秒回滚保护
    /// </summary>
    /// <param name="request">物理网卡应用参数</param>
    /// <param name="caller">已核验管理员与 Sudo 的在途身份</param>
    /// <param name="english">是否请求英文错误消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>应用后的最新快照与待确认回滚令牌</returns>
    public async Task<KernelHostNetApplyResult> ApplyNicAsync(
        KernelHostNetNicApplyRequest request,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        if (!_isKernelHosted || _http is null)
        {
            return new KernelHostNetApplyResult(CreateStandaloneFallbackSnapshot(), null);
        }

        return await SendAsync(
            HttpMethod.Post,
            "/sdk/v1/host/net/nic/apply",
            request,
            NetworkJsonContext.Default.KernelHostNetNicApplyRequest,
            NetworkJsonContext.Default.KernelHostNetApplyResult,
            caller,
            english,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用 POST /sdk/v1/host/net/rollback/confirm 确认保留当前网络变更并解除 30 秒倒计时
    /// </summary>
    /// <param name="payload">回滚令牌载荷</param>
    /// <param name="caller">已核验管理员的在途身份</param>
    /// <param name="english">是否请求英文错误消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>确认后的最新快照</returns>
    public async Task<KernelHostNetApplyResult> ConfirmRollbackAsync(
        RollbackTokenInput payload,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        if (!_isKernelHosted || _http is null)
        {
            return new KernelHostNetApplyResult(CreateStandaloneFallbackSnapshot(), null);
        }

        return await SendAsync(
            HttpMethod.Post,
            "/sdk/v1/host/net/rollback/confirm",
            payload,
            NetworkJsonContext.Default.RollbackTokenInput,
            NetworkJsonContext.Default.KernelHostNetApplyResult,
            caller,
            english,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用 POST /sdk/v1/host/net/rollback/revert 立即执行手动回滚恢复到变更前网络配置
    /// </summary>
    /// <param name="payload">可选回滚令牌载荷</param>
    /// <param name="caller">已核验管理员的在途身份</param>
    /// <param name="english">是否请求英文错误消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>回滚完成后的最新快照</returns>
    public async Task<KernelHostNetApplyResult> RevertRollbackAsync(
        RollbackTokenInput payload,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        if (!_isKernelHosted || _http is null)
        {
            return new KernelHostNetApplyResult(CreateStandaloneFallbackSnapshot(), null);
        }

        return await SendAsync(
            HttpMethod.Post,
            "/sdk/v1/host/net/rollback/revert",
            payload,
            NetworkJsonContext.Default.RollbackTokenInput,
            NetworkJsonContext.Default.KernelHostNetApplyResult,
            caller,
            english,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用 POST /sdk/v1/host/net/wg/apply 在宿主机创建或热同步 WireGuard 虚拟网卡及对端配置
    /// </summary>
    /// <param name="request">含解密私钥的同步规格</param>
    /// <param name="caller">已核验管理员与 Sudo 的在途身份</param>
    /// <param name="english">是否请求英文错误消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>同步后的最新宿主机网络快照</returns>
    public async Task<KernelHostNetApplyResult> ApplyWireGuardAsync(
        KernelWireGuardApplyRequest request,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        if (!_isKernelHosted || _http is null)
        {
            return new KernelHostNetApplyResult(CreateStandaloneFallbackSnapshot(), null);
        }

        return await SendAsync(
            HttpMethod.Post,
            "/sdk/v1/host/net/wg/apply",
            request,
            NetworkJsonContext.Default.KernelWireGuardApplyRequest,
            NetworkJsonContext.Default.KernelHostNetApplyResult,
            caller,
            english,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用 POST /sdk/v1/host/net/wg/down 停止并清理指定 WireGuard 虚拟网卡及其防火墙与路由规则
    /// </summary>
    /// <param name="interfaceName">WireGuard 接口名称</param>
    /// <param name="caller">已核验管理员与 Sudo 的在途身份</param>
    /// <param name="english">是否请求英文错误消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>清理后的最新宿主机网络快照</returns>
    public async Task<KernelHostNetApplyResult> DownWireGuardAsync(
        string interfaceName,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        if (!_isKernelHosted || _http is null)
        {
            return new KernelHostNetApplyResult(CreateStandaloneFallbackSnapshot(), null);
        }

        return await SendAsync(
            HttpMethod.Post,
            "/sdk/v1/host/net/wg/down",
            new KernelWireGuardDownRequest(interfaceName),
            NetworkJsonContext.Default.KernelWireGuardDownRequest,
            NetworkJsonContext.Default.KernelHostNetApplyResult,
            caller,
            english,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用 POST /sdk/v1/host/net/diagnose 执行受控 ICMP Ping 或 TCP 端口测速
    /// </summary>
    /// <param name="request">受控诊断请求</param>
    /// <param name="caller">已认证的在途调用方身份</param>
    /// <param name="english">是否请求英文错误消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>诊断结果与延迟</returns>
    public async Task<NetworkDiagnoseResponse> DiagnoseAsync(
        KernelHostNetDiagnoseRequest request,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        if (!_isKernelHosted || _http is null)
        {
            var msg = english
                ? "Host network gateway is unavailable in standalone local preview mode"
                : "独立本地开发模式下未连接宿主机网络网关";
            return new NetworkDiagnoseResponse(false, msg, msg, null);
        }

        return await SendAsync(
            HttpMethod.Post,
            "/sdk/v1/host/net/diagnose",
            request,
            NetworkJsonContext.Default.KernelHostNetDiagnoseRequest,
            NetworkJsonContext.Default.NetworkDiagnoseResponse,
            caller,
            english,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用系统包专属 POST /sdk/v1/host/net/reconcile 在开机或守护进程重启后幂等恢复全部 WireGuard 状态
    /// </summary>
    /// <param name="request">需要确保拉起与确保拆除的 WireGuard 接口清单</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>恢复完成任务</returns>
    public async Task ReconcileWireGuardAsync(
        KernelWireGuardReconcileRequest request,
        CancellationToken ct)
    {
        if (!_isKernelHosted || _http is null)
        {
            return;
        }

        using var httpReq = new HttpRequestMessage(HttpMethod.Post, "/sdk/v1/host/net/reconcile")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(request, NetworkJsonContext.Default.KernelWireGuardReconcileRequest),
                Encoding.UTF8,
                "application/json"),
        };

        using var response = await _http.SendAsync(httpReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw await ReadSdkErrorAsync(response, english: false, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 发送带在途 X-MistyBerry-Trace-Id 与语言头的零反射 JSON 请求并解析响应
    /// </summary>
    /// <typeparam name="TPayload">请求体契约类型</typeparam>
    /// <typeparam name="TResponse">响应体契约类型</typeparam>
    /// <param name="method">HTTP 方法</param>
    /// <param name="path">目标 SDK 网关路径</param>
    /// <param name="payload">可选请求体对象</param>
    /// <param name="requestTypeInfo">请求体源生成类型信息</param>
    /// <param name="responseTypeInfo">响应体源生成类型信息</param>
    /// <param name="caller">可选在途调用方身份</param>
    /// <param name="english">是否偏好英文响应</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>强类型反序列化响应</returns>
    private async Task<TResponse> SendAsync<TPayload, TResponse>(
        HttpMethod method,
        string path,
        TPayload? payload,
        JsonTypeInfo<TPayload>? requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        MistyBerryCallerIdentity? caller,
        bool english,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, path);
        if (caller is not null && !string.IsNullOrWhiteSpace(caller.TraceId))
        {
            req.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderTraceId, caller.TraceId);
        }

        req.Headers.AcceptLanguage.ParseAdd(english ? "en-US" : "zh-CN");
        if (payload is not null && requestTypeInfo is not null)
        {
            var json = JsonSerializer.Serialize(payload, requestTypeInfo);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var resp = await _http!.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw await ReadSdkErrorAsync(resp, english, ct).ConfigureAwait(false);
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var parsed = await JsonSerializer.DeserializeAsync(stream, responseTypeInfo, ct).ConfigureAwait(false);
        return parsed ?? throw new NetworkError(
            StatusCodes.Status502BadGateway,
            "empty_sdk_response",
            "宿主机网络网关返回了空响应",
            "Host network gateway returned an empty response");
    }

    /// <summary>
    /// 从非 2xx 网关响应解析标准 { code, message } 结构化异常
    /// </summary>
    /// <param name="response">非成功 HTTP 响应</param>
    /// <param name="english">是否偏好英文回退说明</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>保留上游状态码与错误码的业务异常</returns>
    private static async Task<NetworkError> ReadSdkErrorAsync(
        HttpResponseMessage response,
        bool english,
        CancellationToken ct)
    {
        var status = (int)response.StatusCode;
        try
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(body))
            {
                var err = JsonSerializer.Deserialize(body, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
                if (err is not null && !string.IsNullOrWhiteSpace(err.Code))
                {
                    var text = !string.IsNullOrWhiteSpace(err.Message)
                        ? err.Message
                        : (english ? "Host network operation failed" : "宿主机网络操作失败");
                    return new NetworkError(status, err.Code, text, text);
                }
            }
        }
        catch (JsonException)
        {
            // 非 JSON 错误体时回退至默认双语说明
        }

        var fallbackCode = status == StatusCodes.Status403Forbidden ? "sudo_elevation_required" : $"http_{status}";
        return new NetworkError(
            status is >= 400 and <= 599 ? status : StatusCodes.Status502BadGateway,
            fallbackCode,
            "宿主机网络能力调用失败",
            "Host network capability request failed");
    }

    /// <summary>
    /// 构造脱离微内核独立本地调试时的空快照回退对象
    /// </summary>
    /// <returns>离线空网络快照</returns>
    private static KernelHostNetSnapshot CreateStandaloneFallbackSnapshot() => new(
        Interfaces: [],
        Routes: [],
        DnsServers: [],
        PrimaryPersistenceBackend: "unmanaged",
        ManagementInterfaces: [],
        PendingRollback: null);

    /// <summary>
    /// 释放底层 Unix 域套接字 HTTP 客户端
    /// </summary>
    public void Dispose()
    {
        _http?.Dispose();
    }
}
