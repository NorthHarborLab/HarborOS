using System.Text;

namespace MistyBerry.DataStudio;

/// <summary>
/// 解析 Redis 命令行并按命令名判定写命令与硬性禁止的危险命令
/// </summary>
public static class RedisCommandPolicy
{
    /// <summary>
    /// 硬性拒绝执行的全局破坏性或阻塞性 Redis 命令集合
    /// </summary>
    private static readonly HashSet<string> ForbiddenCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "AUTH", "HELLO", "SELECT", "SWAPDB", "RESET", "FCALL", "FCALL_RO",
        "MULTI", "EXEC", "DISCARD", "WATCH", "UNWATCH", "XREAD", "XREADGROUP",
        "BLMPOP", "BZMPOP", "WAIT", "WAITAOF", "REPLCONF", "SENTINEL",
        "FLUSHALL",
        "FLUSHDB",
        "CONFIG",
        "SHUTDOWN",
        "DEBUG",
        "MONITOR",
        "SCRIPT",
        "CLUSTER",
        "REPLICAOF",
        "SLAVEOF",
        "KEYS",
        "EVAL",
        "EVALSHA",
        "EVAL_RO",
        "EVALSHA_RO",
        "FUNCTION",
        "MODULE",
        "ACL",
        "FAILOVER",
        "MIGRATE",
        "RESTORE",
        "BGREWRITEAOF",
        "BGSAVE",
        "SAVE",
        "SYNC",
        "PSYNC",
        "SUBSCRIBE",
        "PSUBSCRIBE",
        "SSUBSCRIBE",
        "BLPOP",
        "BRPOP",
        "BRPOPLPUSH",
        "BLMOVE",
        "BZPOPMIN",
        "BZPOPMAX",
    };

    /// <summary>
    /// 允许在只读连接与无二次确认下直接执行的只读 Redis 命令白名单
    /// </summary>
    private static readonly HashSet<string> ReadOnlyCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "PING",
        "ECHO",
        "INFO",
        "DBSIZE",
        "TIME",
        "SCAN",
        "TYPE",
        "TTL",
        "PTTL",
        "EXPIRETIME",
        "PEXPIRETIME",
        "EXISTS",
        "OBJECT",
        "DUMP",
        "RANDOMKEY",
        "GET",
        "MGET",
        "GETRANGE",
        "SUBSTR",
        "STRLEN",
        "GETBIT",
        "BITCOUNT",
        "BITPOS",
        "LCS",
        "HGET",
        "HMGET",
        "HGETALL",
        "HKEYS",
        "HVALS",
        "HLEN",
        "HEXISTS",
        "HSCAN",
        "HSTRLEN",
        "HRANDFIELD",
        "LLEN",
        "LINDEX",
        "LRANGE",
        "LPOS",
        "SCARD",
        "SMEMBERS",
        "SISMEMBER",
        "SMISMEMBER",
        "SRANDMEMBER",
        "SDIFF",
        "SINTER",
        "SINTERCARD",
        "SUNION",
        "SSCAN",
        "ZCARD",
        "ZCOUNT",
        "ZLEXCOUNT",
        "ZSCORE",
        "ZMSCORE",
        "ZRANK",
        "ZREVRANK",
        "ZRANGE",
        "ZREVRANGE",
        "ZRANGEBYSCORE",
        "ZREVRANGEBYSCORE",
        "ZRANGEBYLEX",
        "ZREVRANGEBYLEX",
        "ZRANDMEMBER",
        "ZSCAN",
        "XLEN",
        "XRANGE",
        "XREVRANGE",
        "XINFO",
        "XPENDING",
        "PFCOUNT",
        "GEOPOS",
        "GEODIST",
        "GEOHASH",
        "GEOSEARCH",
        "COMMAND",
        "CLIENT",
        "SLOWLOG",
        "LOLWUT",
    };

    /// <summary>
    /// 按引号与转义规则切分命令行并标注读写及禁止属性, 空命令抛出 400 redis_command_invalid, 禁止命令调用 EnsureAllowed 时抛出 400 redis_command_forbidden
    /// </summary>
    /// <param name="commandLine">用户输入的命令行</param>
    /// <returns>已解析命令描述</returns>
    public static RedisCommandDescriptor Parse(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            throw new DataStudioException(400, "redis_command_invalid", "Redis 命令不能为空");
        }

        var parts = TokenizeCommandLine(commandLine);
        if (parts.Count == 0)
        {
            throw new DataStudioException(400, "redis_command_invalid", "Redis 命令不能为空");
        }

        var command = parts[0].ToUpperInvariant();
        var args = parts.Count > 1 ? parts.Skip(1).ToArray() : [];
        var isForbidden = ForbiddenCommands.Contains(command);
        if (command == "MEMORY")
        {
            var blocked = args.Length == 0 || args[0].ToUpperInvariant() is not ("USAGE" or "STATS" or "DOCTOR" or "HELP");
            return new RedisCommandDescriptor(command, args, IsWrite: false, IsForbidden: blocked);
        }
        if (!isForbidden && string.Equals(command, "CLIENT", StringComparison.Ordinal) && args.Length > 0)
        {
            var sub = args[0].ToUpperInvariant();
            if (sub is not ("ID" or "INFO" or "GETNAME" or "LIST"))
            {
                isForbidden = true;
            }
        }

        if (!isForbidden && string.Equals(command, "SLOWLOG", StringComparison.Ordinal) && args.Length > 0)
        {
            var sub = args[0].ToUpperInvariant();
            if (sub is "RESET")
            {
                return new RedisCommandDescriptor(command, args, IsWrite: true, IsForbidden: false);
            }
        }

        var isWrite = !isForbidden && !ReadOnlyCommands.Contains(command);
        return new RedisCommandDescriptor(command, args, isWrite, isForbidden);
    }

    /// <summary>
    /// 校验已解析的 Redis 命令未被安全策略禁止, 命中禁止命令时抛出 400 redis_command_forbidden
    /// </summary>
    /// <param name="descriptor">已解析命令描述</param>
    public static void EnsureAllowed(RedisCommandDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (descriptor.IsForbidden)
        {
            throw new DataStudioException(
                400,
                "redis_command_forbidden",
                $"数据工作台安全策略禁止执行高危或阻塞型 Redis 命令: {descriptor.Command}");
        }
    }

    /// <summary>
    /// 按单双引号与反斜杠转义规则将单行 Redis 命令切分为参数序列
    /// </summary>
    /// <param name="input">原始命令行文本</param>
    /// <returns>切分后的参数列表</returns>
    private static List<string> TokenizeCommandLine(string input)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var hasToken = false;
        char? quote = null;

        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (ch is '\r' or '\n' or '\0')
            {
                throw new DataStudioException(400, "redis_command_invalid", "Redis 单次命令不能包含换行符或空字节");
            }

            if (quote is not null)
            {
                if (ch == '\\' && i + 1 < input.Length)
                {
                    i++;
                    current.Append(input[i] switch
                    {
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        '"' => '"',
                        '\'' => '\'',
                        '\\' => '\\',
                        var other => other,
                    });
                    continue;
                }

                if (ch == quote.Value)
                {
                    quote = null;
                    continue;
                }

                current.Append(ch);
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (hasToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }

                continue;
            }

            if (ch is '"' or '\'')
            {
                quote = ch;
                hasToken = true;
                continue;
            }

            current.Append(ch);
            hasToken = true;
        }

        if (quote is not null)
        {
            throw new DataStudioException(400, "redis_command_invalid", "Redis 命令行包含未闭合的引号");
        }

        if (hasToken)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }
}
