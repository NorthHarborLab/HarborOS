using System.Net.WebSockets;
using System.Security.Cryptography;
using MistyBerry.AppSdk;
using MistyBerry.AiRuntime;

if (args.Length != 0)
{
    Environment.ExitCode = Management.Run(args);
    return;
}

var path = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppSocket) ?? throw new InvalidOperationException();
var key = Convert.FromHexString(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvInstanceToken) ?? throw new InvalidOperationException());
if (key.Length != 32 || !Path.IsPathFullyQualified(path))
{
    throw new InvalidOperationException();
}
var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.ListenUnixSocket(path));
var app = builder.Build();
app.UseWebSockets();
app.MapGet("/runtime/v1", async (HttpContext ctx) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
    try
    {
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted))
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            var challenge = new byte[32];
            var hello = await socket.ReceiveAsync(challenge.AsMemory(), deadline.Token);
            if (hello.MessageType != WebSocketMessageType.Binary || !hello.EndOfMessage || hello.Count != 32)
            {
                return;
            }
            var nonce = RandomNumberGenerator.GetBytes(32);
            byte[] proof = [.. nonce, .. HMACSHA256.HashData(key.AsSpan(), [1, .. challenge, .. nonce])];
            await socket.SendAsync(proof.AsMemory(), WebSocketMessageType.Binary, true, deadline.Token);
            var reply = new byte[32];
            var response = await socket.ReceiveAsync(reply.AsMemory(), deadline.Token);
            if (response.MessageType != WebSocketMessageType.Binary || !response.EndOfMessage || response.Count != 32 ||
                !CryptographicOperations.FixedTimeEquals(reply, HMACSHA256.HashData(key.AsSpan(), [2, .. challenge, .. nonce])))
            {
                return;
            }
        }
        await new RuntimeSession(socket).RunAsync(ctx.RequestAborted);
    }
    catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException)
    {
        socket.Abort();
    }
});
await app.RunAsync();
