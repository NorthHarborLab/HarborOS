using System.Buffers;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 描述逐条脱敏的核心日志, 相同文本仍保留各自的序号
/// </summary>
/// <param name="Id">当前后端进程内的递增序号</param>
/// <param name="TimeMs">接收时刻的 Unix 毫秒数</param>
/// <param name="Level">核心的原始严重程度</param>
/// <param name="Message">有长度限制的单行诊断信息</param>
internal sealed record LadderLogEntry(long Id, long TimeMs, string Level, string Message);

/// <summary>
/// 返回一个有界日志批次, 供独立窗口按各自游标追赶
/// </summary>
/// <param name="Stream">标识本次后端实例, 重启后旧游标失效</param>
/// <param name="Cursor">已扫描到的最后一条记录序号</param>
/// <param name="Missed">上次游标之后已被缓冲区挤出的记录总数</param>
/// <param name="More">是否仍有后续记录待取</param>
/// <param name="Connected">核心是否已响应当前日志订阅</param>
/// <param name="Entries">从旧到新且符合等级的日志</param>
internal sealed record LadderLogBatch(string Stream, long Cursor, long Missed, bool More, bool Connected, LadderLogEntry[] Entries);

/// <summary>
/// 为实时日志响应生成原生编译所需的序列化元数据
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LadderLogBatch))]
internal sealed partial class LadderLogJson : JsonSerializerContext
{
}

/// <summary>
/// 在查看期间共享一条核心事件流, 无人查看十秒后断开且不向磁盘写入请求内容
/// </summary>
/// <param name="client">仅连接管理员配置的本机 Unix 控制套接字的共享客户端</param>
internal sealed class LadderLogFeed(HttpClient client) : IDisposable
{
    /// <summary>
    /// 单行最大字节数, 过长的事件整行丢弃以限制分帧内存
    /// </summary>
    private const int MaxLineBytes = 8192;

    /// <summary>
    /// 在消息进入共享缓冲区前过滤链接, 认证头, 查询参数和常见密钥字段
    /// </summary>
    private static readonly Regex Sensitive = new(
        @"\b[a-z][a-z0-9+.-]*://\S+|\?\S+|\b(?:bearer|basic)\s+\S+|\b(?:[\w-]*(?:token|secret|password|passwd|api[-_]?key|private[-_]?key)|authorization|cookie|uuid|credential|signature)\b[""']?\s*[:=].*|\b[\w.+-]+:[^\s@]+@",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>
    /// 隔离进程重启前后的窗口游标
    /// </summary>
    private readonly string _stream = Guid.NewGuid().ToString("N");

    /// <summary>
    /// 串行化订阅的生命周期及缓冲区读写
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// 最多保留一千零二十四条已脱敏日志, 限制突发流量时的进程占用
    /// </summary>
    private readonly Queue<LadderLogEntry> _entries = new(1024);

    /// <summary>
    /// 本轮订阅的空闲截止信号, 每次读取时续期
    /// </summary>
    private CancellationTokenSource? _idle;

    /// <summary>
    /// 当前唯一的读取任务, 停止或断线后由下一次窗口读取重新建立
    /// </summary>
    private Task _reader = Task.CompletedTask;

    /// <summary>
    /// 不因核心重连而重复的进程内事件序号
    /// </summary>
    private long _sequence;

    /// <summary>
    /// 表示当前读取任务已收到核心流响应头
    /// </summary>
    private volatile bool _connected;

    /// <summary>
    /// 缩小传输批次并对每个调用方独立筛选等级, 保持现有订阅持续读取短连接
    /// </summary>
    /// <param name="stream">上次响应中的流标识, 首次请求为空</param>
    /// <param name="after">上次读取的游标, 首次请求为零</param>
    /// <param name="level">最低展示等级, 不接受其他参数</param>
    /// <returns>至多一百二十八条事件及追赶状态</returns>
    public LadderLogBatch Read(string stream, long after, string level)
    {
        var minimum = Severity(level);
        if (minimum < 0 || after < 0)
        {
            throw new ArgumentException("无效日志等级或游标");
        }

        lock (_gate)
        {
            if (_reader.IsCompleted)
            {
                _idle?.Dispose();
                _idle = new CancellationTokenSource();
                _reader = SubscribeAsync(_idle.Token);
            }

            _idle!.CancelAfter(TimeSpan.FromSeconds(10));
            var cursor = stream == _stream && after <= _sequence ? after : 0;
            var missed = stream == _stream && _entries.TryPeek(out var first)
                ? Math.Max(0, first.Id - cursor - 1) : 0;
            var selected = new List<LadderLogEntry>();
            foreach (var item in _entries)
            {
                if (item.Id <= cursor)
                {
                    continue;
                }

                cursor = item.Id;
                if (Severity(item.Level) >= minimum)
                {
                    selected.Add(item);
                    if (selected.Count == 128)
                    {
                        break;
                    }
                }
            }

            return new LadderLogBatch(_stream, cursor, missed, cursor < _sequence, _connected, selected.ToArray());
        }
    }

    /// <summary>
    /// 将白名单内的核心日志级别映射为可比较的顺序
    /// </summary>
    /// <param name="level">规范化的英文等级</param>
    /// <returns>严重程度从低到高递增, 未知等级返回负一</returns>
    private static int Severity(string level) => level switch
    {
        "debug" => 0,
        "info" => 1,
        "warning" => 2,
        "error" => 3,
        _ => -1
    };

    /// <summary>
    /// 直接订阅核心分发的诊断及请求事件, 独立于核心标准输出等级
    /// </summary>
    /// <param name="ct">窗口停止轮询或进程退出时取消</param>
    /// <returns>本轮订阅结束后完成的任务</returns>
    private async Task SubscribeAsync(CancellationToken ct)
    {
        try
        {
            using var response = await client.GetAsync("http://localhost/logs?level=debug",
                HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            _connected = true;
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await ConsumeAsync(stream, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            // 核心重启或订阅超时时保留已有事件, 由后续请求驱动重连
        }
        finally
        {
            _connected = false;
        }
    }

    /// <summary>
    /// 逐行增量解析核心 JSON, 跳过过长行及其跨读取边界的尾部
    /// </summary>
    /// <param name="source">由订阅调用方负责释放的响应流</param>
    /// <param name="ct">本轮订阅取消信号</param>
    /// <returns>读到响应末尾或取消时结束的任务</returns>
    internal async Task ConsumeAsync(Stream source, CancellationToken ct)
    {
        var reader = PipeReader.Create(source, new StreamPipeReaderOptions(leaveOpen: true));
        var skipping = false;
        try
        {
            while (true)
            {
                var result = await reader.ReadAsync(ct).ConfigureAwait(false);
                var buffer = result.Buffer;
                while (buffer.PositionOf((byte)'\n') is { } end)
                {
                    var line = buffer.Slice(0, end);
                    if (!skipping && line.Length is > 0 and <= MaxLineBytes)
                    {
                        Append(line);
                    }

                    skipping = false;
                    buffer = buffer.Slice(buffer.GetPosition(1, end));
                }

                if (buffer.Length > MaxLineBytes)
                {
                    skipping = true;
                    buffer = buffer.Slice(buffer.End);
                }

                reader.AdvanceTo(buffer.Start, buffer.End);
                if (result.IsCompleted)
                {
                    return;
                }
            }
        }
        finally
        {
            await reader.CompleteAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 严格提取文本字段, 忽略损坏事件并在入队前脱敏和截断
    /// </summary>
    /// <param name="line">不含换行符的单条核心事件</param>
    private void Append(ReadOnlySequence<byte> line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.String)
            {
                return;
            }

            var level = type.GetString()!;
            if (Severity(level) < 0)
            {
                return;
            }

            var clean = Sensitive.Replace(payload.GetString()!, "[…]").ReplaceLineEndings(" ");
            var message = clean.Length > 1024 ? clean[..1023] + "…" : clean;
            lock (_gate)
            {
                if (_entries.Count == 1024)
                {
                    _entries.Dequeue();
                }

                _entries.Enqueue(new LadderLogEntry(++_sequence, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), level, message));
            }
        }
        catch (JsonException)
        {
            // 单条记录格式错误不应影响后续连接的展示
        }
    }

    /// <summary>
    /// 应用退出时取消尚未结束的读取并释放超时资源
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _idle?.Cancel();
            _idle?.Dispose();
        }
    }
}
