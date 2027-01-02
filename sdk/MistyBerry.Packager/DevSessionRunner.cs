using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Packager;

/// <summary>
/// 预览开发会话注册参数或在内核中维持会话直至用户中断
/// </summary>
internal static class DevSessionRunner
{
    /// <summary>
    /// 开发会话管理接口路径
    /// </summary>
    private const string SessionsPath = "/api/system/apps/dev-sessions";

    /// <summary>
    /// 读取并校验本地软件清单, 未提供认证时仅输出注册请求
    /// </summary>
    /// <param name="projectDirectory">项目根目录</param>
    /// <param name="options">开发命令选项</param>
    /// <returns>会话结束任务</returns>
    internal static async Task RunAsync(string projectDirectory, IReadOnlyDictionary<string, string> options)
    {
        var manifest = JsonSerializer.Deserialize(
            await File.ReadAllBytesAsync(Path.Combine(projectDirectory, MbpkgArchiveBuilder.ManifestEntryPath)),
            MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest)
            ?? throw new InvalidDataException("Empty manifest.json");
        MbpkgArchiveBuilder.ValidateManifest(manifest);

        if (!int.TryParse(options.GetValueOrDefault("--frontend-port", "5173"), out var port) || port is < 1 or > 65535)
        {
            throw new ArgumentException("Invalid --frontend-port");
        }

        var kernel = new Uri(options.GetValueOrDefault("--kernel", "http://127.0.0.1:81"), UriKind.Absolute);
        if (kernel.Scheme is not ("http" or "https") || kernel.UserInfo.Length != 0 || kernel.PathAndQuery != "/" || kernel.Fragment.Length != 0)
        {
            throw new ArgumentException("Expected HTTP(S) origin for --kernel");
        }

        var socket = Path.GetFullPath(options.GetValueOrDefault("--backend-socket", "/tmp/mistyberry-dev.sock"));
        var request = new MistyBerryDevSessionRequest(manifest.Id, port, socket, manifest);
        var cookie = options.GetValueOrDefault("--cookie") ?? Environment.GetEnvironmentVariable("MISTYBERRY_DEV_COOKIE");
        if (string.IsNullOrWhiteSpace(cookie))
        {
            Console.WriteLine($"Preview POST {new Uri(kernel, SessionsPath)} (set MISTYBERRY_DEV_COOKIE to register)");
            Console.WriteLine(JsonSerializer.Serialize(request, MistyBerryAppSdkJsonContext.Default.MistyBerryDevSessionRequest));
            return;
        }

        using (var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }))
        {
            client.BaseAddress = kernel;
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.Add("Cookie", cookie);
            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ConsoleCancelEventHandler handler = (_, e) =>
            {
                e.Cancel = true;
                stopped.TrySetResult();
            };

            Console.CancelKeyPress += handler;
            try
            {
                var session = await RegisterAsync(client, request);
                try
                {
                    Console.WriteLine($"Registered {manifest.Id} ({session.SessionId}). Press Ctrl+C to deregister.");
                    if (!string.IsNullOrWhiteSpace(session.PreviewUrl))
                    {
                        Console.WriteLine(session.PreviewUrl);
                    }

                    await stopped.Task;
                }
                finally
                {
                    using (var response = await client.DeleteAsync($"{SessionsPath}/{Uri.EscapeDataString(session.SessionId)}"))
                    {
                        response.EnsureSuccessStatusCode();
                        Console.WriteLine($"Deregistered {manifest.Id}");
                    }
                }
            }
            finally
            {
                Console.CancelKeyPress -= handler;
            }
        }
    }

    /// <summary>
    /// 注册开发会话, 内核未返回会话标识时按软件标识注销
    /// </summary>
    /// <param name="client">已设置认证的内核客户端</param>
    /// <param name="request">开发会话配置</param>
    /// <returns>可供注销的会话信息</returns>
    private static async Task<MistyBerryDevSessionResponse> RegisterAsync(HttpClient client, MistyBerryDevSessionRequest request)
    {
        var json = JsonSerializer.Serialize(request, MistyBerryAppSdkJsonContext.Default.MistyBerryDevSessionRequest);
        using (var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"))
        {
            using (var response = await client.PostAsync(SessionsPath, content))
            {
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync();
                var session = string.IsNullOrWhiteSpace(body)
                    ? null
                    : JsonSerializer.Deserialize(body, MistyBerryAppSdkJsonContext.Default.MistyBerryDevSessionResponse);
                if (session is null || string.IsNullOrWhiteSpace(session.SessionId))
                {
                    return new MistyBerryDevSessionResponse(request.AppId, session?.PreviewUrl);
                }

                if (session.SessionId is "." or "..")
                {
                    throw new InvalidDataException("Invalid session identifier");
                }

                return session;
            }
        }
    }
}
