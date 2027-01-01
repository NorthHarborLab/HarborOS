using System.Text.Json.Nodes;
using Harbor.AppSdk;
using Harbor.Browser.Server;
using Xunit;

namespace Harbor.Browser.Tests;

/// <summary>
/// 验证容器适配器与受控桌面串流, 可连接专属的本机测试屏幕
/// </summary>
public sealed class SelkiesTests
{
    /// <summary>
    /// 仅由本机桌面联测脚本提供真实屏幕, 普通单测明确报告跳过
    /// </summary>
    private sealed class DesktopFactAttribute : FactAttribute
    {
        /// <summary>
        /// 确认测试进程具有专用桌面目录
        /// </summary>
        public DesktopFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HARBOR_TEST_SELKIES_DIR")))
            {
                Skip = "请通过 tests/selkies-desktop.sh 运行真实桌面联测";
            }
        }
    }

    /// <summary>
    /// 在人工指定的隔离显示器上完成真实握手和第一条图像校验
    /// </summary>
    /// <returns>收到图像后结束的验证任务</returns>
    [DesktopFact]
    public async Task DesktopFrame()
    {
        var bridge = Environment.GetEnvironmentVariable("HARBOR_TEST_SELKIES_DIR")!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var stream = new SelkiesStream();
        await stream.ConnectAsync(bridge, 960, 600, deadline.Token);
        var received = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var video = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pump = stream.PumpAsync((frame, _) =>
        {
            if (frame[0] == 4)
            {
                video.TrySetResult(frame);
            }
            else
            {
                received.TrySetResult(frame);
            }
            return Task.CompletedTask;
        }, deadline.Token);
        if (await Task.WhenAny(pump, received.Task) == pump)
        {
            await pump;
            Assert.Fail("未收到桌面画面");
        }
        var image = await received.Task;
        Assert.Equal(3, image[0]);
        Assert.Equal(0xd8, image[7]);
        await stream.InputAsync(new("desktop-video", Text: "h264"), deadline.Token);
        var keyFrame = await video.Task.WaitAsync(deadline.Token);
        Assert.Equal(0x11, keyFrame[1]);
        await stream.InputAsync(new("mouse", "mouseMoved", 90, 75), deadline.Token);
        await using var cdp = new CdpPipeClient(Path.Combine(bridge, "cdp.sock"), desktop: true);
        await cdp.InitializeAsync(960, 600, "about:blank", _ => Assert.Fail("不应截取页面流"), () => { }, deadline.Token);
        var page = await cdp.DesktopViewportAsync(deadline.Token);
        Assert.InRange(page.Height, 1, 599);
        Assert.InRange(page.Width, 1, 960);
        var previous = cdp.GetTabState().ActiveTabId;
        await stream.InputAsync(new("key", "keyDown", Key: "Control"), deadline.Token);
        await stream.InputAsync(new("key", "keyDown", Key: "t"), deadline.Token);
        await stream.InputAsync(new("key", "keyUp", Key: "t"), deadline.Token);
        await stream.InputAsync(new("key", "keyUp", Key: "Control"), deadline.Token);
        while (!await cdp.SyncDesktopTargetAsync(deadline.Token))
        {
            await Task.Delay(100, deadline.Token);
        }
        Assert.NotEqual(previous, cdp.GetTabState().ActiveTabId);
        Assert.NotEmpty((await cdp.CaptureScreenshotAsync(deadline.Token)).ImageBytes);
        await deadline.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pump);
    }

    /// <summary>
    /// 守护程序不可用或未返回不可变镜像编号时不得创建授权
    /// </summary>
    /// <param name="status">镜像检查响应状态</param>
    /// <param name="body">模拟响应的原始正文</param>
    /// <returns>验证受控拒绝的任务</returns>
    [Theory]
    [InlineData(403, "")]
    [InlineData(404, "{}")]
    [InlineData(200, "{")]
    [InlineData(200, "{\"Id\":\"untrusted:latest\"}")]
    public async Task InvalidOrMissingImageIsUnavailable(int status, string body)
    {
        var error = await Assert.ThrowsAsync<BrowserApiException>(() =>
            SelkiesContainer.ResolveAsync((_, _) => Task.FromResult(new HarborSdkDockerProxyResponse(status, body)), default));
        Assert.Equal("selkies_unavailable", error.ErrorCode);
    }

    /// <summary>
    /// 检查启动和失败回收只操作新建编号, 且不允许外部网络或可写根文件系统
    /// </summary>
    /// <param name="fail">模拟引擎拒绝启动</param>
    /// <returns>验证请求序列的任务</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContainerLifecycle(bool fail)
    {
        var image = "sha256:" + new string('d', 64);
        var template = await SelkiesContainer.ResolveAsync((request, _) =>
        {
            Assert.Equal("GET", request.Method);
            Assert.Equal($"/v1.45/images/{SelkiesContainer.Image}/json", request.Path);
            return Task.FromResult(new HarborSdkDockerProxyResponse(200, $$"""{"Id":"{{image}}"}"""));
        }, default);
        Assert.NotEqual(template.Fingerprint(17), template.Fingerprint(28));
        var unit = new string('a', 24);
        var id = new string('b', 64);
        var calls = new List<HarborSdkDockerProxyRequest>();
        var container = new SelkiesContainer((request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(calls.Count switch
            {
                1 => new HarborSdkDockerProxyResponse(201, $$"""{"Id":"{{id}}"}"""),
                2 when fail => new HarborSdkDockerProxyResponse(500, ""),
                3 when fail => new HarborSdkDockerProxyResponse(304, ""),
                _ => new HarborSdkDockerProxyResponse(204, ""),
            });
        }, unit);
        var bridge = "/run/harbor-iso/harbor-browser/" + unit;
        await Assert.ThrowsAsync<BrowserApiException>(() => container.StartAsync(template, "/tmp", 960, 600, default));
        Assert.Empty(calls);
        var start = container.StartAsync(template, bridge, 960, 600, default);
        if (fail)
        {
            await Assert.ThrowsAsync<BrowserApiException>(() => start);
        }
        else
        {
            await start;
        }
        await container.StopAsync();
        await container.StopAsync();
        var spec = JsonNode.Parse(calls[0].BodyJson!)!;
        Assert.Equal(image, spec["Image"]!.ToString());
        var host = spec["HostConfig"]!;
        Assert.Equal("none", host["NetworkMode"]!.ToString());
        Assert.True(host["ReadonlyRootfs"]!.GetValue<bool>());
        Assert.Equal("65534:65534", spec["User"]!.ToString());
        Assert.Equal(bridge, Assert.Single(host["Mounts"]!.AsArray())!["Source"]!.ToString());
        Assert.Equal(fail ? 4 : 3, calls.Count);
        Assert.All(calls.Skip(1), call => Assert.StartsWith($"/v1.45/containers/{id}", call.Path));
        Assert.EndsWith("/start", calls[1].Path);
        Assert.EndsWith("/stop?t=8", calls[2].Path);
        if (fail)
        {
            Assert.Equal("DELETE", calls[3].Method);
        }
    }
}
