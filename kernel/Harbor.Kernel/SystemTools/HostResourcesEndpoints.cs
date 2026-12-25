using System.Globalization;
using System.Text.Json;
using Harbor.HostBridge;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.SystemTools;

namespace Harbor.Kernel.Core;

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
        routes.MapGet("/system/host/resources", invoke(api =>
            api.WithAccess("harbor-resources", () => api.GetHostResources())));
        routes.MapPost("/system/host/processes/{pid:int}/signal", invoke(api =>
            api.WithSudoAccess("harbor-resources", async () => await api.SignalHostProcess(api.HostPid,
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
}
