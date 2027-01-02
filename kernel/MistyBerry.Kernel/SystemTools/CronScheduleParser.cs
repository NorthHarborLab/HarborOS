using System.Globalization;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 解析五段世界时及 Quartz 五六七段时区调度表达式
/// </summary>
public static class CronScheduleParser
{
    /// <summary>
    /// 查找严格晚于基准时刻的首个匹配分钟
    /// </summary>
    /// <param name="expression">调度表达式</param>
    /// <param name="afterUtc">基准时刻</param>
    /// <param name="nextUtc">下次执行时刻</param>
    /// <returns>能否匹配</returns>
    public static bool TryComputeNextUtc(string expression, DateTimeOffset afterUtc, out DateTimeOffset nextUtc)
    {
        nextUtc = default;
        var fields = expression?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (fields is not { Length: 5 } || !Parse(fields[0], 0, 59, out var minutes) ||
            !Parse(fields[1], 0, 23, out var hours) || !Parse(fields[2], 1, 31, out var days) ||
            !Parse(fields[3], 1, 12, out var months) || !Parse(fields[4], 0, 7, out var weekdays))
        {
            return false;
        }

        weekdays[0] |= weekdays[7];
        var start = afterUtc.UtcDateTime.Date;
        // 跨过非闰整世纪时, 相邻两个闰日最多相隔八年
        var horizon = Math.Min(8 * 366, (DateTime.MaxValue.Date - start).Days);
        for (var offset = 0; offset <= horizon; offset++)
        {
            var day = start.AddDays(offset);
            var dom = days[day.Day];
            var dow = weekdays[(int)day.DayOfWeek];
            var matches = fields[2].StartsWith('*') || fields[4].StartsWith('*') ? dom && dow : dom || dow;
            if (!months[day.Month] || !matches)
            {
                continue;
            }

            for (var hour = 0; hour < 24; hour++)
            {
                if (!hours[hour])
                {
                    continue;
                }

                for (var minute = 0; minute < 60; minute++)
                {
                    var candidate = new DateTimeOffset(day.AddMinutes(hour * 60 + minute));
                    if (minutes[minute] && candidate > afterUtc)
                    {
                        nextUtc = candidate;
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 按 IANA 或系统时区标识解析时区对象
    /// </summary>
    /// <param name="timeZoneId">时区标识</param>
    /// <param name="timeZone">解析出的时区对象</param>
    /// <returns>是否成功解析</returns>
    public static bool TryResolveTimeZone(string? timeZoneId, out TimeZoneInfo timeZone)
    {
        timeZone = TimeZoneInfo.Utc;
        var trimmed = timeZoneId?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        if (TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out var resolved))
        {
            timeZone = resolved;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 按指定时区解析五六七段 Quartz 兼容表达式并计算下次 UTC 触发时刻
    /// </summary>
    /// <param name="expression">调度表达式</param>
    /// <param name="timeZone">执行时区</param>
    /// <param name="afterUtc">基准 UTC 时刻</param>
    /// <param name="nextUtc">下次触发的 UTC 时刻</param>
    /// <returns>表达式合法且找到未来触发时刻时返回 true</returns>
    public static bool TryComputeNextZonedUtc(
        string? expression,
        TimeZoneInfo timeZone,
        DateTimeOffset afterUtc,
        out DateTimeOffset nextUtc)
    {
        nextUtc = default;
        var trimmed = expression?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        var parts = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is not (5 or 6 or 7))
        {
            return false;
        }

        var isFivePart = parts.Length == 5;
        var secField = isFivePart ? "0" : parts[0];
        var minField = isFivePart ? parts[0] : parts[1];
        var hourField = isFivePart ? parts[1] : parts[2];
        var domField = isFivePart ? parts[2] : parts[3];
        var monField = isFivePart ? parts[3] : parts[4];
        var dowField = isFivePart ? parts[4] : parts[5];
        var yearField = parts.Length == 7 ? parts[6] : null;

        if (!isFivePart && domField == "?" && dowField == "?")
        {
            return false;
        }

        if (!ParseQuartzField(secField, 0, 59, allowQuestion: false, allowLast: false, isMonth: false, isQuartzDow: false, isUnixDow: false, out var seconds, out _, out _, out _) ||
            !ParseQuartzField(minField, 0, 59, allowQuestion: false, allowLast: false, isMonth: false, isQuartzDow: false, isUnixDow: false, out var minutes, out _, out _, out _) ||
            !ParseQuartzField(hourField, 0, 23, allowQuestion: false, allowLast: false, isMonth: false, isQuartzDow: false, isUnixDow: false, out var hours, out _, out _, out _) ||
            !ParseQuartzField(domField, 1, 31, allowQuestion: !isFivePart, allowLast: !isFivePart, isMonth: false, isQuartzDow: false, isUnixDow: false, out var days, out var domWildcard, out var domLast, out _) ||
            !ParseQuartzField(monField, 1, 12, allowQuestion: false, allowLast: false, isMonth: true, isQuartzDow: false, isUnixDow: false, out var months, out _, out _, out _) ||
            !ParseQuartzField(dowField, isFivePart ? 0 : 1, 7, allowQuestion: !isFivePart, allowLast: !isFivePart, isMonth: false, isQuartzDow: !isFivePart, isUnixDow: isFivePart, out var weekDays, out var dowWildcard, out var dowLast, out var dowLastValues))
        {
            return false;
        }

        bool[]? years = null;
        if (yearField is not null)
        {
            if (!ParseQuartzField(yearField, 1970, 2099, allowQuestion: false, allowLast: false, isMonth: false, isQuartzDow: false, isUnixDow: false, out years, out _, out _, out _))
            {
                return false;
            }
        }

        var hasDomFilter = !domWildcard && domField != "?";
        var hasDowFilter = !dowWildcard && dowField != "?";
        var localAfter = TimeZoneInfo.ConvertTime(afterUtc, timeZone);
        var startDate = localAfter.Date;
        var minFirstDayHour = Math.Max(0, localAfter.Hour - 2);
        var horizon = Math.Min(8 * 366, (DateTime.MaxValue.Date - startDate).Days);

        for (var offset = 0; offset <= horizon; offset++)
        {
            var day = startDate.AddDays(offset);
            if (years is not null && (day.Year < 1970 || day.Year > 2099 || !years[day.Year]))
            {
                continue;
            }

            if (!months[day.Month])
            {
                continue;
            }

            var daysInMonth = DateTime.DaysInMonth(day.Year, day.Month);
            var domMatch = domLast ? day.Day == daysInMonth : days[day.Day];
            var dayOfWeekIndex = (int)day.DayOfWeek;
            var dowMatch = dowLast
                ? dowLastValues[dayOfWeekIndex] && day.Day + 7 > daysInMonth
                : weekDays[dayOfWeekIndex];

            var dayMatches = hasDomFilter && hasDowFilter
                ? domMatch || dowMatch
                : hasDomFilter
                    ? domMatch
                    : hasDowFilter
                        ? dowMatch
                        : true;
            if (!dayMatches)
            {
                continue;
            }

            var hourStart = offset == 0 ? minFirstDayHour : 0;
            for (var hour = hourStart; hour < 24; hour++)
            {
                if (!hours[hour])
                {
                    continue;
                }

                for (var minute = 0; minute < 60; minute++)
                {
                    if (!minutes[minute])
                    {
                        continue;
                    }

                    for (var second = 0; second < 60; second++)
                    {
                        if (!seconds[second])
                        {
                            continue;
                        }

                        var localDt = new DateTime(day.Year, day.Month, day.Day, hour, minute, second, DateTimeKind.Unspecified);
                        if (timeZone.IsInvalidTime(localDt))
                        {
                            continue;
                        }

                        if (timeZone.IsAmbiguousTime(localDt))
                        {
                            var offsets = timeZone.GetAmbiguousTimeOffsets(localDt);
                            Array.Sort(offsets);
                            for (var i = offsets.Length - 1; i >= 0; i--)
                            {
                                var candidateUtc = new DateTimeOffset(localDt, offsets[i]).ToUniversalTime();
                                if (candidateUtc > afterUtc)
                                {
                                    nextUtc = candidateUtc;
                                    return true;
                                }
                            }
                        }
                        else
                        {
                            var candidateUtc = new DateTimeOffset(localDt, timeZone.GetUtcOffset(localDt)).ToUniversalTime();
                            if (candidateUtc > afterUtc)
                            {
                                nextUtc = candidateUtc;
                                return true;
                            }
                        }
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 解析 Quartz 或标准五段 Cron 的单个字段
    /// </summary>
    /// <param name="field">字段文本</param>
    /// <param name="min">允许最小值</param>
    /// <param name="max">允许最大值</param>
    /// <param name="allowQuestion">是否允许问号占位符</param>
    /// <param name="allowLast">是否允许 L 末尾标记</param>
    /// <param name="isMonth">是否启用月份英文别名</param>
    /// <param name="isQuartzDow">是否使用 Quartz 星期编号</param>
    /// <param name="isUnixDow">是否使用 Unix 星期编号</param>
    /// <param name="values">普通匹配位表</param>
    /// <param name="isWildcard">是否为通配星号或问号</param>
    /// <param name="isLast">是否启用月末或最后一个星期匹配</param>
    /// <param name="lastWeekDays">当 isLast 与星期字段同时启用时的星期位表</param>
    /// <returns>是否合法</returns>
    private static bool ParseQuartzField(
        string field,
        int min,
        int max,
        bool allowQuestion,
        bool allowLast,
        bool isMonth,
        bool isQuartzDow,
        bool isUnixDow,
        out bool[] values,
        out bool isWildcard,
        out bool isLast,
        out bool[] lastWeekDays)
    {
        var tableSize = isQuartzDow || isUnixDow ? 7 : max + 1;
        values = new bool[tableSize];
        lastWeekDays = new bool[7];
        isWildcard = false;
        isLast = false;

        var cleaned = field.Trim().ToUpperInvariant();
        if (cleaned.Length == 0)
        {
            return false;
        }

        if (cleaned == "?")
        {
            if (!allowQuestion)
            {
                return false;
            }

            isWildcard = true;
            return true;
        }

        if (cleaned == "*")
        {
            isWildcard = true;
            for (var v = min; v <= max; v++)
            {
                MarkValue(v, values, isQuartzDow, isUnixDow);
            }

            return true;
        }

        if (allowLast && cleaned == "L")
        {
            isLast = true;
            if (isQuartzDow)
            {
                lastWeekDays[(int)DayOfWeek.Saturday] = true;
            }

            return true;
        }

        if (allowLast && isQuartzDow && cleaned.EndsWith('L') && cleaned.Length > 1)
        {
            var dowToken = cleaned[..^1];
            if (!TryParseToken(dowToken, isMonth: false, isWeekDay: true, out var dowNum) || dowNum < min || dowNum > max)
            {
                return false;
            }

            isLast = true;
            MarkValue(dowNum, lastWeekDays, isQuartzDow: true, isUnixDow: false);
            return true;
        }

        foreach (var part in cleaned.Split(','))
        {
            if (part.Length == 0)
            {
                return false;
            }

            var slashParts = part.Split('/');
            var step = 1;
            if (slashParts.Length > 2)
            {
                return false;
            }

            if (slashParts.Length == 2 && (!int.TryParse(slashParts[1], NumberStyles.None, CultureInfo.InvariantCulture, out step) || step < 1 || step > max + 1 - min))
            {
                return false;
            }

            var rangeExpr = slashParts[0];
            int first;
            int last;
            if (rangeExpr == "*")
            {
                first = min;
                last = max;
            }
            else if (rangeExpr.Contains('-', StringComparison.Ordinal))
            {
                var bounds = rangeExpr.Split('-');
                if (bounds.Length != 2 ||
                    !TryParseToken(bounds[0], isMonth, isQuartzDow || isUnixDow, out first) ||
                    !TryParseToken(bounds[1], isMonth, isQuartzDow || isUnixDow, out last) ||
                    first < min || last > max || first > last)
                {
                    return false;
                }
            }
            else
            {
                if (!TryParseToken(rangeExpr, isMonth, isQuartzDow || isUnixDow, out first) || first < min || first > max)
                {
                    return false;
                }

                last = slashParts.Length == 2 ? max : first;
            }

            for (var v = first; v <= last; v += step)
            {
                MarkValue(v, values, isQuartzDow, isUnixDow);
            }
        }

        return true;
    }

    /// <summary>
    /// 将数值按星期语义写入匹配位表
    /// </summary>
    /// <param name="raw">原始数值</param>
    /// <param name="values">目标位表</param>
    /// <param name="isQuartzDow">是否为 Quartz 星期编号</param>
    /// <param name="isUnixDow">是否为 Unix 星期编号</param>
    private static void MarkValue(int raw, bool[] values, bool isQuartzDow, bool isUnixDow)
    {
        if (isQuartzDow)
        {
            values[raw == 7 ? 6 : raw - 1] = true;
            return;
        }

        if (isUnixDow)
        {
            values[raw == 7 ? 0 : raw] = true;
            return;
        }

        values[raw] = true;
    }

    /// <summary>
    /// 解析数字或英文月份星期别名
    /// </summary>
    /// <param name="token">待解析文本</param>
    /// <param name="isMonth">是否允许月份别名</param>
    /// <param name="isWeekDay">是否允许星期别名</param>
    /// <param name="value">解析后的整数值</param>
    /// <returns>是否成功</returns>
    private static bool TryParseToken(string token, bool isMonth, bool isWeekDay, out int value)
    {
        if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        if (isMonth)
        {
            value = token switch
            {
                "JAN" => 1,
                "FEB" => 2,
                "MAR" => 3,
                "APR" => 4,
                "MAY" => 5,
                "JUN" => 6,
                "JUL" => 7,
                "AUG" => 8,
                "SEP" => 9,
                "OCT" => 10,
                "NOV" => 11,
                "DEC" => 12,
                _ => 0,
            };
            return value != 0;
        }

        if (isWeekDay)
        {
            value = token switch
            {
                "SUN" => 1,
                "MON" => 2,
                "TUE" => 3,
                "WED" => 4,
                "THU" => 5,
                "FRI" => 6,
                "SAT" => 7,
                _ => 0,
            };
            return value != 0;
        }

        value = 0;
        return false;
    }

    /// <summary>
    /// 解析列表中的范围及步长
    /// </summary>
    /// <param name="field">单段表达式</param>
    /// <param name="min">最小值</param>
    /// <param name="max">最大值</param>
    /// <param name="values">匹配位表</param>
    /// <returns>是否合法</returns>
    private static bool Parse(string field, int min, int max, out bool[] values)
    {
        values = new bool[max + 1];
        foreach (var part in field.Split(','))
        {
            var pieces = part.Split('/');
            var step = 1;
            if (pieces.Length > 2 || (pieces.Length == 2 && (!Number(pieces[1], out step) || step < 1 || step > max + 1 - min)))
            {
                return false;
            }

            var first = min;
            var last = max;
            if (pieces[0] != "*")
            {
                var bounds = pieces[0].Split('-');
                if (bounds.Length > 2 || !Number(bounds[0], out first) || first < min || first > max)
                {
                    return false;
                }

                last = first;
                if ((bounds.Length == 1 && pieces.Length == 2) ||
                    (bounds.Length == 2 && (!Number(bounds[1], out last) || last < first || last > max)))
                {
                    return false;
                }
            }

            for (var i = first; i <= last; i += step)
            {
                values[i] = true;
            }
        }

        return true;

        static bool Number(string text, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
