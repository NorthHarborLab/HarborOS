using System.Globalization;
using System.Text.Json;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 提供资源监控和进程控制接口
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册宿主机资源路由
    /// </summary>
    /// <param name="routes">路由组</param>
    /// <param name="invoke">请求处理器</param>
    internal static void MapHostResources(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/host/monitor/snapshot", invoke(api =>
            api.WithAccess("mistyberry-resources", () => api.HostResult(api.MonitorSnapshot))));
        routes.MapGet("/system/host/monitor/history", invoke(api =>
            api.WithAccess("mistyberry-resources", () => Task.FromResult(api.MonitorHistory()))));
        routes.MapGet("/system/host/monitor/processes/{pid:int}", invoke(api =>
            api.WithAccess("mistyberry-resources", () => api.HostResult(api.MonitorDetail))));
        routes.MapPost("/system/host/monitor/processes/{pid:int}/priority", invoke(api =>
            api.WithAccess("mistyberry-resources", () => api.HostResult(api.MonitorPriority), "host.process.priority")));
        routes.MapGet("/system/host/resources", invoke(api =>
            api.WithAccess("mistyberry-resources", () => api.GetHostResources())));
        routes.MapPost("/system/host/processes/{pid:int}/signal", invoke(api =>
            api.WithSudoAccess("mistyberry-resources", async () => await api.SignalHostProcess(api.HostPid,
                await api.Read(KernelJsonContext.Default.ProcessSignalInput)), "host.process.signal")));
    }

    /// <summary>
    /// 从当前路由读取进程号
    /// </summary>
    private int HostPid => int.TryParse(context.Request.RouteValues["pid"] as string, out var pid) ? pid : 0;

    /// <summary>
    /// 生成实时资源响应
    /// </summary>
    /// <returns>资源快照</returns>
    private Task<IResult> GetHostResources() => HostResult(() => Task.FromResult(
        Results.Json(LinuxProcSampler.Sample(), KernelJsonContext.Default.HostResourcesSnapshotDto)));

    /// <summary>
    /// 校验目标进程并通过守护进程或本地身份发送信号
    /// </summary>
    /// <param name="pid">目标进程号</param>
    /// <param name="input">待发送信号</param>
    /// <returns>命令执行响应</returns>
    private Task<IResult> SignalHostProcess(int pid, ProcessSignalInput input) => HostResult(async () =>
    {
        var target = AuditTarget = pid.ToString(CultureInfo.InvariantCulture);
        if (pid <= 2 || pid == Environment.ProcessId)
        {
            return Error(403, "protected_pid");
        }
        if (input.Signal is not ("SIGTERM" or "SIGKILL"))
        {
            return Error();
        }

        var json = HostBridgeJsonContext.Default;
        HostActionResultPayload result;
        if (HostBridge.IsSocketPresent)
        {
            result = await HostBridge.InvokeAsync("host.process.signal",
                JsonSerializer.Serialize(new HostProcessSignalPayload(pid, input.Signal), json.HostProcessSignalPayload),
                json.HostActionResultPayload, Ct);
        }
        else
        {
            if (!SameHostUid(target))
            {
                return Error(400, "host_command_failed");
            }
            result = (await HostCommandRunner.RunAsync("/bin/kill", [input.Signal == "SIGKILL" ? "-KILL" : "-TERM", target], Ct))
                with { Action = input.Signal, Target = target };
        }
        return result.Ok ? Results.Json(result, KernelJsonContext.Default.HostActionResultPayload) :
            Error(400, "host_command_failed");
    });

    /// <summary>
    /// 限制本地信号回退仅访问同一有效用户的进程
    /// </summary>
    /// <param name="pid">已校验的十进制进程号</param>
    /// <returns>有效用户是否一致</returns>
    private static bool SameHostUid(string pid)
    {
        try
        {
            var uid = File.ReadLines($"/proc/{pid}/status")
                .FirstOrDefault(line => line.StartsWith("Uid:", StringComparison.Ordinal));
            var fields = uid?.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            return fields is { Length: >= 3 } && uint.TryParse(fields[2], out var effective) &&
                effective == LinuxPeerCredentials.GetCurrentEffectiveUid();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 在所有请求之间共享进程采样基线
    /// </summary>
    private HostResourceMonitor MonitorService => context.RequestServices.GetRequiredService<HostResourceMonitor>();

    /// <summary>
    /// 获取宿主机轻量硬件历史环形缓冲区服务
    /// </summary>
    private HostMonitorHistoryRing MonitorHistoryRing => context.RequestServices.GetRequiredService<HostMonitorHistoryRing>();

    /// <summary>
    /// 返回指定时间窗内的宿主机硬件历史采样序列
    /// </summary>
    /// <returns>包含 1 秒级历史曲线点的 JSON 响应</returns>
    private IResult MonitorHistory()
    {
        int? seconds = int.TryParse(Query("seconds"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
        return Results.Json(
            MonitorHistoryRing.GetHistory(seconds),
            KernelJsonContext.Default.HostMonitorHistoryResponseDto);
    }

    /// <summary>
    /// 返回筛选后的主机资源快照
    /// </summary>
    /// <returns>接口响应</returns>
    private async Task<IResult> MonitorSnapshot()
    {
        var query = new HostMonitorSnapshotQuery(Query("search"), Query("user"), Query("state"), Query("sortBy"),
            Query("sortOrder"), Number("limit", 300, 2000), Environment.ProcessId, Flag("summaryOnly"));
        var json = HostBridgeJsonContext.Default;
        var connected = HostBridge.IsSocketPresent;
        HostResourceSnapshot? snapshot = null;
        if (connected)
        {
            try
            {
                snapshot = await Bridge("host.monitor.snapshot", query, json.HostMonitorSnapshotQuery, json.HostResourceSnapshot);
            }
            catch (Exception ex) when (!Ct.IsCancellationRequested && ex is System.Net.Sockets.SocketException or
                IOException or HostBridgeException { StatusCode: >= 500 } or OperationCanceledException)
            {
                connected = false;
            }
        }
        snapshot ??= await MonitorService.GetSnapshotAsync(query, false, Ct);
        var node = JsonSerializer.SerializeToNode(snapshot, json.HostResourceSnapshot)!.AsObject();
        node["allowSudo"] = User.Profile.AllowSudo;
        node["sudoElevated"] = Elevated;
        node["hostAgentConnected"] = connected;
        node["canManage"] = true;
        return Json(node);
    }

    /// <summary>
    /// 查询单个进程的信息
    /// </summary>
    /// <returns>接口响应</returns>
    private async Task<IResult> MonitorDetail()
    {
        var json = HostBridgeJsonContext.Default;
        var detail = HostBridge.IsSocketPresent ? await Bridge("host.monitor.process-detail",
            new HostProcessDetailQuery(HostPid, Environment.ProcessId), json.HostProcessDetailQuery, json.HostProcessDetail)
            : await MonitorService.GetProcessDetailAsync(HostPid, Environment.ProcessId, Ct);
        return detail == null ? Error(404, "monitor_process_not_found") : Results.Json(detail, json.HostProcessDetail);
    }

    /// <summary>
    /// 由监控器在修改前核对进程归属和原调度值
    /// </summary>
    /// <returns>接口响应</returns>
    private async Task<IResult> MonitorPriority()
    {
        var json = HostBridgeJsonContext.Default;
        var input = await Read(KernelJsonContext.Default.JsonObject);
        if (!int.TryParse(input["nice"]?.ToString(), out var nice))
        {
            return Error();
        }
        var request = new HostProcessPriorityPayload(HostPid, nice, ActorUid, Elevated, Environment.ProcessId);
        var result = HostBridge.IsSocketPresent ? await Bridge("host.monitor.set-priority", request,
            json.HostProcessPriorityPayload, json.HostProcessPriorityResult)
            : await MonitorService.SetProcessPriorityAsync(HostPid, nice, ActorUid, Elevated, Environment.ProcessId, Ct);
        return Results.Json(result, json.HostProcessPriorityResult);
    }
}
