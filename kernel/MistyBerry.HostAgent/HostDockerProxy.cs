using System.Net.Sockets;
using System.Text;
using MistyBerry.HostBridge;

namespace MistyBerry.HostAgent;

/// <summary>
/// 通过固定本地套接字转发受限的容器引擎请求
/// </summary>
internal static class HostDockerProxy
{
    /// <summary>
    /// 请求和响应的字节上限 (16 MiB)
    /// </summary>
    private const int Limit = 16 * 1024 * 1024;

    /// <summary>
    /// 禁用网络代理, 重定向和凭据持久化
    /// </summary>
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = async (_, ct) =>
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await socket.ConnectAsync(new UnixDomainSocketEndPoint("/var/run/docker.sock"), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    });

    /// <summary>
    /// 校验容器引擎请求方法与相对路径白名单并返回规范化校验结果
    /// </summary>
    /// <param name="method">HTTP 请求方法</param>
    /// <param name="path">相对容器引擎接口路径及查询参数</param>
    internal static void ValidateDockerPath(string method, string path)
    {
        if (method is not ("GET" or "HEAD" or "POST" or "PUT" or "DELETE")
            || string.IsNullOrEmpty(path) || path.Length > 8192 || !path.StartsWith('/')
            || path.StartsWith("//", StringComparison.Ordinal) || path.Contains('\\') || path.Contains('#')
            || path.Any(char.IsControl))
        {
            throw new HostBridgeException(400, "docker_invalid_request", "容器请求方法或路径无效");
        }

        var segments = Uri.UnescapeDataString(path.Split('?', 2)[0]).Split('/');
        var index = segments.Length > 1 && segments[1].StartsWith('v') && Version.TryParse(segments[1].AsSpan(1), out _) ? 2 : 1;
        if (index >= segments.Length || segments.Any(s => s is "." or ".." || s.Contains('\\') || s.Any(char.IsControl))
            || segments[index] is not ("_ping" or "version" or "info" or "containers" or "images" or "networks"
                or "volumes" or "system" or "events" or "exec" or "build" or "distribution"))
        {
            throw new HostBridgeException(400, "docker_invalid_path", "容器接口路径无效");
        }
    }

    /// <summary>
    /// 建立至本地容器引擎 Unix 域套接字的原始双向字节流
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>连接成功的套接字流</returns>
    internal static async Task<NetworkStream> ConnectRawAsync(CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint("/var/run/docker.sock"), ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch (Exception ex)
        {
            socket.Dispose();
            throw new HostBridgeException(502, "docker_unavailable", "无法通过本地套接字访问容器引擎", ex);
        }
    }

    /// <summary>
    /// 校验方法和相对本地引擎的路径并限制双向正文长度
    /// </summary>
    /// <param name="request">已授权的容器操作</param>
    /// <param name="ct">取消信号</param>
    /// <returns>容器引擎响应</returns>
    internal static async Task<HostDockerProxyResult> SendAsync(HostDockerProxyPayload request, CancellationToken ct)
    {
        var path = request.Path;
        ValidateDockerPath(request.Method, path);
        if (request.Body != null && request.Method is "GET" or "HEAD")
        {
            throw new HostBridgeException(400, "docker_invalid_request", "容器请求方法或路径无效");
        }
        using var message = new HttpRequestMessage(new HttpMethod(request.Method), "http://localhost" + path);
        if (request.Body != null)
        {
            if (Encoding.UTF8.GetByteCount(request.Body) > Limit)
            {
                throw new HostBridgeException(413, "docker_body_too_large", "容器请求正文过大");
            }
            message.Content = new StringContent(request.Body, Encoding.UTF8, "application/json");
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var response = await Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var bytes = new byte[Limit + 1];
            var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, timeout.Token);
            if (count > Limit)
            {
                throw new HostBridgeException(413, "docker_body_too_large", "容器响应正文过大");
            }
            return new((int)response.StatusCode, response.Content.Headers.ContentType?.ToString(),
                Encoding.UTF8.GetString(bytes, 0, count));
        }
        catch (HttpRequestException ex)
        {
            throw new HostBridgeException(502, "docker_unavailable", "无法通过本地套接字访问容器引擎", ex);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new HostBridgeException(504, "docker_timeout", "容器请求超时");
        }
    }
}
