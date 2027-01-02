using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 串行采集内核计数器并计算相邻窗口的资源变化
/// </summary>
internal static class LinuxProcSampler
{
    /// <summary>
    /// 保护采样窗口和缓存快照
    /// </summary>
    private static readonly Lock Gate = new();

    /// <summary>
    /// 上次采集的总时钟和空闲时钟
    /// </summary>
    private static (long Total, long Idle, int Cores) previous;

    /// <summary>
    /// 上次采集的单调时钟时间戳
    /// </summary>
    private static long timestamp;

    /// <summary>
    /// 上次进程时间片计数
    /// </summary>
    private static Dictionary<(int Pid, long Start), long> ticks = [];

    /// <summary>
    /// 上次网卡字节计数
    /// </summary>
    private static Dictionary<string, (long Rx, long Tx)> network = [];

    /// <summary>
    /// 最近一次完整快照
    /// </summary>
    private static HostResourcesSnapshotDto? snapshot;

    /// <summary>
    /// 获取宿主机实时资源快照
    /// </summary>
    /// <returns>当前资源指标和进程列表</returns>
    internal static HostResourcesSnapshotDto Sample()
    {
        lock (Gate)
        {
            if (snapshot != null && Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds < 200)
            {
                return snapshot;
            }
            if (timestamp == 0)
            {
                previous = Cpu();
                _ = Processes(0, previous.Cores);
                timestamp = Stopwatch.GetTimestamp();
                _ = Interfaces(0);
                Thread.Sleep(40);
            }
            var current = Cpu();
            var delta = current.Total - previous.Total;
            var cpu = delta <= 0 ? 0 : Math.Clamp(100d * (delta - current.Idle + previous.Idle) / delta, 0, 100);
            var now = Stopwatch.GetTimestamp();
            var interfaces = Interfaces(Stopwatch.GetElapsedTime(timestamp, now).TotalSeconds);
            timestamp = now;
            previous = current;
            var processes = Processes(delta, current.Cores);
            var load = File.ReadAllText("/proc/loadavg").Split(' ');
            var uptime = File.ReadAllText("/proc/uptime").Split(' ')[0];
            var memory = File.ReadLines("/proc/meminfo")
                .Select(line => line.Split([' ', ':'], StringSplitOptions.RemoveEmptyEntries))
                .ToDictionary(f => f[0], f => Number(f[1]) * 1024);
            var total = memory.GetValueOrDefault("MemTotal");
            var available = memory.GetValueOrDefault("MemAvailable", memory.GetValueOrDefault("MemFree"));
            var swap = memory.GetValueOrDefault("SwapTotal");
            snapshot = new(Environment.MachineName, RuntimeInformation.OSDescription,
                (long)double.Parse(uptime, CultureInfo.InvariantCulture), current.Cores, cpu,
                double.Parse(load[0], CultureInfo.InvariantCulture), double.Parse(load[1], CultureInfo.InvariantCulture),
                double.Parse(load[2], CultureInfo.InvariantCulture), total, total - available, available, swap,
                swap - memory.GetValueOrDefault("SwapFree"), Mounts(), interfaces, Sensors(), processes,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            return snapshot;
        }
    }

    /// <summary>
    /// 读取内核整数计数
    /// </summary>
    /// <param name="text">原始字段</param>
    /// <returns>计数器值</returns>
    private static long Number(string text) => long.TryParse(text, CultureInfo.InvariantCulture, out var value) ? value : 0;

    /// <summary>
    /// 汇总处理器时间片并排除重复统计的虚拟机时间
    /// </summary>
    /// <returns>总时钟和空闲时钟及核数</returns>
    private static (long Total, long Idle, int Cores) Cpu()
    {
        var rows = File.ReadLines("/proc/stat").TakeWhile(line => line.StartsWith("cpu", StringComparison.Ordinal)).ToArray();
        var counters = rows[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Select(Number).ToArray();
        return (counters.Sum(), counters[3] + counters[4], Math.Max(1, rows.Length - 1));
    }

    /// <summary>
    /// 计算每个网卡的累计流量和秒速率
    /// </summary>
    /// <param name="seconds">相邻窗口间隔秒数</param>
    /// <returns>网卡流量快照</returns>
    private static HostNetThroughputDto[] Interfaces(double seconds)
    {
        var next = new Dictionary<string, (long Rx, long Tx)>();
        var items = new List<HostNetThroughputDto>();
        foreach (var line in File.ReadLines("/proc/net/dev").Skip(2))
        {
            var f = line.Split([' ', ':'], StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 10)
            {
                continue;
            }
            var rx = Number(f[1]);
            var tx = Number(f[9]);
            next[f[0]] = (rx, tx);
            var known = network.TryGetValue(f[0], out var last) && seconds > 0;
            items.Add(new(f[0], rx, tx, known ? (long)(Math.Max(0, rx - last.Rx) / seconds) : 0,
                known ? (long)(Math.Max(0, tx - last.Tx) / seconds) : 0));
        }
        network = next;
        return items.ToArray();
    }

    /// <summary>
    /// 按采样窗口占用和常驻内存筛选前六十个进程
    /// </summary>
    /// <param name="delta">所有处理器累计时间片增量</param>
    /// <param name="cores">逻辑核数</param>
    /// <returns>进程资源摘要</returns>
    private static HostProcessItemDto[] Processes(long delta, int cores)
    {
        var next = new Dictionary<(int, long), long>();
        var items = new List<HostProcessItemDto>();
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), out var pid))
            {
                continue;
            }
            try
            {
                var stat = File.ReadAllText(Path.Combine(dir, "stat"));
                var start = stat.IndexOf('(');
                var end = stat.LastIndexOf(')');
                if (start < 0 || end <= start)
                {
                    continue;
                }
                var f = stat[(end + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 22)
                {
                    continue;
                }
                var key = (pid, Number(f[19]));
                var used = Number(f[11]) + Number(f[12]);
                next[key] = used;
                var percent = delta > 0 && ticks.TryGetValue(key, out var last)
                    ? Math.Max(0, used - last) * 100d * cores / delta : 0;
                items.Add(new(pid, stat[(start + 1)..end], f[0], Number(f[21]) * Environment.SystemPageSize,
                    percent, "", pid <= 2 || pid == Environment.ProcessId));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 进程可能在枚举后退出
            }
        }
        ticks = next;
        return items.OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.RssBytes).Take(60)
            .Select(p => p with { Command = Command(p) }).ToArray();
    }

    /// <summary>
    /// 限长读取进程命令行
    /// </summary>
    /// <param name="process">进程摘要</param>
    /// <returns>命令行或进程短名称</returns>
    private static string Command(HostProcessItemDto process)
    {
        try
        {
            using var stream = File.OpenRead($"/proc/{process.Pid}/cmdline");
            Span<byte> buffer = stackalloc byte[512];
            var length = stream.Read(buffer);
            return length == 0 ? process.Name : Encoding.UTF8.GetString(buffer[..length]).Replace('\0', ' ').Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return process.Name;
        }
    }

    /// <summary>
    /// 枚举可读挂载点容量
    /// </summary>
    /// <returns>挂载点快照</returns>
    private static HostMountUsageDto[] Mounts()
    {
        var items = new List<HostMountUsageDto>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.IsReady && drive.TotalSize > 0)
                {
                    var total = drive.TotalSize;
                    items.Add(new(drive.Name, drive.DriveFormat, total, total - drive.TotalFreeSpace, drive.AvailableFreeSpace));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 忽略不可访问或已卸载的挂载点
            }
        }
        return items.ToArray();
    }

    /// <summary>
    /// 读取可用的温度传感器
    /// </summary>
    /// <returns>摄氏温度列表</returns>
    private static HostThermalSensorDto[] Sensors()
    {
        const string root = "/sys/class/thermal";
        var items = new List<HostThermalSensorDto>();
        if (Directory.Exists(root))
        {
            foreach (var dir in Directory.EnumerateDirectories(root, "thermal_zone*"))
            {
                try
                {
                    if (int.TryParse(File.ReadAllText(Path.Combine(dir, "temp")), out var value))
                    {
                        items.Add(new(Path.GetFileName(dir), File.ReadAllText(Path.Combine(dir, "type")).Trim(), value / 1000d));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 跳过未就绪的传感器
                }
            }
        }
        return items.ToArray();
    }
}
