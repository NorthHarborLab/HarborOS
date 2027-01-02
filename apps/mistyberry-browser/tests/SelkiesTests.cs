using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Browser.Server;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 验证容器适配器与受控桌面串流, 可连接专属的本机测试屏幕
/// </summary>
public sealed class SelkiesTests
{
    /// <summary>
    /// 额外扩展必须明确授权, 两种模式仅增加固定只读策略挂载且不能沿用旧批准
    /// </summary>
    [Fact]
    public void ChromeWebStoreRequiresNewApprovalAndImmutablePolicy()
    {
        var locked = new SelkiesContainer.Template("image", "[]", "/signed/bridge", "hash", "/signed/portal");
        var allowed = locked.Configure(new DesktopOptions(WebStore: true));
        Assert.NotEqual(locked.Fingerprint(1), allowed.Fingerprint(1));
        foreach (var personal in new[] { true, false })
        {
            Assert.DoesNotContain("chrome-web-store.json", locked.BuildBody("test", 1280, 800, personal));
            var spec = JsonNode.Parse(allowed.BuildBody("test", 1280, 800, personal))!;
            var policy = spec["HostConfig"]!["Mounts"]!.AsArray().Single(x =>
                x!["Target"]!.ToString() == "/etc/opt/chrome/policies/managed/mistyberry-extras.json");
            Assert.True(policy!["ReadOnly"]!.GetValue<bool>());
            Assert.Equal("/signed/chrome-web-store.json", policy["Source"]!.ToString());
        }
    }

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
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MISTYBERRY_TEST_SELKIES_DIR")))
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
        var bridge = Environment.GetEnvironmentVariable("MISTYBERRY_TEST_SELKIES_DIR")!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var sizes = System.Threading.Channels.Channel.CreateUnbounded<(int Width, int Height)>();
        using var stream = new SelkiesStream((width, height) => sizes.Writer.TryWrite((width, height)));
        await stream.ConnectAsync(bridge, 960, 600, deadline.Token);
        var received = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var video = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var copied = new TaskCompletionSource<BrowserDesktopGestureDto>(TaskCreationOptions.RunContinuationsAsynchronously);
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
        }, deadline.Token, result => copied.TrySetResult(result));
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
        if (Environment.GetEnvironmentVariable("MISTYBERRY_TEST_PERSONAL") == "1")
        {
            Assert.False(File.Exists(Path.Combine(bridge, "cdp.sock")));
            await using var window = await PersonalDesktop.ConnectAsync(bridge, deadline.Token);
            await window.FitWindowAsync(false, 960, 600, deadline.Token);
            await Task.Delay(180, deadline.Token);
            Assert.Equal("normal", (await window.WindowBoundsAsync(deadline.Token)).State);
            await window.FitWindowAsync(true, 960, 600, deadline.Token);
            await Task.Delay(180, deadline.Token);
            Assert.Equal("maximized", (await window.WindowBoundsAsync(deadline.Token)).State);
            const string address = "https://mistyberry-input.example/test";
            await stream.InputAsync(new("desktop-open", Text: address), deadline.Token);
            await Task.Delay(800, deadline.Token);
            await stream.InputAsync(new("desktop-address", Text: "copy", Gesture: 43), deadline.Token);
            Assert.Equal(new BrowserDesktopGestureDto("desktop-copy", 43, address), await copied.Task.WaitAsync(deadline.Token));
            await ClickTitleAsync(stream, 940, deadline.Token);
            await window.Disconnected.WaitAsync(deadline.Token);
            await deadline.CancelAsync();
            return;
        }
        await using var cdp = new CdpPipeClient(Path.Combine(bridge, "cdp.sock"), desktop: true);
        await cdp.InitializeAsync(960, 600, "about:blank", _ => Assert.Fail("不应截取页面流"), () => { }, deadline.Token);
        var page = await cdp.DesktopViewportAsync(deadline.Token);
        Assert.InRange(page.Height, 1, 599);
        Assert.InRange(page.Width, 1, 960);
        await cdp.FitWindowAsync(false, 960, 600, deadline.Token);
        await Task.Delay(150, deadline.Token);
        Assert.Equal("normal", await cdp.WindowStateAsync(deadline.Token));
        await ShortcutAsync(stream, "l", deadline.Token);
        await stream.InputAsync(new("desktop-paste", Text: "mistyberry,本地桌面"), deadline.Token);
        await Task.Delay(150, deadline.Token);
        Assert.False(copied.Task.IsCompleted);
        await ShortcutAsync(stream, "a", deadline.Token);
        await ShortcutAsync(stream, "c", deadline.Token, 42);
        Assert.Equal(new BrowserDesktopGestureDto("desktop-copy", 42, "mistyberry,本地桌面"), await copied.Task.WaitAsync(deadline.Token));
        await stream.InputAsync(new("key", "keyDown", Key: "Escape"), deadline.Token);
        await stream.InputAsync(new("key", "keyUp", Key: "Escape"), deadline.Token);
        await ClickTitleAsync(stream, 902, deadline.Token);
        Assert.Equal("maximized", await cdp.WindowStateAsync(deadline.Token));
        await ClickTitleAsync(stream, 862, deadline.Token);
        Assert.Equal("minimized", await cdp.WindowStateAsync(deadline.Token));
        await cdp.FitWindowAsync(true, 960, 600, deadline.Token);
        await Task.Delay(200, deadline.Token);
        Assert.Equal("maximized", await cdp.WindowStateAsync(deadline.Token));
        await ClickTitleAsync(stream, 902, deadline.Token);
        Assert.Equal("normal", await cdp.WindowStateAsync(deadline.Token));
        foreach (var size in new[] { (Width: 1216, Height: 768), (Width: 960, Height: 600) })
        {
            await stream.InputAsync(new("viewport", Width: size.Width, Height: size.Height), deadline.Token);
            while (await sizes.Reader.ReadAsync(deadline.Token) != size)
            {
                // 等待目标尺寸, 忽略首次连接和切换编码器的初始帧
            }
            await cdp.FitWindowAsync(false, size.Width, size.Height, deadline.Token);
            await Task.Delay(250, deadline.Token);
            var actual = await cdp.DesktopViewportAsync(deadline.Token);
            Assert.InRange(actual.Width, size.Width - 24, size.Width);
            Assert.InRange(actual.Height, size.Height - 180, size.Height - 50);
        }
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
        Assert.False(cdp.Disconnected.IsCompleted);
        await ClickTitleAsync(stream, 940, deadline.Token);
        await cdp.Disconnected.WaitAsync(deadline.Token);
        await deadline.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pump);
    }

    /// <summary>
    /// 在独立测试显示器内发送完整的控制组合键, 不触碰宿主桌面的剪贴板
    /// </summary>
    /// <param name="stream">测试观看连接</param>
    /// <param name="key">小写快捷键字母</param>
    /// <param name="ct">桌面测试截止信号</param>
    /// <param name="gesture">仅主动复制时提供正整数编号</param>
    /// <returns>组合键释放后的等待任务</returns>
    private static async Task ShortcutAsync(SelkiesStream stream, string key, CancellationToken ct, int gesture = 0)
    {
        await stream.InputAsync(new("key", "keyDown", Key: "Control"), ct);
        await stream.InputAsync(new("key", "keyDown", Key: key, Modifiers: 2, Gesture: gesture), ct);
        await stream.InputAsync(new("key", "keyUp", Key: key, Modifiers: 2), ct);
        await stream.InputAsync(new("key", "keyUp", Key: "Control"), ct);
        await Task.Delay(60, ct);
    }

    /// <summary>
    /// 未请求, 已消费, 其他连接, 秘密与历史快照均不得覆写用户剪贴板
    /// </summary>
    [Fact]
    public void ClipboardOnlyDeliversOneExplicitChange()
    {
        var source = new SelkiesClipboard();
        var other = new SelkiesClipboard();
        var frame = "clipboard,YWJj"u8;
        Assert.Null(source.Receive(frame));
        source.Begin(1);
        Assert.Null(other.Receive(frame));
        Assert.Equal(new BrowserDesktopGestureDto("desktop-copy", 1, "abc"), source.Receive(frame));
        Assert.Null(source.Receive(frame));
        source.Begin(2);
        Assert.Null(source.Receive("clipboard_secret"u8));
        source.Begin(3);
        Assert.Null(source.Receive(frame));
        source.Begin(4);
        Assert.Null(source.Receive("clipboard_reply,cr"u8));
        Assert.Null(source.Receive(frame));
        source.Begin(5);
        source.Begin(0);
        Assert.Null(source.Receive(frame));
    }

    /// <summary>
    /// 网页选区只提取纯文本, 图片, 乱码与过长内容不会作为文本写回
    /// </summary>
    [Fact]
    public void ClipboardExtractsPlainTextAndBoundsFragments()
    {
        var source = new SelkiesClipboard();
        var json = """{"text/plain":"示例","text/html":"<b>其他</b>"}"""u8;
        var encoded = Convert.ToBase64String(json);
        const string flavors = "application/x-selkies-clipboard-flavours";
        source.Begin(1);
        Assert.Equal("示例", source.Receive(Encoding.UTF8.GetBytes($"clipboard_binary,{flavors},{encoded}"))?.Text);
        source.Begin(2);
        Assert.Null(source.Receive(Encoding.UTF8.GetBytes($"clipboard_start,{flavors},{json.Length}")));
        Assert.Null(source.Receive(Encoding.UTF8.GetBytes("clipboard_data," + encoded[..8])));
        Assert.Null(source.Receive(Encoding.UTF8.GetBytes("clipboard_data," + encoded[8..])));
        Assert.Equal("示例", source.Receive("clipboard_finish"u8)?.Text);
        foreach (var invalid in new[] { "clipboard_binary,image/png,YWJj", "clipboard_start,text/plain,9999999",
            "clipboard,%%", "clipboard,/w==", "clipboard,AA==", "clipboard," + Convert.ToBase64String(new byte[8193]) })
        {
            source.Begin(3);
            Assert.Equal(new BrowserDesktopGestureDto("desktop-copy", 3), source.Receive(Encoding.UTF8.GetBytes(invalid)));
            Assert.Null(source.Receive("clipboard,YWJj"u8));
        }
    }

    /// <summary>
    /// 通过真实 Selkies 链路点击固定测试环境的 Chrome 原生标题栏
    /// </summary>
    /// <param name="stream">本机隔离桌面</param>
    /// <param name="x">测试分辨率下的横坐标</param>
    /// <param name="ct">测试超时信号</param>
    /// <returns>窗口管理器收到点击的等待任务</returns>
    private static async Task ClickTitleAsync(SelkiesStream stream, int x, CancellationToken ct)
    {
        await stream.InputAsync(new("mouse", "mouseMoved", x, 20), ct);
        await stream.InputAsync(new("mouse", "mousePressed", x, 20, "left"), ct);
        await stream.InputAsync(new("mouse", "mouseReleased", x, 20, "left"), ct);
        await Task.Delay(250, ct);
    }

    /// <summary>
    /// 守护程序不可用或未返回不可变镜像编号时不得创建授权
    /// </summary>
    /// <param name="status">镜像检查响应状态</param>
    /// <param name="body">模拟响应的原始正文</param>
    /// <param name="code">界面可识别的错误类别</param>
    /// <returns>验证受控拒绝的任务</returns>
    [Theory]
    [InlineData(403, "", "selkies_docker_denied")]
    [InlineData(500, "", "selkies_docker_unavailable")]
    [InlineData(404, "{}", "selkies_image_missing")]
    [InlineData(200, "{", "selkies_docker_unavailable")]
    [InlineData(200, "{\"Id\":\"untrusted:latest\"}", "selkies_docker_unavailable")]
    public async Task InvalidOrMissingImageIsUnavailable(int status, string body, string code)
    {
        var error = await Assert.ThrowsAsync<BrowserApiException>(() =>
            SelkiesContainer.ResolveAsync((_, _) => Task.FromResult(new MistyBerrySdkDockerProxyResponse(status, body)), default));
        Assert.Equal(code, error.ErrorCode);
        if (status == 404)
        {
            Assert.Contains(SelkiesContainer.Image, error.ZhMessage);
            Assert.Contains(SelkiesContainer.Image, error.EnMessage);
        }
    }

    /// <summary>
    /// 构建回复即使包含中间进度或镜像编号也必须检查最后的错误
    /// </summary>
    /// <returns>完成流式结果验证的任务</returns>
    [Fact]
    public async Task ImageBuildRequiresVerifiedFinalId()
    {
        var image = "sha256:" + new string('d', 64);
        var success = $$$"""{"id":"moby.image.id","aux":{"ID":"{{{image}}}"}}""";
        var failure = """{"error":"private logs"}""";
        var valid = "{\"aux\":\"trace\"}\n" + success;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(valid));
        Assert.Equal(image, await SelkiesImageBuilder.ReadResultAsync(stream, default));
        foreach (var invalid in new[] { "", "{}", success.Replace(image, "bad"), valid + "\n" + failure })
        {
            using var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(invalid));
            var error = await Assert.ThrowsAsync<BrowserApiException>(() => SelkiesImageBuilder.ReadResultAsync(input, default));
            Assert.Equal("selkies_build_failed", error.ErrorCode);
            Assert.DoesNotContain("private logs", error.Message);
        }
    }

    /// <summary>
    /// 检查区域和资源上限进入两种容器的授权摘要, 采样请求只读取本次创建的完整编号
    /// </summary>
    /// <returns>验证受限模板和采样容错的任务</returns>
    [Fact]
    public async Task DesktopLimitsAndPrivateSamples()
    {
        var template = new SelkiesContainer.Template("id", "[]");
        var configured = template.Configure(new DesktopOptions("en-US", "UTC", 6000, 8192, 2048));
        Assert.NotEqual(template.Fingerprint(1), configured.Fingerprint(1));
        foreach (var personal in new[] { true, false })
        {
            var body = JsonNode.Parse(configured.BuildBody("test", 900, 600, personal))!;
            Assert.Contains("LANG=en_US.UTF-8", body["Env"]!.ToString());
            Assert.Contains("TZ=UTC", body["Env"]!.ToString());
            var host = body["HostConfig"]!;
            Assert.Equal(6000000000L, host["NanoCpus"]!.GetValue<long>());
            Assert.Equal(8589934592L, host["Memory"]!.GetValue<long>());
            Assert.Equal(2147483648L, host["ShmSize"]!.GetValue<long>());
            Assert.Null(host["Devices"]);
        }
        var unit = new string('a', 24);
        var id = new string('b', 64);
        var stats = """{"memory_stats":{"usage":21,"limit":32},"cpu_stats":{"throttling_data":{"throttled_periods":11}}}""";
        var container = new SelkiesContainer((request, _) =>
        {
            if (request.Method == "GET")
            {
                Assert.Equal($"/v1.45/containers/{id}/stats?stream=false&one-shot=true", request.Path);
                return Task.FromResult(new MistyBerrySdkDockerProxyResponse(200, stats));
            }
            return Task.FromResult(request.Path.EndsWith("/create", StringComparison.Ordinal)
                ? new MistyBerrySdkDockerProxyResponse(201, $$"""{"Id":"{{id}}"}""")
                : new MistyBerrySdkDockerProxyResponse(204, ""));
        }, unit);
        Assert.Null(await container.SampleAsync(default));
        await container.StartAsync(configured, "/run/mistyberry-iso/mistyberry-browser/" + unit, 960, 600, default);
        Assert.Equal(new ContainerSample(21, 32, 11), await container.SampleAsync(default));
        stats = "invalid";
        Assert.Null(await container.SampleAsync(default));
        await container.StopAsync();
        Assert.Null(await container.SampleAsync(default));
    }

    /// <summary>
    /// 自检回执只允许版本与布尔值, 不向前台泄露日志内容
    /// </summary>
    [Fact]
    public void ProbeRejectsUnexpectedOutput()
    {
        var probe = SelkiesImageBuilder.ParseProbe("HB_PROBE/159.0.8154.112-1/no/yes/unknown\r\n");
        Assert.False(probe.WebGl);
        Assert.True(probe.H264);
        Assert.Null(probe.Efficient);
        var error = Assert.Throws<BrowserApiException>(() => SelkiesImageBuilder.ParseProbe("HB_PROBE/private-log/no/yes/no"));
        Assert.DoesNotContain("private-log", error.Message);
    }

    /// <summary>
    /// 诊断容器不挂载用户目录, 禁止单文件日志压缩, 只取一次输出并回收容器
    /// </summary>
    /// <returns>自检容器规格和回执的验证任务</returns>
    [Fact]
    public async Task DisposableProbeReadsOneLine()
    {
        var calls = new List<MistyBerrySdkDockerProxyRequest>();
        var id = new string('b', 64);
        var builder = new SelkiesImageBuilder((request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(calls.Count switch
            {
                1 => new MistyBerrySdkDockerProxyResponse(201, $$"""{"Id":"{{id}}"}"""),
                3 => new MistyBerrySdkDockerProxyResponse(200, "HB_PROBE/159.0.8154.112-1/no/yes/no\r\n"),
                _ => new MistyBerrySdkDockerProxyResponse(204, ""),
            });
        }, (_, _) => Task.FromResult(new HttpResponseMessage { Content = new StringContent("""{"StatusCode":0}""") }));
        var probe = await builder.CheckAsync("sha256:" + id, "check", default, report: true);
        Assert.Equal(new DesktopProbe("159.0.8154.112-1", false, true, false), probe);
        var host = JsonNode.Parse(calls[0].BodyJson!)!["HostConfig"]!;
        Assert.Null(host["Mounts"]);
        Assert.Equal("none", host["NetworkMode"]!.ToString());
        Assert.Equal("false", host["LogConfig"]!["Config"]!["compress"]!.ToString());
        Assert.Equal($"/v1.45/containers/{id}/logs?stdout=1&tail=1", calls[2].Path);
        Assert.Equal("DELETE", calls[3].Method);
    }

    /// <summary>
    /// 自检无权访问外网和宿主目录, 验收失败也要回收临时容器
    /// </summary>
    /// <returns>验证失败清理和隔离规格的任务</returns>
    [Fact]
    public async Task FailedCheckRemovesIsolatedContainer()
    {
        var id = new string('a', 64);
        var image = "sha256:" + new string('d', 64);
        var calls = new List<MistyBerrySdkDockerProxyRequest>();
        var builder = new SelkiesImageBuilder((request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(calls.Count == 1
                ? new MistyBerrySdkDockerProxyResponse(201, $$"""{"Id":"{{id}}"}""")
                : new MistyBerrySdkDockerProxyResponse(204, ""));
        }, (request, _) =>
        {
            Assert.Equal($"/v1.45/containers/{id}/wait?condition=not-running", request.Path);
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent("""{"StatusCode":1}""") });
        });
        var error = await Assert.ThrowsAsync<BrowserApiException>(() => builder.CheckAsync(image, "exit 1", default));
        Assert.Equal("selkies_check_failed", error.ErrorCode);
        Assert.Equal(3, calls.Count);
        var spec = JsonNode.Parse(calls[0].BodyJson!)!;
        Assert.Equal(image, spec["Image"]!.ToString());
        Assert.Equal("65534:65534", spec["User"]!.ToString());
        Assert.Equal("none", spec["HostConfig"]!["NetworkMode"]!.ToString());
        Assert.Null(spec["HostConfig"]!["Mounts"]);
        Assert.Null(spec["HostConfig"]!["Binds"]);
        Assert.Equal("DELETE", calls[2].Method);
        Assert.Equal($"/v1.45/containers/{id}?force=true&v=true", calls[2].Path);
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
            return Task.FromResult(new MistyBerrySdkDockerProxyResponse(200, $$"""{"Id":"{{image}}"}"""));
        }, default);
        Assert.NotEqual(template.Fingerprint(17), template.Fingerprint(28));
        var unit = new string('a', 24);
        var id = new string('b', 64);
        var calls = new List<MistyBerrySdkDockerProxyRequest>();
        var container = new SelkiesContainer((request, _) =>
        {
            calls.Add(request);
            return Task.FromResult(calls.Count switch
            {
                1 => new MistyBerrySdkDockerProxyResponse(201, $$"""{"Id":"{{id}}"}"""),
                2 when fail => new MistyBerrySdkDockerProxyResponse(500, ""),
                3 when fail => new MistyBerrySdkDockerProxyResponse(304, ""),
                _ => new MistyBerrySdkDockerProxyResponse(204, ""),
            });
        }, unit);
        var bridge = "/run/mistyberry-iso/mistyberry-browser/" + unit;
        await Assert.ThrowsAsync<BrowserApiException>(() => container.StartAsync(template, "/tmp", 960, 600, default));
        Assert.Empty(calls);
        var start = container.StartAsync(template, bridge, 960, 600, default);
        if (fail)
        {
            var error = await Assert.ThrowsAsync<BrowserApiException>(() => start);
            Assert.Equal("selkies_start_failed", error.ErrorCode);
        }
        else
        {
            await start;
        }
        await container.StopAsync();
        await container.StopAsync();
        var spec = JsonNode.Parse(calls[0].BodyJson!)!;
        Assert.Equal(image, spec["Image"]!.ToString());
        var startup = spec["Entrypoint"]![2]!.ToString();
        Assert.Contains("--manual-resolution false", startup);
        Assert.Contains("--disable-background-mode", startup);
        Assert.Contains("--proxy-server=http://127.0.0.1:18080", startup);
        Assert.DoesNotContain("host-resolver-rules", startup);
        Assert.DoesNotContain("--no-sandbox", startup);
        var host = spec["HostConfig"]!;
        Assert.Equal("none", host["NetworkMode"]!.ToString());
        Assert.Equal(768, host["PidsLimit"]!.GetValue<int>());
        Assert.Equal(4294967296L, host["Memory"]!.GetValue<long>());
        Assert.Equal(host["Memory"]!.ToString(), host["MemorySwap"]!.ToString());
        Assert.Equal(1073741824, host["ShmSize"]!.GetValue<int>());
        Assert.Null(host["Devices"]);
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
