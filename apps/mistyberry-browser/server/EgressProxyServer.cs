using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 抽象出站代理的单次 DNS 解析与已核验 IP 套接字传输层, 支持无外网确定性防 DNS 重绑定测试
/// </summary>
internal interface IEgressUpstreamConnector
{
    /// <summary>
    /// 在建立连接前对目标主机名执行单次 DNS 查询并返回全部候选 IP 地址
    /// </summary>
    /// <param name="host">目标域名或字面量 IP</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>解析得到的候选 IP 列表</returns>
    Task<IReadOnlyList<IPAddress>> ResolveHostOnceAsync(string host, CancellationToken cancellationToken);

    /// <summary>
    /// 直接向已通过 IpSecurityGuard 核验的单一 IPAddress (或经配置的上游代理) 建立双向字节流, 严禁再次解析目标域名
    /// </summary>
    /// <param name="validatedAddress">已通过 SSRF 与内网门控校验的目标 IPAddress</param>
    /// <param name="port">目标 TCP 端口</param>
    /// <param name="upstreamProxyUrl">已通过出站检查且固定为 IP 的可选 HTTP 或 SOCKS5 代理地址</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已连通的上游双向字节流</returns>
    Task<Stream> ConnectValidatedAsync(
        IPAddress validatedAddress,
        int port,
        string? upstreamProxyUrl,
        CancellationToken cancellationToken);
}

/// <summary>
/// 使用操作系统套接字直接连接已验证 IPAddress 并支持串联 MistyBerry Ladder HTTP/SOCKS5 出口代理的默认传输实现
/// </summary>
/// <param name="onFallback">仅通知本会话执行了一次虚拟地址补查, 不传递查询内容</param>
internal sealed class SocketEgressUpstreamConnector(Action? onFallback = null) : IEgressUpstreamConnector
{
    /// <summary>
    /// 一次确定全部候选地址, 仅对纯虚拟映射补查实际地址, 字面量 IP 原样返回
    /// </summary>
    /// <param name="host">主机名或字面量 IP</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>候选 IP 集合</returns>
    public async Task<IReadOnlyList<IPAddress>> ResolveHostOnceAsync(string host, CancellationToken cancellationToken)
    {
        var clean = host.Trim().Trim('[', ']');
        if (IPAddress.TryParse(clean, out var literal))
        {
            return [literal];
        }

        var addresses = await Dns.GetHostAddressesAsync(clean, cancellationToken).ConfigureAwait(false);
        if (!VirtualDns.RequiresLookup(clean, addresses))
        {
            return addresses;
        }
        onFallback?.Invoke();
        return await VirtualDns.ResolveAsync(clean, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 直接按已核验 IPAddress 建立 TCP 连接, 或经上游 HTTP CONNECT / SOCKS5 代理按该已核验 IP 字节握手出站
    /// </summary>
    /// <param name="validatedAddress">已核验的目标 IPAddress</param>
    /// <param name="port">目标端口</param>
    /// <param name="upstreamProxyUrl">已在本次连接中解析并核验为 IP 的可选上游代理 URL</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>连接成功的 NetworkStream</returns>
    public async Task<Stream> ConnectValidatedAsync(
        IPAddress validatedAddress,
        int port,
        string? upstreamProxyUrl,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(upstreamProxyUrl))
        {
            var directSocket = new Socket(validatedAddress.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true,
            };
            try
            {
                await directSocket.ConnectAsync(new IPEndPoint(validatedAddress, port), cancellationToken).ConfigureAwait(false);
                return new NetworkStream(directSocket, ownsSocket: true);
            }
            catch
            {
                directSocket.Dispose();
                throw;
            }
        }

        var proxyUri = new Uri(upstreamProxyUrl, UriKind.Absolute);
        var proxyIp = IPAddress.Parse(proxyUri.IdnHost);
        var proxySocket = new Socket(proxyIp.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
        {
            NoDelay = true,
        };
        try
        {
            await proxySocket.ConnectAsync(new IPEndPoint(proxyIp, proxyUri.Port), cancellationToken).ConfigureAwait(false);
            var stream = new NetworkStream(proxySocket, ownsSocket: true);
            if (string.Equals(proxyUri.Scheme, "socks5", StringComparison.OrdinalIgnoreCase))
            {
                await PerformSocks5HandshakeAsync(stream, validatedAddress, port, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await PerformHttpConnectHandshakeAsync(stream, validatedAddress, port, cancellationToken).ConfigureAwait(false);
            }

            return stream;
        }
        catch
        {
            proxySocket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 与上游 SOCKS5 代理执行无认证握手并按已验证 IPAddress 建立隧道 (防止上游二次 DNS 重绑定)
    /// </summary>
    /// <param name="stream">上游代理流</param>
    /// <param name="validatedAddress">已验证目标 IP</param>
    /// <param name="port">目标端口</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>握手完成任务</returns>
    private static async Task PerformSocks5HandshakeAsync(
        Stream stream,
        IPAddress validatedAddress,
        int port,
        CancellationToken cancellationToken)
    {
        byte[] greeting = [0x05, 0x01, 0x00];
        await stream.WriteAsync(greeting, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        var methodReply = new byte[2];
        await ReadExactBytesAsync(stream, methodReply, cancellationToken).ConfigureAwait(false);
        if (methodReply[0] != 0x05 || methodReply[1] != 0x00)
        {
            throw new IOException("上游 SOCKS5 代理握手协商失败");
        }

        var effectiveIp = IpSecurityGuard.TryExtractEmbeddedIpv4(validatedAddress, out var v4) ? v4 : validatedAddress;
        var ipBytes = effectiveIp.GetAddressBytes();
        var atyp = effectiveIp.AddressFamily == AddressFamily.InterNetwork ? (byte)0x01 : (byte)0x04;
        var req = new byte[4 + ipBytes.Length + 2];
        req[0] = 0x05;
        req[1] = 0x01;
        req[2] = 0x00;
        req[3] = atyp;
        Buffer.BlockCopy(ipBytes, 0, req, 4, ipBytes.Length);
        req[4 + ipBytes.Length] = (byte)((port >> 8) & 0xFF);
        req[5 + ipBytes.Length] = (byte)(port & 0xFF);

        await stream.WriteAsync(req, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        var head = new byte[4];
        await ReadExactBytesAsync(stream, head, cancellationToken).ConfigureAwait(false);
        if (head[0] != 0x05 || head[1] != 0x00)
        {
            throw new IOException($"上游 SOCKS5 代理拒绝连接目标: 0x{head[1]:X2}");
        }

        var skipLen = head[3] switch
        {
            0x01 => 4 + 2,
            0x04 => 16 + 2,
            0x03 => -1,
            _ => throw new IOException("未知的 SOCKS5 绑定地址类型"),
        };
        if (skipLen == -1)
        {
            var domainLen = new byte[1];
            await ReadExactBytesAsync(stream, domainLen, cancellationToken).ConfigureAwait(false);
            skipLen = domainLen[0] + 2;
        }

        var tail = new byte[skipLen];
        await ReadExactBytesAsync(stream, tail, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 与上游 HTTP 代理执行 CONNECT 隧道握手并锁定已验证 IPAddress
    /// </summary>
    /// <param name="stream">上游代理流</param>
    /// <param name="validatedAddress">已验证目标 IP</param>
    /// <param name="port">目标端口</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>握手完成任务</returns>
    private static async Task PerformHttpConnectHandshakeAsync(
        Stream stream,
        IPAddress validatedAddress,
        int port,
        CancellationToken cancellationToken)
    {
        var effectiveIp = IpSecurityGuard.TryExtractEmbeddedIpv4(validatedAddress, out var v4) ? v4 : validatedAddress;
        var hostLiteral = effectiveIp.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{effectiveIp}]"
            : effectiveIp.ToString();
        var target = $"{hostLiteral}:{port.ToString(CultureInfo.InvariantCulture)}";
        var payload = Encoding.ASCII.GetBytes($"CONNECT {target} HTTP/1.1\r\nHost: {target}\r\nProxy-Connection: keep-alive\r\n\r\n");
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        var headerBuf = new List<byte>(256);
        var one = new byte[1];
        while (headerBuf.Count < 8192)
        {
            await ReadExactBytesAsync(stream, one, cancellationToken).ConfigureAwait(false);
            headerBuf.Add(one[0]);
            var count = headerBuf.Count;
            if (count >= 4 &&
                headerBuf[count - 4] == '\r' &&
                headerBuf[count - 3] == '\n' &&
                headerBuf[count - 2] == '\r' &&
                headerBuf[count - 1] == '\n')
            {
                break;
            }
        }

        var responseHead = Encoding.ASCII.GetString(headerBuf.ToArray());
        if (!responseHead.StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase) &&
            !responseHead.StartsWith("HTTP/1.0 200", StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("上游 HTTP CONNECT 代理未返回 200 隧道确认");
        }
    }

    /// <summary>
    /// 精确读取指定长度字节
    /// </summary>
    /// <param name="stream">输入流</param>
    /// <param name="buffer">目标缓冲区</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>读取完成任务</returns>
    private static async Task ReadExactBytesAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer[offset..], cancellationToken).ConfigureAwait(false);
            if (n <= 0)
            {
                throw new EndOfStreamException("上游代理握手期间连接提前关闭");
            }

            offset += n;
        }
    }
}

/// <summary>
/// 绑定在单会话专属 bridgeHostPath/egress-proxy.sock 上的零 TOCTOU 防 SSRF 正向 HTTP 与 CONNECT 代理网关
/// </summary>
internal sealed class EgressProxyServer : IAsyncDisposable
{
    /// <summary>
    /// 单次代理请求允许的最大 HTTP 请求头字节上限 (32 KiB)
    /// </summary>
    private const int MaxHeaderBytes = 32 * 1024;

    /// <summary>
    /// 会话内独立的不可变聚合样本, 不包含目标字符串
    /// </summary>
    private EgressSnapshot _snapshot = new();

    /// <summary>
    /// 多条并发隧道的计数更新锁, 不在锁内执行网络操作
    /// </summary>
    private readonly Lock _stats = new();

    /// <summary>
    /// 返回最近一次完整计数, 不触发网络请求
    /// </summary>
    internal EgressSnapshot Snapshot
    {
        get
        {
            lock (_stats)
            {
                return _snapshot;
            }
        }
    }

    /// <summary>
    /// 原子更新会话计数
    /// </summary>
    /// <param name="change">基于已有快照的更新函数</param>
    private void Record(Func<EgressSnapshot, EgressSnapshot> change)
    {
        lock (_stats)
        {
            _snapshot = change(_snapshot);
        }
    }

    /// <summary>
    /// 为两种代理协议统一统计建连结果, 截止时间只作用于建连握手
    /// </summary>
    /// <param name="ip">已放行且固定的目标</param>
    /// <param name="port">经过校验的端口</param>
    /// <param name="proxy">可选的已核验上游</param>
    /// <param name="ct">会话结束或内网授权撤销信号</param>
    /// <returns>建立完成的流</returns>
    private async Task<Stream> ConnectAsync(IPAddress ip, int port, string? proxy, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var start = Stopwatch.GetTimestamp();
        try
        {
            var stream = await _connector.ConnectValidatedAsync(ip, port, proxy, deadline.Token).ConfigureAwait(false);
            var elapsed = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var route = proxy is null ? "host" : new Uri(proxy).Scheme;
            var scope = IpSecurityGuard.ClassifyAddress(ip, out _) == IpAccessClassification.IntranetRestricted
                ? "intranet" : "public";
            Record(s => s with { Connected = s.Connected + 1, Route = route, Rule = scope, ConnectMs = elapsed });
            return stream;
        }
        catch (Exception error) when (!ct.IsCancellationRequested &&
            error is OperationCanceledException or SocketException or IOException or TimeoutException)
        {
            if (deadline.IsCancellationRequested || error is TimeoutException or SocketException { SocketErrorCode: SocketError.TimedOut })
            {
                Record(s => s with { Timeouts = s.Timeouts + 1 });
            }
            else
            {
                Record(s => s with { ConnectErrors = s.ConnectErrors + 1 });
            }
            throw new IOException("Upstream connect failed", error);
        }
    }

    /// <summary>
    /// 流式隧道复制共享缓冲区大小 (32 KiB)
    /// </summary>
    private const int PumpBufferBytes = 32 * 1024;

    /// <summary>
    /// 宿主机桥接目录内的代理 Unix 域套接字完整路径
    /// </summary>
    private readonly string _socketPath;

    /// <summary>
    /// 拥有当前浏览器会话的 OS 账号标识
    /// </summary>
    private readonly long _accountId;

    /// <summary>
    /// 当前会话绑定的会话仓标识
    /// </summary>
    private readonly string _profileId;

    /// <summary>
    /// 会话仓配置的可选上游代理地址
    /// </summary>
    private readonly string? _upstreamProxyUrl;

    /// <summary>
    /// 用于实时核验限时内网授权的存储门面
    /// </summary>
    private readonly BrowserStore _store;

    /// <summary>
    /// 用于写入阻断与内网访问审计事件的内核 SDK 客户端
    /// </summary>
    private readonly IMistyBerryKernelSdkClient _sdk;

    /// <summary>
    /// 可注入的单次 DNS 解析与已核验 IP 连接器
    /// </summary>
    private readonly IEgressUpstreamConnector _connector;

    /// <summary>
    /// 代理停止取消源
    /// </summary>
    private readonly CancellationTokenSource _shutdown = new();

    /// <summary>
    /// 会话本地授权, 撤销时切断使用本次授权的长连接
    /// </summary>
    private volatile CancellationTokenSource? _intranet;

    /// <summary>
    /// 为当前会话创建独立授权周期, 禁止探索舱扩大网络范围
    /// </summary>
    /// <param name="allow">允许访问受限内网段</param>
    internal void SetIntranet(bool allow)
    {
        var old = Interlocked.Exchange(ref _intranet, allow && Scout is null ? new CancellationTokenSource() : null);
        old?.Cancel();
    }

    /// <summary>
    /// 对已核验的目标或上游代理绑定本次内网授权, 撤销后拒绝复用旧隧道
    /// </summary>
    /// <param name="ip">单次解析后固定的目标地址</param>
    /// <param name="proxy">已固定地址的代理</param>
    /// <param name="ct">当前连接的关闭信号</param>
    /// <returns>仅内网通道需要附加的生命周期</returns>
    private CancellationTokenSource? RouteLifetime(IPAddress ip, string? proxy, CancellationToken ct)
    {
        if (IpSecurityGuard.ClassifyAddress(ip, out _) != IpAccessClassification.IntranetRestricted &&
            (proxy is null || IpSecurityGuard.ClassifyAddress(IPAddress.Parse(new Uri(proxy).IdnHost), out _) != IpAccessClassification.IntranetRestricted))
        {
            return null;
        }
        var permission = _intranet?.Token ?? new CancellationToken(true);
        permission.ThrowIfCancellationRequested();
        return CancellationTokenSource.CreateLinkedTokenSource(ct, permission);
    }

    /// <summary>
    /// Unix 域监听套接字句柄
    /// </summary>
    private Socket? _listener;

    /// <summary>
    /// 后台连接受理循环任务
    /// </summary>
    private Task? _acceptTask;

    /// <summary>
    /// 获取当前代理监听的 Unix 域套接字绝对路径
    /// </summary>
    public string SocketPath => _socketPath;

    /// <summary>
    /// 临时人工浏览绑定的唯一来源和结束时限
    /// </summary>
    internal ScoutSource? Scout { get; }

    /// <summary>
    /// 禁止新连接并等待所有现有传输结束, 用于离线核对前的网络切断
    /// </summary>
    /// <returns>所有隧道结束时完成的任务</returns>
    internal async Task DisconnectScoutAsync()
    {
        if (Scout is not null)
        {
            await _shutdown.CancelAsync();
            if (_acceptTask is not null)
            {
                await _acceptTask;
            }
        }
    }

    /// <summary>
    /// 创建绑定特定账号与会话仓的出站正向代理服务实例
    /// </summary>
    /// <param name="socketPath">监听 Unix 域套接字路径 (桥接目录/egress-proxy.sock)</param>
    /// <param name="accountId">归属 OS 账号标识</param>
    /// <param name="profileId">会话仓标识</param>
    /// <param name="upstreamProxyUrl">可选串联的上游代理地址</param>
    /// <param name="store">浏览器私库存储</param>
    /// <param name="sdk">内核 SDK 客户端 (已绑定适当调用追踪上下文)</param>
    /// <param name="connector">可选自定义上游连接器 (测试注入)</param>
    /// <param name="scout">可选临时探索会话范围</param>
    public EgressProxyServer(
        string socketPath,
        long accountId,
        string profileId,
        string? upstreamProxyUrl,
        BrowserStore store,
        IMistyBerryKernelSdkClient sdk,
        IEgressUpstreamConnector? connector = null,
        ScoutSource? scout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileId);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(sdk);
        if (accountId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(accountId));
        }

        _socketPath = Path.GetFullPath(socketPath);
        _accountId = accountId;
        _profileId = profileId;
        _upstreamProxyUrl = upstreamProxyUrl;
        _store = store;
        _sdk = sdk;
        _connector = connector ?? new SocketEgressUpstreamConnector(() =>
            Record(s => s with { FallbackDns = s.FallbackDns + 1 }));
        Scout = scout;
        if (scout is not null)
        {
            _shutdown.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(0, scout.ExpiresAt - store.NowMs())));
        }
    }

    /// <summary>
    /// 创建 0660 权限的 Unix 域代理套接字并在后台启动连接受理循环
    /// </summary>
    public void Start()
    {
        var dir = Path.GetDirectoryName(_socketPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (File.Exists(_socketPath))
        {
            File.Delete(_socketPath);
        }

        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(_socketPath));
        listener.Listen(64);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                _socketPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
        }

        _listener = listener;
        _acceptTask = AcceptLoopAsync(listener, _shutdown.Token);
    }

    /// <summary>
    /// 持续接受来自沙箱微桥接器的代理连接请求
    /// </summary>
    /// <param name="listener">已绑定的监听套接字</param>
    /// <param name="cancellationToken">停止信号</param>
    /// <returns>受理循环任务</returns>
    private async Task AcceptLoopAsync(Socket listener, CancellationToken cancellationToken)
    {
        var tasks = new List<Task>();
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var client = await listener.AcceptAsync(cancellationToken).ConfigureAwait(false);
                tasks.RemoveAll(static t => t.IsCompleted);
                tasks.Add(HandleClientConnectionAsync(client, cancellationToken));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // 停机关闭监听套接字时正常退出
        }

        if (tasks.Count > 0)
        {
            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 单连接异常已内部消化
            }
        }
    }

    /// <summary>
    /// 解析单条 HTTP 正向代理或 HTTPS CONNECT 隧道请求, 执行零 TOCTOU IP 核验并转发流量
    /// </summary>
    /// <param name="clientSocket">已接受的客户端 Unix 域套接字</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>连接处理完成任务</returns>
    private async Task HandleClientConnectionAsync(Socket clientSocket, CancellationToken cancellationToken)
    {
        using (clientSocket)
        {
            await using var clientStream = new NetworkStream(clientSocket, ownsSocket: false);
            var (headerText, bodyRemainder) = await ReadHttpHeaderBlockAsync(clientStream, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(headerText))
            {
                return;
            }

            var lines = headerText.Split("\r\n", StringSplitOptions.None);
            if (lines.Length == 0)
            {
                return;
            }

            var firstParts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (firstParts.Length < 3)
            {
                await WriteProxyResponseAsync(clientStream, "400 Bad Request", "Malformed proxy request", cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            var method = firstParts[0];
            var rawTarget = firstParts[1];

            if (string.Equals(method, "CONNECT", StringComparison.OrdinalIgnoreCase))
            {
                await HandleConnectTunnelAsync(clientStream, rawTarget, bodyRemainder, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (Scout is not null)
            {
                await WriteProxyResponseAsync(clientStream, "403 Forbidden", "HTTPS only", cancellationToken);
                return;
            }
            await HandlePlainHttpRequestAsync(clientStream, method, rawTarget, lines, bodyRemainder, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 处理 HTTPS/WSS CONNECT host:port 隧道请求, 单次解析 DNS 并验证全部候选 IP 后直接向锁定 IP 建立双向隧道
    /// </summary>
    /// <param name="clientStream">客户端流</param>
    /// <param name="authorityTarget">隧道目标主机与端口 (host:port)</param>
    /// <param name="initialRemainder">请求头之后预读到的首包字节</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>隧道完成任务</returns>
    private async Task HandleConnectTunnelAsync(
        Stream clientStream,
        string authorityTarget,
        ReadOnlyMemory<byte> initialRemainder,
        CancellationToken cancellationToken)
    {
        if (!TryParseConnectAuthority(authorityTarget, out var host, out var port))
        {
            await WriteProxyResponseAsync(clientStream, "400 Bad Request", "Invalid CONNECT authority", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var auditTarget = IpSecurityGuard.SanitizeUrlForAudit($"https://{host}:{port.ToString(CultureInfo.InvariantCulture)}/");
        var (allowedIp, proxy, blockCode) = await ResolveRouteAsync(host, port, auditTarget, cancellationToken)
            .ConfigureAwait(false);
        if (allowedIp is null)
        {
            await WriteProxyResponseAsync(
                    clientStream,
                    "403 Forbidden",
                    $"Blocked by MistyBerry Browser Egress Guard ({blockCode})",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        using var lifetime = RouteLifetime(allowedIp, proxy, cancellationToken);
        cancellationToken = lifetime?.Token ?? cancellationToken;
        Stream upstreamStream;
        try
        {
            upstreamStream = await ConnectAsync(allowedIp, port, proxy, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            await WriteProxyResponseAsync(clientStream, "502 Bad Gateway", "Upstream connect failed", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await using (upstreamStream)
        {
            var established = "HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray();
            await clientStream.WriteAsync(established, cancellationToken).ConfigureAwait(false);
            await clientStream.FlushAsync(cancellationToken).ConfigureAwait(false);

            if (!initialRemainder.IsEmpty)
            {
                await upstreamStream.WriteAsync(initialRemainder, cancellationToken).ConfigureAwait(false);
                await upstreamStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            var upTask = PumpHalfAsync(clientStream, upstreamStream, cancellationToken);
            var downTask = PumpHalfAsync(upstreamStream, clientStream, cancellationToken);
            await Task.WhenAll(upTask, downTask).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 处理明文 HTTP 正向代理请求, 拦截非 http:// 协议, 锁定已验证 IP 并回传原始上游响应 (不自动跟随 30x 以确保每跳重定向重新核验 IP)
    /// </summary>
    /// <param name="clientStream">客户端流</param>
    /// <param name="method">HTTP 方法</param>
    /// <param name="rawUrl">完整代理请求 URL</param>
    /// <param name="headerLines">原始请求头行数组</param>
    /// <param name="bodyRemainder">已预读的请求体前缀</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理请求完成任务</returns>
    private async Task HandlePlainHttpRequestAsync(
        Stream clientStream,
        string method,
        string rawUrl,
        string[] headerLines,
        ReadOnlyMemory<byte> bodyRemainder,
        CancellationToken cancellationToken)
    {
        if (!IpSecurityGuard.TryValidateHttpUrl(rawUrl, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            RecordRejection("unsupported_scheme");
            var blockedAudit = IpSecurityGuard.SanitizeUrlForAudit(rawUrl);
            await TryAuditEgressAsync("egress.scheme_blocked", blockedAudit, "denied", cancellationToken).ConfigureAwait(false);
            await WriteProxyResponseAsync(
                    clientStream,
                    "403 Forbidden",
                    "Blocked by MistyBerry Browser Egress Guard (unsupported_scheme)",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var auditTarget = IpSecurityGuard.SanitizeUrlForAudit(uri.AbsoluteUri);
        var (allowedIp, proxy, blockCode) = await ResolveRouteAsync(uri.Host, uri.Port, auditTarget, cancellationToken)
            .ConfigureAwait(false);
        if (allowedIp is null)
        {
            await WriteProxyResponseAsync(
                    clientStream,
                    "403 Forbidden",
                    $"Blocked by MistyBerry Browser Egress Guard ({blockCode})",
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        using var lifetime = RouteLifetime(allowedIp, proxy, cancellationToken);
        cancellationToken = lifetime?.Token ?? cancellationToken;
        Stream upstreamStream;
        try
        {
            upstreamStream = await ConnectAsync(allowedIp, uri.Port, proxy, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            await WriteProxyResponseAsync(clientStream, "502 Bad Gateway", "Upstream connect failed", cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await using (upstreamStream)
        {
            var pathAndQuery = string.IsNullOrEmpty(uri.PathAndQuery) ? "/" : uri.PathAndQuery;
            var hostHeader = uri.IsDefaultPort
                ? uri.IdnHost
                : $"{uri.IdnHost}:{uri.Port.ToString(CultureInfo.InvariantCulture)}";

            var sb = new StringBuilder(512);
            sb.Append(method).Append(' ').Append(pathAndQuery).Append(" HTTP/1.1\r\n");
            var hasHost = false;
            long contentLength = 0;

            for (var i = 1; i < headerLines.Length; i++)
            {
                var line = headerLines[i];
                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }

                var colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }

                var headerName = line[..colon].Trim();
                var headerVal = line[(colon + 1)..].Trim();
                if (headerName.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(headerName, "Connection", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(headerName, "Keep-Alive", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(headerName, "Host", StringComparison.OrdinalIgnoreCase))
                {
                    hasHost = true;
                    sb.Append("Host: ").Append(hostHeader).Append("\r\n");
                    continue;
                }

                if (string.Equals(headerName, "Content-Length", StringComparison.OrdinalIgnoreCase) &&
                    long.TryParse(headerVal, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedLen) &&
                    parsedLen > 0)
                {
                    contentLength = parsedLen;
                }

                sb.Append(headerName).Append(": ").Append(headerVal).Append("\r\n");
            }

            if (!hasHost)
            {
                sb.Append("Host: ").Append(hostHeader).Append("\r\n");
            }

            sb.Append("Connection: close\r\n\r\n");
            var rewrittenHead = Encoding.ASCII.GetBytes(sb.ToString());
            await upstreamStream.WriteAsync(rewrittenHead, cancellationToken).ConfigureAwait(false);

            var forwardedBody = 0L;
            if (!bodyRemainder.IsEmpty)
            {
                var sliceLen = contentLength > 0
                    ? (int)Math.Min(bodyRemainder.Length, contentLength)
                    : bodyRemainder.Length;
                await upstreamStream.WriteAsync(bodyRemainder[..sliceLen], cancellationToken).ConfigureAwait(false);
                forwardedBody += sliceLen;
            }

            if (contentLength > forwardedBody)
            {
                await CopyBoundedBytesAsync(clientStream, upstreamStream, contentLength - forwardedBody, cancellationToken)
                    .ConfigureAwait(false);
            }

            await upstreamStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            await PumpHalfAsync(upstreamStream, clientStream, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 每次连接分别验证网页与用户配置的上游代理, 防止利用第二跳访问未授权内网
    /// </summary>
    /// <param name="host">网页主机</param>
    /// <param name="port">网页端口</param>
    /// <param name="target">脱敏审计目标</param>
    /// <param name="ct">取消解析与授权查询的信号</param>
    /// <returns>目标地址, 已固定地址的可选代理和决策码, 任一跳拒绝时目标为空</returns>
    private async Task<(IPAddress? Address, string? Proxy, string Code)> ResolveRouteAsync(
        string host, int port, string target, CancellationToken ct)
    {
        var (address, code) = await ResolveAndAuthorizeTargetAsync(host, port, target, ct);
        if (address is null)
        {
            RecordRejection(code);
            return (null, null, code);
        }
        if (string.IsNullOrEmpty(_upstreamProxyUrl))
        {
            return (address, null, code);
        }

        var proxy = new Uri(_upstreamProxyUrl);
        var (proxyIp, proxyCode) = await ResolveAndAuthorizeTargetAsync(proxy.IdnHost, proxy.Port, "upstream-proxy", ct);
        if (proxyIp is null)
        {
            RecordRejection(proxyCode);
            return (null, null, proxyCode);
        }
        return (address, new UriBuilder(proxy.Scheme, proxyIp.ToString(), proxy.Port).Uri.AbsoluteUri, code);
    }

    /// <summary>
    /// 仅按解析与策略归类一次拒绝, 不记录目标或原始异常
    /// </summary>
    /// <param name="code">出站门禁结果</param>
    private void RecordRejection(string code)
    {
        if (code is "dns_resolution_failed" or "dns_empty_records")
        {
            Record(s => s with { DnsErrors = s.DnsErrors + 1 });
        }
        else
        {
            Record(s => s with { Blocked = s.Blocked + 1 });
        }
    }

    /// <summary>
    /// 对目标域名执行唯一一次 DNS 查询并核验全部返回的 IP 记录, 任一记录命中违规即整次拒绝以彻底杜绝多记录 DNS 重绑定
    /// </summary>
    /// <param name="host">请求主机名或 IP</param>
    /// <param name="port">目标端口</param>
    /// <param name="sanitizedAuditTarget">已剥离查询串的审计目标</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>放行时返回锁定的首选 IPAddress, 拒绝时返回 null 与拒绝码</returns>
    internal async Task<(IPAddress? ValidatedIp, string ReasonCode)> ResolveAndAuthorizeTargetAsync(
        string host,
        int port,
        string sanitizedAuditTarget,
        CancellationToken cancellationToken)
    {
        var cleanHost = host.Trim().Trim('[', ']').ToLowerInvariant();
        if (Scout is not null && (port != 443 || Scout.ExpiresAt <= _store.NowMs() || _shutdown.IsCancellationRequested ||
            !cleanHost.Equals(new Uri(Scout.Url).IdnHost, StringComparison.OrdinalIgnoreCase)))
        {
            return (null, "scout_scope_denied");
        }
        if (cleanHost is "localhost" || cleanHost.EndsWith(".localhost", StringComparison.Ordinal))
        {
            await TryAuditEgressAsync("egress.ssrf_blocked", sanitizedAuditTarget, "denied", cancellationToken)
                .ConfigureAwait(false);
            return (null, "ssrf_blocked_localhost");
        }

        if (IPAddress.TryParse(cleanHost, out _))
        {
            Record(s => s with { Literals = s.Literals + 1 });
        }
        else
        {
            Record(s => s with { SystemDns = s.SystemDns + 1 });
        }
        IReadOnlyList<IPAddress> candidates;
        try
        {
            candidates = await _connector.ResolveHostOnceAsync(cleanHost, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            return (null, "dns_resolution_failed");
        }

        if (candidates.Count == 0)
        {
            return (null, "dns_empty_records");
        }

        IPAddress? selected = null;
        string? matchedGrantId = null;
        foreach (var ip in candidates)
        {
            string? currentGrantId = null;
            var decision = IpSecurityGuard.EvaluateEndpoint(ip, port);
            if (Scout is null && decision.ReasonCode == "intranet_grant_required")
            {
                currentGrantId = _intranet is { IsCancellationRequested: false } ? $"session:{_accountId}" : null;
                decision = IpSecurityGuard.EvaluateEndpoint(ip, port, (_, _) => currentGrantId is not null);
            }

            if (!decision.Allowed)
            {
                await TryAuditEgressAsync($"egress.{decision.ReasonCode}", sanitizedAuditTarget, "denied", cancellationToken)
                    .ConfigureAwait(false);
                return (null, decision.ReasonCode);
            }

            selected ??= ip;
            matchedGrantId ??= currentGrantId;
        }

        if (matchedGrantId is not null)
        {
            await TryAuditEgressAsync("egress.intranet_authorized", $"{sanitizedAuditTarget} (grant:{matchedGrantId})", "success", cancellationToken)
                .ConfigureAwait(false);
        }

        return (selected, "allowed");
    }

    /// <summary>
    /// 解析 CONNECT host:port 目标文本 (支持 [IPv6]:port)
    /// </summary>
    /// <param name="authority">原始 authority 文本</param>
    /// <param name="host">解析出的主机或 IP</param>
    /// <param name="port">解析出的端口号</param>
    /// <returns>格式有效时返回 true</returns>
    private static bool TryParseConnectAuthority(string authority, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        if (string.IsNullOrWhiteSpace(authority))
        {
            return false;
        }

        var trimmed = authority.Trim();
        if (trimmed.StartsWith('['))
        {
            var closeBracket = trimmed.IndexOf(']');
            if (closeBracket <= 1 || closeBracket + 2 >= trimmed.Length || trimmed[closeBracket + 1] != ':')
            {
                return false;
            }

            host = trimmed[1..closeBracket];
            return int.TryParse(trimmed[(closeBracket + 2)..], NumberStyles.None, CultureInfo.InvariantCulture, out port) &&
                   port is > 0 and <= 65535;
        }

        var colon = trimmed.LastIndexOf(':');
        if (colon <= 0 || colon == trimmed.Length - 1)
        {
            return false;
        }

        host = trimmed[..colon];
        return int.TryParse(trimmed[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out port) &&
               port is > 0 and <= 65535;
    }

    /// <summary>
    /// 从代理连接流读取完整 HTTP 请求头块并返回多读到的请求体首包字节
    /// </summary>
    /// <param name="stream">输入流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>ASCII 请求头文本与剩余字节切片</returns>
    private static async Task<(string HeaderText, ReadOnlyMemory<byte> Remainder)> ReadHttpHeaderBlockAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxHeaderBytes];
        var total = 0;
        while (total < MaxHeaderBytes)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, MaxHeaderBytes - total), cancellationToken)
                .ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            total += read;
            var delim = FindHeaderTerminator(buffer.AsSpan(0, total));
            if (delim >= 0)
            {
                var headerText = Encoding.ASCII.GetString(buffer, 0, delim);
                var remStart = delim + 4;
                var remLen = total - remStart;
                return (headerText, remLen > 0 ? buffer.AsMemory(remStart, remLen) : ReadOnlyMemory<byte>.Empty);
            }
        }

        return (string.Empty, ReadOnlyMemory<byte>.Empty);
    }

    /// <summary>
    /// 在字节切片中定位首个 \r\n\r\n 分隔符起始下标
    /// </summary>
    /// <param name="span">待扫描字节切片</param>
    /// <returns>找到时返回起始偏移, 否则返回 -1</returns>
    private static int FindHeaderTerminator(ReadOnlySpan<byte> span)
    {
        for (var i = 0; i <= span.Length - 4; i++)
        {
            if (span[i] == (byte)'\r' &&
                span[i + 1] == (byte)'\n' &&
                span[i + 2] == (byte)'\r' &&
                span[i + 3] == (byte)'\n')
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 向客户端流输出简洁的纯文本 HTTP 代理错误响应
    /// </summary>
    /// <param name="stream">客户端流</param>
    /// <param name="statusText">HTTP 状态码及短语</param>
    /// <param name="body">纯文本响应体</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>输出完成任务</returns>
    private static async Task WriteProxyResponseAsync(
        Stream stream,
        string statusText,
        string body,
        CancellationToken cancellationToken)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body + "\n");
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {statusText}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {bodyBytes.Length.ToString(CultureInfo.InvariantCulture)}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(bodyBytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 按精确字节上限从输入流复制请求体至上游流
    /// </summary>
    /// <param name="source">输入流</param>
    /// <param name="destination">目标流</param>
    /// <param name="remainingBytes">待复制字节数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>复制完成任务</returns>
    private static async Task CopyBoundedBytesAsync(
        Stream source,
        Stream destination,
        long remainingBytes,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(PumpBufferBytes);
        try
        {
            var left = remainingBytes;
            while (left > 0)
            {
                var toRead = (int)Math.Min(PumpBufferBytes, left);
                var read = await source.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                left -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 单向流式转发直到对端关闭或取消
    /// </summary>
    /// <param name="source">读取端流</param>
    /// <param name="destination">写入端流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>转发完成任务</returns>
    private static async Task PumpHalfAsync(
        Stream source,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(PumpBufferBytes);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, PumpBufferBytes), cancellationToken)
                    .ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // 隧道关闭时静默收尾
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 尽力向内核滚动审计库写入已剥离 Query 令牌的出站安全事件
    /// </summary>
    /// <param name="action">动作分类名</param>
    /// <param name="sanitizedTarget">已脱敏的目标地址</param>
    /// <param name="outcome">执行结果 (success 或 denied)</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>审计完成任务</returns>
    private async Task TryAuditEgressAsync(
        string action,
        string sanitizedTarget,
        string outcome,
        CancellationToken cancellationToken)
    {
        try
        {
            await _sdk.WriteAuditAsync(
                    new MistyBerrySdkAuditWriteRequest(
                        "browser.egress",
                        action,
                        sanitizedTarget,
                        outcome,
                        $"profile:{_profileId}"),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or OperationCanceledException)
        {
            // 独立开发或内核审计不可达时不阻塞阻断决策
        }
    }

    /// <summary>
    /// 关闭代理监听套接字并删除残留 Unix 域套接字文件
    /// </summary>
    /// <returns>释放完成任务</returns>
    public async ValueTask DisposeAsync()
    {
        SetIntranet(false);
        await _shutdown.CancelAsync().ConfigureAwait(false);
        if (_listener is not null)
        {
            try
            {
                _listener.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // 已释放时忽略
            }

            _listener = null;
        }

        if (_acceptTask is not null)
        {
            try
            {
                await _acceptTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 清理阶段忽略
            }
        }

        try
        {
            if (File.Exists(_socketPath))
            {
                File.Delete(_socketPath);
            }
        }
        catch (IOException)
        {
            // 桥接目录已被宿主擦除时忽略
        }

        _shutdown.Dispose();
    }
}
