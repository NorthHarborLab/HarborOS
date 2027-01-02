using System.Globalization;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace MistyBerry.DataStudio.Drivers;

/// <summary>
/// 每次请求独占一个 RESP2 会话, 以字节长度编解码并限制响应资源
/// </summary>
internal sealed class AotRedisClient : IDisposable
{
    /// <summary>
    /// 由客户端持有并在断开时释放的底层连接
    /// </summary>
    private readonly TcpClient socket = new();

    /// <summary>
    /// 会话超时与请求取消信号
    /// </summary>
    private readonly CancellationTokenSource timeout;

    /// <summary>
    /// 明文或加密传输流
    /// </summary>
    private Stream stream = Stream.Null;

    /// <summary>
    /// 复用接收空间以解析可能跨多次读取的 Redis 回复
    /// </summary>
    private readonly byte[] buffer = new byte[8192];

    /// <summary>
    /// 下一未读字节的位置
    /// </summary>
    private int position;

    /// <summary>
    /// 缓冲区有效字节数
    /// </summary>
    private int length;

    /// <summary>
    /// 单次请求剩余可接收字节数
    /// </summary>
    private int remaining = 8 * 1024 * 1024;

    /// <summary>
    /// 限制嵌套数组分配总量
    /// </summary>
    private int elements = 100_000;

    /// <summary>
    /// 严格验证键与内容的文本编码, 避免替换字符造成误写
    /// </summary>
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>
    /// 绑定请求截止时间
    /// </summary>
    /// <param name="ct">取消信号</param>
    private AotRedisClient(CancellationToken ct)
    {
        timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
    }

    /// <summary>
    /// 建立连接并按配置进行证书校验, AUTH 与 SELECT
    /// </summary>
    /// <param name="settings">已解析的连接配置</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>完成认证的独占连接</returns>
    internal static async Task<AotRedisClient> ConnectAsync(DataStudioConnectionSettings settings, CancellationToken ct)
    {
        var client = new AotRedisClient(ct);
        try
        {
            var token = client.timeout.Token;
            await client.socket.ConnectAsync(settings.Host!, settings.Port ?? 6379, token);
            client.stream = client.socket.GetStream();
            if (settings.SslMode is "require" or "verify-ca" or "verify-full")
            {
                var tls = new SslStream(client.stream);
                client.stream = tls;
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = settings.Host! }, token);
            }

            if (!string.IsNullOrEmpty(settings.Password))
            {
                await client.ExecuteAsync(string.IsNullOrEmpty(settings.Username)
                    ? ["AUTH", settings.Password] : ["AUTH", settings.Username, settings.Password]);
            }
            await client.ExecuteAsync("SELECT", (settings.RedisDatabase ?? 0).ToString(CultureInfo.InvariantCulture));
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 发送一个参数数组并读取一个完整响应
    /// </summary>
    /// <param name="parts">命令与参数</param>
    /// <returns>文本, 空值或嵌套数组</returns>
    internal async Task<object?> ExecuteAsync(params string[] parts)
    {
        using (var request = new MemoryStream())
        {
            request.Write(Encoding.ASCII.GetBytes($"*{parts.Length}\r\n"));
            foreach (var part in parts)
            {
                var bytes = Utf8.GetBytes(part);
                request.Write(Encoding.ASCII.GetBytes($"${bytes.Length}\r\n"));
                request.Write(bytes);
                request.Write("\r\n"u8);
            }
            await stream.WriteAsync(request.GetBuffer().AsMemory(0, (int)request.Length), timeout.Token);
            return await ReadAsync(0);
        }
    }

    /// <summary>
    /// 从缓冲区读取下一字节, 拒绝过长响应或提前断开
    /// </summary>
    /// <returns>下一字节</returns>
    private async ValueTask<byte> NextAsync()
    {
        if (--remaining < 0)
        {
            throw new InvalidDataException();
        }
        if (position == length)
        {
            length = await stream.ReadAsync(buffer, timeout.Token);
            position = 0;
            if (length == 0)
            {
                throw new EndOfStreamException();
            }
        }
        return buffer[position++];
    }

    /// <summary>
    /// 解析简单字符串, 整数, 错误, 批量字符串及数组
    /// </summary>
    /// <param name="depth">当前嵌套深度</param>
    /// <returns>解码后的值</returns>
    private async Task<object?> ReadAsync(int depth)
    {
        var marker = (char)await NextAsync();
        var line = new List<byte>();
        byte current;
        while ((current = await NextAsync()) != 13)
        {
            if (line.Count >= 65536)
            {
                throw new InvalidDataException();
            }
            line.Add(current);
        }
        if (await NextAsync() != 10 || depth > 16)
        {
            throw new InvalidDataException();
        }
        var text = Utf8.GetString(line.ToArray());
        if (marker == '-')
        {
            throw new DataStudioException(400, "redis_error", "Redis 拒绝命令, 请检查认证, 权限与参数");
        }
        if (marker is '+' or ':')
        {
            return text;
        }
        if (marker is not ('$' or '*') || !int.TryParse(text, CultureInfo.InvariantCulture, out var count) ||
            count < -1 || count > remaining)
        {
            throw new InvalidDataException();
        }
        if (count == -1)
        {
            return null;
        }
        if (marker == '*')
        {
            if ((elements -= count) < 0)
            {
                throw new InvalidDataException();
            }
            var values = new object?[count];
            for (var i = 0; i < count; i++)
            {
                values[i] = await ReadAsync(depth + 1);
            }
            return values;
        }

        var bytes = new byte[count];
        var buffered = Math.Min(count, length - position);
        buffer.AsSpan(position, buffered).CopyTo(bytes);
        position += buffered;
        remaining -= count;
        await stream.ReadExactlyAsync(bytes.AsMemory(buffered), timeout.Token);
        if (await NextAsync() != 13 || await NextAsync() != 10)
        {
            throw new InvalidDataException();
        }
        return Utf8.GetString(bytes);
    }

    /// <summary>
    /// 关闭传输流与连接
    /// </summary>
    public void Dispose()
    {
        stream.Dispose();
        socket.Dispose();
        timeout.Dispose();
    }
}
