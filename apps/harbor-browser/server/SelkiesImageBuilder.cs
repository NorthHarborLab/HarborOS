using System.Text;
using System.Text.Json;
using Harbor.AppSdk;

namespace Harbor.Browser.Server;

/// <summary>
/// 仅向内核代理提交签名包中的固定构建材料, 将通过桌面验收的镜像发布到本地
/// </summary>
/// <param name="send">当前前台身份的 Docker 请求</param>
/// <param name="stream">当前前台身份的流式 Docker 请求</param>
internal sealed class SelkiesImageBuilder(
    Func<HarborSdkDockerProxyRequest, CancellationToken, Task<HarborSdkDockerProxyResponse>> send,
    Func<HarborSdkDockerStreamRequest, CancellationToken, Task<HttpResponseMessage>> stream)
{
    /// <summary>
    /// 不把构建日志中的宿主路径或代理凭据返回给前端
    /// </summary>
    /// <returns>可安全展示的构建错误</returns>
    internal static BrowserApiException Failed() => new(503, "selkies_build_failed",
        "镜像构建失败，请检查 Docker BuildKit、磁盘空间和到 Docker Hub、Debian、Google、PyPI 的网络连接",
        "Image build failed. Check Docker BuildKit, disk space and access to Docker Hub, Debian, Google and PyPI");

    /// <summary>
    /// 无标签构建后先验收, 发布前再次确认目标标签仍不存在
    /// </summary>
    /// <param name="ct">前台取消或构建超时信号</param>
    /// <returns>通过自检的不可变镜像编号</returns>
    internal async Task<string> BuildAsync(CancellationToken ct)
    {
        var context = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "selkies-build.tar"), ct);
        var body = new UTF8Encoding(false, true).GetString(context);
        using var response = await stream(new("POST",
            "/v1.45/build?version=2&platform=linux%2Famd64&rm=1&forcerm=1", body, 900), ct);
        if (!response.IsSuccessStatusCode)
        {
            throw Failed();
        }
        var image = await ReadResultAsync(await response.Content.ReadAsStreamAsync(ct), ct);
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "selkies-check.sh"), ct);
        await CheckAsync(image, script, ct);
        var current = await send(new("GET", $"/v1.45/images/{SelkiesContainer.Image}/json"), ct);
        if (current.StatusCode != 404)
        {
            throw new BrowserApiException(409, "selkies_image_changed",
                "镜像状态已变化，请重新检查", "Image state changed. Check again");
        }
        var tag = await send(new("POST",
            $"/v1.45/images/{image}/tag?repo={SelkiesContainer.Repository}&tag={SelkiesContainer.Tag}"), ct);
        if (tag.StatusCode != 201)
        {
            throw Failed();
        }
        return image;
    }

    /// <summary>
    /// 消费构建事件到结尾, 只接受 BuildKit 的最终镜像编号, 拒绝流内错误和中断
    /// </summary>
    /// <param name="source">内核转发的构建事件流</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>已校验的镜像编号</returns>
    internal static async Task<string> ReadResultAsync(Stream source, CancellationToken ct)
    {
        using var reader = new StreamReader(source);
        string? image = null;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            using var doc = JsonDocument.Parse(line);
            var item = doc.RootElement;
            if (item.ValueKind != JsonValueKind.Object || item.TryGetProperty("error", out _) ||
                item.TryGetProperty("errorDetail", out _))
            {
                throw Failed();
            }
            if (item.TryGetProperty("id", out var kind) && kind.ValueKind == JsonValueKind.String &&
                kind.ValueEquals("moby.image.id") &&
                item.TryGetProperty("aux", out var aux) && aux.ValueKind == JsonValueKind.Object &&
                aux.TryGetProperty("ID", out var id) && id.ValueKind == JsonValueKind.String)
            {
                image = id.GetString();
            }
        }
        if (image is not { Length: 71 } || !image.StartsWith("sha256:", StringComparison.Ordinal) ||
            image[7..].Any(c => !char.IsAsciiHexDigitLower(c)))
        {
            throw Failed();
        }
        return image;
    }

    /// <summary>
    /// 用临时内存目录在无网容器内检查音频和真实 Chrome 截图, 退出后按完整编号回收
    /// </summary>
    /// <param name="image">本次构建返回的镜像编号</param>
    /// <param name="script">随包签名的自检脚本</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>完成临时桌面验收的任务</returns>
    internal async Task CheckAsync(string image, string script, CancellationToken ct)
    {
        var command = JsonSerializer.Serialize(new[] { "/bin/bash", "-ec", script }, BrowserJsonContext.Default.StringArray);
        var security = await SelkiesContainer.SecurityAsync(ct);
        var body = $$"""
            {
              "Image":"{{image}}","User":"65534:65534","Entrypoint":{{command}},"Cmd":[],
              "HostConfig":{
                "NetworkMode":"none","ReadonlyRootfs":true,"CapDrop":["ALL"],"Init":true,"SecurityOpt":{{security}},
                "Tmpfs":{"/tmp":"rw,nosuid,nodev,noexec,size=256m,mode=1777","/sandbox":"rw,nosuid,nodev,noexec,size=256m,mode=1777"},
                "ShmSize":536870912,"Memory":2147483648,"MemorySwap":2147483648,
                "NanoCpus":2500000000,"PidsLimit":768,"LogConfig":{"Type":"none"}
              }
            }
            """;
        ct.ThrowIfCancellationRequested();
        var created = await send(new("POST", "/v1.45/containers/create", body), CancellationToken.None);
        if (created.StatusCode != 201)
        {
            throw Failed();
        }
        using var doc = JsonDocument.Parse(created.Body);
        if (!doc.RootElement.TryGetProperty("Id", out var value) || value.ValueKind != JsonValueKind.String ||
            value.GetString() is not { Length: 64 } id || id.Any(c => !char.IsAsciiHexDigitLower(c)))
        {
            throw Failed();
        }
        var path = "/v1.45/containers/" + id;
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromMinutes(2));
            var started = await send(new("POST", path + "/start"), deadline.Token);
            if (started.StatusCode != 204)
            {
                throw Failed();
            }
            using var result = await stream(new("POST", path + "/wait?condition=not-running", TimeoutSeconds: 125), deadline.Token);
            result.EnsureSuccessStatusCode();
            using var status = JsonDocument.Parse(await result.Content.ReadAsStringAsync(deadline.Token));
            if (!status.RootElement.TryGetProperty("StatusCode", out var code) || !code.TryGetInt32(out var exit) || exit != 0)
            {
                throw new BrowserApiException(503, "selkies_check_failed",
                    "容器自检失败，请检查 Chrome 沙箱、音频服务和桌面启动环境",
                    "Container check failed. Check the Chrome sandbox, audio and desktop environment");
            }
        }
        finally
        {
            var removed = await send(new("DELETE", path + "?force=true&v=true"), CancellationToken.None);
            if (removed.StatusCode is not (204 or 404))
            {
                throw Failed();
            }
        }
    }
}
