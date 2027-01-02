using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 统一处理宿主机调用的身份与请求参数
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 当前已核验的提权状态
    /// </summary>
    private bool Elevated => User.Profile.AllowSudo && User.Until > Now;

    /// <summary>
    /// 由服务端确定操作账号
    /// </summary>
    private int ActorUid => checked((int)(User.Profile.LinuxUid ?? LinuxPeerCredentials.GetCurrentEffectiveUid()));

    /// <summary>
    /// 获取账号工作根目录
    /// </summary>
    private string AccountHome => Path.TrimEndingDirectorySeparator(Path.GetFullPath(
        Path.IsPathFullyQualified(User.Profile.HomeDirectory ?? "") ? User.Profile.HomeDirectory! : options.WorkspaceDirectory));

    /// <summary>
    /// 读取可选查询参数
    /// </summary>
    /// <param name="key">查询参数名称</param>
    /// <returns>处理结果</returns>
    private string? Query(string key) => context.Request.Query[key].FirstOrDefault();

    /// <summary>
    /// 读取分页参数
    /// </summary>
    /// <param name="key">查询参数名称</param>
    /// <param name="fallback">缺省值</param>
    /// <param name="max">最大值</param>
    /// <returns>处理结果</returns>
    private int Number(string key, int fallback = 1, int max = 1000000) =>
        int.TryParse(Query(key), out var value) ? Math.Clamp(value, 1, max) : fallback;

    /// <summary>
    /// 读取布尔开关
    /// </summary>
    /// <param name="key">查询参数名称</param>
    /// <returns>处理结果</returns>
    private bool Flag(string key) => bool.TryParse(Query(key), out var value) && value;

    /// <summary>
    /// 使用源生成上下文返回扩展字段
    /// </summary>
    /// <param name="value">响应内容</param>
    /// <returns>接口响应</returns>
    private static IResult Json(JsonObject value) => Results.Json(value, KernelJsonContext.Default.JsonObject);

    /// <summary>
    /// 使用桥接契约传送受控请求
    /// </summary>
    /// <typeparam name="TIn">泛型数据类型</typeparam>
    /// <typeparam name="TOut">泛型数据类型</typeparam>
    /// <param name="op">代理操作名称</param>
    /// <param name="payload">请求载荷</param>
    /// <param name="input">输入契约元数据</param>
    /// <param name="output">响应契约元数据</param>
    /// <returns>处理结果</returns>
    private Task<TOut> Bridge<TIn, TOut>(string op, TIn payload, JsonTypeInfo<TIn> input, JsonTypeInfo<TOut> output)
        where TOut : class => HostBridge.InvokeAsync(op, JsonSerializer.Serialize(payload, input), output, Ct);

    /// <summary>
    /// 注册桌面设备快捷操作
    /// </summary>
    /// <param name="routes">接口组</param>
    /// <param name="invoke">请求处理器工厂</param>
    private static void MapDesktopDevices(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        foreach (var device in new[] { "audio", "wifi" })
        {
            routes.MapMethods("/host/desktop/" + device, ["GET", "POST"], invoke(api =>
                api.WithAccess(null, () => api.HostResult(() => api.DesktopDevice(device)))));
        }
    }

    /// <summary>
    /// 读取或修改桌面设备状态
    /// </summary>
    /// <param name="device">桌面设备类型</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> DesktopDevice(string device)
    {
        var json = HostBridgeJsonContext.Default;
        var post = HttpMethods.IsPost(context.Request.Method);
        if (device == "audio")
        {
            var audio = post ? await Read(json.HostAudioPayload) : new HostAudioPayload();
            return Results.Json(await Bridge("host.desktop.audio", audio with { Uid = ActorUid },
                json.HostAudioPayload, json.HostAudioState), json.HostAudioState);
        }
        var wifi = post ? await Read(json.HostWifiRequest) : new HostWifiRequest(Flag("scan") ? "scan" : "status");
        var node = JsonSerializer.SerializeToNode(wifi, json.HostWifiRequest)!;
        node["uid"] = ActorUid;
        return Results.Json(await HostBridge.InvokeAsync("host.desktop.wifi", node.ToJsonString(),
            json.HostWifiState, Ct), json.HostWifiState);
    }

    /// <summary>
    /// 检查内置代理与系统代理的安装和运行状态
    /// </summary>
    /// <returns>接口响应</returns>
    private async Task<IResult> GatewayStatus()
    {
        var status = new JsonObject
        {
            ["hostAgentConnected"] = HostBridge.IsSocketPresent, ["builtinInstalled"] = true,
            ["builtinVersion"] = KernelApplication.KernelVersion, ["builtinActive"] = false
        };
        foreach (var name in new[] { "caddy", "nginx" })
        {
            var binary = new[] { "/usr/bin", "/usr/sbin", "/usr/local/bin", "/usr/local/sbin" }
                .Select(dir => Path.Combine(dir, name)).FirstOrDefault(File.Exists);
            status[name + "Installed"] = binary != null;
            status[name + "Version"] = binary == null ? "" : (await HostCommandRunner.RunAsync(binary,
                [name == "nginx" ? "-v" : "version"], Ct, 2)).Output.Trim();
            status[name + "Active"] = binary != null && File.Exists("/usr/bin/systemctl") &&
                (await HostCommandRunner.RunAsync("/usr/bin/systemctl", ["is-active", name], Ct, 2)).Ok;
        }
        return Json(status);
    }
}
