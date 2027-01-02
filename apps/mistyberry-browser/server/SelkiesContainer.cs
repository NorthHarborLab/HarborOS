using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 仅经已授权的内核代理管理单次会话的固定规格容器, 不向浏览器提供 Docker 套接字
/// </summary>
/// <param name="send">绑定应用身份的 Docker 请求委托</param>
/// <param name="unitId">服务端生成的桥接目录名</param>
/// <param name="personal">是否只启动窗口桥和人工桌面</param>
internal sealed partial class SelkiesContainer(
    Func<MistyBerrySdkDockerProxyRequest, CancellationToken, Task<MistyBerrySdkDockerProxyResponse>> send, string unitId, bool personal = false)
{
    /// <summary>
    /// 包版本对应的本地预置镜像, 不允许客户端指定或请求在线拉取
    /// </summary>
    internal const string Image = Repository + ":" + Tag;

    /// <summary>
    /// 应用独占的本地镜像名称
    /// </summary>
    internal const string Repository = "mistyberry-browser-selkies";

    /// <summary>
    /// 与应用版本独立的桌面运行环境版本
    /// </summary>
    internal const string Tag = "0.2.5";

    /// <summary>
    /// 仅在创建成功后记录引擎返回的完整容器编号, 禁止按可复用名称删除容器
    /// </summary>
    private string? _id;

    /// <summary>
    /// 不允许在容器启动后更改会话类型
    /// </summary>
    internal bool Personal { get; } = personal;

    /// <summary>
    /// 隐藏容器守护程序的内部路径和诊断详情
    /// </summary>
    /// <returns>客户端可识别的运行环境错误</returns>
    internal static BrowserApiException Unavailable() => new(503, "selkies_unavailable",
        "无法启动容器桌面，请检查 Docker 授权、本地镜像和 Chrome 沙箱",
        "Check Docker access, the local Selkies image and the Chrome sandbox");

    /// <summary>
    /// 区分应用能力缺失与宿主 Docker 服务故障, 不暴露代理返回的原始错误
    /// </summary>
    /// <param name="status">镜像查询或能力网关返回的状态码</param>
    /// <returns>可向用户显示的镜像检查错误</returns>
    private static BrowserApiException InspectionFailed(int status) => status is 401 or 403
        ? new(403, "selkies_docker_denied",
            "Docker 访问被拒绝，请在软件中心检查 MistyBerry Browser 的 host.docker 权限",
            "Docker access denied. Check the host.docker permission for MistyBerry Browser in Software Center")
        : new(503, "selkies_docker_unavailable",
            "无法查询本地镜像，请检查宿主机的 Docker 服务和 HostAgent",
            "Cannot inspect the local image. Check Docker and HostAgent on the host");

    /// <summary>
    /// 只读检查固定标签的本地镜像和随包策略, 后续只按不可变镜像编号创建
    /// </summary>
    /// <param name="inspect">内核 Docker 代理的只读查询委托</param>
    /// <param name="ct">查询取消信号</param>
    /// <returns>绑定实际镜像和安全策略的启动规格</returns>
    internal static async Task<Template> ResolveAsync(
        Func<MistyBerrySdkDockerProxyRequest, CancellationToken, Task<MistyBerrySdkDockerProxyResponse>> inspect, CancellationToken ct)
    {
        try
        {
            var result = await inspect(new("GET", $"/v1.45/images/{Image}/json"), ct);
            if (result.StatusCode == 404)
            {
                throw new BrowserApiException(503, "selkies_image_missing",
                    $"宿主机缺少镜像 {Image}，请在「会话仓与代理」中检查镜像并选择「构建并授权」",
                    $"Missing {Image}. In Profiles & Proxy, check the image and select Build and authorize");
            }
            if (result.StatusCode != 200)
            {
                throw InspectionFailed(result.StatusCode);
            }
            using var doc = JsonDocument.Parse(result.Body);
            if (!doc.RootElement.TryGetProperty("Id", out var id) || id.ValueKind != JsonValueKind.String ||
                id.GetString() is not { Length: 71 } image || !image.StartsWith("sha256:", StringComparison.Ordinal) ||
                image[7..].Any(c => !char.IsAsciiHexDigitLower(c)))
            {
                throw InspectionFailed(result.StatusCode);
            }
            var security = await SecurityAsync(ct);
            var helper = Path.Combine(BrowserRuntimeProbe.ResolveReadOnlySandboxAssetsDirectory(), "mistyberry-browser-netbridge");
            if (!File.Exists(helper))
            {
                return new Template(image, security);
            }
            await using var input = File.OpenRead(helper);
            var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(input, ct));
            var portal = Path.Combine(Path.GetDirectoryName(helper)!, "mistyberry-browser-portal");
            await using var portalInput = File.OpenRead(portal);
            var portalDigest = Convert.ToHexStringLower(await SHA256.HashDataAsync(portalInput, ct));
            await using var store = File.OpenRead(Path.Combine(Path.GetDirectoryName(helper)!, "chrome-web-store.json"));
            var storeDigest = Convert.ToHexStringLower(await SHA256.HashDataAsync(store, ct));
            return new Template(image, security, helper, digest + ":" + portalDigest + ":" + storeDigest, portal);
        }
        catch (MistyBerrySdkException error)
        {
            throw InspectionFailed(error.StatusCode);
        }
        catch (IOException)
        {
            throw new BrowserApiException(503, "selkies_policy_unavailable",
                "无法读取容器隔离策略，请重新安装 MistyBerry Browser",
                "Cannot read the container policy. Reinstall MistyBerry Browser");
        }
        catch (Exception error) when (error is JsonException or HttpRequestException)
        {
            throw InspectionFailed(503);
        }
    }

    /// <summary>
    /// 会话和镜像验收共用同一份随包隔离策略
    /// </summary>
    /// <param name="ct">读取取消信号</param>
    /// <returns>已序列化的固定安全选项</returns>
    internal static async Task<string> SecurityAsync(CancellationToken ct)
    {
        var assets = BrowserRuntimeProbe.ResolveReadOnlySandboxAssetsDirectory();
        var policy = await File.ReadAllTextAsync(Path.Combine(assets, "selkies-seccomp.json"), ct);
        return JsonSerializer.Serialize(new[] { "no-new-privileges=true", "seccomp=" + policy },
            BrowserJsonContext.Default.StringArray);
    }

    /// <summary>
    /// 从签名应用读取固定入口, 旧镜像也使用相同的显示与网络设置
    /// </summary>
    /// <returns>仅接收屏幕尺寸和固定模式的入口数组</returns>
    private static string StartupCommand()
    {
        using var stream = typeof(SelkiesContainer).Assembly.GetManifestResourceStream("MistyBerry.Browser.Server.SelkiesStartup")
            ?? throw new InvalidOperationException("缺少容器启动入口");
        using var reader = new StreamReader(stream);
        return JsonSerializer.Serialize(new[] { "/bin/bash", "-c", reader.ReadToEnd(), "mistyberry-selkies" },
            BrowserJsonContext.Default.StringArray);
    }

    /// <summary>
    /// 将批准内容与实际发送的 Docker 请求绑定, 仅目录编号和屏幕尺寸按会话生成
    /// </summary>
    /// <param name="imageId">本机经过格式检查的镜像编号</param>
    /// <param name="security">随包只读安全选项</param>
    /// <param name="helper">随包安装的个人桌面桥绝对路径</param>
    /// <param name="digest">只读桌面桥文件摘要</param>
    /// <param name="portal">随包只读挂载的文件选择与书签服务</param>
    /// <param name="options">经用户授权的资源上限与区域配置</param>
    internal sealed class Template(string imageId, string security, string? helper = null, string? digest = null, string? portal = null,
        DesktopOptions? options = null)
    {
        /// <summary>
        /// 固定在创建与复核摘要时使用同一组参数
        /// </summary>
        internal DesktopOptions Desktop { get; } = (options ?? new DesktopOptions()).Validate();

        /// <summary>
        /// 保持镜像编号与只读策略不变, 绑定账号级桌面设置
        /// </summary>
        /// <param name="settings">已验证的桌面配置</param>
        /// <returns>带配置的不可变容器模板</returns>
        internal Template Configure(DesktopOptions settings) => new(imageId, security, helper, digest, portal, settings);

        /// <summary>
        /// 已完成格式校验的本机镜像编号, 仅供临时自检容器使用
        /// </summary>
        internal string ImageId => imageId;

        /// <summary>
        /// 核对正式标签仍指向刚通过自检的镜像
        /// </summary>
        /// <param name="expected">通过自检的镜像编号</param>
        /// <returns>当前标签是否与已验证镜像一致</returns>
        internal bool Matches(string expected) => imageId == expected;

        /// <summary>
        /// 个人启动要求已校验随包桥接文件, 不使用旧镜像内的管道实现回退
        /// </summary>
        internal bool HasHelper => helper is not null && digest is not null;

        /// <summary>
        /// 按账号计算授权摘要, 替换镜像或变更隔离规则后旧授权失效
        /// </summary>
        /// <param name="account">由网关验证的账号</param>
        /// <returns>固定规格的摘要, 不包含会话数据或提权凭据</returns>
        internal string Fingerprint(long account) => Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{account}:{Image}:{digest}:{BuildBody(new string('0', 24), 1280, 720)}:" +
                BuildBody(new string('0', 24), 1280, 720, true))));

        /// <summary>
        /// 生成受限的无网络临时容器请求, 不将网页地址写入容器配置
        /// </summary>
        /// <param name="unitId">服务端生成的桥接目录名</param>
        /// <param name="width">已限制的屏幕宽度</param>
        /// <param name="height">已限制的屏幕高度</param>
        /// <param name="personal">为个人浏览附加单个私有只读程序</param>
        /// <returns>用于批准和启动的同一容器规格</returns>
        internal string BuildBody(string unitId, int width, int height, bool personal = false)
        {
            var mount = personal && HasHelper
                ? $$""",{"Type":"bind","Source":{{JsonSerializer.Serialize(helper, BrowserJsonContext.Default.String)}},"Target":"/usr/local/bin/mistyberry-browser-netbridge","ReadOnly":true}"""
                : "";
            if (portal is not null)
            {
                mount += $$""",{"Type":"bind","Source":{{JsonSerializer.Serialize(portal, BrowserJsonContext.Default.String)}},"Target":"/usr/local/bin/mistyberry-browser-portal","ReadOnly":true}""";
            }
            if (Desktop.WebStore)
            {
                if (portal is null)
                {
                    throw Unavailable();
                }
                var source = Path.Combine(Path.GetDirectoryName(portal)!, "chrome-web-store.json");
                mount += $$""",{"Type":"bind","Source":{{JsonSerializer.Serialize(source, BrowserJsonContext.Default.String)}},"Target":"/etc/opt/chrome/policies/managed/mistyberry-extras.json","ReadOnly":true}""";
            }
            var locale = Desktop.Locale.Replace('-', '_') + ".UTF-8";
            var env = JsonSerializer.Serialize(new[] { "LANG=" + locale, "LC_ALL=" + locale, "TZ=" + Desktop.TimeZone },
                BrowserJsonContext.Default.StringArray);
            var memory = Desktop.MemoryMiB * 1048576L;
            var mode = personal ? "personal" : "collaboration";
            return $$"""
                {
                  "Image":"{{imageId}}","User":"65534:65534","Entrypoint":{{StartupCommand()}},"Cmd":["{{width}}","{{height}}","{{mode}}"],
                  "Env":{{env}},"Labels":{"mistyberry.browser.unit":"{{unitId}}"},
                  "HostConfig":{
                    "NetworkMode":"none","ReadonlyRootfs":true,"CapDrop":["ALL"],"Init":true,
                    "AutoRemove":true,"SecurityOpt":{{security}},
                    "Mounts":[{"Type":"bind","Source":"/run/mistyberry-iso/mistyberry-browser/{{unitId}}","Target":"/sandbox"}{{mount}}],
                    "Tmpfs":{"/tmp":"rw,nosuid,nodev,noexec,size=256m,mode=1777"},
                    "ShmSize":{{Desktop.ShmMiB * 1048576L}},"Memory":{{memory}},"MemorySwap":{{memory}},
                    "NanoCpus":{{Desktop.CpuMilli * 1000000L}},"PidsLimit":768,"LogConfig":{"Type":"none"}
                  }
                }
                """;
        }
    }

    /// <summary>
    /// 启动已批准的镜像和规格, 仅绑定会话目录及签名包中的固定只读程序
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
            bridge != "/run/mistyberry-iso/mistyberry-browser/" + unitId ||
            width is < 640 or > 2560 || height is < 480 or > 1440)
        {
            throw Unavailable();
        }
        if (Personal && !template.HasHelper)
        {
            throw Unavailable();
        }
        var body = template.BuildBody(unitId, width, height, Personal);
        ct.ThrowIfCancellationRequested();
        var result = await send(new("POST", "/v1.45/containers/create", body), CancellationToken.None);
        if (result.StatusCode != 201)
        {
            throw new BrowserApiException(503, "selkies_create_failed",
                "Docker 未能创建容器，请检查宿主机资源和 Docker 日志",
                "Docker could not create the container. Check host resources and Docker logs");
        }
        using var doc = JsonDocument.Parse(result.Body);
        if (!doc.RootElement.TryGetProperty("Id", out var property) || property.GetString() is not { Length: 64 } id ||
            id.Any(c => !char.IsAsciiHexDigitLower(c)))
        {
            throw Unavailable();
        }
        _id = id;
        Desktop = template.Desktop;
        ct.ThrowIfCancellationRequested();
        var start = await send(new("POST", $"/v1.45/containers/{id}/start"), CancellationToken.None);
        if (start.StatusCode != 204)
        {
            throw new BrowserApiException(503, "selkies_start_failed",
                "Docker 未能启动容器，请检查挂载和隔离配置",
                "Docker could not start the container. Check mounts and isolation settings");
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
