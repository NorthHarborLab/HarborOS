using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 描述宿主机浏览器与 Xvfb 虚拟显示环境的运行时探测快照
/// </summary>
/// <param name="RuntimeAvailable">浏览器与 Xvfb 是否同时就绪可用</param>
/// <param name="BrowserBinary">探测到的宿主机 Chromium 或 Chrome 路径</param>
/// <param name="XvfbAvailable">探测到 /usr/bin/Xvfb 可执行文件时为 true</param>
public sealed record BrowserHostRuntimeInfo(
    bool RuntimeAvailable,
    string? BrowserBinary,
    bool XvfbAvailable);

/// <summary>
/// 探测宿主机安装的 Debian Chromium 或 Ubuntu Google Chrome 及 Xvfb 可执行文件
/// </summary>
public static class BrowserRuntimeProbe
{
    /// <summary>
    /// 按优先级依次探测的标准系统浏览器可执行路径候选表
    /// </summary>
    private static readonly string[] CandidateBrowserPaths =
    [
        "/usr/bin/chromium",
        "/usr/bin/chromium-browser",
        "/usr/bin/google-chrome",
        "/usr/bin/google-chrome-stable",
    ];

    /// <summary>
    /// 标准 Xvfb 虚拟帧缓冲 X11 服务端路径
    /// </summary>
    private const string XvfbBinaryPath = "/usr/bin/Xvfb";

    /// <summary>
    /// 检查当前宿主机可用浏览器二进制与 Xvfb 状态
    /// </summary>
    /// <returns>探测到的宿主机运行时快照</returns>
    public static BrowserHostRuntimeInfo Probe()
    {
        string? browser = null;
        foreach (var candidate in CandidateBrowserPaths)
        {
            if (File.Exists(candidate))
            {
                browser = candidate;
                break;
            }
        }

        var xvfb = File.Exists(XvfbBinaryPath);
        return new BrowserHostRuntimeInfo(
            RuntimeAvailable: browser is not null && xvfb,
            BrowserBinary: browser,
            XvfbAvailable: xvfb);
    }

    /// <summary>
    /// 解析随包分发的只读资产, 在挂载前确保隔离身份可穿越目录并读取辅助程序
    /// </summary>
    /// <returns>严格位于应用私有服务端目录内的只读资产目录路径</returns>
    public static string ResolveReadOnlySandboxAssetsDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        var stagedRo = Path.Combine(baseDir, "sandbox-ro");
        var selected = Directory.Exists(stagedRo)
            ? stagedRo
            : Path.Combine(baseDir, "SandboxAssets");
        var fullDir = Path.GetFullPath(selected);

        if (OperatingSystem.IsLinux() && Directory.Exists(fullDir))
        {
            if (selected == stagedRo)
            {
                EnsureSandboxTraversal(fullDir);
            }
            TryEnsureExecutableMode(Path.Combine(fullDir, "mistyberry-browser-sandbox-init.sh"));
            TryEnsureExecutableMode(Path.Combine(fullDir, "mistyberry-browser-netbridge"));
            TryEnsureExecutableMode(Path.Combine(fullDir, "mistyberry-browser-portal"));
        }

        return fullDir;
    }

    /// <summary>
    /// 仅为只读绑定的 sandbox-ro 末级目录补齐穿越位, 不开放目录列表, 写入或私有父目录
    /// </summary>
    /// <param name="path">已安装应用目录中的 sandbox-ro 绝对路径, 不允许符号链接</param>
    /// <exception cref="IOException">挂载源不是预期的实体目录时拒绝修改权限</exception>
    internal static void EnsureSandboxTraversal(string path)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var directory = new DirectoryInfo(path);
        if (directory.Name != "sandbox-ro" || directory.LinkTarget is not null || !directory.Exists)
        {
            throw new IOException("浏览器只读资产目录无效");
        }

        // HostAgent 将此目录单独绑定到 /sandbox-ro, 单元身份不属于后端主组。
        var mode = directory.UnixFileMode;
        if ((mode & UnixFileMode.OtherExecute) == 0)
        {
            directory.UnixFileMode = mode | UnixFileMode.OtherExecute;
        }
    }

    /// <summary>
    /// 当当前后端用户拥有写权限时尽力为辅助脚本或微桥接程序补齐 0755 执行权限
    /// </summary>
    /// <param name="filePath">目标文件路径</param>
    private static void TryEnsureExecutableMode(string filePath)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(filePath))
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(
                filePath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 只读挂载环境下由沙箱初始化脚本复制到私有 /tmp 执行
        }
    }
}

/// <summary>
/// 定义与内核 /sdk/v1/host/isolated-units/* 通信管理瞬态 systemd 沙箱单元的客户端契约
/// </summary>
internal interface ISandboxUnitClient
{
    /// <summary>
    /// 获取当前客户端是否连接真实内核隔离沙箱驱动 (独立开发或单元测试桩返回 false)
    /// </summary>
    bool IsRealKernelSandbox { get; }

    /// <summary>
    /// 请求内核在 /run/mistyberry-iso 下预创建单会话专属 IPC 桥接目录
    /// </summary>
    /// <param name="unitId">16 至 32 位小写十六进制单元标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>桥接目录与挂载点信息</returns>
    Task<IsolatedUnitPrepareBridgeResponse> PrepareBridgeAsync(
        string unitId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 启动带 PrivateNetwork=yes, MountNS 黑洞隔离与 cgroup v2 硬限的瞬态隔离服务单元
    /// </summary>
    /// <param name="request">启动规格载荷</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>启动成功的单元状态回执</returns>
    Task<IsolatedUnitStartResponse> StartUnitAsync(
        IsolatedUnitStartRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 原子停止瞬态隔离单元进程组并按需保留桥接目录以执行加密封存
    /// </summary>
    /// <param name="unitId">单元标识</param>
    /// <param name="cleanupBridge">是否立即删除桥接目录</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>停止完成任务</returns>
    Task StopUnitAsync(
        string unitId,
        bool cleanupBridge,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 确保隔离单元已停止并彻底擦除宿主机桥接目录
    /// </summary>
    /// <param name="unitId">单元标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>擦除完成任务</returns>
    Task DeleteUnitAsync(
        string unitId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 查询指定瞬态隔离单元的实时运行状态
    /// </summary>
    /// <param name="unitId">单元标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>单元状态快照</returns>
    Task<IsolatedUnitStatusResponse> GetUnitStatusAsync(
        string unitId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 经 MISTYBERRY_KERNEL_SDK_SOCKET 与实例 Bearer 令牌调用内核瞬态隔离单元原语的零反射客户端
/// </summary>
internal sealed class KernelSandboxUnitClient : ISandboxUnitClient, IDisposable
{
    /// <summary>
    /// 绑定至内核 SDK Unix 域套接字的专用 HttpClient
    /// </summary>
    private readonly HttpClient _httpClient;

    /// <summary>
    /// 获取当前客户端固定为真实内核隔离沙箱驱动
    /// </summary>
    public bool IsRealKernelSandbox => true;

    /// <summary>
    /// 从内核托管环境变量读取套接字路径与实例令牌并构造隔离单元客户端
    /// </summary>
    /// <param name="kernelSdkSocketPath">内核 SDK Unix 域套接字路径</param>
    /// <param name="instanceToken">内核注入的单实例认证令牌</param>
    public KernelSandboxUnitClient(string kernelSdkSocketPath, string instanceToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kernelSdkSocketPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceToken);

        var fullSocket = Path.GetFullPath(kernelSdkSocketPath);
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(fullSocket), ct).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };

        _httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost"),
            Timeout = TimeSpan.FromSeconds(30),
        };
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", instanceToken);
    }

    /// <summary>
    /// 从当前进程环境变量构造内核隔离单元客户端
    /// </summary>
    /// <returns>绑定内核 SDK 套接字的客户端实例</returns>
    public static KernelSandboxUnitClient CreateFromEnvironment()
    {
        var socketPath = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvKernelSdkSocket);
        var token = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvInstanceToken);
        if (string.IsNullOrWhiteSpace(socketPath) || string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("缺少 MISTYBERRY_KERNEL_SDK_SOCKET 或 MISTYBERRY_APP_INSTANCE_TOKEN 环境变量");
        }

        return new KernelSandboxUnitClient(socketPath, token);
    }

    /// <summary>
    /// 调用 POST /sdk/v1/host/isolated-units/prepare-bridge 准备专属桥接目录
    /// </summary>
    /// <param name="unitId">隔离单元标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>桥接目录响应</returns>
    public Task<IsolatedUnitPrepareBridgeResponse> PrepareBridgeAsync(
        string unitId,
        CancellationToken cancellationToken = default) =>
        SendJsonAsync(
            HttpMethod.Post,
            "/sdk/v1/host/isolated-units/prepare-bridge",
            new IsolatedUnitPrepareBridgeRequest(unitId),
            BrowserJsonContext.Default.IsolatedUnitPrepareBridgeRequest,
            BrowserJsonContext.Default.IsolatedUnitPrepareBridgeResponse,
            cancellationToken);

    /// <summary>
    /// 调用 POST /sdk/v1/host/isolated-units/start 启动瞬态隔离服务单元
    /// </summary>
    /// <param name="request">启动请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>启动响应</returns>
    public Task<IsolatedUnitStartResponse> StartUnitAsync(
        IsolatedUnitStartRequest request,
        CancellationToken cancellationToken = default) =>
        SendJsonAsync(
            HttpMethod.Post,
            "/sdk/v1/host/isolated-units/start",
            request,
            BrowserJsonContext.Default.IsolatedUnitStartRequest,
            BrowserJsonContext.Default.IsolatedUnitStartResponse,
            cancellationToken);

    /// <summary>
    /// 调用 POST /sdk/v1/host/isolated-units/{unitId}/stop 停止隔离单元
    /// </summary>
    /// <param name="unitId">隔离单元标识</param>
    /// <param name="cleanupBridge">是否立即删除桥接目录</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>停止完成任务</returns>
    public async Task StopUnitAsync(
        string unitId,
        bool cleanupBridge,
        CancellationToken cancellationToken = default)
    {
        using var req = CreateJsonRequest(
            HttpMethod.Post,
            $"/sdk/v1/host/isolated-units/{Uri.EscapeDataString(unitId)}/stop",
            new IsolatedUnitStopRequest(cleanupBridge),
            BrowserJsonContext.Default.IsolatedUnitStopRequest);
        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(resp, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用 DELETE /sdk/v1/host/isolated-units/{unitId} 彻底停止并擦除桥接目录
    /// </summary>
    /// <param name="unitId">隔离单元标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除完成任务</returns>
    public async Task DeleteUnitAsync(
        string unitId,
        CancellationToken cancellationToken = default)
    {
        using var req = new HttpRequestMessage(
            HttpMethod.Delete,
            $"/sdk/v1/host/isolated-units/{Uri.EscapeDataString(unitId)}");
        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if ((int)resp.StatusCode == 404)
        {
            return;
        }

        await EnsureSuccessOrThrowAsync(resp, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 调用 GET /sdk/v1/host/isolated-units/{unitId} 查询单元存活状态
    /// </summary>
    /// <param name="unitId">隔离单元标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>状态响应</returns>
    public Task<IsolatedUnitStatusResponse> GetUnitStatusAsync(
        string unitId,
        CancellationToken cancellationToken = default) =>
        SendGetJsonAsync(
            $"/sdk/v1/host/isolated-units/{Uri.EscapeDataString(unitId)}",
            BrowserJsonContext.Default.IsolatedUnitStatusResponse,
            cancellationToken);

    /// <summary>
    /// 发送源生成 JSON 请求并反序列化响应
    /// </summary>
    /// <typeparam name="TRequest">请求类型</typeparam>
    /// <typeparam name="TResponse">响应类型</typeparam>
    /// <param name="method">HTTP 方法</param>
    /// <param name="path">请求路径</param>
    /// <param name="body">请求载荷</param>
    /// <param name="requestTypeInfo">请求源生成元数据</param>
    /// <param name="responseTypeInfo">响应源生成元数据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>反序列化响应实例</returns>
    private async Task<TResponse> SendJsonAsync<TRequest, TResponse>(
        HttpMethod method,
        string path,
        TRequest body,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken cancellationToken)
    {
        using var req = CreateJsonRequest(method, path, body, requestTypeInfo);
        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(resp, cancellationToken).ConfigureAwait(false);
        var bytes = await resp.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, responseTypeInfo)
               ?? throw new InvalidDataException("内核隔离单元网关返回空 JSON 载荷");
    }

    /// <summary>
    /// 发送无正文 GET 请求并按源生成类型解析响应
    /// </summary>
    /// <typeparam name="TResponse">响应类型</typeparam>
    /// <param name="path">请求路径</param>
    /// <param name="responseTypeInfo">响应源生成元数据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>反序列化响应实例</returns>
    private async Task<TResponse> SendGetJsonAsync<TResponse>(
        string path,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken cancellationToken)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(resp, cancellationToken).ConfigureAwait(false);
        var bytes = await resp.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, responseTypeInfo)
               ?? throw new InvalidDataException("内核隔离单元状态网关返回空 JSON 载荷");
    }

    /// <summary>
    /// 构造定长 UTF-8 JSON HttpRequestMessage
    /// </summary>
    /// <typeparam name="TRequest">请求类型</typeparam>
    /// <param name="method">HTTP 方法</param>
    /// <param name="path">路径</param>
    /// <param name="body">请求对象</param>
    /// <param name="requestTypeInfo">源生成类型信息</param>
    /// <returns>准备就绪的请求消息</returns>
    private static HttpRequestMessage CreateJsonRequest<TRequest>(
        HttpMethod method,
        string path,
        TRequest body,
        JsonTypeInfo<TRequest> requestTypeInfo)
    {
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(body, requestTypeInfo);
        var content = new ByteArrayContent(jsonBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = Encoding.UTF8.WebName,
        };
        return new HttpRequestMessage(method, path)
        {
            Content = content,
        };
    }

    /// <summary>
    /// 校验内核 SDK 响应状态码并在失败时转换为结构化 MistyBerrySdkException
    /// </summary>
    /// <param name="response">HTTP 响应消息</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>核验完成任务</returns>
    private static async Task EnsureSuccessOrThrowAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var payload = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (payload.Length > 0)
        {
            try
            {
                var err = JsonSerializer.Deserialize(payload, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
                if (err is not null && !string.IsNullOrWhiteSpace(err.Code))
                {
                    throw new MistyBerrySdkException((int)response.StatusCode, err.Code, err.Message ?? err.Code);
                }
            }
            catch (JsonException)
            {
                // 非标准错误体时回退通用状态码异常
            }
        }

        throw new MistyBerrySdkException(
            (int)response.StatusCode,
            "isolated_unit_error",
            $"内核隔离沙箱单元操作失败 (HTTP {(int)response.StatusCode})");
    }

    /// <summary>
    /// 释放底层 Unix 域套接字连接池
    /// </summary>
    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

/// <summary>
/// 用于脱离内核独立本地预览与纯内存单元测试的沙箱单元模拟驱动, 维护真实本地桥接目录与生命周期记录
/// </summary>
internal sealed class LocalSimulatedSandboxUnitClient : ISandboxUnitClient
{
    /// <summary>
    /// 模拟桥接根目录
    /// </summary>
    private readonly string _bridgesRoot;

    /// <summary>
    /// 记录每个模拟单元的桥接目录与当前状态
    /// </summary>
    private readonly ConcurrentDictionary<string, (string BridgeDir, bool Running, IsolatedUnitStartRequest? StartSpec)> _units =
        new(StringComparer.Ordinal);

    /// <summary>
    /// 获取当前客户端为内存模拟模式
    /// </summary>
    public bool IsRealKernelSandbox => false;

    /// <summary>
    /// 获取已记录的启动请求快照列表供单元测试断言安全参数
    /// </summary>
    public IReadOnlyList<IsolatedUnitStartRequest> RecordedStartRequests =>
        _units.Values
            .Where(static v => v.StartSpec is not null)
            .Select(static v => v.StartSpec!)
            .ToArray();

    /// <summary>
    /// 使用指定基础目录初始化本地模拟沙箱客户端
    /// </summary>
    /// <param name="baseDirectory">存放模拟桥接目录的父路径</param>
    public LocalSimulatedSandboxUnitClient(string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        _bridgesRoot = Path.Combine(Path.GetFullPath(baseDirectory), "sim-bridges");
        Directory.CreateDirectory(_bridgesRoot);
    }

    /// <summary>
    /// 在模拟根目录下创建 0700 单单元专属桥接目录及下载/上传/配置子目录
    /// </summary>
    /// <param name="unitId">单元标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>桥接目录响应</returns>
    public Task<IsolatedUnitPrepareBridgeResponse> PrepareBridgeAsync(
        string unitId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bridgePath = Path.Combine(_bridgesRoot, unitId);
        Directory.CreateDirectory(bridgePath);
        Directory.CreateDirectory(Path.Combine(bridgePath, "profile"));
        Directory.CreateDirectory(Path.Combine(bridgePath, "downloads"));
        Directory.CreateDirectory(Path.Combine(bridgePath, "uploads"));
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(bridgePath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        _units[unitId] = (bridgePath, false, null);
        return Task.FromResult(new IsolatedUnitPrepareBridgeResponse(unitId, bridgePath, "/sandbox", "/sandbox-ro"));
    }

    /// <summary>
    /// 记录单元启动规格并将模拟状态置为 running
    /// </summary>
    /// <param name="request">启动请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>运行状态响应</returns>
    public async Task<IsolatedUnitStartResponse> StartUnitAsync(
        IsolatedUnitStartRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!_units.TryGetValue(request.UnitId, out var existing))
        {
            var prepared = await PrepareBridgeAsync(request.UnitId, cancellationToken).ConfigureAwait(false);
            existing = (prepared.BridgeHostPath, false, null);
        }

        _units[request.UnitId] = (existing.BridgeDir, true, request);
        return new IsolatedUnitStartResponse(
            request.UnitId,
            $"mistyberry-iso-mistyberry-browser-{request.UnitId}.service",
            existing.BridgeDir,
            "/sandbox",
            "/sandbox-ro",
            "running");
    }

    /// <summary>
    /// 将模拟单元标记为停止并在 cleanupBridge 为 true 时擦除桥接目录
    /// </summary>
    /// <param name="unitId">单元标识</param>
    /// <param name="cleanupBridge">是否立即擦除桥接目录</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>停止任务</returns>
    public Task StopUnitAsync(
        string unitId,
        bool cleanupBridge,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_units.TryGetValue(unitId, out var existing))
        {
            _units[unitId] = (existing.BridgeDir, false, existing.StartSpec);
            if (cleanupBridge)
            {
                SafeDeleteDirectory(existing.BridgeDir);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 彻底移除模拟单元记录并擦除桥接目录
    /// </summary>
    /// <param name="unitId">单元标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除任务</returns>
    public Task DeleteUnitAsync(
        string unitId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_units.TryRemove(unitId, out var existing))
        {
            SafeDeleteDirectory(existing.BridgeDir);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 查询指定单元在内存模拟驱动中的桥接目录是否存在 (用于断言销毁擦除行为)
    /// </summary>
    /// <param name="unitId">单元标识</param>
    /// <returns>目录仍在磁盘存在时返回 true</returns>
    public bool BridgeDirectoryExists(string unitId) =>
        Directory.Exists(Path.Combine(_bridgesRoot, unitId));

    /// <summary>
    /// 获取模拟桥接目录路径
    /// </summary>
    /// <param name="unitId">单元标识</param>
    /// <returns>桥接目录绝对路径</returns>
    public string GetBridgePath(string unitId) =>
        Path.Combine(_bridgesRoot, unitId);

    /// <summary>
    /// 查询模拟单元状态
    /// </summary>
    /// <param name="unitId">单元标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>单元状态响应</returns>
    public Task<IsolatedUnitStatusResponse> GetUnitStatusAsync(
        string unitId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_units.TryGetValue(unitId, out var existing) && existing.Running)
        {
            return Task.FromResult(new IsolatedUnitStatusResponse(unitId, true, "running"));
        }

        return Task.FromResult(new IsolatedUnitStatusResponse(unitId, false, "stopped"));
    }

    /// <summary>
    /// 安全递归擦除本地目录
    /// </summary>
    /// <param name="path">待擦除目录路径</param>
    private static void SafeDeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
            // 忽略并发清理竞争
        }
    }
}
