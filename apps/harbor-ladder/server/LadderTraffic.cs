using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Harbor.Ladder.Server;

/// <summary>
/// 记录采样服务统计周期内的双向字节数
/// </summary>
/// <param name="Download">累计下载字节</param>
/// <param name="Upload">累计上传字节</param>
public sealed record LadderTrafficBytes(long Download, long Upload);

/// <summary>
/// 描述主机级离线统计, 不包含连接或采样器的进程身份
/// </summary>
/// <param name="Zone">统计日期使用的 IANA 时区</param>
/// <param name="Since">首次建立计量基线的时间戳, UTC 毫秒</param>
/// <param name="Updated">最后一个有效样本的时间戳, UTC 毫秒</param>
/// <param name="Day">本日流量</param>
/// <param name="Month">本月流量</param>
/// <param name="Total">开始计量以来的流量</param>
/// <param name="Rates">最近八个时间和双向速率三元组, 旧采集器不提供</param>
/// <param name="Now">服务端读取快照时的 UTC 毫秒, 不使用文件中的时钟</param>
public sealed record LadderTraffic(string Zone, long Since, long Updated, LadderTrafficBytes Day,
    LadderTrafficBytes Month, LadderTrafficBytes Total, long[][]? Rates = null, long Now = 0)
{
    /// <summary>
    /// 验证实时累计值和少量增量样本, 未读到可用累计值时回退到持久化检查点
    /// </summary>
    /// <param name="directories">按优先级排列的采集器目录, 默认使用固定宿主路径</param>
    /// <returns>从已知字段重新构造的统计, 旧版主机未安装服务或数据无效时返回空值</returns>
    internal static LadderTraffic? Read(string[]? directories = null)
    {
        foreach (var summary in LadderTrafficFiles.Read(directories, "totals.json", 4096, LadderTrafficJson.Default.LadderTraffic))
        {
            if (summary is { Zone.Length: > 0 and <= 64, Since: > 0, Updated: > 0,
                Day: { Upload: >= 0, Download: >= 0 }, Month: { Upload: >= 0, Download: >= 0 },
                Total: { Upload: >= 0, Download: >= 0 } })
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                return summary with { Now = now, Rates = LadderTrafficHistory.Window(summary.Rates, now, 8) };
            }
        }

        return null;
    }
}

/// <summary>
/// 只向已授权窗口提供主机级网络速率, 不包含应用或连接信息
/// </summary>
/// <param name="Now">读取完成时的服务端 UTC 毫秒</param>
/// <param name="Rates">按 UTC 毫秒升序排列的时间, 下载 B/s 和上传 B/s, 未部署或不可读时为空值</param>
internal sealed record LadderTrafficHistory(long Now, long[][]? Rates)
{
    /// <summary>
    /// 浏览器能无损接收的最大整数, 同采集器约束一致
    /// </summary>
    private const long MaxSafe = 9_007_199_254_740_991;

    /// <summary>
    /// 仅在窗口打开或需要补齐缺口时读取完整历史, 允许无有效样本的空时间窗
    /// </summary>
    /// <param name="directories">按优先级排列的采集器目录, 默认使用固定宿主路径</param>
    /// <returns>采集器的最近一小时数据, 已损坏的运行文件回退到持久化检查点</returns>
    internal static LadderTrafficHistory Read(string[]? directories = null)
    {
        foreach (var rates in LadderTrafficFiles.Read(directories, "rates.json", 224 * 1024, LadderTrafficJson.Default.RateSamples))
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (Window(rates, now, 3601) is { } window)
            {
                return new LadderTrafficHistory(now, window);
            }
        }

        return new LadderTrafficHistory(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), null);
    }

    /// <summary>
    /// 拒绝乱序及超出浏览器安全整数范围的速率, 裁剪过期和时钟回拨前的未来样本
    /// </summary>
    /// <param name="rates">未经校验的时间和速率三元组, 旧版本可能缺失</param>
    /// <param name="now">截止时刻的 UTC 毫秒</param>
    /// <param name="limit">当前文件允许的最大样本数</param>
    /// <returns>有效时间窗内的升序样本, 数据缺失或格式无效时返回空值</returns>
    internal static long[][]? Window(long[][]? rates, long now, int limit)
    {
        if (rates is null || rates.Length > limit)
        {
            return null;
        }

        long previous = 0;
        var start = 0;
        var end = 0;
        foreach (var point in rates)
        {
            if (point is not [> 0 and <= MaxSafe, >= 0 and <= MaxSafe, >= 0 and <= MaxSafe] || point[0] <= previous)
            {
                return null;
            }

            previous = point[0];
            if (previous < now - 3_600_000)
            {
                start++;
            }
            if (previous <= now)
            {
                end++;
            }
        }

        return start == 0 && end == rates.Length ? rates : rates[start..end];
    }
}

/// <summary>
/// 依次读取独立采集器原子发布的运行文件与持久化检查点
/// </summary>
internal static class LadderTrafficFiles
{
    /// <summary>
    /// 从同一文件句柄检查大小并反序列化, 遇到缺失或损坏的快照继续尝试下一目录
    /// </summary>
    /// <typeparam name="T">源生成上下文支持的快照类型</typeparam>
    /// <param name="directories">采集器目录列表, 为空值时优先运行目录</param>
    /// <param name="file">固定的快照文件名, 不接收用户输入</param>
    /// <param name="limit">允许读取的最大字节数</param>
    /// <param name="type">对应快照类型的静态元数据</param>
    /// <returns>按优先级排列的可反序列化快照</returns>
    internal static IEnumerable<T> Read<T>(string[]? directories, string file, int limit, JsonTypeInfo<T> type) where T : class
    {
        foreach (var root in directories ?? ["/run/harbor-ladder-stats", "/var/lib/harbor-ladder-stats"])
        {
            T? value;
            try
            {
                using var input = File.OpenRead(Path.Combine(root, file));
                if (input.Length <= 0 || input.Length > limit)
                {
                    continue;
                }

                value = JsonSerializer.Deserialize(input, type);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                continue;
            }

            if (value is not null)
            {
                yield return value;
            }
        }
    }
}

/// <summary>
/// 为独立服务的流量文件生成固定的 JSON 契约, 忽略内部恢复字段
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LadderTraffic))]
[JsonSerializable(typeof(LadderTrafficHistory))]
[JsonSerializable(typeof(long[][]), TypeInfoPropertyName = "RateSamples")]
internal sealed partial class LadderTrafficJson : JsonSerializerContext
{
}
