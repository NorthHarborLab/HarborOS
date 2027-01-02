using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.Browser.Server;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 通过真实 Unix 套接字检查生产管道客户端的画面流命令顺序
/// </summary>
public sealed class CdpViewportTests
{
    /// <summary>
    /// 检查同尺寸重连, 拖动按键掩码和缩放及切换标签时的画面流切换顺序
    /// </summary>
    /// <returns>客户端操作与命令序列断言任务</returns>
    [Fact]
    public async Task ReconnectingResizingAndSwitchingNeverStartTwoScreencasts()
    {
        var root = Directory.CreateTempSubdirectory("hb-cdp-");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            var path = Path.Combine(root.FullName, "cdp.sock");
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen(1);
            var recording = RecordCommandsAsync(listener, ct);
            await using (var client = new CdpPipeClient(path))
            {
                await client.InitializeAsync(1280, 720, "about:blank", _ => { }, () => { }, ct);
                await client.SetViewportAsync(1280, 720, ct);
                await client.DispatchMouseAsync("mousePressed", 5, 10, "left", 1, 0, 0, 0, ct);
                await client.DispatchMouseAsync("mouseMoved", 8, 10, "left", 0, 0, 0, 0, ct);
                await client.DispatchMouseAsync("mouseReleased", 8, 10, "left", 1, 0, 0, 0, ct);
                await client.SetViewportAsync(960, 540, ct);
                await client.SetViewportAsync(960, 540, ct);
                await client.CreateTabAsync("about:blank", ct);
                await client.SwitchTabAsync("first", ct);
            }

            Assert.Equal(new[]
            {
                "Page.startScreencast:first:1280", "mousePressed:1", "mouseMoved:1", "mouseReleased:0",
                "Page.stopScreencast:first:",
                "Page.startScreencast:first:960", "Page.stopScreencast:first:",
                "Page.startScreencast:second:960", "Page.stopScreencast:second:",
                "Page.startScreencast:first:960",
            }, await recording);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>
    /// 响应以空字节分隔的串行测试命令, 记录鼠标按键掩码和各标签页的启停顺序及推流宽度
    /// </summary>
    /// <param name="listener">仅供本次测试使用的本地监听器</param>
    /// <param name="ct">限制连接和读写时长的测试令牌</param>
    /// <returns>按到达顺序记录的画面流命令</returns>
    private static async Task<List<string>> RecordCommandsAsync(Socket listener, CancellationToken ct)
    {
        using var connection = await listener.AcceptAsync(ct);
        await using var stream = new NetworkStream(connection);
        var commands = new List<string>();
        var buffer = new byte[4096];
        var size = 0;
        while (await stream.ReadAsync(buffer.AsMemory(size, 1), ct) != 0)
        {
            if (buffer[size] != 0)
            {
                size++;
                continue;
            }

            var command = JsonNode.Parse(buffer.AsSpan(0, size))!;
            size = 0;
            var method = command["method"]!.GetValue<string>();
            var parameters = command["params"]!;
            var result = method switch
            {
                "Target.getTargets" => new JsonObject
                {
                    ["targetInfos"] = new JsonArray(new JsonObject { ["type"] = "page", ["targetId"] = "first" }),
                },
                "Target.createTarget" => new JsonObject { ["targetId"] = "second" },
                "Target.attachToTarget" => new JsonObject { ["sessionId"] = parameters["targetId"]!.GetValue<string>() },
                _ => new JsonObject(),
            };
            if (method == "Input.dispatchMouseEvent")
            {
                commands.Add($"{parameters["type"]}:{parameters["buttons"]}");
            }
            if (method is "Page.startScreencast" or "Page.stopScreencast")
            {
                commands.Add($"{method}:{command["sessionId"]}:{parameters["maxWidth"]}");
            }
            var reply = new JsonObject { ["id"] = command["id"]!.GetValue<int>(), ["result"] = result };
            await stream.WriteAsync(Encoding.UTF8.GetBytes(reply.ToJsonString() + "\0"), ct);
        }
        return commands;
    }
}
