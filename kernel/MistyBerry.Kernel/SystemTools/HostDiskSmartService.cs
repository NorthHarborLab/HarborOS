using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using MistyBerry.HostBridge.Disks;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 提供基于本地 SQLite 的磁盘 SMART 77 项中文指标知识库, 原始值解码, 历史快照与告警状态持久化服务
/// </summary>
internal sealed class HostDiskSmartService
{
    /// <summary>
    /// 常见不可靠 USB 桥接芯片伪造或复用序列号黑名单特征
    /// </summary>
    private static readonly string[] UnreliableSerialMarkers =
    [
        "00000000",
        "12345678",
        "ABCDEF",
        "JMICRON",
        "ASMT",
        "REALTEK",
        "GENERIC",
        "USB",
    ];

    /// <summary>
    /// 表示单条内置 SMART 中文知识词条静态定义
    /// </summary>
    /// <param name="Protocol">协议 ATA 或 NVMe</param>
    /// <param name="Key">属性编码或字段键</param>
    /// <param name="EnglishName">英文标准名称</param>
    /// <param name="ChineseName">中文指标名称</param>
    /// <param name="Category">指标分类</param>
    /// <param name="DecodeKind">原始值解码规则</param>
    /// <param name="SeverityRule">严重度规则</param>
    /// <param name="Unit">可选单位</param>
    /// <param name="Description">中文原理解释与运维建议</param>
    private sealed record SeedItem(
        string Protocol,
        string Key,
        string EnglishName,
        string ChineseName,
        string Category,
        string DecodeKind,
        string SeverityRule,
        string? Unit,
        string Description);

    /// <summary>
    /// 获取内置 77 项覆盖 NVMe 与 ATA/SATA 机械盘和固态盘的完整中文知识词条总数
    /// </summary>
    internal static int BuiltInSeedCount => BuiltInSeeds.Length;

    /// <summary>
    /// 内置 77 项 SMART 中文字典静态种子数组
    /// </summary>
    private static readonly SeedItem[] BuiltInSeeds =
    [
        // NVMe SMART / Health Information Log (15 items)
        new("NVMe", "critical_warning", "Critical Warning", "控制器致命警告位", "media", "HexMask", "CriticalNonZero", null,
            "NVMe 控制器综合危险位掩码: 非 0 代表备用块耗尽、温度越过致命上限、介质可靠性降级或已进入只读保护模式, 需立即迁移数据"),
        new("NVMe", "temperature", "Composite Temperature", "综合盘体温度", "thermal", "KelvinToCelsius", "HighTempWarn", "℃",
            "主控与闪存颗粒复合温度传感器读数, 长期高于 70℃ 会触发降速限流并加速电荷泄漏"),
        new("NVMe", "available_spare", "Available Spare", "可用备用闪存百分比", "media", "Percent", "ThresholdOnly", "%",
            "当前剩余可替换坏块的冗余闪存比例, 满值为 100%, 跌破备用空间阈值时预示闪存寿命即将耗尽"),
        new("NVMe", "available_spare_threshold", "Available Spare Threshold", "备用闪存告警阈值", "media", "Percent", "Info", "%",
            "厂商设定的最低冗余备用空间警戒线, 当可用备用百分比低于此值时控制器会发出硬件告警"),
        new("NVMe", "percentage_used", "Percentage Used", "额定写入寿命已用比例", "lifetime", "Percent", "WearPercentWarn", "%",
            "按厂商标称耐久度估算的寿命消耗百分比, 达到 100% 表示已达质保擦写量(部分盘可继续工作至超过 100%, 建议 90% 以上纳入换盘计划)"),
        new("NVMe", "data_units_read", "Data Units Read", "累计主机读取数据总量", "lifetime", "NvmeDataUnitsToBytes", "Info", null,
            "自出厂以来宿主机从固态盘累计读取的总数据量(原始 1 单位等于 1000 个 512 字节扇区即 512 KB)"),
        new("NVMe", "data_units_written", "Data Units Written", "累计主机写入数据总量 (TBW)", "lifetime", "NvmeDataUnitsToBytes", "Info", null,
            "自出厂以来宿主机向固态盘累计写入的总数据量, 是评估 SSD 闪存磨损程度与剩余 TBW 的核心指标"),
        new("NVMe", "host_read_commands", "Host Read Commands", "累计主机读命令数", "interface", "RawUInt", "Info", "次",
            "控制器累计完成的主机读取 I/O 指令总数"),
        new("NVMe", "host_write_commands", "Host Write Commands", "累计主机写命令数", "interface", "RawUInt", "Info", "次",
            "控制器累计完成的主机写入 I/O 指令总数"),
        new("NVMe", "controller_busy_time", "Controller Busy Time", "主控繁忙累计时长", "lifetime", "RawUInt", "Info", "分钟",
            "NVMe 控制器处于活动处理 I/O 命令状态的累计分钟数"),
        new("NVMe", "power_cycles", "Power Cycles", "通电启停周期次数", "lifetime", "RawUInt", "Info", "次",
            "硬盘经历完整上电启动的累计次数"),
        new("NVMe", "power_on_hours", "Power On Hours", "累计通电运行时间", "lifetime", "PowerOnHours", "Info", "小时",
            "控制器处于通电活动状态的累计小时数(通常不含极低功耗深睡时间)"),
        new("NVMe", "unsafe_shutdowns", "Unsafe Shutdowns", "异常断电关机次数", "lifetime", "RawUInt", "Info", "次",
            "未收到主机正常关机通知即突然掉电的次数, 频繁增长需检查服务器电源或强制重启记录"),
        new("NVMe", "media_errors", "Media and Data Integrity Errors", "媒体与数据完整性错误", "media", "RawUInt", "CriticalNonZero", "次",
            "控制器检出但无法通过 ECC 或 LDPC 恢复的闪存读取错误次数, 大于 0 或发生增长代表存在真实数据块损坏, 须立即备份换盘"),
        new("NVMe", "num_err_log_entries", "Error Information Log Entries", "错误日志累计条数", "interface", "RawUInt", "Info", "条",
            "控制器生命周期内写入内部错误日志环的累计记录数"),

        // ATA / SATA Standard & Vendor SMART Attributes (62 items)
        new("ATA", "1", "Raw Read Error Rate", "底层数据读取错误率", "media", "RawUInt", "ThresholdOnly", null,
            "磁头或闪存底层读取原始错误统计(注: 希捷等厂商原始值为复合高低位传输计数而非坏道数, 应以归一化当前值未跌破阈值为准)"),
        new("ATA", "2", "Throughput Performance", "磁盘整体吞吐性能", "mechanical", "RawUInt", "ThresholdOnly", null,
            "磁盘内部离线自检评估的综合读写吞吐效率, 归一化值持续下降通常暗示机械传动或磁头老化"),
        new("ATA", "3", "Spin-Up Time", "主轴电机起旋耗时", "mechanical", "Low16UInt", "ThresholdOnly", "ms",
            "机械硬盘盘片从静止加速至额定工作转速所需的平均毫秒数, 供电不足或轴承润滑老化会导致数值升高"),
        new("ATA", "4", "Start/Stop Count", "主轴电机启停次数", "mechanical", "RawUInt", "Info", "次",
            "机械硬盘主轴马达启动与停转的累计循环次数"),
        new("ATA", "5", "Reallocated Sectors Count", "重映射坏扇区计数", "media", "Low32UInt", "CriticalNonZero", "扇区",
            "核心坏道指标: 磁盘发现读写异常后已永久迁移至备用区的坏扇区数量, 非 0 或持续增长预示盘片/闪存已出现物理退化, 建议尽快更换"),
        new("ATA", "7", "Seek Error Rate", "磁头寻道错误率", "mechanical", "RawUInt", "ThresholdOnly", null,
            "机械磁头定位磁道时的偏差率(部分厂商将总寻道次数编码在原始值低位, 判定健康应看当前值是否高于阈值)"),
        new("ATA", "8", "Seek Time Performance", "磁头寻道耗时性能", "mechanical", "RawUInt", "ThresholdOnly", null,
            "磁头机械定位操作的平均效率, 持续恶化代表音圈电机或伺服系统磨损"),
        new("ATA", "9", "Power-On Hours", "累计通电运行时间", "lifetime", "Low32PowerOnHours", "Info", "小时",
            "硬盘自出厂以来的累计通电工作小时数"),
        new("ATA", "10", "Spin Retry Count", "主轴起旋失败重试数", "mechanical", "Low32UInt", "CriticalNonZero", "次",
            "主轴电机首次未能达到额定转速而重试启动的次数, 非 0 通常意味着电机驱动故障或主机 +12V 供电严重不足"),
        new("ATA", "11", "Calibration Retry Count", "磁头热校准重试计数", "mechanical", "Low32UInt", "WarnOnNonZero", "次",
            "磁头复位校准失败后重新尝试的次数, 增长表明机械传动机构出现卡滞"),
        new("ATA", "12", "Power Cycle Count", "通电开关机次数", "lifetime", "Low32UInt", "Info", "次",
            "整盘经历完整断电再上电的累计循环次数"),
        new("ATA", "13", "Soft Read Error Rate", "软件可纠正读错误率", "media", "RawUInt", "ThresholdOnly", null,
            "未上报操作系统的固件层软读取重试错误统计"),
        new("ATA", "22", "Current Helium Level", "企业盘氦气密封余量", "mechanical", "LowBytePercent", "ThresholdOnly", "%",
            "充氦密封企业级机械硬盘内部氦气浓度百分比, 明显下降说明盘体密封泄漏需提前替换"),
        new("ATA", "170", "Available Reserved Space", "可用保留闪存块比例", "media", "LowBytePercent", "ThresholdOnly", "%",
            "固态硬盘剩余可用于坏块替换的预留闪存百分比"),
        new("ATA", "171", "SSD Program Fail Count", "闪存页编程失败计数", "media", "Low32UInt", "WarnOnNonZero", "次",
            "NAND 闪存写入编程失败并重映射的累计次数"),
        new("ATA", "172", "SSD Erase Fail Count", "闪存块擦除失败计数", "media", "Low32UInt", "WarnOnNonZero", "次",
            "NAND 闪存块擦除操作失败的累计次数"),
        new("ATA", "173", "SSD Wear Leveling Count", "闪存平均擦写磨损数", "lifetime", "Low32UInt", "ThresholdOnly", "次",
            "SSD 闪存块经历编程/擦除(P/E)循环的平均次数"),
        new("ATA", "174", "Unexpected Power Loss Count", "意外掉电计数", "lifetime", "Low32UInt", "Info", "次",
            "未完成标准 STANDBY IMMEDIATE 缓存刷盘即断电的累计次数"),
        new("ATA", "175", "Power Loss Protection Failure", "掉电保护电容故障", "media", "Low32UInt", "CriticalNonZero", null,
            "企业级 SSD 板载掉电保护钽电容或超级电容自检失败标记, 非 0 时断电存在丢缓存风险"),
        new("ATA", "176", "Erase Fail Count (Chip)", "单颗粒擦除失败计数", "media", "Low32UInt", "WarnOnNonZero", "次",
            "单颗闪存芯片级擦除失败累计次数"),
        new("ATA", "177", "Wear Range Delta", "闪存块磨损均衡极差", "lifetime", "Low32UInt", "ThresholdOnly", "%",
            "磨损最重与最轻闪存块之间的擦写差距百分比"),
        new("ATA", "178", "Used Reserved Block Count (Chip)", "单芯片已用备用块数", "media", "Low32UInt", "ThresholdOnly", "块",
            "单颗闪存芯片已消耗的坏块替换备用块数量"),
        new("ATA", "179", "Used Reserved Block Count Total", "全局已用备用闪存块数", "media", "Low32UInt", "ThresholdOnly", "块",
            "整盘累计已用于替换坏块的预留闪存块总数"),
        new("ATA", "180", "Unused Reserved Block Count Total", "剩余未用备用闪存块数", "media", "Low32UInt", "ThresholdOnly", "块",
            "整盘当前仍可调配替换坏块的空闲备用闪存块总数"),
        new("ATA", "181", "Program Fail Count Total", "全局编程失败总计", "media", "Low32UInt", "WarnOnNonZero", "次",
            "整盘累计发生的闪存写入编程失败次数"),
        new("ATA", "182", "Erase Fail Count Total", "全局擦除失败总计", "media", "Low32UInt", "WarnOnNonZero", "次",
            "整盘累计发生的闪存擦除失败次数"),
        new("ATA", "183", "SATA Downshift / Runtime Bad Block", "SATA 链路降速或运行坏块", "interface", "Low32UInt", "WarnOnNonZero", "次",
            "因信号干扰导致 SATA 协商速率降级或运行期新增坏块计数, 增长时优先排查 SATA 数据线与背板接触"),
        new("ATA", "184", "End-to-End Error", "端到端缓存数据校验错误", "media", "Low32UInt", "CriticalNonZero", "次",
            "主机接口与硬盘高速缓存之间发生奇偶校验失配的次数, 非 0 代表硬盘板载缓存 RAM 故障, 极易静默损坏数据"),
        new("ATA", "187", "Reported Uncorrectable Errors", "上报无法校正读错误", "media", "Low32UInt", "CriticalNonZero", "次",
            "核心故障指标: 硬件 ECC 无法修复并向操作系统返回 I/O 错误的次数, 大于 0 代表介质已出现不可恢复坏块"),
        new("ATA", "188", "Command Timeout", "磁盘命令响应超时计数", "interface", "Low16UInt", "WarnOnNonZero", "次",
            "由于供电抖动、背板接触不良或坏道卡死导致命令超时的次数, 异常偏高会引发 RAID 阵列误踢盘"),
        new("ATA", "189", "High Fly Writes", "磁头超高飞行写入计数", "mechanical", "Low32UInt", "WarnOnNonZero", "次",
            "检测到磁头飞行高度超出安全范围而中止写入的次数, 多由机箱剧烈共振或冲击引起"),
        new("ATA", "190", "Airflow Temperature", "盘体气流摄氏温度", "thermal", "LowByteCelsius", "HighTempWarn", "℃",
            "硬盘内部气流通道实时摄氏温度(原始值高字节常附带历史最高/最低温, 系统已自动提取低字节当前温度)"),
        new("ATA", "191", "G-Sense Error Rate", "重力冲击振动计数", "mechanical", "Low32UInt", "Info", "次",
            "加速度传感器捕捉到的外部撞击或机架强共振事件累计次数"),
        new("ATA", "192", "Power-Off Retract Count", "断电磁头紧急缩回次数", "mechanical", "Low32UInt", "Info", "次",
            "突发断电依靠反电动势将磁头紧急泊入停泊区的累计次数"),
        new("ATA", "193", "Load/Unload Cycle Count", "磁头加载卸载循环计数", "mechanical", "Low32UInt", "Info", "次",
            "磁头进出斜坡停泊区的累计次数(消费级盘额定约 30 万次, 企业级盘额定约 60 万次, 节能策略过激会导致激增)"),
        new("ATA", "194", "Temperature Celsius", "盘体实时摄氏温度", "thermal", "LowByteCelsius", "HighTempWarn", "℃",
            "盘体热敏传感器实时摄氏温度, 机械盘建议长期保持在 25℃~50℃ 之间, 超过 55℃ 故障率显著上升"),
        new("ATA", "195", "Hardware ECC Recovered", "硬件 ECC 自动纠错统计", "media", "RawUInt", "Info", null,
            "内部纠错电路实时透明修正信号抖动的常规运行统计, 数值较大属现代高密度盘正常物理现象"),
        new("ATA", "196", "Reallocation Event Count", "扇区重映射操作事件数", "media", "Low32UInt", "WarnOnNonZero", "次",
            "固件尝试将不稳定扇区数据搬迁至备用区的操作总次数"),
        new("ATA", "197", "Current Pending Sector Count", "当前待映射不稳定扇区", "media", "Low32UInt", "WarnOnNonZero", "扇区",
            "重点预警指标: 当前读取困难等待下次覆写确认或重映射的不稳定扇区数, 大于 0 时极易引发文件读取卡顿或 RAID 降级"),
        new("ATA", "198", "Offline Uncorrectable Sector Count", "脱机无法校正坏扇区数", "media", "Low32UInt", "CriticalNonZero", "扇区",
            "核心坏道指标: 后台脱机扫描确认彻底无法读取也无法自动修复的扇区总数, 非 0 时必须立刻备份重要数据"),
        new("ATA", "199", "UDMA CRC Error Count", "UDMA 接口通信 CRC 错误", "interface", "Low32UInt", "WarnOnNonZero", "次",
            "主板控制器与硬盘接口线缆传输校验错误历史累计值(该计数永不清零; 若数值不再继续增长则代表更换数据线后已恢复正常)"),
        new("ATA", "200", "Multi-Zone Error Rate", "磁道写入错误率", "media", "Low32UInt", "ThresholdOnly", null,
            "向磁道写入扇区时检测到的写错误频率"),
        new("ATA", "201", "Soft Read Error Rate (Off-Track)", "磁头偏轨软读取错误", "mechanical", "Low32UInt", "ThresholdOnly", null,
            "磁头轻微偏离磁道中心引发的软纠错计数"),
        new("ATA", "202", "Data Address Mark Errors", "扇区地址标记错误计数", "media", "Low32UInt", "ThresholdOnly", "次",
            "扇区头部地址同步标记识别错误的累计次数"),
        new("ATA", "206", "Flying Height", "磁头悬浮高度状态", "mechanical", "RawUInt", "ThresholdOnly", null,
            "磁头距离盘片磁性涂层表面的悬浮间隙监测值, 过低有划盘风险"),
        new("ATA", "220", "Disk Shift", "盘片轴心位移量", "mechanical", "RawUInt", "ThresholdOnly", null,
            "因跌落撞击或热胀冷缩导致的盘片相对主轴偏移程度"),
        new("ATA", "222", "Loaded Hours", "磁头在轨工作小时数", "mechanical", "Low32PowerOnHours", "Info", "小时",
            "机械磁头离开停泊区实际悬浮在盘片上方工作的累计小时数"),
        new("ATA", "223", "Load/Unload Retry Count", "磁头进出停泊区重试数", "mechanical", "Low32UInt", "WarnOnNonZero", "次",
            "磁头加载到盘片表面失败并重试的次数"),
        new("ATA", "226", "Load-in Time", "磁头加载平均耗时", "mechanical", "Low16UInt", "Info", "ms",
            "磁头从停泊斜坡移动至数据磁道的耗时"),
        new("ATA", "230", "Drive Life Protection Status", "固态寿命保护状态", "lifetime", "RawUInt", "ThresholdOnly", null,
            "固态硬盘综合磨损保护状态评估值"),
        new("ATA", "231", "SSD Life Left", "SSD 剩余寿命百分比", "lifetime", "LowBytePercent", "ThresholdOnly", "%",
            "SATA 固态硬盘根据闪存额定擦写寿命计算的剩余健康度(100% 为全新, 接近阈值时应及时更换)"),
        new("ATA", "232", "Endurance Remaining", "可用闪存耐久度余量", "lifetime", "LowBytePercent", "ThresholdOnly", "%",
            "固态盘剩余可用备用擦写空间百分比"),
        new("ATA", "233", "Media Wearout Indicator", "闪存介质磨损指示器", "lifetime", "RawUInt", "ThresholdOnly", null,
            "Intel 等 SATA SSD 的闪存寿命指标, 关注归一化当前值从 100 向阈值递减的进度"),
        new("ATA", "234", "Thermal Throttle Status", "过热降频限流计数", "thermal", "RawUInt", "Info", null,
            "SSD 因温度过高触发主控主动降速保护的状态记录"),
        new("ATA", "235", "POR Recovery Count", "异常掉电固件恢复次数", "lifetime", "Low32UInt", "Info", "次",
            "上电时执行异常断电映射表重建恢复的累计次数"),
        new("ATA", "240", "Head Flying Hours", "磁头飞行累计小时", "mechanical", "Low32PowerOnHours", "Info", "小时",
            "磁头实际处于读写定位状态的累计小时数(高字节可能含厂商内部子计数, 已自动截取低 32 位小时值)"),
        new("ATA", "241", "Total LBAs Written", "累计主机写入扇区总量", "lifetime", "Sectors512ToBytes", "Info", null,
            "按 512 字节逻辑扇区累计的主机总写入数据量"),
        new("ATA", "242", "Total LBAs Read", "累计主机读取扇区总量", "lifetime", "Sectors512ToBytes", "Info", null,
            "按 512 字节逻辑扇区累计的主机总读取数据量"),
        new("ATA", "243", "Total LBAs Written Expanded", "累计写入扇区高位扩展", "lifetime", "RawUInt", "Info", null,
            "超大写入量企业盘用于扩展 241 属性的高位写入计数"),
        new("ATA", "249", "NAND Writes (1GiB)", "NAND 闪存底层实际写入量", "lifetime", "GiBToBytes", "Info", null,
            "包含垃圾回收写放大在内的底层 NAND 颗粒真实物理写入量(单位 GiB)"),
        new("ATA", "250", "Read Error Retry Rate", "读取错误重试计数", "media", "Low32UInt", "Info", "次",
            "磁盘从扇区读取数据时执行重试的累计次数"),
        new("ATA", "254", "Free Fall Protection", "自由跌落保护触发次数", "mechanical", "Low32UInt", "WarnOnNonZero", "次",
            "失重跌落传感器检测到坠落并紧急锁死磁头的触发次数"),
    ];

    /// <summary>
    /// 幂等播种全部内置 SMART 中文知识词条且不覆盖用户已自定义项
    /// </summary>
    /// <param name="ops">运维 SQLite 数据库</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步初始化任务</returns>
    internal static async Task EnsureSeededAsync(SqliteDatabase ops, CancellationToken ct)
    {
        var existing = await ops.QueryListAsync(
            """
            SELECT protocol || ':' || attribute_key
            FROM smart_attribute_definitions
            WHERE vendor_pattern IS NULL AND model_pattern IS NULL
            """,
            r => r.GetString(0),
            cancellationToken: ct);
        var known = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        foreach (var seed in BuiltInSeeds)
        {
            var key = $"{seed.Protocol}:{seed.Key}";
            if (known.Contains(key))
            {
                continue;
            }
            await ops.ExecuteWriteAsync(
                """
                INSERT INTO smart_attribute_definitions(
                    id, protocol, attribute_key, vendor_pattern, model_pattern,
                    english_name, chinese_name, category, raw_decode_kind, severity_rule,
                    unit_label, chinese_description, is_built_in, concurrency_version, updated_at_ms)
                VALUES(
                    $id, $protocol, $key, NULL, NULL,
                    $en, $zh, $cat, $decode, $sev,
                    $unit, $desc, 1, 1, $now)
                """,
                p =>
                {
                    p.AddWithValue("$id", SnowflakeId.NewId());
                    p.AddWithValue("$protocol", seed.Protocol);
                    p.AddWithValue("$key", seed.Key);
                    p.AddWithValue("$en", seed.EnglishName);
                    p.AddWithValue("$zh", seed.ChineseName);
                    p.AddWithValue("$cat", seed.Category);
                    p.AddWithValue("$decode", seed.DecodeKind);
                    p.AddWithValue("$sev", seed.SeverityRule);
                    p.AddWithValue("$unit", (object?)seed.Unit ?? DBNull.Value);
                    p.AddWithValue("$desc", seed.Description);
                    p.AddWithValue("$now", now);
                },
                ct);
        }
    }

    /// <summary>
    /// 读取或初始化单行磁盘巡检策略设置
    /// </summary>
    /// <param name="ops">运维 SQLite 数据库</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>巡检策略 DTO</returns>
    internal static async Task<HostDiskInspectionSettingsDto> GetOrCreateSettingsAsync(SqliteDatabase ops, CancellationToken ct)
    {
        var items = await ops.QueryListAsync(
            """
            SELECT enabled, schedule_kind, interval_minutes, cron_expression, time_zone_id,
                   standby_policy, ssd_temp_warn_celsius, hdd_temp_warn_celsius,
                   snapshot_retention_days, auto_raid_check_monthly, concurrency_version
            FROM disk_inspection_settings
            WHERE id = 1
            """,
            r => new HostDiskInspectionSettingsDto(
                r.GetInt64(0) != 0,
                r.GetString(1),
                r.GetInt32(2),
                r.IsNull(3) ? null : r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetInt32(6),
                r.GetInt32(7),
                r.GetInt32(8),
                r.GetInt64(9) != 0,
                r.GetInt32(10)),
            cancellationToken: ct);
        if (items.Count > 0)
        {
            return items[0];
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await ops.ExecuteWriteAsync(
            """
            INSERT OR IGNORE INTO disk_inspection_settings(
                id, enabled, schedule_kind, interval_minutes, cron_expression, time_zone_id,
                standby_policy, ssd_temp_warn_celsius, hdd_temp_warn_celsius,
                snapshot_retention_days, auto_raid_check_monthly, concurrency_version, updated_at_ms)
            VALUES(1, 1, 'interval', 360, '0 0 */6 * * ?', 'Asia/Shanghai', 'SkipSleeping', 70, 55, 90, 0, 1, $now)
            """,
            p =>
            {
                p.AddWithValue("$now", now);
            },
            ct);
        return new HostDiskInspectionSettingsDto(
            true,
            "interval",
            360,
            "0 0 */6 * * ?",
            "Asia/Shanghai",
            "SkipSleeping",
            70,
            55,
            90,
            false,
            1);
    }

    /// <summary>
    /// 读取持久化 SMART 健康中心概览
    /// </summary>
    /// <param name="ops">运维 SQLite 数据库</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>健康中心概览 DTO</returns>
    internal static async Task<HostSmartOverviewDto> GetOverviewAsync(SqliteDatabase ops, CancellationToken ct)
    {
        await EnsureSeededAsync(ops, ct);
        var settings = await GetOrCreateSettingsAsync(ops, ct);
        var assets = await ops.QueryListAsync(
            """
            SELECT id, hardware_key, hardware_key_reliable, current_device_path, protocol, media_kind,
                   vendor, model, serial_number, firmware_version, capacity_bytes, assessment,
                   health_grade, status_message, latest_temperature_c, latest_available_spare_percent,
                   latest_life_used_percent, latest_power_on_hours, reallocated_count, pending_count,
                   uncorrectable_count, media_error_count_decimal, data_written_bytes_decimal,
                   data_read_bytes_decimal, first_seen_at_ms, last_sampled_at_ms, latest_attributes_json
            FROM disk_assets
            ORDER BY current_device_path ASC
            """,
            r => new HostDiskAssetDto(
                r.GetInt64(0).ToString(CultureInfo.InvariantCulture),
                r.GetString(1),
                r.GetInt64(2) != 0,
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.IsNull(6) ? null : r.GetString(6),
                r.IsNull(7) ? null : r.GetString(7),
                r.IsNull(8) ? null : r.GetString(8),
                r.IsNull(9) ? null : r.GetString(9),
                r.GetInt64(10),
                r.GetString(11),
                r.GetString(12),
                r.IsNull(13) ? null : r.GetString(13),
                r.IsNull(14) ? null : r.GetInt32(14),
                r.IsNull(15) ? null : r.GetInt32(15),
                r.IsNull(16) ? null : r.GetInt32(16),
                r.IsNull(17) ? null : r.GetInt64(17),
                r.IsNull(18) ? null : r.GetInt64(18),
                r.IsNull(19) ? null : r.GetInt64(19),
                r.IsNull(20) ? null : r.GetInt64(20),
                r.IsNull(21) ? null : r.GetString(21),
                r.IsNull(22) ? null : r.GetString(22),
                r.IsNull(23) ? null : r.GetString(23),
                FormatIsoUtc(r.GetInt64(24)),
                FormatIsoUtc(r.GetInt64(25)),
                DeserializeAttributes(r.GetString(26))),
            cancellationToken: ct);

        var alerts = await ops.QueryListAsync(
            """
            SELECT id, target_key, rule_key, severity, summary, last_observed_value,
                   first_detected_at_ms, last_detected_at_ms, is_active
            FROM disk_alert_states
            WHERE is_active = 1
            ORDER BY last_detected_at_ms DESC
            """,
            r => new HostDiskAlertDto(
                r.GetInt64(0).ToString(CultureInfo.InvariantCulture),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.IsNull(5) ? null : r.GetString(5),
                FormatIsoUtc(r.GetInt64(6)),
                FormatIsoUtc(r.GetInt64(7)),
                r.GetInt64(8) != 0),
            cancellationToken: ct);

        return new HostSmartOverviewDto(assets.ToArray(), alerts.ToArray(), settings);
    }

    /// <summary>
    /// 查询单块物理磁盘资产的最近历史采样快照列表
    /// </summary>
    /// <param name="ops">运维 SQLite 数据库</param>
    /// <param name="assetId">磁盘资产主键</param>
    /// <param name="limit">最大返回条数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>按采样时间倒序的历史快照数组, 资产不存在时返回 null</returns>
    internal static async Task<HostSmartSnapshotDto[]?> ListSnapshotsAsync(
        SqliteDatabase ops,
        long assetId,
        int limit,
        CancellationToken ct)
    {
        var bounded = Math.Clamp(limit <= 0 ? 60 : limit, 1, 365);
        var exists = await ops.QueryScalarInt64Async(
            "SELECT COUNT(1) FROM disk_assets WHERE id = $id",
            p =>
            {
                p.AddWithValue("$id", assetId);
            },
            ct);
        if (exists <= 0)
        {
            return null;
        }

        var rows = await ops.QueryListAsync(
            """
            SELECT id, disk_asset_id, trigger_source, assessment, health_grade, temperature_c,
                   power_on_hours, life_used_percent, reallocated_count, pending_count,
                   uncorrectable_count, media_error_count_decimal, data_written_bytes_decimal,
                   sampled_at_ms, attributes_json
            FROM disk_smart_snapshots
            WHERE disk_asset_id = $assetId
            ORDER BY sampled_at_ms DESC
            LIMIT $limit
            """,
            r => new HostSmartSnapshotDto(
                r.GetInt64(0).ToString(CultureInfo.InvariantCulture),
                r.GetInt64(1).ToString(CultureInfo.InvariantCulture),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.IsNull(5) ? null : r.GetInt32(5),
                r.IsNull(6) ? null : r.GetInt64(6),
                r.IsNull(7) ? null : r.GetInt32(7),
                r.IsNull(8) ? null : r.GetInt64(8),
                r.IsNull(9) ? null : r.GetInt64(9),
                r.IsNull(10) ? null : r.GetInt64(10),
                r.IsNull(11) ? null : r.GetString(11),
                r.IsNull(12) ? null : r.GetString(12),
                FormatIsoUtc(r.GetInt64(13)),
                DeserializeAttributes(r.GetString(14))),
            p =>
            {
                p.AddWithValue("$assetId", assetId);
                p.AddWithValue("$limit", bounded);
            },
            ct);
        return rows.ToArray();
    }

    /// <summary>
    /// 使用中文知识库解码原生 SMART 报告并持久化资产, 历史快照与告警状态
    /// </summary>
    /// <param name="ops">运维 SQLite 数据库</param>
    /// <param name="reports">原始 SMART 报告数组</param>
    /// <param name="topology">当前存储拓扑快照</param>
    /// <param name="triggerSource">触发来源 manual 或 scheduled</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>更新后的 SMART 健康中心概览</returns>
    internal static async Task<HostSmartOverviewDto> PersistReportsAsync(
        SqliteDatabase ops,
        IReadOnlyList<HostSmartDeviceReport> reports,
        HostStorageTopologySnapshot topology,
        string triggerSource,
        CancellationToken ct)
    {
        await EnsureSeededAsync(ops, ct);
        var settings = await GetOrCreateSettingsAsync(ops, ct);
        var definitions = await LoadDefinitionsAsync(ops, ct);
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        foreach (var report in reports)
        {
            var topoNode = topology.Disks.FirstOrDefault(x =>
                string.Equals(x.DevicePath, report.DevicePath, StringComparison.Ordinal));
            var (hardwareKey, reliable) = BuildHardwareKey(report, topoNode, topology.BootId);
            var protocol = string.IsNullOrWhiteSpace(report.Protocol) ? (topoNode?.Protocol ?? "Unknown") : report.Protocol;
            var mediaKind = report.MediaKind != "Unknown" ? report.MediaKind : (topoNode?.MediaKind ?? "Unknown");
            var vendor = report.Vendor ?? topoNode?.Vendor;
            var model = report.Model ?? topoNode?.Model;
            var serial = report.Serial ?? topoNode?.Serial;
            var firmware = report.Firmware ?? topoNode?.Firmware;
            var capacity = report.CapacityBytes > 0 ? report.CapacityBytes : (topoNode?.CapacityBytes ?? 0L);

            var existingAssetId = await ops.QuerySingleOrDefaultAsync<long?>(
                "SELECT id FROM disk_assets WHERE hardware_key = $hk",
                r => r.GetInt64(0),
                p =>
                {
                    p.AddWithValue("$hk", hardwareKey);
                },
                ct);
            var assetId = existingAssetId ?? SnowflakeId.NewId();
            var tempThreshold = string.Equals(mediaKind, "SSD", StringComparison.OrdinalIgnoreCase)
                ? settings.SsdTempWarnCelsius
                : settings.HddTempWarnCelsius;

            if (report.Assessment == HostSmartAssessmentStatus.SkippedSleeping && existingAssetId.HasValue)
            {
                await ops.ExecuteWriteAsync(
                    """
                    UPDATE disk_assets
                    SET current_device_path = $path, status_message = $msg, last_sampled_at_ms = $now
                    WHERE id = $id
                    """,
                    p =>
                    {
                        p.AddWithValue("$path", report.DevicePath);
                        p.AddWithValue("$msg", report.StatusMessage);
                        p.AddWithValue("$now", nowMs);
                        p.AddWithValue("$id", assetId);
                    },
                    ct);
                continue;
            }

            var decoded = DecodeAttributes(report, vendor, model, definitions, tempThreshold);
            var grade = EvaluateOverallHealthGrade(report, decoded, tempThreshold);
            var assessmentText = report.Assessment.ToString();
            var attrsJson = JsonSerializer.Serialize(decoded, KernelJsonContext.Default.HostSmartDecodedAttributeDtoArray);

            if (existingAssetId.HasValue)
            {
                await ops.ExecuteWriteAsync(
                    """
                    UPDATE disk_assets
                    SET hardware_key_reliable = $reliable, current_device_path = $path, protocol = $proto,
                        media_kind = $media, vendor = $vendor, model = $model, serial_number = $serial,
                        firmware_version = $fw, capacity_bytes = $cap, assessment = $assessment,
                        health_grade = $grade, status_message = $msg, latest_temperature_c = $temp,
                        latest_available_spare_percent = $spare, latest_life_used_percent = $life,
                        latest_power_on_hours = $poh, reallocated_count = $realloc, pending_count = $pending,
                        uncorrectable_count = $uncorr, media_error_count_decimal = $mediaErr,
                        data_written_bytes_decimal = $written, data_read_bytes_decimal = $read,
                        latest_attributes_json = $attrs, last_sampled_at_ms = $now
                    WHERE id = $id
                    """,
                    p =>
                    {
                        p.AddWithValue("$reliable", reliable ? 1 : 0);
                        p.AddWithValue("$path", report.DevicePath);
                        p.AddWithValue("$proto", protocol);
                        p.AddWithValue("$media", mediaKind);
                        p.AddWithValue("$vendor", (object?)vendor ?? DBNull.Value);
                        p.AddWithValue("$model", (object?)model ?? DBNull.Value);
                        p.AddWithValue("$serial", (object?)serial ?? DBNull.Value);
                        p.AddWithValue("$fw", (object?)firmware ?? DBNull.Value);
                        p.AddWithValue("$cap", capacity);
                        p.AddWithValue("$assessment", assessmentText);
                        p.AddWithValue("$grade", grade);
                        p.AddWithValue("$msg", (object?)report.StatusMessage ?? DBNull.Value);
                        p.AddWithValue("$temp", (object?)report.TemperatureCelsius ?? DBNull.Value);
                        p.AddWithValue("$spare", (object?)report.AvailableSparePercent ?? DBNull.Value);
                        p.AddWithValue("$life", (object?)report.LifeUsedPercent ?? DBNull.Value);
                        p.AddWithValue("$poh", (object?)report.PowerOnHours ?? DBNull.Value);
                        p.AddWithValue("$realloc", (object?)report.ReallocatedSectors ?? DBNull.Value);
                        p.AddWithValue("$pending", (object?)report.PendingSectors ?? DBNull.Value);
                        p.AddWithValue("$uncorr", (object?)report.UncorrectableErrors ?? DBNull.Value);
                        p.AddWithValue("$mediaErr", (object?)report.MediaErrorsDecimal ?? DBNull.Value);
                        p.AddWithValue("$written", (object?)report.DataUnitsWrittenBytesDecimal ?? DBNull.Value);
                        p.AddWithValue("$read", (object?)report.DataUnitsReadBytesDecimal ?? DBNull.Value);
                        p.AddWithValue("$attrs", attrsJson);
                        p.AddWithValue("$now", nowMs);
                        p.AddWithValue("$id", assetId);
                    },
                    ct);
            }
            else
            {
                await ops.ExecuteWriteAsync(
                    """
                    INSERT INTO disk_assets(
                        id, hardware_key, hardware_key_reliable, current_device_path, protocol, media_kind,
                        vendor, model, serial_number, firmware_version, capacity_bytes, assessment,
                        health_grade, status_message, latest_temperature_c, latest_available_spare_percent,
                        latest_life_used_percent, latest_power_on_hours, reallocated_count, pending_count,
                        uncorrectable_count, media_error_count_decimal, data_written_bytes_decimal,
                        data_read_bytes_decimal, latest_attributes_json, first_seen_at_ms, last_sampled_at_ms)
                    VALUES(
                        $id, $hk, $reliable, $path, $proto, $media,
                        $vendor, $model, $serial, $fw, $cap, $assessment,
                        $grade, $msg, $temp, $spare,
                        $life, $poh, $realloc, $pending,
                        $uncorr, $mediaErr, $written,
                        $read, $attrs, $now, $now)
                    """,
                    p =>
                    {
                        p.AddWithValue("$id", assetId);
                        p.AddWithValue("$hk", hardwareKey);
                        p.AddWithValue("$reliable", reliable ? 1 : 0);
                        p.AddWithValue("$path", report.DevicePath);
                        p.AddWithValue("$proto", protocol);
                        p.AddWithValue("$media", mediaKind);
                        p.AddWithValue("$vendor", (object?)vendor ?? DBNull.Value);
                        p.AddWithValue("$model", (object?)model ?? DBNull.Value);
                        p.AddWithValue("$serial", (object?)serial ?? DBNull.Value);
                        p.AddWithValue("$fw", (object?)firmware ?? DBNull.Value);
                        p.AddWithValue("$cap", capacity);
                        p.AddWithValue("$assessment", assessmentText);
                        p.AddWithValue("$grade", grade);
                        p.AddWithValue("$msg", (object?)report.StatusMessage ?? DBNull.Value);
                        p.AddWithValue("$temp", (object?)report.TemperatureCelsius ?? DBNull.Value);
                        p.AddWithValue("$spare", (object?)report.AvailableSparePercent ?? DBNull.Value);
                        p.AddWithValue("$life", (object?)report.LifeUsedPercent ?? DBNull.Value);
                        p.AddWithValue("$poh", (object?)report.PowerOnHours ?? DBNull.Value);
                        p.AddWithValue("$realloc", (object?)report.ReallocatedSectors ?? DBNull.Value);
                        p.AddWithValue("$pending", (object?)report.PendingSectors ?? DBNull.Value);
                        p.AddWithValue("$uncorr", (object?)report.UncorrectableErrors ?? DBNull.Value);
                        p.AddWithValue("$mediaErr", (object?)report.MediaErrorsDecimal ?? DBNull.Value);
                        p.AddWithValue("$written", (object?)report.DataUnitsWrittenBytesDecimal ?? DBNull.Value);
                        p.AddWithValue("$read", (object?)report.DataUnitsReadBytesDecimal ?? DBNull.Value);
                        p.AddWithValue("$attrs", attrsJson);
                        p.AddWithValue("$now", nowMs);
                    },
                    ct);
            }

            await ops.ExecuteWriteAsync(
                """
                INSERT INTO disk_smart_snapshots(
                    id, disk_asset_id, trigger_source, assessment, health_grade, temperature_c,
                    power_on_hours, life_used_percent, reallocated_count, pending_count,
                    uncorrectable_count, media_error_count_decimal, data_written_bytes_decimal,
                    attributes_json, sampled_at_ms)
                VALUES(
                    $id, $assetId, $source, $assessment, $grade, $temp,
                    $poh, $life, $realloc, $pending,
                    $uncorr, $mediaErr, $written,
                    $attrs, $now)
                """,
                p =>
                {
                    p.AddWithValue("$id", SnowflakeId.NewId());
                    p.AddWithValue("$assetId", assetId);
                    p.AddWithValue("$source", triggerSource);
                    p.AddWithValue("$assessment", assessmentText);
                    p.AddWithValue("$grade", grade);
                    p.AddWithValue("$temp", (object?)report.TemperatureCelsius ?? DBNull.Value);
                    p.AddWithValue("$poh", (object?)report.PowerOnHours ?? DBNull.Value);
                    p.AddWithValue("$life", (object?)report.LifeUsedPercent ?? DBNull.Value);
                    p.AddWithValue("$realloc", (object?)report.ReallocatedSectors ?? DBNull.Value);
                    p.AddWithValue("$pending", (object?)report.PendingSectors ?? DBNull.Value);
                    p.AddWithValue("$uncorr", (object?)report.UncorrectableErrors ?? DBNull.Value);
                    p.AddWithValue("$mediaErr", (object?)report.MediaErrorsDecimal ?? DBNull.Value);
                    p.AddWithValue("$written", (object?)report.DataUnitsWrittenBytesDecimal ?? DBNull.Value);
                    p.AddWithValue("$attrs", attrsJson);
                    p.AddWithValue("$now", nowMs);
                },
                ct);

            await EvaluateDiskAlertsAsync(ops, hardwareKey, report.DevicePath, model ?? protocol, report, tempThreshold, nowMs, ct);
        }

        if (settings.SnapshotRetentionDays > 0)
        {
            var cutoffMs = nowMs - (settings.SnapshotRetentionDays * 86_400_000L);
            await ops.ExecuteWriteAsync(
                "DELETE FROM disk_smart_snapshots WHERE sampled_at_ms < $cutoff",
                p =>
                {
                    p.AddWithValue("$cutoff", cutoffMs);
                },
                ct);
        }

        return await GetOverviewAsync(ops, ct);
    }

    /// <summary>
    /// 分页检索 SMART 中文指标知识词典库
    /// </summary>
    /// <param name="ops">运维 SQLite 数据库</param>
    /// <param name="page">页码</param>
    /// <param name="pageSize">每页条数</param>
    /// <param name="protocol">可选协议筛选</param>
    /// <param name="category">可选分类筛选</param>
    /// <param name="keyword">可选关键词筛选</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>分页词典结果</returns>
    internal static async Task<HostSmartDictionaryPageDto> ListDictionaryAsync(
        SqliteDatabase ops,
        int page,
        int pageSize,
        string? protocol,
        string? category,
        string? keyword,
        CancellationToken ct)
    {
        await EnsureSeededAsync(ops, ct);
        var p = Math.Max(1, page);
        var ps = Math.Clamp(pageSize <= 0 ? 50 : pageSize, 1, 200);
        var proto = string.IsNullOrWhiteSpace(protocol) ? null : protocol.Trim();
        var cat = string.IsNullOrWhiteSpace(category) ? null : category.Trim().ToLowerInvariant();
        var kw = string.IsNullOrWhiteSpace(keyword) ? null : keyword.Trim();

        var total = await ops.QueryScalarInt64Async(
            """
            SELECT COUNT(1) FROM smart_attribute_definitions
            WHERE ($proto IS NULL OR lower(protocol) = lower($proto))
              AND ($cat IS NULL OR lower(category) = $cat)
              AND ($kw IS NULL OR attribute_key LIKE '%' || $kw || '%'
                   OR lower(english_name) LIKE '%' || lower($kw) || '%'
                   OR chinese_name LIKE '%' || $kw || '%'
                   OR chinese_description LIKE '%' || $kw || '%')
            """,
            psb =>
            {
                psb.AddWithValue("$proto", (object?)proto ?? DBNull.Value);
                psb.AddWithValue("$cat", (object?)cat ?? DBNull.Value);
                psb.AddWithValue("$kw", (object?)kw ?? DBNull.Value);
            },
            ct);

        var items = await ops.QueryListAsync(
            """
            SELECT id, protocol, attribute_key, vendor_pattern, model_pattern, english_name,
                   chinese_name, category, raw_decode_kind, severity_rule, unit_label,
                   chinese_description, is_built_in, concurrency_version
            FROM smart_attribute_definitions
            WHERE ($proto IS NULL OR lower(protocol) = lower($proto))
              AND ($cat IS NULL OR lower(category) = $cat)
              AND ($kw IS NULL OR attribute_key LIKE '%' || $kw || '%'
                   OR lower(english_name) LIKE '%' || lower($kw) || '%'
                   OR chinese_name LIKE '%' || $kw || '%'
                   OR chinese_description LIKE '%' || $kw || '%')
            ORDER BY protocol ASC,
                     CASE WHEN protocol = 'ATA' THEN CAST(attribute_key AS INTEGER) ELSE 0 END ASC,
                     attribute_key ASC,
                     is_built_in ASC
            LIMIT $limit OFFSET $offset
            """,
            r => new HostSmartDictionaryItemDto(
                r.GetInt64(0).ToString(CultureInfo.InvariantCulture),
                r.GetString(1),
                r.GetString(2),
                r.IsNull(3) ? null : r.GetString(3),
                r.IsNull(4) ? null : r.GetString(4),
                r.GetString(5),
                r.GetString(6),
                r.GetString(7),
                r.GetString(8),
                r.GetString(9),
                r.IsNull(10) ? null : r.GetString(10),
                r.GetString(11),
                r.GetInt64(12) != 0,
                r.GetInt32(13)),
            psb =>
            {
                psb.AddWithValue("$proto", (object?)proto ?? DBNull.Value);
                psb.AddWithValue("$cat", (object?)cat ?? DBNull.Value);
                psb.AddWithValue("$kw", (object?)kw ?? DBNull.Value);
                psb.AddWithValue("$limit", ps);
                psb.AddWithValue("$offset", (p - 1) * ps);
            },
            ct);

        return new HostSmartDictionaryPageDto(items.ToArray(), (int)total, p, ps);
    }

    /// <summary>
    /// 新增自定义 SMART 中文词条或按并发版本更新现有词条
    /// </summary>
    /// <param name="ops">运维 SQLite 数据库</param>
    /// <param name="input">保存参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>状态码, 可选错误码及保存后的词条</returns>
    internal static async Task<(int Status, string? ErrorCode, HostSmartDictionaryItemDto? Item)> SaveDictionaryEntryAsync(
        SqliteDatabase ops,
        SaveHostSmartDictionaryInput input,
        CancellationToken ct)
    {
        var protoUpper = (input.Protocol ?? "").Trim().ToUpperInvariant();
        if (protoUpper is not ("ATA" or "NVME"))
        {
            return (400, "invalid_smart_protocol", null);
        }
        var proto = protoUpper == "NVME" ? "NVMe" : "ATA";
        var cat = (input.Category ?? "").Trim().ToLowerInvariant();
        if (cat is not ("media" or "thermal" or "mechanical" or "interface" or "lifetime"))
        {
            return (400, "invalid_smart_category", null);
        }
        if (string.IsNullOrWhiteSpace(input.AttributeKey)
            || string.IsNullOrWhiteSpace(input.EnglishName)
            || string.IsNullOrWhiteSpace(input.ChineseName)
            || string.IsNullOrWhiteSpace(input.RawDecodeKind)
            || string.IsNullOrWhiteSpace(input.SeverityRule))
        {
            return (400, "validation_failed", null);
        }

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var vendor = string.IsNullOrWhiteSpace(input.VendorPattern) ? null : input.VendorPattern.Trim();
        var model = string.IsNullOrWhiteSpace(input.ModelPattern) ? null : input.ModelPattern.Trim();
        var unit = string.IsNullOrWhiteSpace(input.UnitLabel) ? null : input.UnitLabel.Trim();
        var desc = (input.ChineseDescription ?? "").Trim();

        if (!string.IsNullOrWhiteSpace(input.Id))
        {
            if (!long.TryParse(input.Id.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var existingId))
            {
                return (400, "validation_failed", null);
            }
            var found = await ops.QueryListAsync(
                "SELECT is_built_in, concurrency_version FROM smart_attribute_definitions WHERE id = $id",
                r => (BuiltIn: r.GetInt64(0) != 0, Version: r.GetInt32(1)),
                p =>
                {
                    p.AddWithValue("$id", existingId);
                },
                ct);
            if (found.Count == 0)
            {
                return (404, "not_found", null);
            }
            if (input.ConcurrencyVersion.HasValue && found[0].Version != input.ConcurrencyVersion.Value)
            {
                return (409, "conflict", null);
            }
            var nextVer = found[0].Version + 1;
            await ops.ExecuteWriteAsync(
                """
                UPDATE smart_attribute_definitions
                SET protocol = $proto, attribute_key = $key, vendor_pattern = $vendor, model_pattern = $model,
                    english_name = $en, chinese_name = $zh, category = $cat, raw_decode_kind = $decode,
                    severity_rule = $sev, unit_label = $unit, chinese_description = $desc,
                    concurrency_version = $ver, updated_at_ms = $now
                WHERE id = $id
                """,
                p =>
                {
                    p.AddWithValue("$proto", proto);
                    p.AddWithValue("$key", input.AttributeKey.Trim());
                    p.AddWithValue("$vendor", (object?)vendor ?? DBNull.Value);
                    p.AddWithValue("$model", (object?)model ?? DBNull.Value);
                    p.AddWithValue("$en", input.EnglishName.Trim());
                    p.AddWithValue("$zh", input.ChineseName.Trim());
                    p.AddWithValue("$cat", cat);
                    p.AddWithValue("$decode", input.RawDecodeKind.Trim());
                    p.AddWithValue("$sev", input.SeverityRule.Trim());
                    p.AddWithValue("$unit", (object?)unit ?? DBNull.Value);
                    p.AddWithValue("$desc", desc);
                    p.AddWithValue("$ver", nextVer);
                    p.AddWithValue("$now", nowMs);
                    p.AddWithValue("$id", existingId);
                },
                ct);
            return (200, null, new HostSmartDictionaryItemDto(
                existingId.ToString(CultureInfo.InvariantCulture),
                proto,
                input.AttributeKey.Trim(),
                vendor,
                model,
                input.EnglishName.Trim(),
                input.ChineseName.Trim(),
                cat,
                input.RawDecodeKind.Trim(),
                input.SeverityRule.Trim(),
                unit,
                desc,
                found[0].BuiltIn,
                nextVer));
        }

        var id = SnowflakeId.NewId();
        await ops.ExecuteWriteAsync(
            """
            INSERT INTO smart_attribute_definitions(
                id, protocol, attribute_key, vendor_pattern, model_pattern, english_name,
                chinese_name, category, raw_decode_kind, severity_rule, unit_label,
                chinese_description, is_built_in, concurrency_version, updated_at_ms)
            VALUES(
                $id, $proto, $key, $vendor, $model, $en,
                $zh, $cat, $decode, $sev, $unit,
                $desc, 0, 1, $now)
            """,
            p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$proto", proto);
                p.AddWithValue("$key", input.AttributeKey.Trim());
                p.AddWithValue("$vendor", (object?)vendor ?? DBNull.Value);
                p.AddWithValue("$model", (object?)model ?? DBNull.Value);
                p.AddWithValue("$en", input.EnglishName.Trim());
                p.AddWithValue("$zh", input.ChineseName.Trim());
                p.AddWithValue("$cat", cat);
                p.AddWithValue("$decode", input.RawDecodeKind.Trim());
                p.AddWithValue("$sev", input.SeverityRule.Trim());
                p.AddWithValue("$unit", (object?)unit ?? DBNull.Value);
                p.AddWithValue("$desc", desc);
                p.AddWithValue("$now", nowMs);
            },
            ct);
        return (200, null, new HostSmartDictionaryItemDto(
            id.ToString(CultureInfo.InvariantCulture),
            proto,
            input.AttributeKey.Trim(),
            vendor,
            model,
            input.EnglishName.Trim(),
            input.ChineseName.Trim(),
            cat,
            input.RawDecodeKind.Trim(),
            input.SeverityRule.Trim(),
            unit,
            desc,
            false,
            1));
    }

    /// <summary>
    /// 更新磁盘 SMART 定时巡检与温度告警阈值设置
    /// </summary>
    /// <param name="ops">运维 SQLite 数据库</param>
    /// <param name="input">待保存设置</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>状态码, 可选错误码与更新后的设置</returns>
    internal static async Task<(int Status, string? ErrorCode, HostDiskInspectionSettingsDto? Settings)> UpdateSettingsAsync(
        SqliteDatabase ops,
        SaveHostDiskInspectionSettingsInput input,
        CancellationToken ct)
    {
        var kind = (input.ScheduleKind ?? "").Trim().ToLowerInvariant();
        if (kind is not ("interval" or "cron"))
        {
            return (400, "invalid_schedule_kind", null);
        }
        if (input.StandbyPolicy is not ("SkipSleeping" or "AllowWake"))
        {
            return (400, "invalid_standby_policy", null);
        }
        var current = await GetOrCreateSettingsAsync(ops, ct);
        if (input.ConcurrencyVersion.HasValue && current.ConcurrencyVersion != input.ConcurrencyVersion.Value)
        {
            return (409, "conflict", null);
        }

        var interval = Math.Clamp(input.IntervalMinutes, 5, 525600);
        var ssdWarn = Math.Clamp(input.SsdTempWarnCelsius, 30, 120);
        var hddWarn = Math.Clamp(input.HddTempWarnCelsius, 25, 100);
        var retention = Math.Clamp(input.SnapshotRetentionDays, 1, 3650);
        var tz = string.IsNullOrWhiteSpace(input.TimeZoneId) ? "Asia/Shanghai" : input.TimeZoneId.Trim();
        var cron = string.IsNullOrWhiteSpace(input.CronExpression) ? null : input.CronExpression.Trim();
        var nextVersion = current.ConcurrencyVersion + 1;
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await ops.ExecuteWriteAsync(
            """
            UPDATE disk_inspection_settings
            SET enabled = $enabled, schedule_kind = $kind, interval_minutes = $interval,
                cron_expression = $cron, time_zone_id = $tz, standby_policy = $standby,
                ssd_temp_warn_celsius = $ssd, hdd_temp_warn_celsius = $hdd,
                snapshot_retention_days = $retention, auto_raid_check_monthly = $raid,
                concurrency_version = $ver, updated_at_ms = $now
            WHERE id = 1
            """,
            p =>
            {
                p.AddWithValue("$enabled", input.Enabled ? 1 : 0);
                p.AddWithValue("$kind", kind);
                p.AddWithValue("$interval", interval);
                p.AddWithValue("$cron", (object?)cron ?? DBNull.Value);
                p.AddWithValue("$tz", tz);
                p.AddWithValue("$standby", input.StandbyPolicy);
                p.AddWithValue("$ssd", ssdWarn);
                p.AddWithValue("$hdd", hddWarn);
                p.AddWithValue("$retention", retention);
                p.AddWithValue("$raid", input.AutoRaidCheckMonthly ? 1 : 0);
                p.AddWithValue("$ver", nextVersion);
                p.AddWithValue("$now", nowMs);
            },
            ct);
        return (200, null, new HostDiskInspectionSettingsDto(
            input.Enabled,
            kind,
            interval,
            cron,
            tz,
            input.StandbyPolicy,
            ssdWarn,
            hddWarn,
            retention,
            input.AutoRaidCheckMonthly,
            nextVersion));
    }

    /// <summary>
    /// 读取全部已启用的中文字典词条供解码匹配使用
    /// </summary>
    /// <param name="ops">运维 SQLite 数据库</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>词条列表</returns>
    private static Task<List<HostSmartDictionaryItemDto>> LoadDefinitionsAsync(SqliteDatabase ops, CancellationToken ct) =>
        ops.QueryListAsync(
            """
            SELECT id, protocol, attribute_key, vendor_pattern, model_pattern, english_name,
                   chinese_name, category, raw_decode_kind, severity_rule, unit_label,
                   chinese_description, is_built_in, concurrency_version
            FROM smart_attribute_definitions
            """,
            r => new HostSmartDictionaryItemDto(
                r.GetInt64(0).ToString(CultureInfo.InvariantCulture),
                r.GetString(1),
                r.GetString(2),
                r.IsNull(3) ? null : r.GetString(3),
                r.IsNull(4) ? null : r.GetString(4),
                r.GetString(5),
                r.GetString(6),
                r.GetString(7),
                r.GetString(8),
                r.GetString(9),
                r.IsNull(10) ? null : r.GetString(10),
                r.GetString(11),
                r.GetInt64(12) != 0,
                r.GetInt32(13)),
            cancellationToken: ct);

    /// <summary>
    /// 将单块磁盘的原始 SMART 属性按中文字典逐项解码
    /// </summary>
    /// <param name="report">原始 SMART 报告</param>
    /// <param name="vendor">厂商</param>
    /// <param name="model">型号</param>
    /// <param name="definitions">词典列表</param>
    /// <param name="tempWarnCelsius">高温告警阈值</param>
    /// <returns>解码属性数组</returns>
    internal static HostSmartDecodedAttributeDto[] DecodeAttributes(
        HostSmartDeviceReport report,
        string? vendor,
        string? model,
        IReadOnlyList<HostSmartDictionaryItemDto> definitions,
        int tempWarnCelsius)
    {
        var list = new List<HostSmartDecodedAttributeDto>(report.Attributes.Length);
        var proto = string.Equals(report.Protocol, "NVMe", StringComparison.OrdinalIgnoreCase) ? "NVMe" : "ATA";
        foreach (var attr in report.Attributes)
        {
            var match = FindBestDefinition(proto, attr.Key, vendor, model, definitions);
            var rawBig = ParseBigIntOrZero(attr.RawValueDecimalString);
            var rawBytes = ParseHexBytes(attr.RawBytesHex);
            var decodeKind = match?.RawDecodeKind ?? "RawUInt";
            var severityRule = match?.SeverityRule ?? "Info";
            var unit = match?.UnitLabel;
            var display = FormatDecodedValue(decodeKind, rawBig, rawBytes, unit);
            var severity = EvaluateAttributeSeverity(attr, severityRule, rawBig, rawBytes, tempWarnCelsius);

            list.Add(new HostSmartDecodedAttributeDto(
                attr.AttributeId,
                attr.Key,
                match?.EnglishName ?? attr.Key,
                match?.ChineseName ?? attr.Key,
                match?.Category ?? (proto == "NVMe" ? "interface" : "media"),
                unit,
                match?.ChineseDescription ?? "尚未收录该厂商扩展属性的中文说明",
                display,
                attr.RawValueDecimalString,
                attr.RawBytesHex,
                attr.CurrentValue,
                attr.WorstValue,
                attr.Threshold,
                attr.PreFail,
                severity));
        }
        return list.ToArray();
    }

    /// <summary>
    /// 按型号专属优先, 厂商匹配次之, 通用内置兜底的原则选择最佳词条
    /// </summary>
    /// <param name="protocol">协议</param>
    /// <param name="key">属性键</param>
    /// <param name="vendor">厂商</param>
    /// <param name="model">型号</param>
    /// <param name="definitions">词典集合</param>
    /// <returns>命中的词条或 null</returns>
    private static HostSmartDictionaryItemDto? FindBestDefinition(
        string protocol,
        string key,
        string? vendor,
        string? model,
        IReadOnlyList<HostSmartDictionaryItemDto> definitions)
    {
        HostSmartDictionaryItemDto? best = null;
        var bestScore = -1;
        foreach (var item in definitions)
        {
            if (!string.Equals(item.Protocol, protocol, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(item.AttributeKey, key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var score = 0;
            if (!string.IsNullOrWhiteSpace(item.VendorPattern))
            {
                if (string.IsNullOrWhiteSpace(vendor)
                    || !vendor.Contains(item.VendorPattern, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                score += 2;
            }
            if (!string.IsNullOrWhiteSpace(item.ModelPattern))
            {
                if (string.IsNullOrWhiteSpace(model)
                    || !model.Contains(item.ModelPattern, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                score += 4;
            }
            if (score > bestScore)
            {
                bestScore = score;
                best = item;
            }
        }
        return best;
    }

    /// <summary>
    /// 按解码规则格式化原始数值
    /// </summary>
    /// <param name="decodeKind">解码规则</param>
    /// <param name="rawBig">无损大整数</param>
    /// <param name="rawBytes">小端原始字节</param>
    /// <param name="unit">单位</param>
    /// <returns>可读字符串</returns>
    internal static string FormatDecodedValue(string decodeKind, BigInteger rawBig, byte[] rawBytes, string? unit)
    {
        var suffix = string.IsNullOrWhiteSpace(unit) ? string.Empty : $" {unit}";
        switch (decodeKind)
        {
            case "KelvinToCelsius":
            {
                var kelvin = rawBytes.Length >= 2
                    ? BinaryPrimitives.ReadUInt16LittleEndian(rawBytes)
                    : (int)(rawBig & 0xFFFF);
                return kelvin <= 0 ? "未上报" : $"{kelvin - 273} ℃";
            }
            case "LowByteCelsius":
            {
                var temp = rawBytes.Length >= 1 ? (sbyte)rawBytes[0] : (int)(rawBig & 0xFF);
                if (rawBytes.Length >= 5 && (rawBytes[2] != 0 || rawBytes[4] != 0))
                {
                    var min = (sbyte)rawBytes[2];
                    var max = (sbyte)rawBytes[4];
                    if (min >= -20 && max <= 120 && min <= max)
                    {
                        return $"{temp} ℃ (历史 {min}~{max} ℃)";
                    }
                }
                return $"{temp} ℃";
            }
            case "Low16UInt":
            {
                var v = rawBytes.Length >= 2 ? BinaryPrimitives.ReadUInt16LittleEndian(rawBytes) : (uint)(rawBig & 0xFFFF);
                return v.ToString("N0", CultureInfo.InvariantCulture) + suffix;
            }
            case "Low32UInt":
            case "Low32PowerOnHours":
            {
                var v = rawBytes.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(rawBytes) : (uint)(rawBig & 0xFFFFFFFF);
                return v.ToString("N0", CultureInfo.InvariantCulture) + suffix;
            }
            case "LowBytePercent":
            case "Percent":
            {
                var v = rawBytes.Length >= 1 ? rawBytes[0] : (int)(rawBig & 0xFF);
                return $"{v}%";
            }
            case "HexMask":
            {
                return $"0x{rawBig:X2}";
            }
            case "NvmeDataUnitsToBytes":
            {
                return FormatBytesHumanReadable(rawBig * 512000);
            }
            case "Sectors512ToBytes":
            {
                return FormatBytesHumanReadable(rawBig * 512);
            }
            case "GiBToBytes":
            {
                return FormatBytesHumanReadable(rawBig * 1024 * 1024 * 1024);
            }
            case "BytesFormatted":
            {
                return FormatBytesHumanReadable(rawBig);
            }
            default:
            {
                return rawBig.ToString("N0", CultureInfo.InvariantCulture) + suffix;
            }
        }
    }

    /// <summary>
    /// 评估单个 SMART 属性的严重度分级
    /// </summary>
    /// <param name="attr">原始属性</param>
    /// <param name="severityRule">严重度规则</param>
    /// <param name="rawBig">无损大整数</param>
    /// <param name="rawBytes">小端字节</param>
    /// <param name="tempWarnCelsius">高温告警阈值</param>
    /// <returns>严重度级别</returns>
    private static string EvaluateAttributeSeverity(
        HostSmartRawAttribute attr,
        string severityRule,
        BigInteger rawBig,
        byte[] rawBytes,
        int tempWarnCelsius)
    {
        if (attr.Threshold is > 0 && attr.CurrentValue.HasValue && attr.CurrentValue.Value <= attr.Threshold.Value)
        {
            return attr.PreFail ? "critical" : "warning";
        }
        switch (severityRule)
        {
            case "CriticalNonZero":
            {
                var count = attr.AttributeId.HasValue && rawBytes.Length >= 4
                    ? BinaryPrimitives.ReadUInt32LittleEndian(rawBytes)
                    : rawBig;
                return count > 0 ? "critical" : "normal";
            }
            case "WarnOnNonZero":
            {
                var count = attr.AttributeId.HasValue && rawBytes.Length >= 4
                    ? BinaryPrimitives.ReadUInt32LittleEndian(rawBytes)
                    : rawBig;
                return count > 0 ? "warning" : "normal";
            }
            case "HighTempWarn":
            {
                int celsius;
                if (!attr.AttributeId.HasValue && rawBytes.Length >= 2)
                {
                    var k = BinaryPrimitives.ReadUInt16LittleEndian(rawBytes);
                    celsius = k > 0 ? k - 273 : 0;
                }
                else
                {
                    celsius = rawBytes.Length >= 1 ? (sbyte)rawBytes[0] : (int)(rawBig & 0xFF);
                }
                if (celsius >= tempWarnCelsius + 10)
                {
                    return "critical";
                }
                return celsius >= tempWarnCelsius ? "warning" : "normal";
            }
            case "WearPercentWarn":
            {
                if (string.Equals(attr.Key, "available_spare", StringComparison.OrdinalIgnoreCase))
                {
                    return rawBig <= 10 ? "critical" : (rawBig <= 20 ? "warning" : "normal");
                }
                return rawBig >= 100 ? "critical" : (rawBig >= 85 ? "warning" : (rawBig >= 70 ? "attention" : "normal"));
            }
            default:
            {
                return "normal";
            }
        }
    }

    /// <summary>
    /// 综合原生自评与解码属性计算整体健康等级
    /// </summary>
    /// <param name="report">原生报告</param>
    /// <param name="decoded">解码属性数组</param>
    /// <param name="tempWarnCelsius">高温告警阈值</param>
    /// <returns>健康等级文本</returns>
    private static string EvaluateOverallHealthGrade(
        HostSmartDeviceReport report,
        IReadOnlyList<HostSmartDecodedAttributeDto> decoded,
        int tempWarnCelsius)
    {
        if (report.Assessment == HostSmartAssessmentStatus.Failed)
        {
            return "critical";
        }
        if (report.Assessment is not HostSmartAssessmentStatus.Passed)
        {
            return "unknown";
        }
        if (decoded.Any(static x => x.Severity == "critical"))
        {
            return "critical";
        }
        if (decoded.Any(static x => x.Severity == "warning")
            || (report.TemperatureCelsius.HasValue && report.TemperatureCelsius.Value >= tempWarnCelsius))
        {
            return "warning";
        }
        if (decoded.Any(static x => x.Severity == "attention"))
        {
            return "attention";
        }
        return "healthy";
    }

    /// <summary>
    /// 按磁盘与规则更新告警状态
    /// </summary>
    /// <param name="ops">运维 SQLite 数据库</param>
    /// <param name="hardwareKey">硬件指纹</param>
    /// <param name="devicePath">设备路径</param>
    /// <param name="label">型号标签</param>
    /// <param name="report">原生报告</param>
    /// <param name="tempWarnThreshold">高温阈值</param>
    /// <param name="nowMs">当前毫秒时间戳</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private static async Task EvaluateDiskAlertsAsync(
        SqliteDatabase ops,
        string hardwareKey,
        string devicePath,
        string label,
        HostSmartDeviceReport report,
        int tempWarnThreshold,
        long nowMs,
        CancellationToken ct)
    {
        var targetKey = $"disk:{hardwareKey}";
        var diskLabel = $"{devicePath} ({label})";

        await UpsertAlertAsync(ops, targetKey, "smart_failed",
            report.Assessment == HostSmartAssessmentStatus.Failed || (report.CriticalWarningBits ?? 0) != 0,
            "critical", $"磁盘 {diskLabel} SMART 硬件健康自评失败, 请立即备份数据",
            report.Assessment.ToString(), nowMs, ct);

        var defects = (report.ReallocatedSectors ?? 0L) + (report.PendingSectors ?? 0L) + (report.UncorrectableErrors ?? 0L);
        var mediaErrors = ParseBigIntOrZero(report.MediaErrorsDecimal);
        await UpsertAlertAsync(ops, targetKey, "defect_growth",
            defects > 0 || mediaErrors > 0,
            (report.UncorrectableErrors ?? 0L) > 0 || mediaErrors > 0 ? "critical" : "warning",
            $"磁盘 {diskLabel} 检出介质坏道或待映射扇区 (扇区异常 {defects}, 媒体错误 {mediaErrors})",
            $"{defects}:{mediaErrors}", nowMs, ct);

        await UpsertAlertAsync(ops, targetKey, "high_temp",
            report.TemperatureCelsius.HasValue && report.TemperatureCelsius.Value >= tempWarnThreshold,
            report.TemperatureCelsius >= tempWarnThreshold + 10 ? "critical" : "warning",
            $"磁盘 {diskLabel} 当前温度 {report.TemperatureCelsius} ℃ 超过阈值 {tempWarnThreshold} ℃",
            report.TemperatureCelsius?.ToString(CultureInfo.InvariantCulture), nowMs, ct);

        await UpsertAlertAsync(ops, targetKey, "wear_high",
            (report.LifeUsedPercent.HasValue && report.LifeUsedPercent.Value >= 90)
            || (report.AvailableSparePercent.HasValue && report.AvailableSparePercent.Value <= 15),
            (report.LifeUsedPercent >= 100 || report.AvailableSparePercent <= 5) ? "critical" : "warning",
            $"磁盘 {diskLabel} 闪存寿命已用 {report.LifeUsedPercent ?? 0}%, 备用块余量 {report.AvailableSparePercent?.ToString(CultureInfo.InvariantCulture) ?? "N/A"}%",
            $"{report.LifeUsedPercent}:{report.AvailableSparePercent}", nowMs, ct);
    }

    /// <summary>
    /// 幂等更新或解除单条磁盘告警规则状态
    /// </summary>
    /// <param name="ops">运维 SQLite 数据库</param>
    /// <param name="targetKey">目标标识</param>
    /// <param name="ruleKey">规则标识</param>
    /// <param name="triggered">是否触发</param>
    /// <param name="severity">严重度</param>
    /// <param name="summary">摘要</param>
    /// <param name="observedValue">观测值</param>
    /// <param name="nowMs">当前时间戳</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private static async Task UpsertAlertAsync(
        SqliteDatabase ops,
        string targetKey,
        string ruleKey,
        bool triggered,
        string severity,
        string summary,
        string? observedValue,
        long nowMs,
        CancellationToken ct)
    {
        if (!triggered)
        {
            await ops.ExecuteWriteAsync(
                "UPDATE disk_alert_states SET is_active = 0, last_detected_at_ms = $now WHERE target_key = $tk AND rule_key = $rk AND is_active = 1",
                p =>
                {
                    p.AddWithValue("$now", nowMs);
                    p.AddWithValue("$tk", targetKey);
                    p.AddWithValue("$rk", ruleKey);
                },
                ct);
            return;
        }
        await ops.ExecuteWriteAsync(
            """
            INSERT INTO disk_alert_states(
                id, target_key, rule_key, severity, summary, last_observed_value,
                first_detected_at_ms, last_detected_at_ms, is_active)
            VALUES($id, $tk, $rk, $sev, $sum, $obs, $now, $now, 1)
            ON CONFLICT(target_key, rule_key) DO UPDATE SET
                severity = excluded.severity,
                summary = excluded.summary,
                last_observed_value = excluded.last_observed_value,
                last_detected_at_ms = excluded.last_detected_at_ms,
                is_active = 1
            """,
            p =>
            {
                p.AddWithValue("$id", SnowflakeId.NewId());
                p.AddWithValue("$tk", targetKey);
                p.AddWithValue("$rk", ruleKey);
                p.AddWithValue("$sev", severity);
                p.AddWithValue("$sum", summary);
                p.AddWithValue("$obs", (object?)observedValue ?? DBNull.Value);
                p.AddWithValue("$now", nowMs);
            },
            ct);
    }

    /// <summary>
    /// 构造物理磁盘的跨盘符稳定指纹键
    /// </summary>
    /// <param name="report">原生报告</param>
    /// <param name="node">拓扑节点</param>
    /// <param name="bootId">系统启动标识</param>
    /// <returns>硬件指纹与可靠性标识</returns>
    private static (string Key, bool Reliable) BuildHardwareKey(
        HostSmartDeviceReport report,
        HostBlockNodeSnapshot? node,
        string bootId)
    {
        var wwn = (report.Wwn ?? node?.Wwn)?.Trim();
        var serial = (report.Serial ?? node?.Serial)?.Trim();
        var model = (report.Model ?? node?.Model)?.Trim();
        var usbBridge = string.Equals(report.Protocol, "USB", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(node?.UsbId);
        if (!string.IsNullOrWhiteSpace(wwn) && !usbBridge)
        {
            return ($"wwn:{wwn}", true);
        }
        var serialReliable = !string.IsNullOrWhiteSpace(serial)
            && serial.Length >= 6
            && !UnreliableSerialMarkers.Any(marker =>
                serial.Contains(marker, StringComparison.OrdinalIgnoreCase));
        if (serialReliable && !usbBridge)
        {
            return ($"{report.Protocol}:{model ?? "disk"}:{serial}", true);
        }
        var diskSeq = node?.Identity.DiskSequence ?? 0UL;
        return ($"instance:{bootId}:{diskSeq}:{report.DevicePath}", false);
    }

    /// <summary>
    /// 解析十进制大整数字符串, 非法值返回 0
    /// </summary>
    /// <param name="value">原始十进制字符串</param>
    /// <returns>大整数</returns>
    private static BigInteger ParseBigIntOrZero(string? value) =>
        BigInteger.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : BigInteger.Zero;

    /// <summary>
    /// 解析十六进制原始字节序列
    /// </summary>
    /// <param name="hex">十六进制字符串</param>
    /// <returns>字节数组</returns>
    private static byte[] ParseHexBytes(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return [];
        }
        try
        {
            var clean = hex.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
            if (clean.Length % 2 != 0)
            {
                return [];
            }
            return Convert.FromHexString(clean);
        }
        catch (FormatException)
        {
            return [];
        }
    }

    /// <summary>
    /// 将任意精度字节数格式化为二进制容量字符串
    /// </summary>
    /// <param name="bytes">字节数</param>
    /// <returns>容量文本</returns>
    private static string FormatBytesHumanReadable(BigInteger bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];
        var value = (double)bytes;
        var idx = 0;
        while (value >= 1024.0 && idx < units.Length - 1)
        {
            value /= 1024.0;
            idx++;
        }
        return idx == 0 ? $"{bytes} B" : $"{value.ToString("F2", CultureInfo.InvariantCulture)} {units[idx]}";
    }

    /// <summary>
    /// 将毫秒时间戳格式化为 UTC ISO-8601 字符串
    /// </summary>
    /// <param name="unixMs">Unix 毫秒时间戳</param>
    /// <returns>ISO-8601 字符串</returns>
    private static string FormatIsoUtc(long unixMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    /// <summary>
    /// 反序列化数据库中存储的中文解码属性 JSON 数组
    /// </summary>
    /// <param name="json">JSON 文本</param>
    /// <returns>属性数组</returns>
    private static HostSmartDecodedAttributeDto[] DeserializeAttributes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize(json, KernelJsonContext.Default.HostSmartDecodedAttributeDtoArray) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
