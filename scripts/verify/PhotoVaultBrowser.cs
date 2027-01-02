using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 通过受限桌面桥在浏览器中执行私密相册完整往返, 后端和文件服务均为隔离的原生包
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 只转发测试账号当前相册所需的接口, 不输出浏览器中的凭据和文件内容
    /// </summary>
    /// <param name="source">测试目录的授权标识</param>
    /// <param name="key">允许读取的唯一媒体版本</param>
    /// <param name="digest">解密后应匹配的合成样本摘要</param>
    /// <returns>浏览器验证任务</returns>
    private async Task VerifyBrowserVaultAsync(string source, string key, string digest)
    {
        var script = Path.GetFullPath("../../../../../apps/mistyberry-photos/benchmarks/vault-browser.mjs", AppContext.BaseDirectory);
        using var process = Process.Start(new ProcessStartInfo("node")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, ArgumentList = { script, digest }
        }) ?? throw new InvalidOperationException();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            var exported = 0;
            while (await process.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
            {
                using var data = JsonDocument.Parse(line);
                var api = data.RootElement.GetProperty("path").GetString();
                var post = data.RootElement.GetProperty("method").GetString() == "POST";
                if (post ? api is not ("/privacy" or "/vault") :
                    api is not ("/gallery" or "/sources" or "/settings") &&
                    api != $"/media/{source}/{key}/info" && api != $"/media/{source}/{key}/0")
                {
                    throw new InvalidOperationException("浏览器请求超出验收范围");
                }
                using var req = new HttpRequestMessage(post ? HttpMethod.Post : HttpMethod.Get, "apps/mistyberry-photos" + api);
                req.Headers.Add("X-MistyBerry-Shell", "1");
                if (post)
                {
                    var body = data.RootElement.GetProperty("body");
                    if (api == "/vault" && body.GetProperty("action").GetString() == "commit")
                    {
                        exported++;
                    }
                    req.Content = new StringContent(body.GetRawText(), Encoding.UTF8, "application/json");
                }
                using var response = await _client!.SendAsync(req, timeout.Token);
                var result = new JsonObject
                {
                    ["status"] = (int)response.StatusCode,
                    ["bodyText"] = await response.Content.ReadAsStringAsync(timeout.Token), ["headers"] = new JsonObject()
                };
                await process.StandardInput.WriteLineAsync(result.ToJsonString().AsMemory(), timeout.Token);
            }
            await process.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, process.ExitCode);
            Assert.Equal(2, exported);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
    }
}
