namespace MistyBerry.Browser.Server;

/// <summary>
/// 仅允许镜像内实际安装的区域和受限资源组合, 不接受任意环境变量或额外启动参数
/// </summary>
/// <param name="Locale">桌面语言及地区</param>
/// <param name="TimeZone">系统时区数据库中的区域名称</param>
/// <param name="CpuMilli">千分之一逻辑处理器为单位的上限</param>
/// <param name="MemoryMiB">容器内存硬上限</param>
/// <param name="ShmMiB">计入内存上限的共享内存容量</param>
/// <param name="WebStore">是否允许用户从 Chrome 应用商店安装其他扩展</param>
public sealed record DesktopOptions(string Locale = "zh-CN", string TimeZone = "Asia/Shanghai",
    int CpuMilli = 4000, int MemoryMiB = 4096, int ShmMiB = 1024, bool WebStore = false)
{
    /// <summary>
    /// 在授权前及启动前验证离散选项, 共享内存不得超过内存上限的一半
    /// </summary>
    /// <returns>验证完成的配置</returns>
    internal DesktopOptions Validate()
    {
        if (Locale is not ("zh-CN" or "zh-TW" or "en-US" or "en-GB") ||
            TimeZone is not ("UTC" or "Asia/Shanghai" or "Asia/Hong_Kong" or "Asia/Taipei" or "Asia/Singapore" or
                "Asia/Tokyo" or "Europe/London" or "Europe/Berlin" or "America/New_York" or "America/Chicago" or
                "America/Denver" or "America/Los_Angeles" or "Australia/Sydney") ||
            CpuMilli is not (2000 or 2500 or 4000 or 6000 or 8000) ||
            MemoryMiB is not (2048 or 4096 or 6144 or 8192) || ShmMiB is not (512 or 1024 or 2048) ||
            ShmMiB > MemoryMiB / 2)
        {
            throw new BrowserApiException(400, "invalid_desktop", "请检查桌面语言、时区与资源上限",
                "Check the desktop locale, time zone and resource limits");
        }
        return this;
    }
}
