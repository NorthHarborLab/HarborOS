using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 定义主脑访问内核 SDK 语音合成与音频转写受控端点的抽象契约, 支持离线单测替身注入
/// </summary>
internal interface IMindSpeechBridge
{
 /// <summary>
 /// 查询当前账号在系统 AI 配置中可用的语音合成与转写模型目录
 /// </summary>
 /// <param name="traceId">显式前台在途调用链路追踪标识</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>可用语音模型目录</returns>
    Task<MindSpeechCatalogDto> GetSpeechCatalogAsync(string? traceId, CancellationToken ct = default);

 /// <summary>
 /// 调用内核受预算门控保护的语音合成端点将精炼口语文本合成为音频
 /// </summary>
 /// <param name="input">合成请求参数</param>
 /// <param name="traceId">显式前台在途调用链路追踪标识</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>合成成功时返回音频输出, 未配置语音模型时返回空值供前端平滑回退</returns>
    Task<MindSpeechSynthesizeOutput?> TrySynthesizeAsync(
        MindSpeechSynthesizeInput input,
        string? traceId,
        CancellationToken ct = default);

 /// <summary>
 /// 调用内核受预算门控保护的音频转文字端点执行语音识别
 /// </summary>
 /// <param name="input">音频转写请求</param>
 /// <param name="traceId">显式前台在途调用链路追踪标识</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>识别文本与计费回执</returns>
    Task<MindAudioTranscribeOutput> TranscribeAsync(
        MindAudioTranscribeInput input,
        string? traceId,
        CancellationToken ct = default);
}

/// <summary>
/// 经内核 SDK Unix 域套接字并携带显式在途调用身份访问受控语音合成与识别端点
/// </summary>
internal sealed class MindKernelSpeechClient : IMindSpeechBridge, IDisposable
{
 /// <summary>
 /// 指向内核 SDK 套接字的专用 HttpClient, 当脱离内核独立本地预览时为空
 /// </summary>
    private readonly HttpClient? _http;

 /// <summary>
 /// 根据应用运行时环境变量初始化内核 SDK 语音桥接客户端
 /// </summary>
 /// <param name="runtime">MistyBerry 应用运行时配置</param>
    public MindKernelSpeechClient(MistyBerryAppRuntime runtime)
    {
        var socketPath = Environment.GetEnvironmentVariable("MISTYBERRY_KERNEL_SDK_SOCKET");
        var instanceToken = Environment.GetEnvironmentVariable("MISTYBERRY_APP_INSTANCE_TOKEN");
        _ = runtime;
        if (!string.IsNullOrWhiteSpace(socketPath) && !string.IsNullOrWhiteSpace(instanceToken))
        {
            var handler = new SocketsHttpHandler
            {
                UseCookies = false,
                UseProxy = false,
                ConnectCallback = async (_, ct) =>
                {
                    var sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                    try
                    {
                        await sock.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct).ConfigureAwait(false);
                        return new NetworkStream(sock, ownsSocket: true);
                    }
                    catch
                    {
                        sock.Dispose();
                        throw;
                    }
                },
            };
            _http = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(45),
            };
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", instanceToken.Trim());
        }
    }

 /// <summary>
 /// 查询内核当前已启用的语音合成与语音转写模型目录, 离线或无套接字时返回空目录
 /// </summary>
 /// <param name="traceId">在途请求追踪标识</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>语音目录快照</returns>
    public async Task<MindSpeechCatalogDto> GetSpeechCatalogAsync(string? traceId, CancellationToken ct = default)
    {
        if (_http is null || string.IsNullOrWhiteSpace(traceId))
        {
            return new MindSpeechCatalogDto([], []);
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "http://localhost/sdk/v1/ai/speech/models");
            req.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderTraceId, traceId.Trim());
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new MindSpeechCatalogDto([], []);
            }

            var dto = await JsonSerializer.DeserializeAsync(
                await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false),
                MindJsonContext.Default.MindSpeechCatalogDto,
                ct).ConfigureAwait(false);
            return dto ?? new MindSpeechCatalogDto([], []);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
        {
            return new MindSpeechCatalogDto([], []);
        }
    }

 /// <summary>
 /// 请求内核合成单段精炼语音, 若未配置语音合成模型则返回空值以便前端无缝回退浏览器语音合成
 /// </summary>
 /// <param name="input">合成参数</param>
 /// <param name="traceId">在途请求追踪标识</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>音频 Base64 结果或空值</returns>
    public async Task<MindSpeechSynthesizeOutput?> TrySynthesizeAsync(
        MindSpeechSynthesizeInput input,
        string? traceId,
        CancellationToken ct = default)
    {
        if (_http is null || string.IsNullOrWhiteSpace(traceId))
        {
            return null;
        }

        try
        {
            var json = JsonSerializer.Serialize(input, MindJsonContext.Default.MindSpeechSynthesizeInput);
            using var req = new HttpRequestMessage(HttpMethod.Post, "http://localhost/sdk/v1/ai/speech/synthesize")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderTraceId, traceId.Trim());
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.ServiceUnavailable || !resp.IsSuccessStatusCode)
            {
                return null;
            }

            return await JsonSerializer.DeserializeAsync(
                await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false),
                MindJsonContext.Default.MindSpeechSynthesizeOutput,
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
        {
            return null;
        }
    }

 /// <summary>
 /// 请求内核执行音频转写, 未配置语音识别模型时抛出带稳定错误码的 503 异常
 /// </summary>
 /// <param name="input">音频转写输入</param>
 /// <param name="traceId">在途请求追踪标识</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>识别文本与成本回执</returns>
    public async Task<MindAudioTranscribeOutput> TranscribeAsync(
        MindAudioTranscribeInput input,
        string? traceId,
        CancellationToken ct = default)
    {
        if (_http is null || string.IsNullOrWhiteSpace(traceId))
        {
            throw new MindApiException(
                503,
                "speech_model_not_configured",
                "系统尚未配置语音转写模型，可使用浏览器实时语音识别或直接输入文字交流",
                "No speech transcription model is configured; use browser speech recognition or type text directly");
        }

        var json = JsonSerializer.Serialize(input, MindJsonContext.Default.MindAudioTranscribeInput);
        using var req = new HttpRequestMessage(HttpMethod.Post, "http://localhost/sdk/v1/ai/audio/transcriptions")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderTraceId, traceId.Trim());
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            throw new MindApiException(
                503,
                "speech_model_not_configured",
                "系统尚未配置语音转写模型，可使用浏览器实时语音识别或直接输入文字交流",
                "No speech transcription model is configured; use browser speech recognition or type text directly");
        }

        if ((int)resp.StatusCode == 429)
        {
            throw new MindApiException(
                429,
                "ai_budget_exceeded",
                "当日 AI 语音预算已用尽，已为您保留零成本文字与离线规则交流",
                "Daily AI speech budget exceeded; zero-cost text and offline rule chat remain available");
        }

        if (!resp.IsSuccessStatusCode)
        {
            throw new MindApiException(
                502,
                "ai_upstream_failed",
                "上游语音识别服务暂时不可用，请改用文字输入交流",
                "Upstream speech recognition failed; please use text input instead");
        }

        var output = await JsonSerializer.DeserializeAsync(
            await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false),
            MindJsonContext.Default.MindAudioTranscribeOutput,
            ct).ConfigureAwait(false);
        return output ?? throw new MindApiException(502, "ai_upstream_failed", "语音转写返回为空", "Empty transcription payload");
    }

 /// <summary>
 /// 释放内部套接字 HTTP 客户端资源
 /// </summary>
    public void Dispose()
    {
        _http?.Dispose();
    }
}
