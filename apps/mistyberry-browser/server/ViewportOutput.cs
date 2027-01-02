using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 单个观看者的有界输出队列, 仅用新画面替换尚未取走的相邻画面, 保留控制消息顺序
/// </summary>
internal sealed class ViewportOutput
{
    /// <summary>
    /// 队尾图像可被替换的消息, 发送循环取走后不再修改
    /// </summary>
    /// <param name="type">文本或二进制消息类型</param>
    /// <param name="data">由全部观看者共享的只读字节</param>
    private sealed class Packet(WebSocketMessageType type, byte[] data)
    {
        /// <summary>
        /// 发送时使用的消息类型
        /// </summary>
        public WebSocketMessageType Type { get; } = type;

        /// <summary>
        /// 最新的完整消息内容, 更新时只交换引用
        /// </summary>
        public byte[] Data { get; set; } = data;
    }

    /// <summary>
    /// 同步队尾图像的替换和取走, 不覆盖已经开始写出的帧
    /// </summary>
    private readonly Lock _sync = new();

    /// <summary>
    /// 单个发送任务消费的有序消息队列
    /// </summary>
    private readonly Channel<Packet> _messages =
        Channel.CreateBounded<Packet>(new BoundedChannelOptions(16) { SingleReader = true });

    /// <summary>
    /// 可被后续图像覆盖的队尾, 遇到控制消息或开始发送即清空
    /// </summary>
    private Packet? _tailFrame;

    /// <summary>
    /// 提交一条消息, 连续图像只保留最新帧
    /// </summary>
    /// <param name="type">消息类型</param>
    /// <param name="data">无需复制的不可变内容</param>
    /// <returns>队列已关闭或无法容纳新消息时返回假</returns>
    public bool TryPost(WebSocketMessageType type, byte[] data)
    {
        lock (_sync)
        {
            if (type == WebSocketMessageType.Binary && _tailFrame is not null)
            {
                _tailFrame.Data = data;
                return true;
            }
            var packet = new Packet(type, data);
            if (!_messages.Writer.TryWrite(packet))
            {
                return false;
            }
            _tailFrame = type == WebSocketMessageType.Binary ? packet : null;
            return true;
        }
    }

    /// <summary>
    /// 保序传递增量桌面分条, 队列满时等待发送端, 避免覆盖尚未绘制的其他区域
    /// </summary>
    /// <param name="data">带有纵向偏移的图像条</param>
    /// <param name="ct">下游断开信号</param>
    /// <returns>数据入队完成任务</returns>
    public Task WriteStripeAsync(byte[] data, CancellationToken ct) =>
        _messages.Writer.WriteAsync(new Packet(WebSocketMessageType.Binary, data), ct).AsTask();

    /// <summary>
    /// 按顺序取出发送时的最新内容, 网络写入期间允许接收下一帧
    /// </summary>
    /// <param name="ct">连接取消信号</param>
    /// <returns>待发送消息的异步序列</returns>
    public async IAsyncEnumerable<(WebSocketMessageType Type, byte[] Data)> ReadAllAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var packet in _messages.Reader.ReadAllAsync(ct))
        {
            lock (_sync)
            {
                if (packet == _tailFrame)
                {
                    _tailFrame = null;
                }
            }
            yield return (packet.Type, packet.Data);
        }
    }

    /// <summary>
    /// 停止接收并允许发送任务排空剩余消息
    /// </summary>
    public void Complete()
    {
        lock (_sync)
        {
            _tailFrame = null;
            _messages.Writer.TryComplete();
        }
    }
}
