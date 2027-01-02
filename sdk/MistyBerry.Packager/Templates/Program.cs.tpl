using System.Net.WebSockets;
using System.Text.Json.Serialization;
using MistyBerry.AppSdk;

namespace MistyBerry.Sample;

/// <summary>
/// 描述示例应用后端返回给前端桌面的运行状态快照
/// </summary>
/// <param name="AppId">应用标识</param>
/// <param name="Version">应用版本</param>
/// <param name="Caller">当前已认证调用方用户名</param>
/// <param name="IsKernelHosted">是否处于内核托管模式</param>
internal sealed record SampleStatusDto(
    string AppId,
    string Version,
    string Caller,
    bool IsKernelHosted);

/// <summary>
/// 为示例应用后端提供零反射 Native AOT JSON 源生成上下文
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SampleStatusDto))]
internal sealed partial class SampleJsonContext : JsonSerializerContext
{
}

/// <summary>
/// 独立全栈软件的零反射 Native AOT 后端宿主入口
/// </summary>
internal static class Program
{
    /// <summary>
    /// 启动网关认证管线及状态查询, SSE 计数与 WebSocket 回显示例
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <returns>异步宿主运行任务</returns>
    public static async Task Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(SampleJsonContext.Default);

        var app = builder.Build();
        app.UseMistyBerryGateway();

        app.MapGet("/status", (RequestDelegate)(async context =>
        {
            var caller = context.GetMistyBerryCaller();
            var sdk = context.RequestServices.GetRequiredService<IMistyBerryKernelSdkClient>();
            var runtime = context.RequestServices.GetRequiredService<MistyBerryAppRuntime>();
            var sdkContext = await sdk.GetContextAsync(context.RequestAborted);
            var status = new SampleStatusDto(
                sdkContext.AppId,
                sdkContext.Version,
                caller.Username,
                runtime.IsKernelHosted);
            await Results.Json(status, SampleJsonContext.Default.SampleStatusDto).ExecuteAsync(context);
        }));

        app.MapGet("/events", async (HttpContext context) =>
        {
            context.Response.ContentType = "text/event-stream";
            var ct = context.RequestAborted;
            for (var i = 1; i <= 5; i++)
            {
                await context.Response.WriteAsync($"data: {i}\n\n", ct);
                await context.Response.Body.FlushAsync(ct);
                await Task.Delay(1000, ct);
            }
        });

        app.MapGet("/ws", async (HttpContext context) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using (var socket = await context.WebSockets.AcceptWebSocketAsync())
            {
                var buffer = new byte[4096];
                var ct = context.RequestAborted;
                while (socket.State == WebSocketState.Open)
                {
                    var frame = await socket.ReceiveAsync(buffer.AsMemory(), ct);
                    if (frame.MessageType == WebSocketMessageType.Close)
                    {
                        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
                        break;
                    }

                    await socket.SendAsync(buffer.AsMemory(0, frame.Count), frame.MessageType, frame.EndOfMessage, ct);
                }
            }
        });

        await app.RunAsync();
    }
}
