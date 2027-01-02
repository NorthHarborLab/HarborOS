using System.Globalization;

namespace MistyBerry.HostBridge;

/// <summary>
/// 读取 Linux 内核已公开的温度通道和 DRM 图形设备, 独立容忍通道离线和权限不足
/// </summary>
internal static class LinuxSensorReader
{
    /// <summary>
    /// 从同一 sysfs 根目录采集传感器并将显卡关联到对应测温点
    /// </summary>
    /// <param name="sysRoot">宿主机 sysfs 挂载目录</param>
    /// <returns>当前可用的温度与显卡快照</returns>
    internal static HostSensorMetrics Read(string sysRoot)
    {
        var root = Path.Combine(sysRoot, "class");
        var temperatures = new List<HostTemperature>();
        foreach (var chip in Entries(Path.Combine(root, "hwmon"), "hwmon*"))
        {
            var name = Text(chip, "name") ?? Path.GetFileName(chip);
            foreach (var file in Entries(chip, "temp*_input"))
            {
                var channel = Path.GetFileName(file)[..^6];
                var label = Text(chip, channel + "_label") ?? channel;
                var value = Number(chip, channel + "_input");
                if (value is >= -50000 and <= 200000)
                {
                    temperatures.Add(new HostTemperature($"{Path.GetFileName(chip)}/{channel}",
                        $"{name} · {label}", value.Value / 1000.0));
                }
            }
        }

        if (temperatures.Count == 0)
        {
            foreach (var zone in Entries(Path.Combine(root, "thermal"), "thermal_zone*"))
            {
                var value = Number(zone, "temp");
                if (value is >= -50000 and <= 200000)
                {
                    var id = Path.GetFileName(zone);
                    temperatures.Add(new HostTemperature(id, Text(zone, "type") ?? id, value.Value / 1000.0));
                }
            }
        }

        var gpus = new List<HostGpuMetrics>();
        foreach (var card in Entries(Path.Combine(root, "drm"), "card*"))
        {
            var id = Path.GetFileName(card);
            var device = Path.Combine(card, "device");
            if (!int.TryParse(id.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out _)
                || !Directory.Exists(device))
            {
                continue;
            }

            var events = Text(device, "uevent")?.Split('\n') ?? [];
            var driver = events.FirstOrDefault(line => line.StartsWith("DRIVER=", StringComparison.Ordinal))?[7..];
            var pci = events.FirstOrDefault(line => line.StartsWith("PCI_ID=", StringComparison.Ordinal))?[7..].Split(':');
            var vendorId = Text(device, "vendor") ?? (pci is { Length: 2 } ? "0x" + pci[0] : "");
            var deviceId = Text(device, "device") ?? (pci is { Length: 2 } ? "0x" + pci[1] : "");
            var vendor = vendorId.ToLowerInvariant() switch
            {
                "0x1002" => "AMD",
                "0x10de" => "NVIDIA",
                "0x8086" => "Intel",
                _ => driver ?? id,
            };
            var model = Text(device, "product_name") ?? $"{vendor} {deviceId}".Trim();
            var busy = Number(device, "gpu_busy_percent");
            var used = Number(device, "mem_info_vram_used");
            var total = Number(device, "mem_info_vram_total");
            var chips = Entries(Path.Combine(device, "hwmon"), "hwmon*").Select(Path.GetFileName).ToHashSet();
            var temperature = temperatures.FirstOrDefault(t => chips.Contains(t.Id.Split('/')[0]));
            gpus.Add(new HostGpuMetrics(id, model, vendor, deviceId, driver ?? string.Empty,
                busy is >= 0 and <= 100 ? busy : null, used >= 0 ? used : null, total > 0 ? total : null,
                temperature?.Celsius ?? Entries(Path.Combine(device, "hwmon"), "hwmon*")
                    .Select(chip => Number(chip, "temp1_input")).FirstOrDefault(value => value.HasValue) / 1000.0));
        }

        return new HostSensorMetrics(temperatures.ToArray(), gpus.ToArray());
    }

    /// <summary>
    /// 枚举驱动公开的设备或读数文件, 热插拔时允许缺失
    /// </summary>
    /// <param name="directory">设备目录</param>
    /// <param name="pattern">内核节点名模式</param>
    /// <returns>按节点名排序的路径集合</returns>
    private static string[] Entries(string directory, string pattern)
    {
        try
        {
            return Directory.Exists(directory)
                ? Directory.GetFileSystemEntries(directory, pattern).Order(StringComparer.Ordinal).ToArray()
                : [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// 读取设备的可选属性, 忽略离线或未授权的通道
    /// </summary>
    /// <param name="directory">驱动属性目录</param>
    /// <param name="attribute">内核属性名</param>
    /// <returns>去除空白的属性值, 不可读时为空</returns>
    private static string? Text(string directory, string attribute)
    {
        var path = Path.Combine(directory, attribute);
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 解析驱动输出的十进制计数器, 保留零读数
    /// </summary>
    /// <param name="directory">驱动属性目录</param>
    /// <param name="attribute">内核计数器名</param>
    /// <returns>有效计数或空值</returns>
    private static long? Number(string directory, string attribute) =>
        long.TryParse(Text(directory, attribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
}
