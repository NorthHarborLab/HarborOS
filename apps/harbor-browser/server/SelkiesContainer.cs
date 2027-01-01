using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Harbor.AppSdk;

namespace Harbor.Browser.Server;

/// <summary>
/// 仅经已授权的内核代理管理单次会话的固定规格容器, 不向浏览器提供 Docker 套接字
/// </summary>
/// <param name="send">绑定应用身份的 Docker 请求委托</param>
/// <param name="unitId">服务端生成的桥接目录名</param>
internal sealed class SelkiesContainer(
    Func<HarborSdkDockerProxyRequest, CancellationToken, Task<HarborSdkDockerProxyResponse>> send, string unitId)
{
    /// <summary>
    /// 包版本对应的本地预置镜像, 不允许客户端指定或请求在线拉取
    /// </summary>
    internal const string Image = "harbor-browser-selkies:0.2.0";

    /// <summary>
    /// 仅在创建成功后记录引擎返回的完整容器编号, 禁止按可复用名称删除容器
    /// </summary>
    private string? _id;

    /// <summary>
    /// 隐藏容器守护程序的内部路径和诊断详情
    /// </summary>
    /// <returns>客户端可识别的运行环境错误</returns>
    internal static BrowserApiException Unavailable() => new(503, "selkies_unavailable",
        "无法启动容器桌面，请检查 Docker 授权、本地镜像和 Chrome 沙箱",
        "Check Docker access, the local Selkies image and the Chrome sandbox");

    /// <summary>
    /// 只读检查固定标签的本地镜像和随包策略, 后续只按不可变镜像编号创建
    /// </summary>
    /// <param name="inspect">内核 Docker 代理的只读查询委托</param>
    /// <param name="ct">查询取消信号</param>
    /// <returns>绑定实际镜像和安全策略的启动规格</returns>
    internal static async Task<Template> ResolveAsync(
        Func<HarborSdkDockerProxyRequest, CancellationToken, Task<HarborSdkDockerProxyResponse>> inspect, CancellationToken ct)
    {
        try
        {
            var result = await inspect(new("GET", $"/v1.45/images/{Image}/json"), ct);
            if (result.StatusCode != 200)
            {
                throw Unavailable();
            }
            using var doc = JsonDocument.Parse(result.Body);
            if (!doc.RootElement.TryGetProperty("Id", out var id) || id.ValueKind != JsonValueKind.String ||
                id.GetString() is not { Length: 71 } image || !image.StartsWith("sha256:", StringComparison.Ordinal) ||
                image[7..].Any(c => !char.IsAsciiHexDigitLower(c)))
            {
                throw Unavailable();
            }
            var assets = BrowserRuntimeProbe.ResolveReadOnlySandboxAssetsDirectory();
            var policy = await File.ReadAllTextAsync(Path.Combine(assets, "selkies-seccomp.json"), ct);
            var security = JsonSerializer.Serialize(new[] { "no-new-privileges=true", "seccomp=" + policy },
                BrowserJsonContext.Default.StringArray);
            return new Template(image, security);
        }
        catch (Exception error) when (error is JsonException or IOException or HarborSdkException or HttpRequestException)
        {
            throw Unavailable();
        }
    }

    /// <summary>
    /// 将批准内容与实际发送的 Docker 请求绑定, 仅目录编号和屏幕尺寸按会话生成
    /// </summary>
    /// <param name="imageId">本机经过格式检查的镜像编号</param>
    /// <param name="security">随包只读安全选项</param>
    internal sealed class Template(string imageId, string security)
    {
        /// <summary>
        /// 按账号计算授权摘要, 替换镜像或变更隔离规则后旧授权失效
        /// </summary>
        /// <param name="account">由网关验证的账号</param>
        /// <returns>固定规格的摘要, 不包含会话数据或提权凭据</returns>
        internal string Fingerprint(long account) => Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{account}:{Image}:{BuildBody(new string('0', 24), 1280, 720)}")));

        /// <summary>
        /// 生成受限的无网络临时容器请求, 初始网址通过管道发送
        /// </summary>
        /// <param name="unitId">服务端生成的桥接目录名</param>
        /// <param name="width">已限制的屏幕宽度</param>
        /// <param name="height">已限制的屏幕高度</param>
        /// <returns>用于批准和启动的同一容器规格</returns>
        internal string BuildBody(string unitId, int width, int height) =>
            $$"""
                {
                  "Image":"{{imageId}}","User":"65534:65534","Cmd":["{{width}}","{{height}}"],
                  "Labels":{"harbor.browser.unit":"{{unitId}}"},
                  "HostConfig":{
                    "NetworkMode":"none","ReadonlyRootfs":true,"CapDrop":["ALL"],"Init":true,
                    "AutoRemove":true,"SecurityOpt":{{security}},
                    "Mounts":[{"Type":"bind","Source":"/run/harbor-iso/harbor-browser/{{unitId}}","Target":"/sandbox"}],
                    "Tmpfs":{"/tmp":"rw,nosuid,nodev,noexec,size=256m,mode=1777"},
                    "ShmSize":268435456,"Memory":1610612736,"MemorySwap":1610612736,
                    "NanoCpus":2500000000,"PidsLimit":256,"LogConfig":{"Type":"none"}
                  }
                }
                """;
    }

    /// <summary>
    /// 启动已批准的镜像和规格, 只允许绑定当前会话桥接目录
    /// </summary>
    /// <param name="template">已复核账号授权的固定规格</param>
    /// <param name="bridge">内核返回的专属桥接目录</param>
    /// <param name="width">虚拟屏幕宽度, 像素</param>
    /// <param name="height">虚拟屏幕高度, 像素</param>
    /// <param name="ct">启动前检查取消, 创建后即使请求取消也保留回收所需的编号</param>
    /// <returns>完成启动请求的任务</returns>
    internal async Task StartAsync(Template template, string bridge, int width, int height, CancellationToken ct)
    {
        if (unitId.Length != 24 || unitId.Any(c => !char.IsAsciiHexDigitLower(c)) ||
            bridge != "/run/harbor-iso/harbor-browser/" + unitId ||
            width is < 640 or > 2560 || height is < 480 or > 1440)
        {
            throw Unavailable();
        }
        var body = template.BuildBody(unitId, width, height);
        ct.ThrowIfCancellationRequested();
        var result = await send(new("POST", "/v1.45/containers/create", body), CancellationToken.None);
        if (result.StatusCode != 201)
        {
            throw Unavailable();
        }
        using var doc = JsonDocument.Parse(result.Body);
        if (!doc.RootElement.TryGetProperty("Id", out var property) || property.GetString() is not { Length: 64 } id ||
            id.Any(c => !char.IsAsciiHexDigitLower(c)))
        {
            throw Unavailable();
        }
        _id = id;
        ct.ThrowIfCancellationRequested();
        var start = await send(new("POST", $"/v1.45/containers/{id}/start"), CancellationToken.None);
        if (start.StatusCode != 204)
        {
            throw Unavailable();
        }
    }

    /// <summary>
    /// 先让 Chrome 刷盘, 未启动或已自动移除时也可重复回收, 失败时阻止覆盖个人仓
    /// </summary>
    /// <returns>确认容器停机的任务</returns>
    internal async Task StopAsync()
    {
        if (_id is not { } id)
        {
            return;
        }
        var path = "/v1.45/containers/" + id;
        var stop = await send(new("POST", path + "/stop?t=8"), CancellationToken.None);
        if (stop.StatusCode is not (204 or 404))
        {
            var remove = await send(new("DELETE", path + "?force=true&v=true"), CancellationToken.None);
            if (remove.StatusCode is not (204 or 404))
            {
                throw Unavailable();
            }
        }
        _id = null;
    }
}
