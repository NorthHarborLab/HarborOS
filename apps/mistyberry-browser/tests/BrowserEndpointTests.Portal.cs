using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk.Testing;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 使用实际顺序包通道验证文件交付和原生收藏事件
/// </summary>
public sealed partial class BrowserEndpointTests
{
    /// <summary>
    /// 通过设备与文件管理器选择同名文件, 验证隔离, 过期及取消, 书签随原生事件增删
    /// </summary>
    /// <returns>模拟隔离桌面的完整收发任务</returns>
    [Fact]
    public async Task PortalDeliversPickedFilesAndBookmarksOnlyToOwner()
    {
        using var listener = new Socket(AddressFamily.Unix, SocketType.Seqpacket, ProtocolType.Unspecified);
        _desktop.Portal = listener;
        await RequestAsync("/engine", new JsonObject { ["engine"] = "selkies" },
            caller: Caller with { IsAdmin = true, SudoActive = true });
        var path = "/sessions/" + await StartAsync(mode: "collaboration");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var channel = await listener.AcceptAsync(timeout.Token);
        var bridge = Path.GetDirectoryName(listener.LocalEndPoint!.ToString())!;
        var nonce = new string('a', 32);
        var picker = path + "/picker/" + nonce;
        var ask = Encoding.UTF8.GetBytes($$"""{"kind":"choose","id":"{{nonce}}","multiple":true}""");
        var grant = new JsonObject { ["fileGrantToken"] = "source" };
        await RequestAsync(picker + "/grant", grant, 409);
        await channel.SendAsync(ask, SocketFlags.None, timeout.Token);
        while ((await RequestAsync(path))["pickerId"]?.ToString() != nonce)
        {
            await Task.Delay(10, timeout.Token);
        }
        await RequestAsync(picker + "/grant", grant, 404, Other);
        _sdk.SetFileGrant("source", "doc.txt", "host"u8.ToArray(), false);
        var host = (await RequestAsync(picker + "/grant", grant))["sandboxPath"]!.ToString();
        using var request = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
            new HttpRequestMessage(HttpMethod.Post, picker + "/device?name=doc.txt&total=6"), Caller);
        request.Content = new ByteArrayContent("dev"u8.ToArray());
        using var result = await _http.SendAsync(request, timeout.Token);
        var device = JsonNode.Parse(await result.Content.ReadAsStringAsync(timeout.Token))!["sandboxPath"]!.ToString();
        Assert.NotEqual(device, host);
        await RequestAsync(picker + "/finish", new JsonObject { ["keys"] = new JsonArray(device) }, 400);
        foreach (var offset in new[] { 1, 3 })
        {
            using var chunk = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
                new HttpRequestMessage(HttpMethod.Post, picker + $"/device?name=doc.txt&total=6&offset={offset}&key={device}"), Caller);
            chunk.Content = new ByteArrayContent("ice"u8.ToArray());
            using var appended = await _http.SendAsync(chunk, timeout.Token);
            Assert.Equal(offset == 3 ? 200 : 409, (int)appended.StatusCode);
        }
        await RequestAsync(picker + "/finish", new JsonObject { ["keys"] = new JsonArray(host, host) }, 400);
        await RequestAsync(picker + "/finish", new JsonObject { ["keys"] = new JsonArray(host, device) });
        var buffer = new byte[4096];
        var count = await channel.ReceiveAsync(buffer, SocketFlags.None, timeout.Token);
        var reply = JsonNode.Parse(buffer.AsSpan(0, count))!;
        Assert.Equal(nonce, reply["id"]!.ToString());
        Assert.Equal(host + "/doc.txt", reply["files"]![0]!.ToString());
        Assert.Equal(device + "/doc.txt", reply["files"]![1]!.ToString());
        Assert.Equal("host", await File.ReadAllTextAsync(Path.Combine(bridge, "uploads", host, "doc.txt"), timeout.Token));
        Assert.Equal("device", await File.ReadAllTextAsync(Path.Combine(bridge, "uploads", device, "doc.txt"), timeout.Token));
        await RequestAsync(picker + "/grant", grant, 409);
        await channel.SendAsync(ask, SocketFlags.None, timeout.Token);
        while ((await RequestAsync(path))["pickerId"]?.ToString() != nonce)
        {
            await Task.Delay(10, timeout.Token);
        }
        await RequestAsync(picker + "/finish", new JsonObject { ["keys"] = new JsonArray(device) }, 400);
        await RequestAsync(picker + "/finish", new JsonObject { ["keys"] = new JsonArray() });
        count = await channel.ReceiveAsync(buffer, SocketFlags.None, timeout.Token);
        Assert.Empty(JsonNode.Parse(buffer.AsSpan(0, count))!["files"]!.AsArray());

        var sequence = 0;
        foreach (var title in new[] { "first", "edited", "deleted" })
        {
            var kind = title == "deleted" ? "removed" : "bookmark";
            var change = $$"""{"kind":"{{kind}}","id":"12345678-0000-4000-8000-000000000000","title":"{{title}}","url":"https://example.org/"}""";
            await channel.SendAsync(Encoding.UTF8.GetBytes(change), SocketFlags.None, timeout.Token);
            sequence++;
            while ((await RequestAsync(path))["bookmarkRevision"]!.GetValue<int>() < sequence)
            {
                await Task.Delay(10, timeout.Token);
            }
            var saved = (await RequestAsync("/state"))["bookmarks"]!.AsArray();
            if (kind == "removed")
            {
                Assert.Empty(saved);
            }
            else
            {
                Assert.Equal(title, Assert.Single(saved)!["title"]!.ToString());
            }
            Assert.Empty((await RequestAsync("/state", caller: Other))["bookmarks"]!.AsArray());
        }
        await RequestAsync(path, delete: true);
    }
}
