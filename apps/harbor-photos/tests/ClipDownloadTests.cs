using System.Net;
using System.Net.Http.Headers;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 用隔离的暂存目录和内存响应验证中文搜图模型的分段下载与发布边界
/// </summary>
public sealed class ClipDownloadTests : IDisposable
{
    /// <summary>
    /// 词表在组合模型头部占用的固定字节数
    /// </summary>
    private const int Vocabulary = 109540;

    /// <summary>
    /// 离线导入和在线下载共用的最小断点字节数
    /// </summary>
    private const int Part = 131072;

    /// <summary>
    /// 已审查的模型提交地址, 测试不访问真实网络
    /// </summary>
    private const string Source = "https://huggingface.co/Xenova/chinese-clip-vit-base-patch16/resolve/f26904860903e70e050b8f48255e5f48401816e9/";

    /// <summary>
    /// 每个用例独享的应用私库目录
    /// </summary>
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();

    /// <summary>
    /// 只按用例提供的规则返回响应, 检查每一跳均无身份和请求正文
    /// </summary>
    /// <param name="reply">验证请求并生成当前响应的函数</param>
    /// <param name="started">可选的请求开始信号, 设置后模拟连接阻塞直至取消</param>
    private sealed class Origin(Func<HttpRequestMessage, HttpResponseMessage> reply, TaskCompletionSource? started = null) : HttpMessageHandler
    {
        /// <summary>
        /// 拦截模型请求并尊重调用方的取消信号
        /// </summary>
        /// <param name="request">下载器构造的当前请求</param>
        /// <param name="cancellationToken">当前批次的取消信号</param>
        /// <returns>本次请求的模拟响应</returns>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Content);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            if (started is not null)
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            return reply(request);
        }
    }

    /// <summary>
    /// 按请求的权重字节范围构造有界分段响应
    /// </summary>
    /// <param name="request">包含单个封闭范围的请求</param>
    /// <param name="fault">可选的范围或长度故障</param>
    /// <returns>带有测试标记的权重字节和指定响应头</returns>
    private static HttpResponseMessage Weights(HttpRequestMessage request, string? fault = null)
    {
        var range = Assert.Single(request.Headers.Range!.Ranges);
        var start = range.From!.Value;
        var end = range.To!.Value;
        Assert.InRange(end - start + 1, 1, 4 * 1024 * 1024);
        var delta = fault switch { "short" or "truncated" => -1, "long" or "excess" => 1, _ => 0 };
        var bytes = new byte[end - start + 1 + delta];
        bytes[0] = 17;
        bytes[^1] = 42;
        var content = new ByteArrayContent(bytes);
        if (fault is "truncated" or "excess")
        {
            content.Headers.ContentLength = end - start + 1;
        }
        content.Headers.ContentRange = new ContentRangeHeaderValue(
            fault == "shifted" ? start - 1 : start, end, ClipModel.Length - Vocabulary);
        return new HttpResponseMessage(fault == "ignored" ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
        {
            Content = content
        };
    }

    /// <summary>
    /// 同账号的离线断点续传时减去词表长度, 跳转后仍请求相同范围且不覆盖已保存部分
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task ResumesImportedPartThroughApprovedRedirect()
    {
        using var model = new ClipModel(root.FullName);
        var prefix = new byte[Part];
        prefix[^1] = 9;
        await model.AppendAsync(1, 0, prefix, default);
        var cdn = new Uri("https://us.aws.cdn.hf.co/model");
        var calls = 0;
        using var client = new HttpClient(new Origin(request =>
        {
            var range = Assert.Single(request.Headers.Range!.Ranges);
            Assert.Equal(Part - Vocabulary, range.From);
            Assert.Equal(Part + 4 * 1024 * 1024 - Vocabulary - 1, range.To);
            if (++calls == 1)
            {
                Assert.Equal(Source + "onnx/model_quantized.onnx", request.RequestUri!.AbsoluteUri);
                return new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = cdn } };
            }
            Assert.Equal(cdn, request.RequestUri);
            return Weights(request);
        }));
        Assert.Null(await model.DownloadAsync(1, Part, client, default));
        Assert.Equal(2, calls);
        var result = await File.ReadAllBytesAsync(Assert.Single(root.GetFiles("*.part")).FullName);
        Assert.Equal(result.Length, model.Offset(1));
        Assert.Equal(0, model.Offset(2));
        Assert.Equal(9, result[Part - 1]);
        Assert.Equal(17, result[Part]);
        Assert.Equal(42, result[^1]);
        Assert.False(model.Installed(1));
    }

    /// <summary>
    /// 词表大小正确但摘要错误时不能继续请求权重
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task RejectsWrongVocabularyBeforeFetchingWeights()
    {
        using var model = new ClipModel(root.FullName);
        using var client = new HttpClient(new Origin(request =>
        {
            Assert.Equal(Source + "vocab.txt", request.RequestUri!.AbsoluteUri);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[Vocabulary]) };
        }));
        Assert.Equal("invalid", await model.DownloadAsync(1, 0, client, default));
        Assert.Empty(root.GetFiles());
    }

    /// <summary>
    /// 首次请求的跳转地址不符合限定来源时不能发出下一跳请求
    /// </summary>
    /// <param name="location">不允许的跳转地址</param>
    /// <returns>异步验证任务</returns>
    [Theory]
    [InlineData("http://huggingface.co/file")]
    [InlineData("https://huggingface.co.example.org/file")]
    [InlineData("https://huggingface.co:8443/file")]
    [InlineData("https://user@huggingface.co/file")]
    public async Task RejectsUntrustedRedirects(string location)
    {
        using var model = new ClipModel(root.FullName);
        var calls = 0;
        using var client = new HttpClient(new Origin(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(location) } };
        }));
        Assert.Equal("invalid", await model.DownloadAsync(1, 0, client, default));
        Assert.Equal(1, calls);
        Assert.Empty(root.GetFiles());
    }

    /// <summary>
    /// 服务器忽略范围, 返回错误区间或截断正文时不能推进已有断点
    /// </summary>
    /// <param name="fault">要注入的错误类型</param>
    /// <returns>异步验证任务</returns>
    [Theory]
    [InlineData("ignored")]
    [InlineData("shifted")]
    [InlineData("short")]
    [InlineData("long")]
    [InlineData("truncated")]
    [InlineData("excess")]
    public async Task InvalidResponsePreservesCheckpoint(string fault)
    {
        using var model = new ClipModel(root.FullName);
        await model.AppendAsync(1, 0, new byte[Part], default);
        using var client = new HttpClient(new Origin(request => Weights(request, fault)));
        Assert.Equal(fault == "truncated" ? "network" : "invalid", await model.DownloadAsync(1, Part, client, default));
        Assert.Equal(Part, model.Offset(1));
        Assert.False(model.Installed(1));
    }

    /// <summary>
    /// 网络阻塞时只锁定当前账号的写入, 取消后可切换回离线导入
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task CancelledTransferReleasesOnlyItsOwnAccount()
    {
        using var model = new ClipModel(root.FullName);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new HttpClient(new Origin(_ => throw new InvalidOperationException(), started));
        var transfer = model.DownloadAsync(1, 0, client, timeout.Token);
        await started.Task.WaitAsync(timeout.Token);
        var bytes = new byte[Part];
        Assert.Equal("conflict", await model.DownloadAsync(1, 0, client, timeout.Token));
        await Assert.ThrowsAsync<InvalidDataException>(() => model.AppendAsync(1, 0, bytes, timeout.Token));
        Assert.Equal(Part, await model.AppendAsync(2, 0, bytes, timeout.Token));
        await timeout.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transfer);
        Assert.Equal(Part, await model.AppendAsync(1, 0, bytes, default));
    }

    /// <summary>
    /// 断点落后或属于其他账号时禁止请求, 取消和断网都保留原断点
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task RejectsStaleOffsetsAndPreservesProgressOnInterruption()
    {
        using var model = new ClipModel(root.FullName);
        await model.AppendAsync(1, 0, new byte[Part], default);
        var calls = 0;
        using var client = new HttpClient(new Origin(_ =>
        {
            calls++;
            throw new HttpRequestException();
        }));
        Assert.Equal("conflict", await model.DownloadAsync(1, 0, client, default));
        Assert.Equal("conflict", await model.DownloadAsync(2, Part, client, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            model.DownloadAsync(1, Part, client, new CancellationToken(true)));
        Assert.Equal(0, calls);
        Assert.Equal("network", await model.DownloadAsync(1, Part, client, default));
        Assert.Equal(Part, model.Offset(1));
        Assert.Equal(0, model.Offset(2));
    }

    /// <summary>
    /// 最后一个区间有效但组合摘要错误时清除断点且不发布模型
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task RejectsCorruptedModelOnLastBatch()
    {
        using var model = new ClipModel(root.FullName);
        await model.AppendAsync(1, 0, new byte[Part], default);
        var offset = ClipModel.Length - ClipModel.Length % Part;
        using (var stream = Assert.Single(root.GetFiles("*.part")).OpenWrite())
        {
            stream.SetLength(offset);
        }
        using var client = new HttpClient(new Origin(request => Weights(request)));
        Assert.Equal("invalid", await model.DownloadAsync(1, offset, client, default));
        Assert.False(model.Installed(1));
        Assert.Empty(root.GetFiles());
    }

    /// <summary>
    /// 清除当前账号的断点不影响另一账号, 过期的清除请求不删除已发布模型
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task DiscardOnlyRemovesCurrentPartial()
    {
        using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
        var store = new PhotoStore(db);
        await store.InitializeAsync();
        using var model = new ClipModel(root.FullName);
        await model.AppendAsync(1, 0, new byte[Part], default);
        await model.AppendAsync(2, 0, new byte[Part], default);
        await model.ConfigureAsync(1, store, "discard", default);
        Assert.Equal(0, model.Offset(1));
        Assert.Equal(Part, model.Offset(2));
        var published = Path.Combine(root.FullName, $"clip-1-{ClipModel.Model}");
        using (var stream = File.Create(published))
        {
            stream.SetLength(ClipModel.Length);
        }
        await model.ConfigureAsync(1, store, "discard", default);
        Assert.True(model.Installed(1));
    }

    /// <summary>
    /// 用例结束后移除模拟的下载文件和临时目录
    /// </summary>
    public void Dispose() => root.Delete(true);
}
