using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 固定同一 GitHub 发布中的两份原始数据及其摘要
/// </summary>
/// <param name="Tag">上游发布编号</param>
/// <param name="Ip">网段文件摘要</param>
/// <param name="Site">域名文件摘要</param>
public sealed record LadderGeoRelease(string Tag, string Ip, string Site);

/// <summary>
/// 请求下载或查看指定版本
/// </summary>
/// <param name="Tag">受控发布编号</param>
internal sealed record LadderGeoDownload(string Tag);

/// <summary>
/// 返回本地可选版本和受控下载任务状态
/// </summary>
/// <param name="Selected">草稿使用版本</param>
/// <param name="Local">本地可用数据</param>
/// <param name="Remote">最近一次检查的上游列表</param>
/// <param name="Job">正在处理的版本或检查任务</param>
/// <param name="Error">脱敏的失败说明</param>
internal sealed record LadderGeoStatus(string Selected, LadderGeoRelease[] Local, LadderGeoRelease[] Remote,
    string Job, string Error);

/// <summary>
/// 管理应用私有目录下不可变的离线规则数据, 下载失败不影响已有文件及已发布策略
/// </summary>
internal sealed class LadderGeoCatalog : IDisposable
{
    /// <summary>
    /// 固定数据仓库, 不接受客户端传入的地址
    /// </summary>
    private const string Repository = "Loyalsoldier/v2ray-rules-dat";

    /// <summary>
    /// 存放成对数据和摘要清单的目录
    /// </summary>
    private readonly string _root;

    /// <summary>
    /// 宿主停止时中止下载
    /// </summary>
    private readonly CancellationToken _stopping;

    /// <summary>
    /// 仅用于受信任的 GitHub 地址, 禁止自动跳转与凭据转发
    /// </summary>
    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = ConnectAsync
    }) { Timeout = TimeSpan.FromSeconds(90), MaxResponseContentBufferSize = 48 * 1024 * 1024 };

    /// <summary>
    /// 保护版本目录与下载状态, 下载过程中不持锁
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// 本次已检查的上游版本列表
    /// </summary>
    private LadderGeoRelease[] _remote = [];

    /// <summary>
    /// 唯一在途操作的公开标识
    /// </summary>
    private string _job = "";

    /// <summary>
    /// 最近的脱敏错误
    /// </summary>
    private string _error = "";

    /// <summary>
    /// 最近一次使用的只读分类索引
    /// </summary>
    private (LadderGeoRelease Release, LadderGeoIndex Index)? _cached;

    /// <summary>
    /// 初始化应用持久化数据位置
    /// </summary>
    /// <param name="dataDir">应用数据根目录</param>
    /// <param name="stopping">停止信号</param>
    public LadderGeoCatalog(string dataDir, CancellationToken stopping)
    {
        _root = Path.Combine(dataDir, "geodata");
        _stopping = stopping;
        Directory.CreateDirectory(_root);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("MistyBerry-Ladder/1.2");
    }

    /// <summary>
    /// 释放下载连接
    /// </summary>
    public void Dispose() => _http.Dispose();

    /// <summary>
    /// 对实际连接地址进行校验, 允许 TUN 映射的虚拟公网目标
    /// </summary>
    /// <param name="context">已核对主机的 HTTPS 请求</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>不再进行二次解析的连接</returns>
    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, AddressFamily.InterNetwork, ct);
        foreach (var ip in addresses)
        {
            var b = ip.GetAddressBytes();
            if (b[0] is 0 or 10 or 127 or >= 224 || b[0] == 169 && b[1] == 254 ||
                b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 ||
                b[0] == 100 && b[1] is >= 64 and < 128)
            {
                continue;
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(ip, 443, ct);
                return new NetworkStream(socket, true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw new HttpRequestException();
    }

    /// <summary>
    /// 请求固定来源及其发布文件跳转, 只接受有界内容
    /// </summary>
    /// <param name="url">由服务构造的上游地址</param>
    /// <returns>响应字节</returns>
    private async Task<byte[]> FetchAsync(string url)
    {
        var uri = new Uri(url);
        for (var i = 0; i < 4; i++)
        {
            if (uri.Scheme != "https" || uri.Port != 443 || uri.UserInfo.Length != 0 ||
                uri.Host is not ("github.com" or "api.github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
            {
                throw new HttpRequestException();
            }

            using var response = await _http.GetAsync(uri, _stopping);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
            {
                uri = new Uri(uri, next);
                continue;
            }

            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsByteArrayAsync(_stopping);
        }

        throw new HttpRequestException();
    }

    /// <summary>
    /// 只接受固定长度的上游版本号
    /// </summary>
    /// <param name="tag">候选标签</param>
    /// <returns>是否可用作版本目录名</returns>
    private static bool Valid(string? tag) => tag is { Length: 12 } && tag.All(char.IsAsciiDigit);

    /// <summary>
    /// 从发布资产中选择精确文件名和 GitHub 返回的摘要
    /// </summary>
    /// <param name="assets">同一发布的资产</param>
    /// <param name="name">原始数据文件名</param>
    /// <returns>十六进制摘要, 缺失时返回空串</returns>
    private static string Digest(JsonElement assets, string name)
    {
        foreach (var file in assets.EnumerateArray())
        {
            if (file.GetProperty("name").GetString() == name && file.TryGetProperty("digest", out var digest) &&
                digest.GetString() is { Length: 71 } value && value.StartsWith("sha256:", StringComparison.Ordinal) &&
                value[7..].All(char.IsAsciiHexDigit))
            {
                return value[7..].ToLowerInvariant();
            }
        }

        return "";
    }

    /// <summary>
    /// 过滤不完整或预发布版本
    /// </summary>
    /// <param name="body">GitHub 版本响应</param>
    /// <returns>可下载的成对数据</returns>
    internal static LadderGeoRelease[] Parse(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        var result = new List<LadderGeoRelease>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var tag = item.GetProperty("tag_name").GetString();
            if (!Valid(tag) || item.GetProperty("draft").GetBoolean() || item.GetProperty("prerelease").GetBoolean())
            {
                continue;
            }

            var assets = item.GetProperty("assets");
            var ip = Digest(assets, "geoip.dat");
            var site = Digest(assets, "geosite.dat");
            if (ip.Length > 0 && site.Length > 0)
            {
                result.Add(new LadderGeoRelease(tag!, ip, site));
            }
        }

        return result.Count == 0 ? throw new InvalidDataException() : result.ToArray();
    }

    /// <summary>
    /// 读取原子发布的版本清单, 隐藏下载临时目录
    /// </summary>
    /// <returns>本地版本按发布时间倒序排列</returns>
    private LadderGeoRelease[] Local()
    {
        var result = new List<LadderGeoRelease>();
        foreach (var dir in Directory.EnumerateDirectories(_root).Where(x => Valid(Path.GetFileName(x))))
        {
            try
            {
                var item = JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(dir, "release.json")),
                    LadderJsonContext.Default.LadderGeoRelease);
                if (item != null && item.Tag == Path.GetFileName(dir) && File.Exists(Path.Combine(dir, "geoip.dat")) &&
                    File.Exists(Path.Combine(dir, "geosite.dat")))
                {
                    result.Add(item);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                continue;
            }
        }

        return result.OrderByDescending(x => x.Tag, StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// 获取不会暴露临时文件的界面状态
    /// </summary>
    /// <param name="selected">草稿选择的版本</param>
    /// <returns>数据与下载状态</returns>
    public LadderGeoStatus Status(LadderGeoRelease? selected)
    {
        lock (_gate)
        {
            return new LadderGeoStatus(selected?.Tag ?? "", Local(), _remote, _job, _error);
        }
    }

    /// <summary>
    /// 仅允许选择本地版本并检查内容
    /// </summary>
    /// <param name="tag">指定的本地版本</param>
    /// <returns>已验证的摘要对</returns>
    public LadderGeoRelease Resolve(string tag)
    {
        var release = Local().FirstOrDefault(x => x.Tag == tag) ?? throw new ArgumentException("缺少本地数据");
        _ = Index(release);
        return release;
    }

    /// <summary>
    /// 验证数据完整性后建立原始分类索引
    /// </summary>
    /// <param name="release">固定版本</param>
    /// <param name="ip">网段文件内容</param>
    /// <param name="site">站点文件内容</param>
    /// <returns>通过校验的索引</returns>
    internal static LadderGeoIndex Verify(LadderGeoRelease release, byte[] ip, byte[] site)
    {
        if (Convert.ToHexStringLower(SHA256.HashData(ip)) != release.Ip ||
            Convert.ToHexStringLower(SHA256.HashData(site)) != release.Site)
        {
            throw new InvalidDataException();
        }

        return new LadderGeoIndex(ip, site);
    }

    /// <summary>
    /// 按版本复用索引, 只保留最近一次加载的数据
    /// </summary>
    /// <param name="release">已选数据摘要</param>
    /// <returns>分类索引</returns>
    public LadderGeoIndex Index(LadderGeoRelease release)
    {
        lock (_gate)
        {
            if (_cached is { } cached && cached.Release == release)
            {
                return cached.Index;
            }

            if (!Valid(release.Tag))
            {
                throw new ArgumentException("无效版本");
            }

            var dir = Path.Combine(_root, release.Tag);
            try
            {
                var index = Verify(release, File.ReadAllBytes(Path.Combine(dir, "geoip.dat")),
                    File.ReadAllBytes(Path.Combine(dir, "geosite.dat")));
                _cached = (release, index);
                return index;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                throw new LadderException(409, "geo_invalid", "本地文件缺失或校验失败", ex);
            }
        }
    }

    /// <summary>
    /// 启动单个检查或下载任务, 网关返回后仍由应用生命周期管理
    /// </summary>
    /// <param name="tag">空值表示检查, 否则仅接受已检查的发布</param>
    public void Start(string? tag)
    {
        lock (_gate)
        {
            if (_job.Length > 0)
            {
                return;
            }

            var release = tag == null ? null : _remote.FirstOrDefault(x => x.Tag == tag)
                ?? throw new ArgumentException("未检查的版本");
            _job = tag ?? "check";
            _error = "";
            _ = RunAsync(release);
        }
    }

    /// <summary>
    /// 下载两份数据后校验并整体切换目录, 拒绝覆盖已缓存的同名版本
    /// </summary>
    /// <param name="release">指定版本, 空值表示仅检查上游</param>
    /// <returns>后台操作任务</returns>
    private async Task RunAsync(LadderGeoRelease? release)
    {
        var error = "";
        var temp = Path.Combine(_root, "." + Guid.NewGuid().ToString("N"));
        try
        {
            if (release == null)
            {
                var releases = Parse(await FetchAsync($"https://api.github.com/repos/{Repository}/releases?per_page=10"));
                lock (_gate)
                {
                    _remote = releases;
                }

                return;
            }

            var path = $"https://github.com/{Repository}/releases/download/{release.Tag}/";
            var ip = await FetchAsync(path + "geoip.dat");
            var site = await FetchAsync(path + "geosite.dat");
            var index = Verify(release, ip, site);
            Directory.CreateDirectory(temp);
            await File.WriteAllBytesAsync(Path.Combine(temp, "geoip.dat"), ip, _stopping);
            await File.WriteAllBytesAsync(Path.Combine(temp, "geosite.dat"), site, _stopping);
            await File.WriteAllBytesAsync(Path.Combine(temp, "release.json"),
                JsonSerializer.SerializeToUtf8Bytes(release, LadderJsonContext.Default.LadderGeoRelease), _stopping);
            Directory.Move(temp, Path.Combine(_root, release.Tag));
            lock (_gate)
            {
                _cached = (release, index);
            }
        }
        catch (Exception ex)
        {
            error = ex is InvalidDataException ? "geo_checksum" :
                ex is IOException ? "geo_save" :
                "geo_fetch";
        }
        finally
        {
            lock (_gate)
            {
                _error = error;
                _job = "";
            }

            if (Directory.Exists(temp))
            {
                Directory.Delete(temp, true);
            }
        }
    }

    /// <summary>
    /// 检查启用的分类和属性在所选版本中可用
    /// </summary>
    /// <param name="policy">准备保存或发布的策略</param>
    /// <param name="release">所选版本</param>
    public void Validate(LadderPolicyDto policy, LadderGeoRelease? release)
    {
        foreach (var term in policy.Rules.Where(x => x.Enabled).SelectMany(x => x.Conditions)
                     .Where(x => x.Kind is "GEOSITE" or "GEOIP")
                     .Concat((policy.DnsPolicy?.Rules ?? []).Where(x => x.Kind == "GEOSITE")
                         .Select(x => new LadderConditionDto("GEOSITE", x.Value, false))))
        {
            if (release == null || !Index(release).Counts.ContainsKey(term.Kind + "," + term.Value))
            {
                throw new LadderException(409, "geo_missing", "缺少启用的地理分类");
            }
        }
    }

    /// <summary>
    /// 将本次发布与数据摘要绑定, 禁用核心自行更新以保持回退可复现
    /// </summary>
    /// <param name="config">编译完成的受控配置</param>
    /// <param name="release">已下载的版本</param>
    public static void Attach(JsonObject config, LadderGeoRelease? release)
    {
        if (release != null)
        {
            config["geodata-mode"] = true;
            config["geo-auto-update"] = false;
            config["mistyberry-ladder-geo"] = JsonSerializer.SerializeToNode(release, LadderJsonContext.Default.LadderGeoRelease);
        }
    }
}
