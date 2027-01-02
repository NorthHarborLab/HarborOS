using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using static MistyBerry.Mind.Server.MindWorkshopEndpoints;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 用户选定图片的离线文字预览, 不接收路径, 不写入私库
/// </summary>
internal static class MindDocument
{
    /// <summary>
    /// 只对明确批准的本次灰度像素执行识别
    /// </summary>
    /// <param name="ctx">前台请求</param>
    /// <param name="body">有界灰度平面</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>候选原文行</returns>
    internal static async Task<IResult> ReadAsync(HttpContext ctx, JsonObject body, CancellationToken ct)
    {
        _ = ctx.GetMistyBerryCaller();
        if (!Flag(body["confirmed"]) || body["width"] is not JsonValue w || !w.TryGetValue<int>(out var width) ||
            body["height"] is not JsonValue h || !h.TryGetValue<int>(out var height) ||
            width is < 16 or > 1024 || height is < 16 or > 1024 || width * height > 524288)
        {
            throw Invalid();
        }
        var encoded = Text(body["pixels"]);
        var pixels = new byte[width * height];
        if (encoded.Length > 700000 || !Convert.TryFromBase64String(encoded, pixels, out var size) || size != pixels.Length)
        {
            throw Invalid();
        }
        var lines = await RecognizeAsync(width, height, pixels, ct);
        if (lines is null)
        {
            throw new MindApiException(503, "ocr_unavailable", "请检查本机隔离环境和中英文识别包", "Check local isolation and OCR language packs.");
        }
        return Results.Json(new JsonObject { ["text"] = lines }, MindJsonContext.Default.JsonObject);
    }

    /// <summary>
    /// 在无网络无用户目录的隔离环境中将定长图像送入本地识别器
    /// </summary>
    /// <param name="width">已校验宽度</param>
    /// <param name="height">已校验高度</param>
    /// <param name="pixels">用户选择的单通道图像</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>候选文字或不可用</returns>
    private static async Task<string?> RecognizeAsync(int width, int height, byte[] pixels, CancellationToken ct)
    {
        var info = new ProcessStartInfo("/usr/bin/bwrap")
        {
            UseShellExecute = false, RedirectStandardError = true, RedirectStandardInput = true, RedirectStandardOutput = true
        };
        info.Environment.Clear();
        foreach (var part in new[] { "--unshare-all", "--die-with-parent", "--new-session", "--cap-drop", "ALL",
            "--ro-bind", "/usr", "/usr", "--symlink", "usr/lib", "/lib", "--symlink", "usr/lib64", "/lib64",
            "--dev", "/dev", "--tmpfs", "/tmp", "--chdir", "/tmp", "--setenv", "OMP_THREAD_LIMIT", "1",
            "--", "/usr/bin/tesseract", "stdin", "stdout", "-l", "chi_sim+eng", "--psm", "6" })
        {
            info.ArgumentList.Add(part);
        }
        using var child = new Process { StartInfo = info };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            child.Start();
            try
            {
                var token = timeout.Token;
                var output = child.StandardOutput.ReadToEndAsync(token);
                var errors = child.StandardError.ReadToEndAsync(token);
                var input = child.StandardInput.BaseStream;
                await input.WriteAsync(Encoding.ASCII.GetBytes($"P5\n{width} {height}\n255\n"), token);
                await input.WriteAsync(pixels, token);
                child.StandardInput.Close();
                await child.WaitForExitAsync(token);
                await errors;
                var text = await output;
                return child.ExitCode == 0 && text.Length <= 32000 ? text : null;
            }
            finally
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                }
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }
}
