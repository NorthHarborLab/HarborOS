using System.Text.Json.Serialization;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 表示单次历史硬件采样中的磁盘吞吐与活动时间快照
/// </summary>
/// <param name="Name">物理块设备名称</param>
/// <param name="ReadBytesPerSec">每秒读取字节速率</param>
/// <param name="WriteBytesPerSec">每秒写入字节速率</param>
/// <param name="ActivePercent">设备繁忙活动时间百分比</param>
public sealed record HostMonitorDiskHistoryPointDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("readBytesPerSec")] double ReadBytesPerSec,
    [property: JsonPropertyName("writeBytesPerSec")] double WriteBytesPerSec,
    [property: JsonPropertyName("activePercent")] double ActivePercent);

/// <summary>
/// 表示单次历史硬件采样中的网卡收发吞吐快照
/// </summary>
/// <param name="Name">网卡接口名称</param>
/// <param name="RxBytesPerSec">每秒接收字节速率</param>
/// <param name="TxBytesPerSec">每秒发送字节速率</param>
public sealed record HostMonitorNetworkHistoryPointDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("rxBytesPerSec")] double RxBytesPerSec,
    [property: JsonPropertyName("txBytesPerSec")] double TxBytesPerSec);

/// <summary>
/// 表示单次历史硬件采样中的温度传感器读数
/// </summary>
/// <param name="Id">温度通道标识</param>
/// <param name="Celsius">摄氏温度读数</param>
public sealed record HostMonitorTemperatureHistoryPointDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("celsius")] double Celsius);

/// <summary>
/// 表示单次历史硬件采样中的显卡利用率与温度读数
/// </summary>
/// <param name="Id">DRM 显卡设备标识</param>
/// <param name="UtilizationPercent">显卡忙碌百分比, 不可用时为空</param>
/// <param name="TemperatureCelsius">显卡温度摄氏度, 不可用时为空</param>
public sealed record HostMonitorGpuHistoryPointDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("utilizationPercent")] double? UtilizationPercent,
    [property: JsonPropertyName("temperatureCelsius")] double? TemperatureCelsius);

/// <summary>
/// 表示宿主机轻量硬件历史环形缓冲区中的单秒采样点
/// </summary>
/// <param name="AtMs">采样完成的 UTC Unix 毫秒时间戳</param>
/// <param name="CpuPercent">整机总体 CPU 利用率百分比</param>
/// <param name="CpuCores">按逻辑处理器序号排列的单核利用率百分比数组</param>
/// <param name="MemoryPercent">物理内存使用率百分比</param>
/// <param name="MemoryUsedBytes">物理内存已使用字节数</param>
/// <param name="Disks">物理磁盘实时吞吐与活动时间快照列表</param>
/// <param name="Networks">网卡接口实时收发速率快照列表</param>
/// <param name="Temperatures">温度传感器实时读数列表</param>
/// <param name="Gpus">图形设备实时利用率与温度列表</param>
public sealed record HostMonitorHistoryPointDto(
    [property: JsonPropertyName("atMs")] long AtMs,
    [property: JsonPropertyName("cpuPercent")] double CpuPercent,
    [property: JsonPropertyName("cpuCores")] double[] CpuCores,
    [property: JsonPropertyName("memoryPercent")] double MemoryPercent,
    [property: JsonPropertyName("memoryUsedBytes")] long MemoryUsedBytes,
    [property: JsonPropertyName("disks")] HostMonitorDiskHistoryPointDto[] Disks,
    [property: JsonPropertyName("networks")] HostMonitorNetworkHistoryPointDto[] Networks,
    [property: JsonPropertyName("temperatures")] HostMonitorTemperatureHistoryPointDto[] Temperatures,
    [property: JsonPropertyName("gpus")] HostMonitorGpuHistoryPointDto[] Gpus);

/// <summary>
/// 表示面向资源监控窗口与桌面小组件的宿主机硬件历史序列响应
/// </summary>
/// <param name="NowMs">服务端响应生成时的 UTC Unix 毫秒时间戳</param>
/// <param name="IntervalMs">后台轻量硬件采样固定周期毫秒数</param>
/// <param name="CapacitySeconds">内存环形缓冲区最大保留秒数</param>
/// <param name="Points">按时间戳升序排列的硬件历史采样点列表</param>
public sealed record HostMonitorHistoryResponseDto(
    [property: JsonPropertyName("nowMs")] long NowMs,
    [property: JsonPropertyName("intervalMs")] int IntervalMs,
    [property: JsonPropertyName("capacitySeconds")] int CapacitySeconds,
    [property: JsonPropertyName("points")] HostMonitorHistoryPointDto[] Points);

/// <summary>
/// 为宿主机硬件历史环形缓冲区接口注册 Native AOT 零反射序列化元数据
/// </summary>
[JsonSerializable(typeof(HostMonitorDiskHistoryPointDto))]
[JsonSerializable(typeof(HostMonitorDiskHistoryPointDto[]))]
[JsonSerializable(typeof(HostMonitorNetworkHistoryPointDto))]
[JsonSerializable(typeof(HostMonitorNetworkHistoryPointDto[]))]
[JsonSerializable(typeof(HostMonitorTemperatureHistoryPointDto))]
[JsonSerializable(typeof(HostMonitorTemperatureHistoryPointDto[]))]
[JsonSerializable(typeof(HostMonitorGpuHistoryPointDto))]
[JsonSerializable(typeof(HostMonitorGpuHistoryPointDto[]))]
[JsonSerializable(typeof(HostMonitorHistoryPointDto))]
[JsonSerializable(typeof(HostMonitorHistoryPointDto[]))]
[JsonSerializable(typeof(HostMonitorHistoryResponseDto))]
public sealed partial class KernelJsonContext;
