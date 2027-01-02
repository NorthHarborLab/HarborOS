using System.Globalization;
using System.Text.Json.Nodes;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 用有界的只读耗时样本重放批量任务, 不解释代码, 不接触工作区或实际调度器
/// </summary>
/// <param name="Memory">用户逐条授权的笔记</param>
/// <param name="Version">已审阅的笔记版本</param>
/// <param name="Commit">用户提供的提交引用</param>
/// <param name="Committed">提交日期</param>
/// <param name="Incident">故障工单引用</param>
/// <param name="Occurred">故障日期</param>
/// <param name="Samples">同批任务的实测独占耗时</param>
/// <param name="Original">历史并发数</param>
/// <param name="Alternative">拟比较的并发数</param>
/// <param name="Deadline">批次截止时长</param>
internal sealed record MindCompanionReplay(string Memory, int Version, string Commit, string Committed,
    string Incident, string Occurred, int[] Samples, int Original, int Alternative, int Deadline)
{
    /// <summary>
    /// 严格解析手工授权的单条记录, 故障不得早于提交, 不读取路径或网络地址
    /// </summary>
    /// <param name="input">前台手动提交的来源和参数</param>
    /// <param name="now">当前时间戳</param>
    /// <returns>经过范围与格式校验的不可变输入</returns>
    internal static MindCompanionReplay Parse(JsonObject input, long now)
    {
        var memory = input["memoryId"]?.ToString() ?? "";
        var commit = input["commit"]?.ToString().Trim().ToLowerInvariant() ?? "";
        var incident = input["incident"]?.ToString().Trim() ?? "";
        var committed = input["committed"]?.ToString() ?? "";
        var occurred = input["occurred"]?.ToString() ?? "";
        var samples = input["samples"]?.ToString() ?? "";
        var version = Number(input, "memoryVersion", int.MaxValue);
        var original = Number(input, "original", 64);
        var alternative = Number(input, "alternative", 64);
        var deadline = Number(input, "deadline", 3600000);
        if (original == alternative || memory.Length is < 1 or > 80 ||
            commit.Length is < 7 or > 64 || !commit.All(char.IsAsciiHexDigit) ||
            incident.Length is < 1 or > 80 || !incident.All(c => char.IsLetterOrDigit(c) || c is '#' or '-' or '_' or '.') ||
            !DateOnly.TryParseExact(committed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first) ||
            !DateOnly.TryParseExact(occurred, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last) ||
            first > last || last > DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(now).UtcDateTime))
        {
            throw Invalid();
        }
        return new(memory, version, commit, committed, incident, occurred, ParseSamples(samples), original, alternative, deadline);
    }

    /// <summary>
    /// 验证只接受正整数的请求字段
    /// </summary>
    /// <param name="input">请求体</param>
    /// <param name="key">字段名</param>
    /// <param name="max">含边界的最大值</param>
    /// <returns>经过核验的数值</returns>
    private static int Number(JsonObject input, string key, int max)
    {
        if (input[key] is JsonValue value && value.TryGetValue<int>(out var n) && n > 0 && n <= max)
        {
            return n;
        }
        throw Invalid();
    }

    /// <summary>
    /// 分隔带单位上限的毫秒样本, 拒绝表达式和超出资源上限的输入
    /// </summary>
    /// <param name="text">以逗号分隔的任务耗时</param>
    /// <returns>按原顺序的正整数数组</returns>
    internal static int[] ParseSamples(string text)
    {
        if (text.Length is < 3 or > 1024)
        {
            throw Invalid();
        }
        var items = text.Split([',', '，'], StringSplitOptions.TrimEntries);
        if (items.Length is < 2 or > 64)
        {
            throw Invalid();
        }
        var samples = new int[items.Length];
        for (var i = 0; i < items.Length; i++)
        {
            if (!int.TryParse(items[i], NumberStyles.None, CultureInfo.InvariantCulture, out samples[i]) ||
                samples[i] is < 1 or > 3600000)
            {
                throw Invalid();
            }
        }
        return samples;
    }

    /// <summary>
    /// 为每个方案分配独立的内存队列副本, 模拟同时到达且按原顺序分配给首个空闲槽的任务
    /// </summary>
    /// <param name="lanes">当前方案的并发上限</param>
    /// <returns>批次完成时间, 最大排队时间和未按时完成数</returns>
    internal JsonObject Run(int lanes)
    {
        var queue = new Queue<int>(Samples);
        var available = new int[lanes];
        var late = 0;
        var wait = 0;
        while (queue.TryDequeue(out var duration))
        {
            var lane = Array.IndexOf(available, available.Min());
            wait = Math.Max(wait, available[lane]);
            available[lane] += duration;
            if (available[lane] > Deadline)
            {
                late++;
            }
        }
        return new JsonObject { ["duration"] = available.Max(), ["wait"] = wait, ["late"] = late };
    }

    /// <summary>
    /// 返回无原始输入的双语参数错误
    /// </summary>
    /// <returns>无效历史记录响应</returns>
    internal static MindApiException Invalid() => new(400, "invalid_request",
        "请核对来源、日期、耗时和并发参数", "Check source references, dates, task durations and concurrency.");
}
