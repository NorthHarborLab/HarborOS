using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Harbor.HostBridge;
using static Harbor.HostAgent.HostCommandRunner;

namespace Harbor.HostAgent;

/// <summary>
/// 按固定操作清单校验和执行已授权请求
/// </summary>
/// <param name="request">待处理请求</param>
internal sealed class HostOpsDispatcher(HostRpcRequest request)
{
    /// <summary>
    /// 使用源生成契约分发宿主机请求
    /// </summary>
    /// <param name="request">请求信封</param>
    /// <param name="ct">取消信号</param>
    /// <returns>请求对应的响应</returns>
    internal static Task<HostRpcResponse> DispatchAsync(HostRpcRequest request, CancellationToken ct) =>
        new HostOpsDispatcher(request).ExecuteAsync(ct);

    /// <summary>
    /// 执行单次请求
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>执行响应</returns>
    private async Task<HostRpcResponse> ExecuteAsync(CancellationToken ct)
    {
        var json = HostBridgeJsonContext.Default;
        var invalid = new HostRpcResponse(request.RequestId, false, 400, "validation_failed");
        try
        {
            switch (request.Operation)
            {
                case "host.process.signal":
                    var signal = Read(json.HostProcessSignalPayload);
                    if (signal.Pid <= 2 || signal.Pid == Environment.ProcessId)
                    {
                        return new(request.RequestId, false, 403, "protected_pid");
                    }
                    if (signal.Signal is not ("SIGKILL" or "SIGTERM"))
                    {
                        return invalid;
                    }
                    var pid = signal.Pid.ToString(CultureInfo.InvariantCulture);
                    return Action(await RunAsync("/bin/kill", [signal.Signal == "SIGKILL" ? "-KILL" : "-TERM", pid], ct),
                        pid, signal.Signal);
                case "host.services.list":
                    return Reply(await ServicesAsync(Read(json.HostServiceQueryPayload), ct), json.HostServiceEntryArray);
                case "host.services.logs":
                    var logs = Read(json.HostServiceLogsPayload);
                    return ValidUnit(logs.Unit) ? Reply(await LogsAsync(logs, ct), json.StringArray) : invalid;
                case "host.services.action":
                    var service = Read(json.HostServiceActionPayload);
                    if (!ValidUnit(service.Unit) || service.Action is not ("start" or "stop" or "restart" or "enable" or "disable"))
                    {
                        return invalid;
                    }
                    return Action(await RunAsync("systemctl", [service.Action, service.Unit], ct), service.Unit, service.Action);
                case "host.apt.packages":
                    return Reply(await PackagesAsync(Read(json.HostAptQueryPayload), ct), json.HostAptPackageEntryArray);
                case "host.apt.sources":
                    return Reply(Sources(), json.HostAptSourceEntryArray);
                case "host.apt.action":
                    var apt = Read(json.HostAptActionPayload);
                    if (!ValidApt(apt))
                    {
                        return invalid;
                    }
                    string[] args = apt.Action switch
                    {
                        "update" => ["-q", "update"],
                        "upgrade" => ["-y", "-q", "-o", "Dpkg::Options::=--force-confdef", "-o",
                            "Dpkg::Options::=--force-confold", "upgrade"],
                        "install" => ["-y", "-q", "--no-install-recommends", "install", apt.PackageName!],
                        "remove" => ["-y", "-q", "remove", apt.PackageName!],
                        _ => throw new JsonException()
                    };
                    return Action(await RunAsync("apt-get", args, ct, 120), apt.PackageName ?? "", apt.Action);
                case "host.logs.query":
                    var journal = Read(json.HostJournalQueryPayload);
                    return ValidJournal(journal) ? Reply(await JournalAsync(journal, ct), json.HostJournalEntryArray) : invalid;
                case "host.logs.vacuum":
                    var size = Read(json.HostJournalVacuumPayload).MaxSizeMb;
                    if (size is < 16 or > 10240)
                    {
                        return invalid;
                    }
                    var target = size.ToString(CultureInfo.InvariantCulture) + "M";
                    return Action(await RunAsync("journalctl", ["--vacuum-size=" + target], ct), target, "vacuum");
                case "host.toolchain.inspect":
                    return Reply(await InspectAsync(ct), json.HostToolchainEntryArray);
                default:
                    return new(request.RequestId, false, 404, "host_operation_unknown");
            }
        }
        catch (JsonException)
        {
            return invalid;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return new(request.RequestId, false, 502, "host_command_failed");
        }
    }

    /// <summary>
    /// 解码操作参数
    /// </summary>
    /// <typeparam name="T">参数类型</typeparam>
    /// <param name="type">参数元数据</param>
    /// <returns>强类型参数</returns>
    private T Read<T>(JsonTypeInfo<T> type) where T : class =>
        JsonSerializer.Deserialize(request.PayloadJson ?? "{}", type) ?? throw new JsonException();

    /// <summary>
    /// 包装命令执行结果
    /// </summary>
    /// <param name="result">执行结果</param>
    /// <param name="target">目标对象</param>
    /// <param name="action">动作名称</param>
    /// <returns>响应信封</returns>
    private HostRpcResponse Action(HostActionResultPayload result, string target, string action) =>
        Reply(result with { Target = target, Action = action }, HostBridgeJsonContext.Default.HostActionResultPayload);

    /// <summary>
    /// 序列化响应载荷
    /// </summary>
    /// <typeparam name="T">响应类型</typeparam>
    /// <param name="value">响应值</param>
    /// <param name="type">响应元数据</param>
    /// <returns>响应信封</returns>
    private HostRpcResponse Reply<T>(T value, JsonTypeInfo<T> type) =>
        new(request.RequestId, true, 200, ResultJson: JsonSerializer.Serialize(value, type));
}
