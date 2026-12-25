using System.Globalization;

namespace Harbor.Kernel.SystemTools;

/// <summary>
/// 解析五段世界时调度表达式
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
