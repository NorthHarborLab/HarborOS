using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Harbor.Photos.Server;

/// <summary>
/// 在暂停和授权约束下逐帧分析, 隐私检查只记录分类位与状态
/// </summary>
internal sealed partial class MediaEngine
{
    /// <summary>
    /// 对连续数字串执行银行卡校验
    /// </summary>
    /// <param name="digits">候选号码</param>
    /// <returns>是否通过校验</returns>
    private static bool Card(string digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var value = (digits[^(i + 1)] - '0') * (1 + i % 2);
            sum += value > 9 ? value - 9 : value;
        }
        return sum % 10 == 0 && digits.Any(d => d != digits[0]);
    }

    /// <summary>
    /// 合并中英文证件, 银行卡, 敏感截图与自定义词命中
    /// </summary>
    /// <param name="raw">瞬时识别文本</param>
    /// <param name="words">用户关键字</param>
    /// <returns>不包含识别原文的位集</returns>
    internal static int TextRisk(string raw, JsonArray words)
    {
        var text = string.Concat(raw.Where(c => !char.IsWhiteSpace(c) && c != '-')).ToUpperInvariant();
        string[] documents = ["身份证", "公民身份号码", "护照", "驾驶证", "PASSPORT", "IDENTITYCARD", "DRIVERLICENSE"];
        string[] financial = ["银行卡", "信用卡", "储蓄卡", "借记卡", "CREDITCARD", "DEBITCARD", "VALIDTHRU"];
        string[] secret = ["验证码", "密码", "私钥", "恢复码", "助记词", "聊天记录", "PASSWORD", "VERIFICATIONCODE", "PRIVATEKEY", "RECOVERYCODE", "SEEDPHRASE"];
        var risk = documents.Any(text.Contains) || Regex.IsMatch(text, @"(?<![0-9])[1-9][0-9]{5}(19|20)[0-9]{6}[0-9]{3}[0-9X](?![0-9])",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)) ? 2 : 0;
        if (financial.Any(text.Contains) || Regex.Matches(text, @"(?<![0-9])[0-9]{13,19}(?![0-9])",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)).Any(m => Card(m.Value)))
        {
            risk |= 4;
        }
        if (secret.Any(text.Contains))
        {
            risk |= 8;
        }
        if (words.Any(w => string.Concat(w!.ToString().Where(c => !char.IsWhiteSpace(c) && c != '-')) is { Length: > 0 } term &&
            text.Contains(term, StringComparison.OrdinalIgnoreCase)))
        {
            risk |= 16;
        }
        return risk;
    }

    /// <summary>
    /// 读取实时规则, 对图片或视频的分散时间点执行本地检测
    /// </summary>
    /// <param name="job">版本与规则代次</param>
    /// <param name="path">服务路径</param>
    /// <param name="bytes">图片或视频首段</param>
    /// <param name="type">受控媒体类型</param>
    /// <param name="size">原件总长度</param>
    /// <param name="ct">中止信号</param>
    /// <returns>检测及提交任务</returns>
    private async Task ScanPrivacyAsync(RenderJob job, string path, byte[] bytes, string type, long size, CancellationToken ct)
    {
        var options = await store.PrivacyOptionsAsync(job.Account, ct);
        if (options["revision"]!.GetValue<long>() != job.Revision)
        {
            return;
        }
        var flags = options["flags"]!.GetValue<int>();
        var risk = 0;
        string? text = null;
        if (type.StartsWith("video/", StringComparison.Ordinal))
        {
            if ((flags & 4) == 0 || !OperatingSystem.IsLinux() || size > 2L << 30)
            {
                throw new InvalidDataException();
            }
            var name = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            await using var file = new FileStream(name, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.Read,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            });
            File.Delete(name);
            await file.WriteAsync(bytes, ct);
            for (long pos = bytes.Length; pos < size; pos += Chunk)
            {
                var data = await ReadAsync(path + pos / Chunk, ct);
                if (data.Length != Math.Min(Chunk, size - pos))
                {
                    throw new InvalidDataException();
                }
                await file.WriteAsync(data, ct);
            }
            await file.FlushAsync(ct);
            var source = $"/proc/{Environment.ProcessId}/fd/{file.SafeFileHandle.DangerousGetHandle()}";
            var format = type switch
            {
                "video/webm" or "video/x-matroska" => "matroska",
                "video/x-msvideo" => "avi",
                "video/mp4" or "video/quicktime" => "mov",
                _ => throw new InvalidDataException()
            };
            var duration = Encoding.ASCII.GetString(await RunAsync("ffprobe", ["-v", "error", "-protocol_whitelist", "file",
                "-f", format, "-show_entries", "format=duration", "-of", "default=nw=1:nk=1", source], default, ct));
            if (!double.TryParse(duration, CultureInfo.InvariantCulture, out var seconds) || !double.IsFinite(seconds) || seconds <= 0)
            {
                throw new InvalidDataException();
            }
            for (var i = 0; i < 5; i++)
            {
                var frame = await DecodeAsync(default, format, file, 1920, false, ct, Math.Max(0, seconds - 0.25) * i / 4);
                risk |= (await DetectFrameAsync(models, job.Account, frame, "image/jpeg", options, ct)).Risk;
            }
        }
        else
        {
            (risk, text) = await DetectFrameAsync(models, job.Account, bytes, type, options, ct);
        }
        await ReadAsync(path + "info", ct);
        await store.SavePrivacyAsync(job, risk, ct, text);
    }

    /// <summary>
    /// 在同一分辨率和语言设置下读取完整文本供规则检查, 不提前裁剪
    /// </summary>
    /// <param name="bytes">原始图像</param>
    /// <param name="type">受控格式</param>
    /// <param name="ct">取消信号</param>
    /// <returns>仅供本次任务使用的文字</returns>
    private static async Task<string> RecognizeAsync(byte[] bytes, string type, CancellationToken ct)
    {
        var frame = await FrameAsync(bytes, type, 1920, false, ct);
        var raw = await RunAsync("tesseract", ["stdin", "stdout", "-l", "chi_sim+eng", "--psm", "11"], frame, ct);
        return Encoding.UTF8.GetString(raw);
    }

    /// <summary>
    /// 限制普通文字索引的长度, 避免截断代理对
    /// </summary>
    /// <param name="raw">完整识别文本</param>
    /// <returns>最多二千零四十八个编码单元</returns>
    private static string SearchText(string raw)
    {
        var text = raw.Trim();
        return text.Length <= 2048 ? text : text[..(char.IsHighSurrogate(text[2047]) ? 2047 : 2048)];
    }

    /// <summary>
    /// 执行本地视觉与文字规则, 仅无风险图片可将识别结果交给独立授权的文字索引
    /// </summary>
    /// <param name="workers">按账号隔离的模型进程</param>
    /// <param name="account">任务所有者</param>
    /// <param name="bytes">单帧媒体</param>
    /// <param name="type">图像格式</param>
    /// <param name="options">个人规则</param>
    /// <param name="ct">取消信号</param>
    /// <returns>分类位集和可复用的单帧文本, 命中风险时不返回文本</returns>
    internal static async Task<(int Risk, string? Text)> DetectFrameAsync(PhotoModelWorkers workers, long account,
        byte[] bytes, string type, JsonObject options, CancellationToken ct)
    {
        var risk = 0;
        var flags = options["flags"]!.GetValue<int>();
        if ((flags & 1) != 0)
        {
            var frame = await FrameAsync(bytes, type, 320, true, ct);
            var result = await workers.PrivacyAsync(account, frame, ct);
            if (result["score"]?.GetValue<double>() is not (>= 0 and <= 1 and var score))
            {
                throw new InvalidDataException();
            }
            risk |= score * 100 >= options["threshold"]!.GetValue<int>() ? 1 : 0;
        }
        if ((flags & 2) != 0)
        {
            var raw = await RecognizeAsync(bytes, type, ct);
            risk |= TextRisk(raw, options["words"]!.AsArray());
            return (risk, risk == 0 ? SearchText(raw) : null);
        }
        return (risk, null);
    }
}
