using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 用内存响应验证软件包分片的边界, 并发隔离和配额回收
/// </summary>
public sealed partial class DesktopOverhaulApiTests
{
    /// <summary>
    /// 分片接口的测试地址
    /// </summary>
    private const string ArchiveDownload = "system/apps/download-source";

    /// <summary>
    /// 只提供测试索引并将实际区间请求交给各测试控制
    /// </summary>
    private sealed class ArchiveRangeHandler : HttpMessageHandler
    {
        /// <summary>
        /// 当前可用的模拟软件源目录
        /// </summary>
        internal string Index { get; set; } = "";

        /// <summary>
        /// 返回指定区间的替身传输函数
        /// </summary>
        internal required Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Transfer { get; init; }

        /// <summary>
        /// 在本机进程中处理索引同步和归档分片
        /// </summary>
        /// <param name="request">应用实际发出的请求</param>
        /// <param name="cancellationToken">客户端取消或超时信号</param>
        /// <returns>合成响应</returns>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/index.json")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(Index, Encoding.UTF8, "application/json")
                });
            }

            return Transfer(request, cancellationToken);
        }
    }

    /// <summary>
    /// 正常写入首片后模拟区间起点, 终点, 总长及正文长度错误, 确保仍从已提交边界恢复
    /// </summary>
    /// <returns>验证失败和不支持区间时的恢复任务</returns>
    [Fact]
    public async Task RepositoryRangeRejectsMalformedAndInterruptedResponses()
    {
        const int boundary = 4 * 1024 * 1024;
        byte[] archive = [];
        var mode = "partial";
        var offsets = new List<long>();
        using var upstream = new ArchiveRangeHandler
        {
            Transfer = (request, _) =>
            {
                var range = Assert.Single(request.Headers.Range!.Ranges);
                var start = checked((int)range.From!.Value);
                var end = checked((int)range.To!.Value);
                offsets.Add(start);
                var full = mode is "full" or "cut-full";
                var length = full ? archive.Length : end - start + 1;
                var count = mode is "cut" or "cut-full" ? length - 1 : length;
                var content = mode == "extra" ? new ByteArrayContent(new byte[length + 1]) :
                    new ByteArrayContent(archive, full ? 0 : start, count);
                content.Headers.ContentLength = mode == "length" ? length + 1 : length;
                if (!full && mode != "missing")
                {
                    content.Headers.ContentRange = new ContentRangeHeaderValue(
                        mode == "start" ? start + 1 : start, mode == "end" ? end - 1 : end,
                        mode == "size" ? archive.Length + 1 : archive.Length);
                }

                return Task.FromResult(new HttpResponseMessage(full ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
                {
                    Content = content
                });
            }
        };
        await StartAsync(upstream);
        var sample = await CreateRepositoryAsync(true);
        archive = sample.Archive;
        upstream.Index = sample.Index.ToJsonString();
        var source = await RegisterSourceAsync("https://ranges.example/index.json", "http");
        var selection = InstallSelection(source, sample.Index["packages"]![0]!);
        var first = await SendJsonAsync(ArchiveDownload, selection);
        Assert.Equal(boundary, first.GetProperty("downloadedBytes").GetInt32());
        var path = Assert.Single(Directory.GetFiles(Path.Combine(_directory, "package-downloads"), "*.part"));
        foreach (var failure in new[] { "missing", "start", "end", "size", "length", "cut", "extra", "cut-full" })
        {
            mode = failure;
            await SendJsonAsync(ArchiveDownload, selection, 502);
            Assert.Equal(boundary, new FileInfo(path).Length);
        }

        mode = "full";
        var result = await SendJsonAsync(ArchiveDownload, selection);
        Assert.True(result.GetProperty("complete").GetBoolean());
        Assert.Equal(0, offsets[0]);
        Assert.All(offsets.Skip(1), offset => Assert.Equal(boundary, offset));
        Assert.Equal(archive, await File.ReadAllBytesAsync(path));
    }

    /// <summary>
    /// 同一应用的第二次请求等待首片关闭后续读, 取消中的在途请求不能泄露名额或破坏进度
    /// </summary>
    /// <returns>取消与并发续传检查</returns>
    [Fact]
    public async Task RepositoryRangeCancellationReleasesTheApplicationSlot()
    {
        byte[] archive = [];
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var offsets = new ConcurrentQueue<long>();
        using var upstream = new ArchiveRangeHandler
        {
            Transfer = async (request, token) =>
            {
                var range = Assert.Single(request.Headers.Range!.Ranges);
                var start = checked((int)range.From!.Value);
                var end = checked((int)range.To!.Value);
                offsets.Enqueue(start);
                if (start > 0 && entered.TrySetResult())
                {
                    await Task.Delay(Timeout.Infinite, token);
                }

                var content = new ByteArrayContent(archive, start, end - start + 1);
                content.Headers.ContentRange = new ContentRangeHeaderValue(start, end, archive.Length);
                return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
            }
        };
        await StartAsync(upstream);
        var sample = await CreateRepositoryAsync(true);
        archive = sample.Archive;
        upstream.Index = sample.Index.ToJsonString();
        var source = await RegisterSourceAsync("https://resume.example/index.json", "http");
        var selection = InstallSelection(source, sample.Index["packages"]![0]!);
        await SendJsonAsync(ArchiveDownload, selection);
        using var cancel = new CancellationTokenSource();
        using var body = new StringContent(selection, Encoding.UTF8, "application/json");
        var interrupted = _client!.PostAsync(ArchiveDownload, body, cancel.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var resumed = SendJsonAsync(ArchiveDownload, selection);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => interrupted);
        var result = await resumed.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(result.GetProperty("complete").GetBoolean());
        Assert.Equal(new long[] { 0, 4194304, 4194304 }, offsets.ToArray());
    }

    /// <summary>
    /// 四个不同应用可同时传输, 同账号同一应用不能通过另一软件源并发写入, 配额回收避开活跃文件
    /// </summary>
    /// <returns>传输名额与磁盘预留检查</returns>
    [Fact]
    public async Task RepositoryRangeReservesCapacityAndProtectsActiveDownloads()
    {
        var entered = new ConcurrentQueue<string>();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var filled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var upstream = new ArchiveRangeHandler
        {
            Transfer = async (request, token) =>
            {
                entered.Enqueue(request.RequestUri!.AbsolutePath);
                first.TrySetResult();
                if (entered.Count >= 4)
                {
                    filled.TrySetResult();
                }

                await release.Task.WaitAsync(token);
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }
        };
        await StartAsync(upstream);
        var (index, _) = await CreateRepositoryAsync();
        var entry = index["packages"]![0]!.AsObject();
        var packages = new JsonArray();
        for (var i = 0; i < 5; i++)
        {
            var item = entry.DeepClone().AsObject();
            item["appId"] = $"demo-{i}";
            item["downloadUrl"] = $"demo-{i}.mbpkg";
            item["sizeBytes"] = 256 * 1024 * 1024;
            packages.Add((JsonNode)item);
        }

        index["packages"] = packages;
        upstream.Index = index.ToJsonString();
        var primary = await RegisterSourceAsync("https://primary.example/index.json", "http");
        var mirror = await RegisterSourceAsync("https://mirror.example/index.json", "http");
        var folder = Directory.CreateDirectory(Path.Combine(_directory, "package-downloads"));
        var old = Path.Combine(folder.FullName, "inactive.part");
        await File.WriteAllBytesAsync(old, [1]);
        var pending = new List<Task<JsonElement>>();
        try
        {
            for (var i = 0; i < 6; i++)
            {
                var selection = JsonNode.Parse(InstallSelection(i == 1 ? mirror : primary, entry))!.AsObject();
                selection["appId"] = i <= 1 ? "demo-0" : $"demo-{i - 1}";
                pending.Add(SendJsonAsync(ArchiveDownload, selection.ToJsonString(), 502));
                if (i == 0)
                {
                    await first.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    var active = Assert.Single(folder.GetFiles("*.part"), file => file.FullName != old);
                    File.SetLastWriteTimeUtc(active.FullName, DateTime.UtcNow.AddDays(-3));
                }
            }

            await filled.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(4, entered.Distinct().Count());
            Assert.Equal(4, entered.Count);
            Assert.False(File.Exists(old));
            Assert.Equal(4, folder.GetFiles("*.part").Length);
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(15));
        }

        Assert.Equal(6, entered.Count);
    }
}
