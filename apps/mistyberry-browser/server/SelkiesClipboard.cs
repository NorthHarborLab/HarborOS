using System.Text;
using System.Text.Json;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 每个观看连接独占一次复制请求, 只接收短时窗口中的首个非秘密纯文本变化
/// </summary>
internal sealed class SelkiesClipboard
{
    /// <summary>
    /// 双向明文 UTF-8 字节上限, 即使全部转义也能放入同屏输入帧
    /// </summary>
    internal const int TextLimit = 8 * 1024;

    /// <summary>
    /// 网页选区可能附带大量格式, 限制单个连接临时接收的总字节数
    /// </summary>
    private const int EnvelopeLimit = 256 * 1024;

    /// <summary>
    /// Selkies 附带纯文本的格式集合, 只解析其中的纯文本字段
    /// </summary>
    private const string Flavors = "application/x-selkies-clipboard-flavours";

    /// <summary>
    /// 拒绝畸形字节序列, 防止替换字符改变剪贴板内容
    /// </summary>
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

    /// <summary>
    /// 在输入发送与独立的帧读取循环之间串行更新单次请求
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// 当前等待的手势编号, 零表示忽略所有数据
    /// </summary>
    private int _gesture;

    /// <summary>
    /// 当前手势失效时的单调时钟毫秒值
    /// </summary>
    private long _expires;

    /// <summary>
    /// 标记后一个载荷为秘密或既有快照, 即使中途开始新手势也须丢弃
    /// </summary>
    private bool _blocked;

    /// <summary>
    /// 当前一次分片载荷的有界缓冲区, 完成或放弃时释放引用
    /// </summary>
    private byte[]? _chunks;

    /// <summary>
    /// 分片载荷已收取的有效字节数
    /// </summary>
    private int _length;

    /// <summary>
    /// 当前分片是否为带格式的选区
    /// </summary>
    private bool _formatted;

    /// <summary>
    /// 只为人工快捷键等待一次变化, 新手势取消前一手势, 零取消等待
    /// </summary>
    /// <param name="gesture">本观看连接内的手势序号</param>
    internal void Begin(int gesture)
    {
        lock (_gate)
        {
            _gesture = gesture;
            _expires = Environment.TickCount64 + 1500;
            _chunks = null;
        }
    }

    /// <summary>
    /// 过滤私有上游消息, 不读取历史剪贴板, 不输出 HTML 或文件
    /// </summary>
    /// <param name="frame">以 clipboard 开头的一帧 UTF-8 数据</param>
    /// <returns>仅在本次复制结束时返回对应的手势和文本, 空文本表示不支持该内容</returns>
    internal BrowserDesktopGestureDto? Receive(ReadOnlySpan<byte> frame)
    {
        lock (_gate)
        {
            if (frame.SequenceEqual("clipboard_secret"u8) || frame.StartsWith("clipboard_reply,"u8))
            {
                _blocked = true;
                _chunks = null;
                return null;
            }
            if (_blocked)
            {
                _blocked = false;
                _gesture = 0;
                return null;
            }
            if (_gesture <= 0 || Environment.TickCount64 > _expires)
            {
                _chunks = null;
                return null;
            }
            try
            {
                if (frame.StartsWith("clipboard_start,"u8))
                {
                    var header = frame.Length < 128 ? Utf8.GetString(frame).Split(',') : [];
                    if (header.Length == 3 && header[1] is Flavors or "text/plain" &&
                        int.TryParse(header[2], out var size) && size is > 0 and <= EnvelopeLimit)
                    {
                        _formatted = header[1] == Flavors;
                        _chunks = new byte[size];
                        _length = 0;
                        return null;
                    }
                }
                else if (frame.StartsWith("clipboard_data,"u8))
                {
                    if (_chunks is null)
                    {
                        return null;
                    }
                    if (frame.Length < 32 * 1024 && Convert.TryFromBase64String(Utf8.GetString(frame[15..]),
                        _chunks.AsSpan(_length), out var bytes))
                    {
                        _length += bytes;
                        return null;
                    }
                }
                else if (frame.SequenceEqual("clipboard_finish"u8))
                {
                    if (_chunks is null)
                    {
                        return null;
                    }
                    if (_length == _chunks.Length)
                    {
                        return Finish(_chunks, _formatted);
                    }
                }
                else if (frame.Length < 32 * 1024)
                {
                    const string rich = "clipboard_binary," + Flavors + ",";
                    var message = Utf8.GetString(frame);
                    if (message.StartsWith("clipboard,", StringComparison.Ordinal))
                    {
                        return Finish(Convert.FromBase64String(message[10..]), false);
                    }
                    if (message.StartsWith(rich, StringComparison.Ordinal))
                    {
                        return Finish(Convert.FromBase64String(message[rich.Length..]), true);
                    }
                }
            }
            catch (Exception ex) when (ex is FormatException or JsonException or DecoderFallbackException or InvalidOperationException)
            {
                // 畸形输入不写入剪贴板, 也不将载荷写入日志
            }
            return Finish([], false);
        }
    }

    /// <summary>
    /// 提取纯文本并消费一次手势, 丢弃超限或含空字符的数据
    /// </summary>
    /// <param name="data">长度已校验的完整内容</param>
    /// <param name="formatted">是否需要提取纯文本字段</param>
    /// <returns>仅投递到请求方的手势结果</returns>
    private BrowserDesktopGestureDto Finish(byte[] data, bool formatted)
    {
        string? text;
        if (formatted)
        {
            using var envelope = JsonDocument.Parse(data);
            text = envelope.RootElement.TryGetProperty("text/plain", out var plain) ? plain.GetString() : null;
        }
        else
        {
            text = data.Length <= TextLimit ? Utf8.GetString(data) : null;
        }
        var gesture = _gesture;
        _chunks = null;
        _gesture = 0;
        return new("desktop-copy", gesture, !string.IsNullOrEmpty(text) && !text.Contains('\0') &&
            Utf8.GetByteCount(text) <= TextLimit ? text : null);
    }
}
