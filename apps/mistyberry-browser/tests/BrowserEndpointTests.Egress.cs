using System.Net;
using System.Net.Sockets;
using System.Text;
using MistyBerry.Browser.NetBridge;
using MistyBerry.Browser.Server;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 用真实的 TCP 与 Unix 代理通道测试连接前的逐跳地址决策, 全程不依赖外网
/// </summary>
public sealed partial class BrowserEndpointTests
{
    /// <summary>
    /// 提供确定性地址并在即将拨号时记录参数, 不创建任何外部连接
    /// </summary>
    private sealed class RecordingConnector : IEgressUpstreamConnector
    {
        /// <summary>
        /// 保存单次代理请求经过的解析顺序, 用于确认无第二次按域名拨号
        /// </summary>
        public List<string> Queries { get; } = [];

        /// <summary>
        /// 记录授权通过后拟拨号的目标地址
        /// </summary>
        public IPAddress? Destination { get; private set; }

        /// <summary>
        /// 记录经验证并替换为地址字面量的上游代理
        /// </summary>
        public string? Proxy { get; private set; }

        /// <summary>
        /// 返回公网, 混合或回环测试记录, 未知主机拒绝解析
        /// </summary>
        /// <param name="host">代理请求中的主机名</param>
        /// <param name="cancellationToken">取消解析的信号</param>
        /// <returns>仅在内存中使用的候选地址</returns>
        public Task<IReadOnlyList<IPAddress>> ResolveHostOnceAsync(string host, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Queries.Add(host);
            IReadOnlyList<IPAddress> addresses = host switch
            {
                "timeout.test" => [IPAddress.Parse("8.8.4.4")],
                "refused.test" => [IPAddress.Parse("1.0.0.1")],
                "public.test" => [IPAddress.Parse("8.8.8.8")],
                "mixed.test" => [IPAddress.Parse("8.8.8.8"), IPAddress.Parse("::ffff:169.254.169.254")],
                "proxy.test" => [IPAddress.Parse("1.1.1.1")],
                "private.test" => [IPAddress.Loopback],
                _ => [],
            };
            return Task.FromResult(addresses);
        }

        /// <summary>
        /// 记录实际连接参数后以空流结束隧道, 避免向真实地址发包
        /// </summary>
        /// <param name="validatedAddress">通过门禁的目标地址</param>
        /// <param name="port">目标端口</param>
        /// <param name="upstreamProxyUrl">可选上游代理 URL</param>
        /// <param name="cancellationToken">取消连接的信号</param>
        /// <returns>不产生网络副作用的流</returns>
        public Task<Stream> ConnectValidatedAsync(
            IPAddress validatedAddress, int port, string? upstreamProxyUrl, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (validatedAddress.Equals(IPAddress.Parse("8.8.4.4")))
            {
                throw new SocketException((int)SocketError.TimedOut);
            }
            if (validatedAddress.Equals(IPAddress.Parse("1.0.0.1")))
            {
                throw new IOException();
            }
            Destination = validatedAddress;
            Proxy = upstreamProxyUrl;
            return Task.FromResult(Stream.Null);
        }
    }

    /// <summary>
    /// 混合地址和回环代理在建连前被拒绝, 合法代理与目标分别只解析一次并固定为 IP
    /// </summary>
    /// <param name="host">目标网页主机</param>
    /// <param name="upstream">会话仓配置的可选代理</param>
    /// <param name="allowed">是否预期建立隧道</param>
    /// <returns>限定十秒的沙箱出站链路验证任务</returns>
    [Theory]
    [InlineData("missing.test", null, false)]
    [InlineData("timeout.test", null, false)]
    [InlineData("refused.test", null, false)]
    [InlineData("mixed.test", null, false)]
    [InlineData("public.test", "http://private.test:8080", false)]
    [InlineData("public.test", "http://proxy.test:8080", true)]
    [InlineData("public.test", null, true)]
    public async Task TunnelPinsEachHopAndRejectsMixedAnswers(string host, string? upstream, bool allowed)
    {
        var connector = new RecordingConnector();
        var path = Path.Combine(_root, "proxy.sock");
        var store = _app.Services.GetRequiredService<BrowserStore>();
        await using var proxy = new EgressProxyServer(path, Caller.AccountId, await ProfileAsync(), upstream, store, _sdk, connector);
        proxy.Start();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = deadline.Token;
        await using var relay = new NetBridgeRelay(new NetBridgeOptions(0, path));
        relay.Start(ct);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, relay.BoundPort, ct);
        await using var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT {host}:443 HTTP/1.1\r\nHost: {host}\r\n\r\n"), ct);
        client.Client.Shutdown(SocketShutdown.Send);
        using var reader = new StreamReader(stream);
        var response = await reader.ReadToEndAsync(ct);
        Assert.Equal(upstream is null ? [host] : new[] { host, new Uri(upstream).Host }, connector.Queries);
        var metrics = proxy.Snapshot;
        Assert.Equal(connector.Queries.Count, metrics.SystemDns);
        if (allowed)
        {
            Assert.Equal(1, metrics.Connected);
            Assert.Equal(upstream is null ? "host" : "http", metrics.Route);
            Assert.Equal("public", metrics.Rule);
            Assert.StartsWith("HTTP/1.1 200", response);
            Assert.Equal(IPAddress.Parse("8.8.8.8"), connector.Destination);
            Assert.Equal(upstream is null ? null : "http://1.1.1.1:8080/", connector.Proxy);
        }
        else if (host is "timeout.test" or "refused.test")
        {
            Assert.StartsWith("HTTP/1.1 502", response);
            Assert.Equal(host == "timeout.test" ? 1 : 0, metrics.Timeouts);
            Assert.Equal(host == "refused.test" ? 1 : 0, metrics.ConnectErrors);
        }
        else if (host == "missing.test")
        {
            Assert.Equal(1, metrics.DnsErrors);
            Assert.Equal(0, metrics.Blocked);
        }
        else
        {
            Assert.Equal(1, metrics.Blocked);
            Assert.StartsWith("HTTP/1.1 403", response);
            Assert.Contains("ssrf_blocked_address", response);
            Assert.Null(connector.Destination);
            Assert.Equal("denied", Assert.Single(_sdk.AuditEntries).Outcome);
        }
    }

    /// <summary>
    /// 显式启用联网冒烟时通过真实代理隧道校验公网域名解析, TLS 证书和 HTTP 响应
    /// </summary>
    /// <returns>限定二十秒的公网访问验证任务</returns>
    [Fact]
    public async Task PublicTunnelSmokeAsync()
    {
        if (Environment.GetEnvironmentVariable("MISTYBERRY_BROWSER_NETWORK_TEST") != "1")
        {
            return;
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = deadline.Token;
        var path = Path.Combine(_root, "public.sock");
        var store = _app.Services.GetRequiredService<BrowserStore>();
        await using var proxy = new EgressProxyServer(path, Caller.AccountId, await ProfileAsync(), null, store, _sdk);
        proxy.Start();
        await using var relay = new NetBridgeRelay(new NetBridgeOptions(0, path));
        relay.Start(ct);
        using var client = new HttpClient(new SocketsHttpHandler
        {
            Proxy = new WebProxy(IPAddress.Loopback.ToString(), relay.BoundPort),
            AllowAutoRedirect = false,
        });
        using var response = await client.GetAsync("https://example.com/", ct);
        response.EnsureSuccessStatusCode();
        Assert.Contains("Example Domain", await response.Content.ReadAsStringAsync(ct));
    }
}
