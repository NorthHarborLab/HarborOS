using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace MistyBerry.HostBridge;

/// <summary>
/// 批量采集宿主机 systemd 服务单元状态, PID, 内存占用, 实时 CPU 使用率及 Unit 详情配置
/// </summary>
public sealed class HostSystemdInspector
{
    /// <summary>
    /// 单次 systemctl 输出缓冲上限字节数
    /// </summary>
    private const int MaxOutputBytes = 512 * 1024;

    /// <summary>
    /// 共享默认 systemd 检查器实例
    /// </summary>
    public static HostSystemdInspector Shared { get; } = new();

    /// <summary>
    /// 跨刷新维护累计 CPU 差分基线的采样器
    /// </summary>
    private readonly SystemdCpuSampler _cpuSampler;

    /// <summary>
    /// 初始化宿主机 systemd 遥测检查器实例
    /// </summary>
    /// <param name="cpuSampler">可选自定义 CPU 差分采样器</param>
    public HostSystemdInspector(SystemdCpuSampler? cpuSampler = null)
    {
        _cpuSampler = cpuSampler ?? new SystemdCpuSampler();
    }

    /// <summary>
    /// 检测当前 Linux 宿主机是否具备可用的 systemctl 环境
    /// </summary>
    /// <returns>可用时返回 true</returns>
    public static bool IsSystemdAvailable()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        return Directory.Exists("/run/systemd/system")
               || File.Exists("/bin/systemctl")
               || File.Exists("/usr/bin/systemctl");
    }

    /// <summary>
    /// 校验 systemd 单元名白名单以防参数注入
    /// </summary>
    /// <param name="name">候选单元名称</param>
    /// <param name="requireSuffix">是否强制包含服务或单元后缀</param>
    /// <returns>名称合法时返回 true</returns>
    public static bool IsValidUnitName(string? name, bool requireSuffix = true)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 255 || name[0] == '-')
        {
            return false;
        }

        foreach (var c in name)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '@' or '-'))
            {
                return false;
            }
        }

        if (!requireSuffix)
        {
            return true;
        }

        return name.LastIndexOf('.') > 0
               && Path.GetExtension(name) is ".service" or ".timer" or ".socket" or ".target";
    }

    /// <summary>
    /// 通过单次批量 systemctl show 与 list-unit-files 并结合滑动窗口差分返回服务实时遥测列表
    /// </summary>
    /// <param name="query">筛选条件</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>匹配条件的服务列表</returns>
    public async Task<HostServiceEntry[]> ListServicesAsync(HostServiceQueryPayload query, CancellationToken ct)
    {
        if (!IsSystemdAvailable())
        {
            return [];
        }

        var showTask = RunCaptureAsync(
            "systemctl",
            [
                "show",
                "*.service",
                "--no-pager",
                "--property=Id,Description,LoadState,ActiveState,SubState,UnitFileState,MainPID,MemoryCurrent,CPUUsageNSec,ActiveEnterTimestamp",
            ],
            ct);
        var unitFilesTask = RunCaptureAsync(
            "systemctl",
            ["list-unit-files", "--type=service", "--no-pager", "--no-legend"],
            ct);

        await Task.WhenAll(showTask, unitFilesTask).ConfigureAwait(false);
        var firstTimestamp = _cpuSampler.GetTimestamp();
        var showResult = await showTask.ConfigureAwait(false);
        var unitFilesResult = await unitFilesTask.ConfigureAwait(false);

        var unitFileStates = ParseUnitFileStates(unitFilesResult.ExitCode == 0 ? unitFilesResult.StdOut : string.Empty);
        var rawSnapshots = showResult.ExitCode == 0 || !string.IsNullOrWhiteSpace(showResult.StdOut)
            ? ParseBatchShowOutput(showResult.StdOut, unitFileStates)
            : new Dictionary<string, RawSystemdUnitSnapshot>(StringComparer.Ordinal);

        foreach (var (unitFile, fileState) in unitFileStates)
        {
            if (rawSnapshots.ContainsKey(unitFile) || unitFile.EndsWith("@.service", StringComparison.Ordinal))
            {
                continue;
            }

            rawSnapshots[unitFile] = new RawSystemdUnitSnapshot(
                unitFile,
                unitFile,
                "loaded",
                "inactive",
                "dead",
                fileState,
                MainPid: 0,
                MemoryCurrentBytes: null,
                CpuUsageNanoseconds: null,
                ActiveSince: null);
        }

        var normalized = new Dictionary<string, RawSystemdUnitSnapshot>(rawSnapshots.Count, StringComparer.Ordinal);
        foreach (var (unitName, entry) in rawSnapshots)
        {
            var isActive = IsActiveServiceState(entry.ActiveState);
            var memoryBytes = entry.MemoryCurrentBytes;
            var cpuNs = entry.CpuUsageNanoseconds;

            if (isActive)
            {
                if (!memoryBytes.HasValue)
                {
                    memoryBytes = TryReadCgroupMemoryBytes(unitName) ?? TryReadProcRssBytes(entry.MainPid);
                }

                if (!cpuNs.HasValue)
                {
                    cpuNs = SystemdCpuSampler.TryReadCgroupCpuUsageNanoseconds(unitName);
                }
            }
            else if (entry.MainPid == 0 && memoryBytes == 0)
            {
                memoryBytes = null;
            }

            normalized[unitName] = entry with
            {
                MemoryCurrentBytes = memoryBytes,
                CpuUsageNanoseconds = cpuNs,
            };
        }

        var warmupCandidates = new List<SystemdCpuSampleInput>(normalized.Count);
        foreach (var entry in normalized.Values)
        {
            warmupCandidates.Add(new SystemdCpuSampleInput(
                entry.UnitName,
                IsActiveServiceState(entry.ActiveState),
                entry.MainPid,
                entry.CpuUsageNanoseconds));
        }

        var warmupUnits = _cpuSampler.PrepareFirstPassAndCollectWarmupUnits(warmupCandidates, firstTimestamp);
        Dictionary<string, long?>? secondPassCpuMap = null;
        var sampleTimestamp = firstTimestamp;

        if (warmupUnits.Count > 0)
        {
            await Task.Delay(SystemdCpuSampler.WarmupSampleDelayMilliseconds, ct).ConfigureAwait(false);
            secondPassCpuMap = await SampleActiveUnitsCpuNanosecondsAsync(warmupUnits, ct).ConfigureAwait(false);
            sampleTimestamp = _cpuSampler.GetTimestamp();
        }

        var needle = (query.Search ?? string.Empty).Trim();
        var stateFilter = (query.ActiveState ?? string.Empty).Trim();
        var results = new List<HostServiceEntry>(normalized.Count);

        foreach (var entry in normalized.Values)
        {
            var isActive = IsActiveServiceState(entry.ActiveState);
            var effectiveCpuNs = entry.CpuUsageNanoseconds;
            var effectiveTs = firstTimestamp;
            if (secondPassCpuMap is not null && secondPassCpuMap.TryGetValue(entry.UnitName, out var refreshedCpuNs))
            {
                if (refreshedCpuNs.HasValue)
                {
                    effectiveCpuNs = refreshedCpuNs.Value;
                }

                effectiveTs = sampleTimestamp;
            }

            var cpuPercent = _cpuSampler.RecordAndComputePercent(
                entry.UnitName,
                effectiveCpuNs,
                entry.MainPid,
                isActive,
                effectiveTs);

            if (!string.IsNullOrEmpty(stateFilter)
                && !string.Equals(stateFilter, "all", StringComparison.OrdinalIgnoreCase)
                && !MatchesState(entry.ActiveState, stateFilter))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(needle))
            {
                var displayName = entry.UnitName.EndsWith(".service", StringComparison.OrdinalIgnoreCase)
                    ? entry.UnitName[..^8]
                    : entry.UnitName;
                if (!entry.UnitName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    && !displayName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    && !entry.Description.Contains(needle, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            results.Add(new HostServiceEntry(
                entry.UnitName,
                entry.LoadState,
                entry.ActiveState,
                entry.SubState,
                entry.Description,
                entry.UnitFileState,
                entry.MainPid,
                entry.MemoryCurrentBytes,
                effectiveCpuNs,
                cpuPercent,
                entry.ActiveSince));
        }

        return results
            .OrderBy(static item => item.Unit, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// 读取指定 systemd 服务单元的实时运行指标及 Unit 配置文件正文
    /// </summary>
    /// <param name="unitName">目标服务单元名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>服务详情对象, 单元不存在时返回 null</returns>
    public async Task<HostServiceDetailEntry?> GetDetailAsync(string unitName, CancellationToken ct)
    {
        var validUnit = (unitName ?? string.Empty).Trim();
        if (!IsValidUnitName(validUnit))
        {
            throw new HostBridgeException(400, "validation_failed", "服务单元名称格式无效");
        }

        if (!IsSystemdAvailable())
        {
            return null;
        }

        var showTask = RunCaptureAsync(
            "systemctl",
            [
                "show",
                validUnit,
                "--no-pager",
                "--property=Id,Description,LoadState,ActiveState,SubState,UnitFileState,MainPID,MemoryCurrent,CPUUsageNSec,ActiveEnterTimestamp,FragmentPath,ExecMainStatus",
            ],
            ct);
        var catTask = RunCaptureAsync("systemctl", ["cat", validUnit, "--no-pager"], ct);

        await Task.WhenAll(showTask, catTask).ConfigureAwait(false);
        var showResult = await showTask.ConfigureAwait(false);
        var catResult = await catTask.ConfigureAwait(false);

        if (showResult.ExitCode != 0 && string.IsNullOrWhiteSpace(showResult.StdOut))
        {
            return null;
        }

        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in showResult.StdOut.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            props[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }

        var loadState = props.GetValueOrDefault("LoadState", "not-found");
        var fragmentPath = NormalizeNullable(props.GetValueOrDefault("FragmentPath"));
        if (string.Equals(loadState, "not-found", StringComparison.OrdinalIgnoreCase) && fragmentPath is null)
        {
            return null;
        }

        var activeState = props.GetValueOrDefault("ActiveState", "inactive");
        var isActive = IsActiveServiceState(activeState);
        var mainPid = int.TryParse(
            props.GetValueOrDefault("MainPID"),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var parsedPid)
            ? Math.Max(0, parsedPid)
            : 0;
        var execStatus = int.TryParse(
            props.GetValueOrDefault("ExecMainStatus"),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var parsedExit)
            ? parsedExit
            : (int?)null;

        var memoryBytes = ParseOptionalCounter(props.GetValueOrDefault("MemoryCurrent"));
        if (isActive && !memoryBytes.HasValue)
        {
            memoryBytes = TryReadCgroupMemoryBytes(validUnit) ?? TryReadProcRssBytes(mainPid);
        }
        else if (!isActive && mainPid == 0 && memoryBytes == 0)
        {
            memoryBytes = null;
        }

        var cpuNs = ParseOptionalCounter(props.GetValueOrDefault("CPUUsageNSec"));
        if (isActive && !cpuNs.HasValue)
        {
            cpuNs = SystemdCpuSampler.TryReadCgroupCpuUsageNanoseconds(validUnit);
        }

        var id = props.GetValueOrDefault("Id", validUnit);
        var cpuPercent = _cpuSampler.RecordAndComputePercent(
            id,
            cpuNs,
            mainPid,
            isActive,
            _cpuSampler.GetTimestamp());
        var activeSince = ParseSystemdTimestampIso(props.GetValueOrDefault("ActiveEnterTimestamp"));

        var unitContent = catResult.ExitCode == 0 ? catResult.StdOut.TrimEnd() : string.Empty;
        if (string.IsNullOrEmpty(unitContent) && !string.IsNullOrEmpty(fragmentPath) && File.Exists(fragmentPath))
        {
            try
            {
                unitContent = await File.ReadAllTextAsync(fragmentPath, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                unitContent = string.Empty;
            }
        }

        var description = props.GetValueOrDefault("Description", string.Empty);
        if (string.IsNullOrWhiteSpace(description))
        {
            description = id;
        }

        var service = new HostServiceEntry(
            id,
            loadState,
            activeState,
            props.GetValueOrDefault("SubState", "dead"),
            description,
            props.GetValueOrDefault("UnitFileState", "unknown"),
            mainPid,
            memoryBytes,
            cpuNs,
            cpuPercent,
            activeSince);
        var cpuTimeMs = cpuNs.HasValue ? cpuNs.Value / 1_000_000L : (long?)null;

        return new HostServiceDetailEntry(service, fragmentPath, execStatus, cpuTimeMs, unitContent);
    }

    /// <summary>
    /// 解析 systemctl list-unit-files 输出构建服务单元到自启状态的字典
    /// </summary>
    /// <param name="stdOut">list-unit-files 标准输出</param>
    /// <returns>单元自启状态映射</returns>
    public static Dictionary<string, string> ParseUnitFileStates(string stdOut)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(stdOut))
        {
            return map;
        }

        foreach (var rawLine in stdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var tokens = line.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2 || !IsValidUnitName(tokens[0]))
            {
                continue;
            }

            map[tokens[0]] = tokens[1];
        }

        return map;
    }

    /// <summary>
    /// 解析批量 systemctl show 输出的空行分隔属性段落集合
    /// </summary>
    /// <param name="stdOut">systemctl show 标准输出</param>
    /// <param name="unitFileStates">已解析的自启状态字典用于回填</param>
    /// <returns>按单元名索引的快照字典</returns>
    public static Dictionary<string, RawSystemdUnitSnapshot> ParseBatchShowOutput(
        string stdOut,
        IReadOnlyDictionary<string, string> unitFileStates)
    {
        var result = new Dictionary<string, RawSystemdUnitSnapshot>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(stdOut))
        {
            return result;
        }

        var current = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in stdOut.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line))
            {
                FlushStanza(current, unitFileStates, result);
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (string.Equals(key, "Id", StringComparison.Ordinal) && current.ContainsKey("Id"))
            {
                FlushStanza(current, unitFileStates, result);
            }

            current[key] = value;
        }

        FlushStanza(current, unitFileStates, result);
        return result;
    }

    /// <summary>
    /// 解析 systemd show 数值计数器并过滤未设置哨兵值
    /// </summary>
    /// <param name="raw">原始属性文本</param>
    /// <returns>有效非负整数或 null</returns>
    public static long? ParseOptionalCounter(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith('['))
        {
            return null;
        }

        if (!ulong.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unsigned)
            || unsigned == ulong.MaxValue
            || unsigned > long.MaxValue)
        {
            return null;
        }

        return (long)unsigned;
    }

    /// <summary>
    /// 将单个 systemctl show 段落归档到结果字典
    /// </summary>
    /// <param name="props">属性键值对字典</param>
    /// <param name="unitFileStates">单元文件自启映射</param>
    /// <param name="target">目标快照字典</param>
    private static void FlushStanza(
        Dictionary<string, string> props,
        IReadOnlyDictionary<string, string> unitFileStates,
        Dictionary<string, RawSystemdUnitSnapshot> target)
    {
        if (props.Count == 0)
        {
            return;
        }

        try
        {
            var unitName = props.GetValueOrDefault("Id", string.Empty);
            if (!IsValidUnitName(unitName))
            {
                return;
            }

            var loadState = props.GetValueOrDefault("LoadState", "loaded");
            var activeState = props.GetValueOrDefault("ActiveState", "inactive");
            var subState = props.GetValueOrDefault("SubState", "dead");
            var description = props.GetValueOrDefault("Description", string.Empty);
            if (string.IsNullOrWhiteSpace(description))
            {
                description = unitName;
            }

            var rawFileState = props.GetValueOrDefault("UnitFileState", string.Empty);
            var unitFileState = !string.IsNullOrWhiteSpace(rawFileState)
                ? rawFileState
                : ResolveUnitFileState(unitName, unitFileStates);

            var mainPid = int.TryParse(
                props.GetValueOrDefault("MainPID"),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var parsedPid)
                ? Math.Max(0, parsedPid)
                : 0;
            var memoryBytes = ParseOptionalCounter(props.GetValueOrDefault("MemoryCurrent"));
            var cpuNs = ParseOptionalCounter(props.GetValueOrDefault("CPUUsageNSec"));
            var activeSince = ParseSystemdTimestampIso(props.GetValueOrDefault("ActiveEnterTimestamp"));

            target[unitName] = new RawSystemdUnitSnapshot(
                unitName,
                description,
                loadState,
                activeState,
                subState,
                unitFileState,
                mainPid,
                memoryBytes,
                cpuNs,
                activeSince);
        }
        finally
        {
            props.Clear();
        }
    }

    /// <summary>
    /// 按单元名或模板单元名回填自启状态
    /// </summary>
    /// <param name="unitName">目标单元名</param>
    /// <param name="unitFileStates">已解析的自启状态字典</param>
    /// <returns>回填的自启状态文本</returns>
    private static string ResolveUnitFileState(
        string unitName,
        IReadOnlyDictionary<string, string> unitFileStates)
    {
        if (unitFileStates.TryGetValue(unitName, out var exact))
        {
            return exact;
        }

        var atIndex = unitName.IndexOf('@');
        if (atIndex > 0)
        {
            var template = unitName[..(atIndex + 1)] + ".service";
            if (unitFileStates.TryGetValue(template, out var templateState))
            {
                return templateState;
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// 对指定活动服务单元批量读取一次最新累计 CPU 纳秒数
    /// </summary>
    /// <param name="unitNames">活动单元名称列表</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>单元名到累计 CPU 纳秒数的映射</returns>
    private static async Task<Dictionary<string, long?>> SampleActiveUnitsCpuNanosecondsAsync(
        IReadOnlyList<string> unitNames,
        CancellationToken ct)
    {
        var map = new Dictionary<string, long?>(unitNames.Count, StringComparer.Ordinal);
        if (unitNames.Count == 0)
        {
            return map;
        }

        var args = new List<string>(unitNames.Count + 3)
        {
            "show",
            "--no-pager",
            "--property=Id,CPUUsageNSec",
        };
        foreach (var unit in unitNames)
        {
            args.Add(unit);
        }

        var showResult = await RunCaptureAsync("systemctl", args, ct).ConfigureAwait(false);
        if (showResult.ExitCode != 0 && string.IsNullOrWhiteSpace(showResult.StdOut))
        {
            foreach (var unit in unitNames)
            {
                var cgroupNs = SystemdCpuSampler.TryReadCgroupCpuUsageNanoseconds(unit);
                if (cgroupNs.HasValue)
                {
                    map[unit] = cgroupNs.Value;
                }
            }

            return map;
        }

        string? currentId = null;
        long? currentCpu = null;
        foreach (var rawLine in showResult.StdOut.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line))
            {
                if (!string.IsNullOrEmpty(currentId))
                {
                    map[currentId] = currentCpu ?? SystemdCpuSampler.TryReadCgroupCpuUsageNanoseconds(currentId);
                }

                currentId = null;
                currentCpu = null;
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim();
            if (string.Equals(key, "Id", StringComparison.Ordinal))
            {
                if (!string.IsNullOrEmpty(currentId))
                {
                    map[currentId] = currentCpu ?? SystemdCpuSampler.TryReadCgroupCpuUsageNanoseconds(currentId);
                }

                currentId = val;
                currentCpu = null;
            }
            else if (string.Equals(key, "CPUUsageNSec", StringComparison.Ordinal))
            {
                currentCpu = ParseOptionalCounter(val);
            }
        }

        if (!string.IsNullOrEmpty(currentId))
        {
            map[currentId] = currentCpu ?? SystemdCpuSampler.TryReadCgroupCpuUsageNanoseconds(currentId);
        }

        return map;
    }

    /// <summary>
    /// 尝试从 cgroup v2 memory.current 读取系统服务切片实时内存占用
    /// </summary>
    /// <param name="unitName">目标单元名</param>
    /// <returns>字节数或 null</returns>
    private static long? TryReadCgroupMemoryBytes(string unitName)
    {
        if (!OperatingSystem.IsLinux() || !IsValidUnitName(unitName))
        {
            return null;
        }

        var path = Path.Combine("/sys/fs/cgroup/system.slice", unitName.Trim(), "memory.current");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var text = File.ReadAllText(path).Trim();
            return ParseOptionalCounter(text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 尝试从 /proc 进程 statm 读取主进程常驻内存作为兜底估算
    /// </summary>
    /// <param name="pid">主进程 PID</param>
    /// <returns>RSS 字节数或 null</returns>
    private static long? TryReadProcRssBytes(int pid)
    {
        if (!OperatingSystem.IsLinux() || pid <= 0)
        {
            return null;
        }

        var statmPath = $"/proc/{pid}/statm";
        if (!File.Exists(statmPath))
        {
            return null;
        }

        try
        {
            var parts = File.ReadAllText(statmPath).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2
                && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var residentPages)
                && residentPages >= 0)
            {
                return residentPages * Environment.SystemPageSize;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return null;
    }

    /// <summary>
    /// 判断服务宏观状态是否处于运行或重载活动态
    /// </summary>
    /// <param name="activeState">ActiveState 字符串</param>
    /// <returns>活动状态返回 true</returns>
    private static bool IsActiveServiceState(string activeState) =>
        string.Equals(activeState, "active", StringComparison.OrdinalIgnoreCase)
        || string.Equals(activeState, "reloading", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 判断服务状态是否命中请求的筛选条件
    /// </summary>
    /// <param name="activeState">单元宏观状态</param>
    /// <param name="filter">筛选词</param>
    /// <returns>匹配时返回 true</returns>
    private static bool MatchesState(string activeState, string filter) =>
        filter.ToLowerInvariant() switch
        {
            "running" => IsActiveServiceState(activeState),
            "failed" => string.Equals(activeState, "failed", StringComparison.OrdinalIgnoreCase),
            "inactive" => !IsActiveServiceState(activeState) && !string.Equals(activeState, "failed", StringComparison.OrdinalIgnoreCase),
            _ => string.Equals(activeState, filter, StringComparison.OrdinalIgnoreCase),
        };

    /// <summary>
    /// 解析 systemd 时间戳并转换为 UTC ISO8601 文本
    /// </summary>
    /// <param name="raw">原始时间戳文本</param>
    /// <returns>UTC ISO8601 字符串或 null</returns>
    private static string? ParseSystemdTimestampIso(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw is "0" or "n/a")
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var direct))
        {
            return direct.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        }

        var firstSpace = trimmed.IndexOf(' ');
        if (firstSpace is 3 or 4)
        {
            var withoutWeekday = trimmed[(firstSpace + 1)..].Trim();
            if (withoutWeekday.EndsWith(" UTC", StringComparison.OrdinalIgnoreCase))
            {
                var core = withoutWeekday[..^4].Trim();
                if (DateTimeOffset.TryParse(core, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var utcParsed))
                {
                    return utcParsed.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
                }
            }

            if (DateTimeOffset.TryParse(withoutWeekday, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var localParsed))
            {
                return localParsed.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    /// <summary>
    /// 规范化空白属性文本为 null
    /// </summary>
    /// <param name="value">原始属性文本</param>
    /// <returns>去空白文本或 null</returns>
    private static string? NormalizeNullable(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// 使用参数数组与 UTF8 区域设置运行外部命令并并发排空输出管道
    /// </summary>
    /// <param name="file">可执行文件名</param>
    /// <param name="args">独立参数列表</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>退出码与标准输出文本</returns>
    private static async Task<(int ExitCode, string StdOut)> RunCaptureAsync(
        string file,
        IReadOnlyList<string> args,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        info.Environment["LC_ALL"] = "C.UTF-8";
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var process = new Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            return (127, string.Empty);
        }

        process.StandardInput.Close();
        using var stdout = new MemoryStream();
        var outTask = DrainAsync(process.StandardOutput.BaseStream, stdout, timeout.Token);
        var errTask = DrainAsync(process.StandardError.BaseStream, null, timeout.Token);

        try
        {
            await Task.WhenAll(outTask, errTask, process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            ct.ThrowIfCancellationRequested();
            return (124, Encoding.UTF8.GetString(stdout.ToArray()));
        }

        return (process.ExitCode, Encoding.UTF8.GetString(stdout.ToArray()));
    }

    /// <summary>
    /// 有界排空子进程输出流以防止管道写满阻塞
    /// </summary>
    /// <param name="stream">子进程输出流</param>
    /// <param name="target">可选内存缓冲目标</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步排空任务</returns>
    private static async Task DrainAsync(Stream stream, MemoryStream? target, CancellationToken ct)
    {
        var buffer = new byte[16384];
        int count;
        while ((count = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (target is not null && target.Length < MaxOutputBytes)
            {
                var keep = Math.Min(count, MaxOutputBytes - (int)target.Length);
                target.Write(buffer, 0, keep);
            }
        }
    }

    /// <summary>
    /// 表示批量 systemctl show 解析后的单个服务原始属性快照
    /// </summary>
    /// <param name="UnitName">服务单元名称</param>
    /// <param name="Description">服务描述</param>
    /// <param name="LoadState">加载状态</param>
    /// <param name="ActiveState">宏观运行状态</param>
    /// <param name="SubState">细分状态</param>
    /// <param name="UnitFileState">开机自启配置状态</param>
    /// <param name="MainPid">当前主进程 PID</param>
    /// <param name="MemoryCurrentBytes">当前内存占用字节数</param>
    /// <param name="CpuUsageNanoseconds">累计 CPU 纳秒数</param>
    /// <param name="ActiveSince">进入活跃状态的 UTC ISO8601 时间戳</param>
    public readonly record struct RawSystemdUnitSnapshot(
        string UnitName,
        string Description,
        string LoadState,
        string ActiveState,
        string SubState,
        string UnitFileState,
        int MainPid,
        long? MemoryCurrentBytes,
        long? CpuUsageNanoseconds,
        string? ActiveSince);
}
