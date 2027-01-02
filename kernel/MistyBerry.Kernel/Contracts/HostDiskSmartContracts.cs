namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 描述经过中文知识库解码后的单条磁盘 SMART 属性指标
/// </summary>
/// <param name="AttributeId">ATA 属性数字编号, NVMe 为 null</param>
/// <param name="Key">属性稳定键名</param>
/// <param name="EnglishName">标准英文名称</param>
/// <param name="ChineseName">中文指标名称</param>
/// <param name="Category">指标分类</param>
/// <param name="UnitLabel">可选单位标签</param>
/// <param name="ChineseDescription">中文原理解释与运维建议</param>
/// <param name="DecodedDisplayValue">按解码规则格式化后的显示文本</param>
/// <param name="RawValueDecimal">无损原始十进制值字符串</param>
/// <param name="RawBytesHex">小端原始字节十六进制表示</param>
/// <param name="CurrentValue">归一化当前值</param>
/// <param name="WorstValue">历史最差归一化值</param>
/// <param name="Threshold">厂商告警阈值</param>
/// <param name="PreFail">是否属于故障预警型属性</param>
/// <param name="Severity">严重度等级 normal, attention, warning 或 critical</param>
public sealed record HostSmartDecodedAttributeDto(
    int? AttributeId,
    string Key,
    string EnglishName,
    string ChineseName,
    string Category,
    string? UnitLabel,
    string ChineseDescription,
    string DecodedDisplayValue,
    string RawValueDecimal,
    string RawBytesHex,
    int? CurrentValue,
    int? WorstValue,
    int? Threshold,
    bool PreFail,
    string Severity);

/// <summary>
/// 描述持久化的物理磁盘健康资产档案
/// </summary>
/// <param name="Id">资产雪花主键字符串</param>
/// <param name="HardwareKey">跨盘符稳定硬件指纹键</param>
/// <param name="HardwareKeyReliable">硬件指纹是否可靠唯一</param>
/// <param name="CurrentDevicePath">当前设备路径</param>
/// <param name="Protocol">采集协议</param>
/// <param name="MediaKind">介质类别</param>
/// <param name="Vendor">厂商名称</param>
/// <param name="Model">硬盘型号</param>
/// <param name="SerialNumber">硬件序列号</param>
/// <param name="FirmwareVersion">固件版本</param>
/// <param name="CapacityBytes">总容量字节数</param>
/// <param name="Assessment">原生健康自评结论</param>
/// <param name="HealthGrade">综合健康等级</param>
/// <param name="StatusMessage">状态说明</param>
/// <param name="LatestTemperatureC">最新摄氏温度</param>
/// <param name="LatestAvailableSparePercent">最新可用备用闪存百分比</param>
/// <param name="LatestLifeUsedPercent">最新额定寿命已用百分比</param>
/// <param name="LatestPowerOnHours">最新累计通电小时数</param>
/// <param name="ReallocatedCount">重映射坏扇区数</param>
/// <param name="PendingCount">待映射不稳定扇区数</param>
/// <param name="UncorrectableCount">脱机无法校正坏扇区数</param>
/// <param name="MediaErrorCountDecimal">媒体错误精确十进制字符串</param>
/// <param name="DataWrittenBytesDecimal">累计写入字节数精确十进制字符串</param>
/// <param name="DataReadBytesDecimal">累计读取字节数精确十进制字符串</param>
/// <param name="FirstSeenAt">首次登记 UTC ISO-8601 时间</param>
/// <param name="LastSampledAt">最近采样 UTC ISO-8601 时间</param>
/// <param name="LatestAttributes">最新中文解码属性列表</param>
public sealed record HostDiskAssetDto(
    string Id,
    string HardwareKey,
    bool HardwareKeyReliable,
    string CurrentDevicePath,
    string Protocol,
    string MediaKind,
    string? Vendor,
    string? Model,
    string? SerialNumber,
    string? FirmwareVersion,
    long CapacityBytes,
    string Assessment,
    string HealthGrade,
    string? StatusMessage,
    int? LatestTemperatureC,
    int? LatestAvailableSparePercent,
    int? LatestLifeUsedPercent,
    long? LatestPowerOnHours,
    long? ReallocatedCount,
    long? PendingCount,
    long? UncorrectableCount,
    string? MediaErrorCountDecimal,
    string? DataWrittenBytesDecimal,
    string? DataReadBytesDecimal,
    string FirstSeenAt,
    string LastSampledAt,
    HostSmartDecodedAttributeDto[] LatestAttributes);

/// <summary>
/// 描述单条持久化磁盘或阵列告警状态
/// </summary>
/// <param name="Id">告警主键字符串</param>
/// <param name="TargetKey">目标标识</param>
/// <param name="RuleKey">告警规则标识</param>
/// <param name="Severity">严重度 warning 或 critical</param>
/// <param name="Summary">中文告警摘要</param>
/// <param name="LastObservedValue">最近观测值</param>
/// <param name="FirstDetectedAt">首次触发 UTC ISO-8601 时间</param>
/// <param name="LastDetectedAt">最近检测 UTC ISO-8601 时间</param>
/// <param name="IsActive">是否仍处于活跃状态</param>
public sealed record HostDiskAlertDto(
    string Id,
    string TargetKey,
    string RuleKey,
    string Severity,
    string Summary,
    string? LastObservedValue,
    string FirstDetectedAt,
    string LastDetectedAt,
    bool IsActive);

/// <summary>
/// 描述磁盘 SMART 定时巡检与温度告警策略设置
/// </summary>
/// <param name="Enabled">是否启用定时巡检</param>
/// <param name="ScheduleKind">调度方式 interval 或 cron</param>
/// <param name="IntervalMinutes">间隔分钟数</param>
/// <param name="CronExpression">可选 Cron 表达式</param>
/// <param name="TimeZoneId">时区标识</param>
/// <param name="StandbyPolicy">休眠盘策略 SkipSleeping 或 AllowWake</param>
/// <param name="SsdTempWarnCelsius">SSD 温度告警阈值摄氏度</param>
/// <param name="HddTempWarnCelsius">HDD 温度告警阈值摄氏度</param>
/// <param name="SnapshotRetentionDays">历史快照保留天数</param>
/// <param name="AutoRaidCheckMonthly">是否开启月度自动只读阵列校验</param>
/// <param name="ConcurrencyVersion">乐观并发版本号</param>
public sealed record HostDiskInspectionSettingsDto(
    bool Enabled,
    string ScheduleKind,
    int IntervalMinutes,
    string? CronExpression,
    string TimeZoneId,
    string StandbyPolicy,
    int SsdTempWarnCelsius,
    int HddTempWarnCelsius,
    int SnapshotRetentionDays,
    bool AutoRaidCheckMonthly,
    int ConcurrencyVersion);

/// <summary>
/// 描述磁盘 SMART 健康中心概览响应
/// </summary>
/// <param name="Assets">物理磁盘资产列表</param>
/// <param name="ActiveAlerts">当前活跃告警列表</param>
/// <param name="Settings">巡检策略设置</param>
public sealed record HostSmartOverviewDto(
    HostDiskAssetDto[] Assets,
    HostDiskAlertDto[] ActiveAlerts,
    HostDiskInspectionSettingsDto Settings);

/// <summary>
/// 描述单次磁盘 SMART 历史采样快照
/// </summary>
/// <param name="Id">快照主键字符串</param>
/// <param name="DiskAssetId">所属磁盘资产主键字符串</param>
/// <param name="TriggerSource">触发来源 manual 或 scheduled</param>
/// <param name="Assessment">原生健康自评结论</param>
/// <param name="HealthGrade">综合健康等级</param>
/// <param name="TemperatureC">摄氏温度</param>
/// <param name="PowerOnHours">累计通电小时数</param>
/// <param name="LifeUsedPercent">额定寿命已用百分比</param>
/// <param name="ReallocatedCount">重映射坏扇区数</param>
/// <param name="PendingCount">待映射不稳定扇区数</param>
/// <param name="UncorrectableCount">脱机无法校正坏扇区数</param>
/// <param name="MediaErrorCountDecimal">媒体错误精确十进制字符串</param>
/// <param name="DataWrittenBytesDecimal">累计写入字节数精确十进制字符串</param>
/// <param name="SampledAt">采样 UTC ISO-8601 时间</param>
/// <param name="Attributes">当次中文解码属性列表</param>
public sealed record HostSmartSnapshotDto(
    string Id,
    string DiskAssetId,
    string TriggerSource,
    string Assessment,
    string HealthGrade,
    int? TemperatureC,
    long? PowerOnHours,
    int? LifeUsedPercent,
    long? ReallocatedCount,
    long? PendingCount,
    long? UncorrectableCount,
    string? MediaErrorCountDecimal,
    string? DataWrittenBytesDecimal,
    string SampledAt,
    HostSmartDecodedAttributeDto[] Attributes);

/// <summary>
/// 描述手动触发 SMART 采集的请求体
/// </summary>
/// <param name="DevicePath">可选单盘路径</param>
/// <param name="AllowWake">可选覆盖唤醒休眠盘策略</param>
public sealed record HostSmartProbeInput(
    string? DevicePath = null,
    bool? AllowWake = null);

/// <summary>
/// 描述下发非破坏性 SMART 自检或中止指令的回执
/// </summary>
/// <param name="DevicePath">目标物理盘路径</param>
/// <param name="Mode">自检模式 short, extended 或 abort</param>
/// <param name="Accepted">是否已受理</param>
/// <param name="Message">结果说明</param>
public sealed record HostSmartSelfTestResultDto(
    string DevicePath,
    string Mode,
    bool Accepted,
    string Message);

/// <summary>
/// 描述单条 SMART 中文指标知识词条
/// </summary>
/// <param name="Id">词条主键字符串</param>
/// <param name="Protocol">协议 ATA 或 NVMe</param>
/// <param name="AttributeKey">属性编号或字段键</param>
/// <param name="VendorPattern">可选厂商匹配词</param>
/// <param name="ModelPattern">可选型号匹配词</param>
/// <param name="EnglishName">英文标准名称</param>
/// <param name="ChineseName">中文指标名称</param>
/// <param name="Category">指标分类</param>
/// <param name="RawDecodeKind">原始值解码规则</param>
/// <param name="SeverityRule">严重度规则</param>
/// <param name="UnitLabel">可选单位标签</param>
/// <param name="ChineseDescription">中文原理解释</param>
/// <param name="IsBuiltIn">是否为内置预置词条</param>
/// <param name="ConcurrencyVersion">乐观并发版本号</param>
public sealed record HostSmartDictionaryItemDto(
    string Id,
    string Protocol,
    string AttributeKey,
    string? VendorPattern,
    string? ModelPattern,
    string EnglishName,
    string ChineseName,
    string Category,
    string RawDecodeKind,
    string SeverityRule,
    string? UnitLabel,
    string ChineseDescription,
    bool IsBuiltIn,
    int ConcurrencyVersion);

/// <summary>
/// 描述分页查询 SMART 中文知识库响应
/// </summary>
/// <param name="Items">当前页词条数组</param>
/// <param name="Total">匹配总条数</param>
/// <param name="Page">当前页码</param>
/// <param name="PageSize">每页条数</param>
public sealed record HostSmartDictionaryPageDto(
    HostSmartDictionaryItemDto[] Items,
    int Total,
    int Page,
    int PageSize);

/// <summary>
/// 描述新增或编辑 SMART 中文知识词条请求
/// </summary>
/// <param name="Id">可选待更新词条主键</param>
/// <param name="Protocol">协议 ATA 或 NVMe</param>
/// <param name="AttributeKey">属性编号或字段键</param>
/// <param name="VendorPattern">可选厂商匹配词</param>
/// <param name="ModelPattern">可选型号匹配词</param>
/// <param name="EnglishName">英文标准名称</param>
/// <param name="ChineseName">中文指标名称</param>
/// <param name="Category">指标分类</param>
/// <param name="RawDecodeKind">原始值解码规则</param>
/// <param name="SeverityRule">严重度规则</param>
/// <param name="UnitLabel">可选单位标签</param>
/// <param name="ChineseDescription">中文原理解释</param>
/// <param name="ConcurrencyVersion">可选乐观并发版本号</param>
public sealed record SaveHostSmartDictionaryInput(
    string? Id,
    string Protocol,
    string AttributeKey,
    string? VendorPattern,
    string? ModelPattern,
    string EnglishName,
    string ChineseName,
    string Category,
    string RawDecodeKind,
    string SeverityRule,
    string? UnitLabel,
    string ChineseDescription,
    int? ConcurrencyVersion);

/// <summary>
/// 描述更新磁盘巡检策略设置请求
/// </summary>
/// <param name="Enabled">是否启用定时巡检</param>
/// <param name="ScheduleKind">调度方式 interval 或 cron</param>
/// <param name="IntervalMinutes">间隔分钟数</param>
/// <param name="CronExpression">可选 Cron 表达式</param>
/// <param name="TimeZoneId">时区标识</param>
/// <param name="StandbyPolicy">休眠盘策略</param>
/// <param name="SsdTempWarnCelsius">SSD 温度告警阈值摄氏度</param>
/// <param name="HddTempWarnCelsius">HDD 温度告警阈值摄氏度</param>
/// <param name="SnapshotRetentionDays">历史快照保留天数</param>
/// <param name="AutoRaidCheckMonthly">是否开启月度自动校验</param>
/// <param name="ConcurrencyVersion">可选乐观并发版本号</param>
public sealed record SaveHostDiskInspectionSettingsInput(
    bool Enabled,
    string ScheduleKind,
    int IntervalMinutes,
    string? CronExpression,
    string TimeZoneId,
    string StandbyPolicy,
    int SsdTempWarnCelsius,
    int HddTempWarnCelsius,
    int SnapshotRetentionDays,
    bool AutoRaidCheckMonthly,
    int? ConcurrencyVersion);

/// <summary>
/// 描述系统服务收藏清单响应
/// </summary>
/// <param name="Units">已收藏的 systemd 单元名称列表</param>
public sealed record HostServiceFavoritesResponse(
    string[] Units);

/// <summary>
/// 描述设置单个系统服务收藏状态的请求体
/// </summary>
/// <param name="Favorite">是否收藏</param>
public sealed record HostServiceFavoriteInput(
    bool Favorite);

/// <summary>
/// 描述更新单个系统服务收藏状态的响应
/// </summary>
/// <param name="UnitName">服务单元名称</param>
/// <param name="Favorite">最新收藏状态</param>
public sealed record HostServiceFavoriteResultDto(
    string UnitName,
    bool Favorite);
