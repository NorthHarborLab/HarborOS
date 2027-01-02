using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 为编辑器终端提供受控的宿主机伪终端通道
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 在当前进程内绑定终端与账号
    /// </summary>
    private static readonly ConcurrentDictionary<string, string> Terminals = new();

    /// <summary>
    /// 代理终端生命周期与偏移读取
    /// </summary>
    /// <param name="operation">终端操作</param>
    /// <param name="input">工作区或终端标识及参数</param>
    /// <returns>终端标识或增量输出</returns>
    public async Task<JsonObject> Terminal(string operation, JsonObject input)
    {
        var cols = Math.Clamp(input.Num("cols", 100), 10, 500);
        var rows = Math.Clamp(input.Num("rows", 30), 2, 250);
        if (operation == "open")
        {
            var w = await Resolve(input.Need("workspaceId"));
            Check(input.Str("expectedRoot", w.RootPath) == w.RootPath);
            var opened = await sdk.OpenHostPtyAsync(new("/bin/bash", ["-i"], w.RootPath, cols, rows, true), ct);
            Terminals[opened.SessionId] = owner;
            return new JsonObject { ["sessionId"] = opened.SessionId };
        }
        var id = input.Need("sessionId");
        if (!Terminals.TryGetValue(id, out var account) || owner != account)
        {
            throw new KeyNotFoundException();
        }
        switch (operation)
        {
            case "input":
                await sdk.WriteHostPtyInputAsync(id, input.Str("data"), ct);
                break;
            case "resize":
                await sdk.ResizeHostPtyAsync(id, cols, rows, ct);
                break;
            case "read":
                var part = await sdk.ReadHostPtyOutputAsync(id, long.Parse(input.Str("afterOffset", "0")), ct);
                return new JsonObject { ["data"] = part.Data, ["nextOffset"] = part.NextOffset, ["exited"] = part.Exited, ["exitCode"] = part.ExitCode };
            case "close":
                await sdk.CloseHostPtyAsync(id, CancellationToken.None);
                Terminals.TryRemove(id, out _);
                break;
            default:
                throw new NotSupportedException();
        }
        return new JsonObject { ["ok"] = true };
    }

    /// <summary>
    /// 使用单发送循环桥接编辑器终端帧并在断开时清理
    /// </summary>
    /// <param name="ctx">已通过票据校验的连接</param>
    /// <param name="workspaceId">工作区标识</param>
    /// <returns>连接结束任务</returns>
    public async Task Connect(HttpContext ctx, string workspaceId)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            throw new ArgumentException();
        }
        var input = new JsonObject { ["workspaceId"] = workspaceId };
        foreach (var pair in ctx.Request.Query)
        {
            if (pair.Key is "cols" or "rows" or "expectedRoot")
            {
                input[pair.Key] = pair.Value.ToString();
            }
        }
        var opened = await Terminal("open", input);
        var id = opened.Need("sessionId");
        try
        {
            using (var socket = await ctx.WebSockets.AcceptWebSocketAsync())
            {
                Task Send(JsonObject frame) => socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(Encode(frame))), WebSocketMessageType.Text, true, ct);
                await Send(new JsonObject { ["type"] = "ready" });
                long offset = 0;
                var buffer = new ArraySegment<byte>(new byte[262144]);
                var receive = socket.ReceiveAsync(buffer, ct);
                while (socket.State == WebSocketState.Open)
                {
                    if (receive.IsCompleted)
                    {
                        var frame = await receive;
                        if (frame.MessageType == WebSocketMessageType.Close)
                        {
                            break;
                        }
                        var length = frame.Count;
                        while (!frame.EndOfMessage && length < buffer.Count)
                        {
                            frame = await socket.ReceiveAsync(buffer.Slice(length), ct);
                            length += frame.Count;
                        }
                        if (!frame.EndOfMessage || frame.MessageType != WebSocketMessageType.Text)
                        {
                            break;
                        }
                        var command = Decode(Encoding.UTF8.GetString(buffer.Array!, 0, length));
                        command["sessionId"] = id;
                        if (command.Str("type") == "ping")
                        {
                            await Send(new JsonObject { ["type"] = "pong" });
                        }
                        else if (command.Str("type") is "resize" or "input")
                        {
                            await Terminal(command.Str("type"), command);
                        }
                        receive = socket.ReceiveAsync(buffer, ct);
                    }
                    var part = await sdk.ReadHostPtyOutputAsync(id, offset, ct);
                    offset = part.NextOffset;
                    if (part.Data.Length > 0)
                    {
                        await Send(new JsonObject { ["type"] = "output", ["data"] = part.Data });
                    }
                    if (part.Exited)
                    {
                        await Send(new JsonObject { ["type"] = "exit", ["exitCode"] = part.ExitCode });
                        break;
                    }
                    await Task.WhenAny(receive, Task.Delay(65, ct));
                }
            }
        }
        finally
        {
            await Terminal("close", opened);
        }
    }
}
