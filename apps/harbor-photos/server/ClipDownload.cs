using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 由相册前台逐批拉取固定版本, 网络等待不占用推理门, 不接收外部地址或凭据
/// </summary>
internal sealed partial class ClipModel
{
    /// <summary>
    /// 固定下载和离线导入共用的上游版本
    /// </summary>
    internal const string Revision = "f26904860903e70e050b8f48255e5f48401816e9";

    /// <summary>
    /// 模型目录展示的固定上游项目
    /// </summary>
    internal const string Repository = "https://huggingface.co/Xenova/chinese-clip-vit-base-patch16";

    /// <summary>
    /// 固定提交的模型地址, 与离线准备脚本使用同一版本
    /// </summary>
    private const string Origin = Repository + "/resolve/" + Revision + "/";

    /// <summary>
    /// 词表在完整文件中占用的前缀字节数, 权重范围需扣除此值
    /// </summary>
    private const int Vocabulary = 109540;

    /// <summary>
    /// 模型门内登记正在下载的账号, 避免重复请求或导入与移除交错
    /// </summary>
    private readonly HashSet<long> downloads = [];

    /// <summary>
    /// 在安装和移除使用的同一互斥门内核对私有模型, 仅报告本账号已提交的整片断点
    /// </summary>
    /// <param name="account">已认证的账号</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>制品状态, 续传偏移量和下载进行标记</returns>
    internal async Task<(string Status, long Offset, bool Downloading)> InspectArtifactAsync(long account, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var status = await ModelCatalog.InspectAsync(Location(account), Length, Model, ct);
            var offset = Offset(account);
            return (status == "missing" && offset > 0 ? "partial" : status, offset, downloads.Contains(account));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 由已认证的窗口按断点推进至多四兆字节, 保留此前完整分片, 不改变启用状态
    /// </summary>
    /// <param name="account">当前账号编号</param>
    /// <param name="offset">前台确认的下一个字节位置</param>
    /// <param name="client">禁用自动重定向和凭据的专用下载客户端</param>
    /// <param name="ct">前台请求取消信号</param>
    /// <returns>成功返回空, 失败仅返回稳定原因码</returns>
    internal async Task<string?> DownloadAsync(long account, long offset, HttpClient client, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (account <= 0 || offset != Offset(account) || Installed(account) ||
                downloads.Count >= 2 || !downloads.Add(account))
            {
                return "conflict";
            }
        }
        finally
        {
            gate.Release();
        }

        var count = (int)Math.Min(32 * PartSize, Length - offset);
        var buffer = ArrayPool<byte>.Shared.Rent(count);
        try
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(40));
                var block = buffer.AsMemory(0, count);
                if (offset == 0)
                {
                    await ReadModelAsync(client, null, block[..Vocabulary], timeout.Token);
                    if (Convert.ToHexStringLower(SHA256.HashData(block.Span[..Vocabulary])) !=
                        "45bbac6b341c319adc98a532532882e91a9cefc0329aa57bac9ae761c27b291c")
                    {
                        return "invalid";
                    }
                    block = block[Vocabulary..];
                }
                await ReadModelAsync(client, Math.Max(0, offset - Vocabulary), block, timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return "network";
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                ct.ThrowIfCancellationRequested();
                return "network";
            }

            await gate.WaitAsync(ct);
            try
            {
                await WriteBatchAsync(account, offset, buffer.AsMemory(0, count), ct);
                return null;
            }
            finally
            {
                gate.Release();
            }
        }
        catch (InvalidDataException)
        {
            return "invalid";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "storage";
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            await gate.WaitAsync(CancellationToken.None);
            try
            {
                downloads.Remove(account);
            }
            finally
            {
                gate.Release();
            }
        }
    }

    /// <summary>
    /// 逐跳核验 HTTPS 分发域名并保持字节范围, 禁止访问任意端口和泄露带签名的临时地址
    /// </summary>
    /// <param name="client">不携带用户上下文的下载客户端</param>
    /// <param name="start">权重内的起始字节, 空表示整份词表</param>
    /// <param name="target">已限定长度的目标缓冲区</param>
    /// <param name="ct">包含整批超时的取消信号</param>
    /// <returns>读满指定字节且无额外内容时完成</returns>
    private static async Task ReadModelAsync(HttpClient client, long? start, Memory<byte> target, CancellationToken ct)
    {
        var uri = new Uri(Origin + (start.HasValue ? "onnx/model_quantized.onnx" : "vocab.txt"));
        var last = start + target.Length - 1;
        for (var hop = 0; hop <= 4; hop++)
        {
            if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                uri.IdnHost is not ("huggingface.co" or "cas-bridge.xethub.hf.co" or "cdn-lfs.hf.co" or
                    "us.aws.cdn.hf.co" or "eu.aws.cdn.hf.co" or "ap.aws.cdn.hf.co"))
            {
                throw new InvalidDataException();
            }
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (start.HasValue)
            {
                request.Headers.Range = new RangeHeaderValue(start, last);
            }
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or
                HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (response.Headers.Location is not { } location || !Uri.TryCreate(uri, location, out uri))
                {
                    throw new InvalidDataException();
                }
                continue;
            }
            response.EnsureSuccessStatusCode();
            var headers = response.Content.Headers;
            var range = headers.ContentRange;
            if (headers.ContentEncoding.Count != 0 || headers.ContentLength is long size && size != target.Length ||
                (start.HasValue
                    ? response.StatusCode != HttpStatusCode.PartialContent || range is not { Unit: "bytes" } ||
                      range.From != start || range.To != last || range.Length != Length - Vocabulary
                    : response.StatusCode != HttpStatusCode.OK || range is not null))
            {
                throw new InvalidDataException();
            }
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            await stream.ReadExactlyAsync(target, ct);
            if (await stream.ReadAsync(new byte[1], ct) != 0)
            {
                throw new InvalidDataException();
            }
            return;
        }
        throw new InvalidDataException();
    }
}
