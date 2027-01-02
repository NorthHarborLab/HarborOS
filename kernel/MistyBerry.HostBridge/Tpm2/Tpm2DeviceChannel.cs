using System.Buffers.Binary;
using System.Security.Cryptography;

namespace MistyBerry.HostBridge.Tpm2;

/// <summary>
/// 封装通过 Linux 内核 TPM 2.0 字符设备收发命令报文的安全通道
/// </summary>
internal sealed class Tpm2DeviceChannel
{
    /// <summary>
    /// 构造读写传输流的工厂委托
    /// </summary>
    private readonly Func<Stream> _streamFactory;

    /// <summary>
    /// 串行化 TPM 设备帧收发的互斥信号量
    /// </summary>
    private readonly SemaphoreSlim _ioGate = new(1, 1);

    /// <summary>
    /// 使用本地 TPM 2.0 设备路径初始化通信通道
    /// </summary>
    /// <param name="devicePath">TPM 资源管理器字符设备路径</param>
    public Tpm2DeviceChannel(string devicePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(devicePath);
        var resolvedPath = devicePath.Trim();
        _streamFactory = () => new FileStream(
            resolvedPath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.ReadWrite,
            bufferSize: 1,
            useAsync: false);
    }

    /// <summary>
    /// 为含多个瞬态句柄的操作打开独立设备会话
    /// </summary>
    /// <returns>由调用方释放的双工流</returns>
    internal Stream OpenSession() => _streamFactory();

    /// <summary>
    /// 向 TPM 设备发送单条命令帧并读取完整长度的响应报文
    /// </summary>
    /// <param name="commandFrame">构造完成的 TPM 2.0 命令帧</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>完整 TPM 2.0 响应字节数组</returns>
    public async Task<byte[]> ExecuteCommandAsync(
        byte[] commandFrame,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(commandFrame);

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using (var stream = _streamFactory())
            {
                return await ExchangeAsync(stream, commandFrame, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ioGate.Release();
        }
    }

    /// <summary>
    /// 在同一资源管理器会话内交换命令, 使瞬态句柄在调用期间持续有效
    /// </summary>
    /// <param name="stream">调用方独占的 TPM 设备流</param>
    /// <param name="commandFrame">单条 TPM 命令</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完整响应帧</returns>
    internal static async Task<byte[]> ExchangeAsync(
        Stream stream,
        byte[] commandFrame,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        try
        {
            await stream.WriteAsync(commandFrame, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

            var totalRead = 0;
            while (totalRead < 10)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(totalRead), cancellationToken).ConfigureAwait(false);
                if (n == 0)
                {
                    break;
                }

                totalRead += n;
            }

            if (totalRead < 10)
            {
                throw new IOException($"TPM 2.0 设备响应过短: 仅读取 {totalRead} 字节");
            }

            var expectedSize = checked((int)BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(2, 4)));
            if (expectedSize < 10 || expectedSize > 65536)
            {
                throw new IOException($"TPM 2.0 响应长度字段异常: {expectedSize}");
            }

            if (expectedSize > buffer.Length)
            {
                var expanded = new byte[expectedSize];
                buffer.AsSpan(0, totalRead).CopyTo(expanded);
                buffer = expanded;
            }

            while (totalRead < expectedSize)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(totalRead, expectedSize - totalRead), cancellationToken)
                    .ConfigureAwait(false);
                if (n == 0)
                {
                    throw new IOException($"TPM 2.0 设备提前关闭响应流, 期望 {expectedSize} 字节, 实际 {totalRead} 字节");
                }

                totalRead += n;
            }

            return buffer.AsSpan(0, expectedSize).ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    /// <summary>
    /// 在完成主父句柄或密钥操作后尽最大努力释放 TPM 瞬态句柄
    /// </summary>
    /// <param name="stream">创建句柄的设备会话</param>
    /// <param name="handle">待释放句柄</param>
    /// <returns>异步句柄释放任务</returns>
    internal static async Task TryFlushHandleAsync(Stream stream, uint handle)
    {
        if (handle == 0)
        {
            return;
        }

        try
        {
            var cmd = Tpm2CommandCodec.BuildFlushContextCommand(handle);
            var response = await ExchangeAsync(stream, cmd, CancellationToken.None).ConfigureAwait(false);
            Tpm2CommandCodec.ParseEmptySuccessResponse(response);
        }
        catch
        {
            // 句柄已清理或进程切换时忽略清理异常
        }
    }
}
