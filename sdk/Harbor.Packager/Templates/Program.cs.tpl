using System.Net.WebSockets;
using Harbor.AppSdk;

namespace Harbor.Sample;

/// <summary>
/// 独立软件的 Unix 域套接字后端入口
/// </summary>
internal static class Program
{
    /// <summary>
    /// 启动状态查询, SSE 计数与 WebSocket 回显示例
    /// </summary>
    /// <param name="args">启动参数</param>
    /// <returns>服务运行任务</returns>
    public static async Task Main(string[] args)
    {
        var builder = HarborAppHost.CreateSlimSocketBuilder(args);
        var hosted = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(HarborAppHost.EnvInstanceToken));
        if (hosted)
        {
            builder.Services.AddSingleton(_ => HarborKernelSdkClient.CreateFromEnvironment());
        }

        var app = builder.Build();
        if (hosted)
        {
            app.Use(async (context, next) =>
            {
                try
                {
                    context.Features.Set(HarborAppHost.RequireCaller(context));
                }
                catch (UnauthorizedAccessException)
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }

                await next(context);
            });
        }

        app.UseWebSockets();
        app.MapGet("/status", async (HttpContext context) =>
        {
            var sdk = context.RequestServices.GetService<HarborKernelSdkClient>();
            var status = "__APP_ID__ (dev)";
            if (sdk is not null)
            {
                var runtime = await sdk.GetContextAsync(context.RequestAborted);
                status = $"{runtime.AppId} v{runtime.Version}";
            }

            await context.Response.WriteAsync(status, context.RequestAborted);
        });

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
