using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace MistyBerry.DataStudio.Drivers;

/// <summary>
/// 将 RESP2 响应映射为工作台的键, 集合与命令结果
/// </summary>
/// <param name="client">当前操作独占的客户端</param>
internal sealed class RedisOperations(AotRedisClient client)
{
    /// <summary>
    /// 读取必需的标量
    /// </summary>
    /// <param name="value">响应值</param>
    /// <returns>字符串表示</returns>
    private static string Scalar(object? value) => value as string ?? throw new InvalidDataException();

    /// <summary>
    /// 验证数组响应
    /// </summary>
    /// <param name="value">响应值</param>
    /// <returns>响应数组</returns>
    private static object?[] Items(object? value) => value as object?[] ?? throw new InvalidDataException();

    /// <summary>
    /// 查询当前 Redis 服务端版本, 无版本信息时返回空值
    /// </summary>
    /// <returns>服务端版本</returns>
    internal async Task<string?> VersionAsync()
    {
        var info = Scalar(await client.ExecuteAsync("INFO", "server"));
        return info.Split('\n').FirstOrDefault(row => row.StartsWith("redis_version:", StringComparison.Ordinal))?[14..].Trim();
    }

    /// <summary>
    /// 将毫秒有效期向上取整为秒
    /// </summary>
    /// <param name="key">键名</param>
    /// <returns>秒数或无过期时间</returns>
    private async Task<long?> TtlAsync(string key)
    {
        var ms = long.Parse(Scalar(await client.ExecuteAsync("PTTL", key)), CultureInfo.InvariantCulture);
        return ms < 0 ? null : (ms + 999) / 1000;
    }

    /// <summary>
    /// 游标扫描并逐键获取元数据
    /// </summary>
    /// <param name="input">扫描参数</param>
    /// <returns>下一游标与键清单</returns>
    internal async Task<RedisKeyScanResult> ScanAsync(ScanInput input)
    {
        var count = input.Count <= 0 ? 100 : Math.Min(500, input.Count);
        var response = Items(await client.ExecuteAsync("SCAN", input.Cursor ?? "0", "MATCH",
            string.IsNullOrEmpty(input.Pattern) ? "*" : input.Pattern, "COUNT", count.ToString(CultureInfo.InvariantCulture)));
        var items = new List<RedisKeyItem>();
        foreach (var key in Items(response[1]).Select(Scalar))
        {
            var type = Scalar(await client.ExecuteAsync("TYPE", key));
            if (type != "none")
            {
                items.Add(new(key, type, await TtlAsync(key)));
            }
        }
        var size = long.Parse(Scalar(await client.ExecuteAsync("DBSIZE")), CultureInfo.InvariantCulture);
        return new(Scalar(response[0]), $"Redis {await VersionAsync()}", size, items.ToArray());
    }

    /// <summary>
    /// 读取完整可编辑值, 超出会话预算时拒绝返回不完整内容
    /// </summary>
    /// <param name="key">键名</param>
    /// <returns>键内容</returns>
    internal async Task<RedisKeyValue> GetAsync(string key)
    {
        var type = Scalar(await client.ExecuteAsync("TYPE", key));
        var ttl = await TtlAsync(key);
        if (type == "string")
        {
            var text = Scalar(await client.ExecuteAsync("GET", key));
            return new(key, type, ttl, Encoding.UTF8.GetByteCount(text), text, []);
        }
        string[] args = type switch
        {
            "hash" => ["HGETALL", key],
            "list" => ["LRANGE", key, "0", "-1"],
            "set" => ["SMEMBERS", key],
            "zset" => ["ZRANGE", key, "0", "-1", "WITHSCORES"],
            "none" => throw new DataStudioException(404, "redis_missing", "键已过期或不存在"),
            _ => throw new DataStudioException(400, "redis_type", "该类型请使用命令台读取")
        };
        var values = Items(await client.ExecuteAsync(args));
        var entries = new List<RedisKeyEntry>();
        for (var i = 0; i < values.Length; i++)
        {
            var value = Scalar(values[i]);
            entries.Add(type switch
            {
                "hash" => new(value, Scalar(values[++i]), null),
                "zset" => new(null, value, double.Parse(Scalar(values[++i]), CultureInfo.InvariantCulture)),
                _ => new(null, value, null)
            });
        }
        return new(key, type, ttl, entries.Count, null, entries.ToArray());
    }

    /// <summary>
    /// 校验所有条目后通过事务整体替换键值及过期时间
    /// </summary>
    /// <param name="input">待保存内容</param>
    /// <returns>保存结果</returns>
    internal async Task<SaveResult> SaveAsync(SaveInput input)
    {
        var key = input.Key;
        var entries = input.Entries ?? [];
        if (string.IsNullOrEmpty(key) || input.TtlSeconds is < -1 or 0 or > 2147483647 ||
            (input.KeyType != "string" && entries.Length == 0) ||
            entries.Any(e => e?.Value == null || (input.KeyType == "hash" && e.Field == null)))
        {
            throw new DataStudioException(400, "redis_invalid", "请检查键名, 有效期和成员内容");
        }
        string[] args = input.KeyType switch
        {
            "string" => ["SET", key, input.StringValue ?? ""],
            "hash" => ["HSET", key, .. entries.SelectMany(e => new[] { e.Field!, e.Value })],
            "list" => ["RPUSH", key, .. entries.Select(e => e.Value)],
            "set" => ["SADD", key, .. entries.Select(e => e.Value)],
            "zset" => ["ZADD", key, .. entries.SelectMany(e =>
                new[] { (e.Score ?? 0).ToString("R", CultureInfo.InvariantCulture), e.Value })],
            _ => throw new DataStudioException(400, "redis_type", "不支持该键类型")
        };
        await client.ExecuteAsync("MULTI");
        if (input.KeyType != "string")
        {
            await client.ExecuteAsync("DEL", key);
        }
        await client.ExecuteAsync(args);
        if (input.TtlSeconds is > 0)
        {
            await client.ExecuteAsync("EXPIRE", key, input.TtlSeconds.Value.ToString(CultureInfo.InvariantCulture));
        }
        _ = Items(await client.ExecuteAsync("EXEC"));
        return new(true, key);
    }

    /// <summary>
    /// 渲染嵌套响应并保留空值
    /// </summary>
    /// <param name="value">响应值</param>
    /// <returns>控制台文本</returns>
    private static string Format(object? value) => value is object?[] values
        ? string.Join("\n", values.Select((entry, i) => $"{i + 1}) {Format(entry)}"))
        : value as string ?? "(nil)";

    /// <summary>
    /// 执行经过策略检查和写入确认的单条命令
    /// </summary>
    /// <param name="command">命令与参数</param>
    /// <returns>执行结果与耗时</returns>
    internal async Task<RedisCommandResult> CommandAsync(RedisCommandDescriptor command)
    {
        RedisCommandPolicy.EnsureAllowed(command);
        var sw = Stopwatch.StartNew();
        var result = await client.ExecuteAsync([command.Command, .. command.Arguments]);
        return new(command.Command, command.IsWrite, sw.ElapsedMilliseconds, Format(result));
    }
}
