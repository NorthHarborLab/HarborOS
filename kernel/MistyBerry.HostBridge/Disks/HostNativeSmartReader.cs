using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Status = MistyBerry.HostBridge.Disks.HostSmartAssessmentStatus;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 采集物理盘健康页并隔离失去响应的设备
/// </summary>
/// <param name="workerCommand">可选的宿主代理子进程启动命令</param>
public sealed class HostNativeSmartReader(HostAgentWorkerCommand? workerCommand = null)
{
    /// <summary>
    /// 按规范设备路径记录单调时钟上的下次允许探测时间
    /// </summary>
    private static readonly ConcurrentDictionary<string, long> RetryAt = new(StringComparer.Ordinal);

    /// <summary>
    /// 按规范顺序标记十组连续的十六字节计数器
    /// </summary>
    private static readonly string[] CounterKeys =
    [
        "data_units_read", "data_units_written", "host_read_commands", "host_write_commands", "controller_busy_time",
        "power_cycles", "power_on_hours", "unsafe_shutdowns", "media_errors", "num_err_log_entries",
    ];

    /// <summary>
    /// 生成不虚构任何设备指标的基础报告
    /// </summary>
    /// <param name="path">设备路径</param>
    /// <param name="protocol">传输协议</param>
    /// <param name="size">字节容量</param>
    /// <param name="time">采样时刻</param>
    /// <param name="status">评估结论</param>
    /// <param name="message">结论依据</param>
    /// <returns>可补充解码结果的报告</returns>
    private static HostSmartDeviceReport Report(string path, string protocol, long size, string time, Status status, string message) =>
        new(path, null, false, protocol, "Unknown", status, message, null, null, null, null, null, size,
            TemperatureCelsius: null, AvailableSparePercent: null, AvailableSpareThresholdPercent: null,
            LifeUsedPercent: null, PowerOnHours: null, PowerCycleCount: null, UnsafeShutdownCount: null,
            ReallocatedSectors: null, PendingSectors: null, UncorrectableErrors: null, MediaErrorsDecimal: null,
            ErrorLogCountDecimal: null, DataUnitsReadBytesDecimal: null, DataUnitsWrittenBytesDecimal: null,
            CriticalWarningBits: null, SelfTestStatus: null, SelfTestRemainingPercent: null, SampledAt: time,
            UsedFallbackSmartctl: false, Attributes: []);

    /// <summary>
    /// 保留原始字节与无符号小端数值
    /// </summary>
    /// <param name="key">日志字段名</param>
    /// <param name="bytes">字段原始字节</param>
    /// <returns>无精度损失的日志属性</returns>
    private static HostSmartRawAttribute LogField(string key, ReadOnlySpan<byte> bytes) =>
        new(null, key, null, null, null, null, new BigInteger(bytes, isUnsigned: true).ToString(CultureInfo.InvariantCulture),
            Convert.ToHexString(bytes), false);

    /// <summary>
    /// 解码控制器身份与健康日志并保留全宽计数
    /// </summary>
    /// <param name="devicePath">设备路径</param>
    /// <param name="capacityBytes">字节容量</param>
    /// <param name="identify4096">控制器身份页</param>
    /// <param name="smartLog512">健康日志页</param>
    /// <param name="sampledAt">采样时间</param>
    /// <returns>控制器健康报告</returns>
    internal static HostSmartDeviceReport DecodeNvmeSmartPayload(
        string devicePath, long capacityBytes, ReadOnlySpan<byte> identify4096, ReadOnlySpan<byte> smartLog512, string sampledAt)
    {
        if (identify4096.Length != 4096 || smartLog512.Length != 512)
        {
            return Report(devicePath, "NVMe", capacityBytes, sampledAt, Status.InvalidData, "NVMe 数据页长度无效");
        }

        var serial = Encoding.ASCII.GetString(identify4096[4..24]).Trim(' ', '\0');
        var model = Encoding.ASCII.GetString(identify4096[24..64]).Trim(' ', '\0');
        var temperature = BinaryPrimitives.ReadUInt16LittleEndian(smartLog512[1..]) - 273;
        var failed = smartLog512[0] != 0 || smartLog512[3] < smartLog512[4];
        var attributes = new List<HostSmartRawAttribute>
        {
            LogField("critical_warning", smartLog512[..1]),
            LogField("temperature", smartLog512[1..3]),
            LogField("available_spare", smartLog512[3..4]),
            LogField("available_spare_threshold", smartLog512[4..5]),
            LogField("percentage_used", smartLog512[5..6]),
        };
        var counts = new UInt128[CounterKeys.Length];
        for (var i = 0; i < counts.Length; i++)
        {
            var bytes = smartLog512.Slice(32 + i * 16, 16);
            counts[i] = BinaryPrimitives.ReadUInt128LittleEndian(bytes);
            attributes.Add(LogField(CounterKeys[i], bytes));
        }

        return Report(devicePath, "NVMe", capacityBytes, sampledAt, failed ? Status.Failed : Status.Passed,
            failed ? "控制器报告严重警告或备用空间不足" : "控制器健康检查通过") with
        {
            Model = model,
            Serial = serial,
            Firmware = Encoding.ASCII.GetString(identify4096[64..72]).Trim(' ', '\0'),
            HardwareKey = serial.Length > 0 ? $"NVMe:{model}:{serial}" : null,
            HardwareKeyReliable = serial.Length > 0 && model.Length > 0,
            MediaKind = "SSD",
            TemperatureCelsius = temperature is >= -40 and <= 125 ? temperature : null,
            CriticalWarningBits = smartLog512[0],
            AvailableSparePercent = smartLog512[3],
            AvailableSpareThresholdPercent = smartLog512[4],
            LifeUsedPercent = smartLog512[5],
            DataUnitsReadBytesDecimal = ((BigInteger)counts[0] * 512000).ToString(CultureInfo.InvariantCulture),
            DataUnitsWrittenBytesDecimal = ((BigInteger)counts[1] * 512000).ToString(CultureInfo.InvariantCulture),
            PowerCycleCount = counts[5] <= (ulong)long.MaxValue ? (long)counts[5] : null,
            PowerOnHours = counts[6] <= (ulong)long.MaxValue ? (long)counts[6] : null,
            UnsafeShutdownCount = counts[7] <= (ulong)long.MaxValue ? (long)counts[7] : null,
            MediaErrorsDecimal = counts[8].ToString(CultureInfo.InvariantCulture),
            ErrorLogCountDecimal = counts[9].ToString(CultureInfo.InvariantCulture),
            Attributes = [.. attributes],
        };
    }

    /// <summary>
    /// 还原身份页中以字为单位交换的 ASCII 文本
    /// </summary>
    /// <param name="field">偶数字节的身份字段</param>
    /// <returns>去除填充的硬件文本</returns>
    private static string AtaText(ReadOnlySpan<byte> field)
    {
        Span<byte> text = stackalloc byte[field.Length];
        for (var i = 0; i < field.Length; i++)
        {
            text[i] = field[i ^ 1];
        }

        return Encoding.ASCII.GetString(text).Trim(' ', '\0');
    }

    /// <summary>
    /// 验证单扇区长度和累加校验和
    /// </summary>
    /// <param name="page">健康属性或阈值页</param>
    /// <returns>完整且校验通过时为真</returns>
    private static bool ValidPage(ReadOnlySpan<byte> page)
    {
        var sum = 0;
        foreach (var b in page)
        {
            sum += b;
        }

        return page.Length == 512 && (sum & 255) == 0;
    }

    /// <summary>
    /// 按属性编号关联阈值并综合设备返回状态
    /// </summary>
    /// <param name="devicePath">设备路径</param>
    /// <param name="protocol">传输协议</param>
    /// <param name="capacityBytes">字节容量</param>
    /// <param name="identify512">身份扇区</param>
    /// <param name="smartData512">健康扇区</param>
    /// <param name="thresholds512">可缺省的阈值扇区</param>
    /// <param name="returnStatusPassed">设备健康签名判定</param>
    /// <param name="sampledAt">采样时间</param>
    /// <returns>含厂商原始属性的健康报告</returns>
    internal static HostSmartDeviceReport DecodeAtaSmartPayload(
        string devicePath, string protocol, long capacityBytes, ReadOnlySpan<byte> identify512,
        ReadOnlySpan<byte> smartData512, ReadOnlySpan<byte> thresholds512, bool? returnStatusPassed, string sampledAt)
    {
        if (identify512.Length != 512 || !ValidPage(smartData512) || (!thresholds512.IsEmpty && !ValidPage(thresholds512)))
        {
            return Report(devicePath, protocol, capacityBytes, sampledAt, Status.InvalidData, "ATA 数据长度或校验和无效");
        }

        var limits = new Dictionary<byte, int?>();
        for (var i = 2; i < 362 && !thresholds512.IsEmpty; i += 12)
        {
            limits[thresholds512[i]] = thresholds512[i + 1];
        }

        var attributes = new List<HostSmartRawAttribute>();
        var values = new Dictionary<int, long?>();
        var failed = returnStatusPassed == false;
        int? temperature = null;
        int? lifeUsed = null;
        for (var i = 2; i < 362; i += 12)
        {
            var slot = smartData512.Slice(i, 12);
            var id = slot[0];
            if (id is 0 or 255)
            {
                continue;
            }

            var flags = BinaryPrimitives.ReadUInt16LittleEndian(slot[1..]);
            var preFail = (flags & 1) != 0;
            var threshold = limits.GetValueOrDefault(id);
            failed |= preFail && threshold > 0 && slot[3] <= threshold;
            var raw = (long)(BinaryPrimitives.ReadUInt64LittleEndian(smartData512[(i + 5)..]) & 0xffffffffffffUL);
            values[id] = raw;
            if (id is 194 or 190 && slot[5] is > 0 and <= 125 && (temperature is null || id == 194))
            {
                temperature = slot[5];
            }

            if (id is 231 or 233 && slot[3] <= 100)
            {
                lifeUsed = Math.Max(lifeUsed ?? 0, 100 - slot[3]);
            }

            var key = id switch
            {
                5 => "reallocated_sectors",
                9 => "power_on_hours",
                12 => "power_cycles",
                187 => "reported_uncorrectable",
                190 => "airflow_temperature",
                194 => "temperature",
                197 => "pending_sectors",
                198 => "offline_uncorrectable",
                231 => "life_left",
                233 => "media_wearout_indicator",
                _ => $"attribute_{id}",
            };
            attributes.Add(new(id, key, flags.ToString("X4", CultureInfo.InvariantCulture), slot[3], slot[4],
                threshold, raw.ToString(CultureInfo.InvariantCulture), Convert.ToHexString(slot[5..11]), preFail));
        }

        var serial = AtaText(identify512[20..40]);
        var model = AtaText(identify512[54..94]);
        var speed = BinaryPrimitives.ReadUInt16LittleEndian(identify512[434..]);
        var status = failed ? Status.Failed : returnStatusPassed == true || attributes.Any(a => a.PreFail && a.Threshold > 0)
            ? Status.Passed : Status.Unknown;
        return Report(devicePath, protocol, capacityBytes, sampledAt, status, status switch
        {
            Status.Failed => "设备报告故障或预警属性达到阈值",
            Status.Passed => "ATA 健康检查通过",
            _ => "缺少健康状态和有效阈值",
        }) with
        {
            Model = model,
            Serial = serial,
            Firmware = AtaText(identify512[46..54]),
            HardwareKey = serial.Length > 0 ? $"ATA:{model}:{serial}" : null,
            HardwareKeyReliable = serial.Length > 0 && model.Length > 0,
            MediaKind = speed switch { 1 => "SSD", > 1 => "HDD", _ => "Unknown" },
            TemperatureCelsius = temperature,
            LifeUsedPercent = lifeUsed,
            PowerOnHours = values.GetValueOrDefault(9),
            PowerCycleCount = values.GetValueOrDefault(12),
            ReallocatedSectors = values.GetValueOrDefault(5),
            PendingSectors = values.GetValueOrDefault(197),
            UncorrectableErrors = values.GetValueOrDefault(198) ?? values.GetValueOrDefault(187),
            SelfTestStatus = (smartData512[363] >> 4).ToString(CultureInfo.InvariantCulture),
            SelfTestRemainingPercent = Math.Min(100, (smartData512[363] & 15) * 10),
            Attributes = [.. attributes],
        };
    }

    /// <summary>
    /// 枚举物理盘或限制在单个规范设备路径
    /// </summary>
    /// <param name="request">采样范围和电源策略</param>
    /// <param name="ct">调用方取消信号</param>
    /// <returns>每个目标一份独立报告</returns>
    public async Task<HostSmartDeviceReport[]> ReadSmartAsync(HostSmartReadRequest request, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(request.PowerPolicy))
        {
            throw new HostBridgeException(422, "smart_invalid_policy", "未知电源策略");
        }

        var reports = new List<HostSmartDeviceReport>();
        foreach (var node in Targets(request.DevicePath))
        {
            ct.ThrowIfCancellationRequested();
            var protocol = DetectProtocol(node);
            var time = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            if (RetryAt.TryGetValue(node.DevicePath, out var retry) && retry > Environment.TickCount64)
            {
                reports.Add(Report(node.DevicePath, protocol, node.CapacityBytes, time, Status.TimedOut, "上次探测超时, 暂停五分钟"));
                continue;
            }

            HostSmartDeviceReport report;
            try
            {
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(12));
                    var token = deadline.Token;
                    report = workerCommand is null
                        ? await Task.Run(() => Probe(node, protocol, request.PowerPolicy, time, token), token).WaitAsync(token)
                        : await RunChildAsync(workerCommand, request with { DevicePath = node.DevicePath }, deadline.Token);
                }
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                report = Report(node.DevicePath, protocol, node.CapacityBytes, time, Status.TimedOut, "设备探测超时");
            }
            catch (Exception ex) when (ex is IOException or JsonException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                report = Report(node.DevicePath, protocol, node.CapacityBytes, time, Status.Unavailable, "无法完成设备采样");
            }

            if (report.Assessment == Status.TimedOut)
            {
                RetryAt[node.DevicePath] = Environment.TickCount64 + 300000;
            }

            reports.Add(report);
        }

        return [.. reports];
    }

    /// <summary>
    /// 限定整盘设备并仅从内核目录取得路径与设备号
    /// </summary>
    /// <param name="path">可选的规范整盘路径</param>
    /// <returns>当前物理设备清单</returns>
    private static IEnumerable<StorageGraphNode> Targets(string? path)
    {
        var found = false;
        if (OperatingSystem.IsLinux() && Directory.Exists("/sys/block"))
        {
            foreach (var dir in Directory.GetDirectories("/sys/block").Order(StringComparer.Ordinal))
            {
                var name = Path.GetFileName(dir);
                var device = "/dev/" + name;
                if ((!string.IsNullOrEmpty(path) && path != device) ||
                    !(name.StartsWith("sd", StringComparison.Ordinal) || name.StartsWith("hd", StringComparison.Ordinal) ||
                      name.StartsWith("nvme", StringComparison.Ordinal)) ||
                    !HostStorageDependencyGraph.TryParseMajorMinor(HostStorageDependencyGraph.ReadOptionalSingleLine(dir + "/dev"),
                        out var major, out var minor))
                {
                    continue;
                }

                long.TryParse(HostStorageDependencyGraph.ReadOptionalSingleLine(dir + "/size"), out var sectors);
                ulong.TryParse(HostStorageDependencyGraph.ReadOptionalSingleLine(dir + "/diskseq"), out var seq);
                found = true;
                yield return new StorageGraphNode
                {
                    DevicePath = device, Name = name, SysPath = dir, Kind = "disk", Major = major, Minor = minor,
                    CapacityBytes = sectors * 512, DiskSequence = seq,
                };
            }
        }

        if (!found && !string.IsNullOrEmpty(path))
        {
            throw new HostBridgeException(404, "smart_device_not_found", "未找到指定物理整盘");
        }
    }

    /// <summary>
    /// 依据总线和厂商识别原生控制器与透传设备
    /// </summary>
    /// <param name="node">整盘节点</param>
    /// <returns>采集协议名</returns>
    internal static string DetectProtocol(StorageGraphNode node)
    {
        if (node.Name.StartsWith("nvme", StringComparison.Ordinal))
        {
            return "NVMe";
        }

        var vendor = HostStorageDependencyGraph.ReadOptionalSingleLine(node.SysPath + "/device/vendor");
        var target = new DirectoryInfo(node.SysPath).LinkTarget;
        if (target?.Contains("/usb", StringComparison.Ordinal) == true)
        {
            return "USB";
        }

        return vendor != "ATA" && (File.Exists(node.SysPath + "/device/sas_address") ||
            target?.Contains("/end_device-", StringComparison.Ordinal) == true) ? "SAS" : "ATA";
    }

    /// <summary>
    /// 打开后复核设备号与实例序列以拒绝路径替换
    /// </summary>
    /// <param name="node">目标整盘</param>
    /// <param name="write">是否提交自检</param>
    /// <returns>通过校验的句柄或空值</returns>
    private static SafeFileHandle? OpenDevice(StorageGraphNode node, bool write)
    {
        var mode = write ? LinuxBlockDeviceInterop.OpenReadWrite : LinuxBlockDeviceInterop.OpenReadOnly;
        if (!LinuxBlockDeviceInterop.TryOpenNoFollow(node.DevicePath, mode | LinuxBlockDeviceInterop.OpenNonBlock,
                out var fd, out _) || fd is null)
        {
            return null;
        }

        if (LinuxBlockDeviceInterop.TryStatxHandle(fd, out var stat) && stat.IsBlockDevice &&
            stat.RdevMajor == node.Major && stat.RdevMinor == node.Minor &&
            LinuxBlockDeviceInterop.TryQueryBlockDeviceGeometry(fd, out var size, out _, out _, out var seq) &&
            size == node.CapacityBytes && (node.DiskSequence == 0 || seq == node.DiskSequence))
        {
            return fd;
        }

        fd.Dispose();
        return null;
    }

    /// <summary>
    /// 在固定设备句柄上读取健康页并严格遵守唤醒策略
    /// </summary>
    /// <param name="node">目标整盘</param>
    /// <param name="protocol">设备协议</param>
    /// <param name="policy">电源策略</param>
    /// <param name="time">采样时间</param>
    /// <param name="ct">取消后停止后续命令</param>
    /// <returns>单盘采样报告</returns>
    private static HostSmartDeviceReport Probe(StorageGraphNode node, string protocol, HostSmartPowerPolicy policy, string time, CancellationToken ct)
    {
        var path = node.DevicePath;
        var size = node.CapacityBytes;
        if (protocol == "SAS")
        {
            return Report(path, protocol, size, time, Status.Unsupported, "SAS 设备不支持 ATA 透传健康页");
        }

        using (var fd = OpenDevice(node, false))
        {
            if (fd is null)
            {
                return Report(path, protocol, size, time, Status.Unavailable, "设备打开或身份复核失败");
            }

            ct.ThrowIfCancellationRequested();
            var data = new byte[512];
            if (protocol == "NVMe")
            {
                var identify = new byte[4096];
                var identified = LinuxNvmeInterop.TryIdentifyController(fd, identify, out var status);
                ct.ThrowIfCancellationRequested();
                if (!identified || !LinuxNvmeInterop.TryReadSmartHealthLog(fd, uint.MaxValue, data, out status))
                {
                    return Report(path, protocol, size, time, status == -110 ? Status.TimedOut : Status.Unavailable,
                        $"NVMe 管理命令失败 ({status})");
                }

                return DecodeNvmeSmartPayload(path, size, identify, data, time);
            }

            if (policy == HostSmartPowerPolicy.SkipSleeping)
            {
                if (!LinuxScsiInterop.TryCheckAtaPowerActiveOrIdle(fd, out var active))
                {
                    return Report(path, protocol, size, time, Status.Unsupported, "无法确认电源状态, 已跳过读取");
                }

                if (!active)
                {
                    return Report(path, protocol, size, time, Status.SkippedSleeping, "设备待机中");
                }
            }

            ct.ThrowIfCancellationRequested();
            var identity = new byte[512];
            var ataIdentified = LinuxScsiInterop.TryAtaIdentify(fd, identity);
            ct.ThrowIfCancellationRequested();
            if (!ataIdentified || !LinuxScsiInterop.TryAtaSmartReadData(fd, data))
            {
                return Report(path, protocol, size, time, Status.Unavailable, "ATA 透传读取失败");
            }

            ct.ThrowIfCancellationRequested();
            var thresholds = new byte[512];
            var valid = LinuxScsiInterop.TryAtaSmartReadThresholds(fd, thresholds);
            ct.ThrowIfCancellationRequested();
            bool? passed = LinuxScsiInterop.TryAtaSmartReturnStatus(fd, out var result) ? result : null;
            return DecodeAtaSmartPayload(path, protocol, size, identity, data, valid ? thresholds : [], passed, time);
        }
    }

    /// <summary>
    /// 请求设备执行指定的非破坏性自检动作
    /// </summary>
    /// <param name="request">目标和模式</param>
    /// <param name="ct">调用方取消信号</param>
    /// <returns>设备接受命令后的任务</returns>
    public async Task TriggerSelfTestAsync(HostSmartSelfTestRequest request, CancellationToken ct = default)
    {
        byte code = request.Mode switch
        {
            "short" => 1,
            "extended" => 2,
            "abort" => 15,
            _ => throw new HostBridgeException(422, "smart_invalid_mode", "无效的自检模式"),
        };
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DevicePath);
        var node = Targets(request.DevicePath).Single();
        var protocol = DetectProtocol(node);
        if (protocol == "SAS")
        {
            throw new HostBridgeException(422, "smart_unsupported", "SAS 设备不支持 ATA 自检");
        }

        if (RetryAt.TryGetValue(node.DevicePath, out var retry) && retry > Environment.TickCount64)
        {
            throw new HostBridgeException(503, "smart_backoff", "设备超时退避中");
        }

        try
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                var token = deadline.Token;
                await Task.Run(() =>
                {
                    using (var fd = OpenDevice(node, true))
                    {
                        token.ThrowIfCancellationRequested();
                        var status = 0;
                        if (fd is null || !(protocol == "NVMe"
                                ? LinuxNvmeInterop.TryStartSelfTest(fd, code, out status)
                                : LinuxScsiInterop.TryAtaSmartSelfTest(fd, code == 15 ? (byte)127 : code)))
                        {
                            if (status == -110)
                            {
                                throw new TimeoutException();
                            }

                            throw new HostBridgeException(502, "smart_self_test_failed", "设备未接受自检命令");
                        }
                    }
                }, token).WaitAsync(token);
            }
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            RetryAt[node.DevicePath] = Environment.TickCount64 + 300000;
            throw new HostBridgeException(504, "smart_timeout", "自检命令超时, 执行状态未知", ex);
        }
    }

    /// <summary>
    /// 隔离单盘采集并在取消或超时时终止工作进程
    /// </summary>
    /// <param name="command">受信宿主启动命令</param>
    /// <param name="request">单盘请求</param>
    /// <param name="ct">含硬时限的取消信号</param>
    /// <returns>路径匹配的单盘报告</returns>
    private static async Task<HostSmartDeviceReport> RunChildAsync(
        HostAgentWorkerCommand command, HostSmartReadRequest request, CancellationToken ct)
    {
        var start = new ProcessStartInfo(command.ExecutablePath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        foreach (var arg in command.LeadingArguments)
        {
            start.ArgumentList.Add(arg);
        }

        start.ArgumentList.Add("--disk-smart-worker");
        HostEnvironmentSanitizer.Sanitize(start);
        using (var child = Process.Start(start) ?? throw new IOException("无法启动采集进程"))
        {
            try
            {
                await JsonSerializer.SerializeAsync(child.StandardInput.BaseStream, request,
                    HostBridgeJsonContext.GetRequiredTypeInfo<HostSmartReadRequest>(), ct);
                child.StandardInput.Close();
                var output = await JsonSerializer.DeserializeAsync(child.StandardOutput.BaseStream,
                    HostBridgeJsonContext.GetRequiredTypeInfo<HostSmartDeviceReport[]>(), ct);
                await child.WaitForExitAsync(ct);
                return child.ExitCode == 0 && output is [{ } report] && report.DevicePath == request.DevicePath
                    ? report : throw new IOException("采集进程返回无效结果");
            }
            finally
            {
                if (!child.HasExited)
                {
                    child.Kill();
                }
            }
        }
    }

    /// <summary>
    /// 通过标准流完成一次源生成 JSON 采集请求
    /// </summary>
    /// <returns>成功返回零, 无效请求返回非零</returns>
    public static async Task<int> RunSmartWorkerModeAsync()
    {
        try
        {
            var request = await JsonSerializer.DeserializeAsync(Console.OpenStandardInput(),
                HostBridgeJsonContext.GetRequiredTypeInfo<HostSmartReadRequest>());
            if (request is null)
            {
                return 2;
            }

            var reports = await new HostNativeSmartReader().ReadSmartAsync(request);
            await JsonSerializer.SerializeAsync(Console.OpenStandardOutput(), reports,
                HostBridgeJsonContext.GetRequiredTypeInfo<HostSmartDeviceReport[]>());
            return 0;
        }
        catch (Exception ex) when (ex is JsonException or HostBridgeException or IOException)
        {
            return 2;
        }
    }
}
