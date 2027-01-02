using System.Security.Cryptography;
using System.Text.Json;

namespace MistyBerry.Ark;

/// <summary>
/// 离线交接入口, 不启动内核或继承旧设备的执行权限
/// </summary>
internal static class Program
{
    /// <summary>
    /// 运行单次命令, 所有失败均隐藏路径, 私密文本和密钥
    /// </summary>
    /// <param name="args">命令, 输入与分持文件路径, 目标标识及可选查询词</param>
    /// <returns>成功返回零, 用法错误返回二, 输入失效或交接失败返回一</returns>
    internal static async Task<int> Main(string[] args)
    {
        try
        {
            return await RunAsync(args, Console.Out);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or JsonException or CryptographicException
            or UnauthorizedAccessException or IOException or OverflowException or PlatformNotSupportedException
            or Microsoft.Data.Sqlite.SqliteException)
        {
            Console.Error.WriteLine(ex switch
            {
                UnauthorizedAccessException => "请复核交接身份和文件权限 / Check identity and access.",
                IOException => "请检查输入文件、介质和未使用的输出路径 / Check files and unused output paths.",
                _ => "核验失败，请检查选择期限、格式、分片和资料完整性 / Check selection age, format, shares and integrity."
            });
            return 1;
        }
    }

    /// <summary>
    /// 严格区分生成, 核对, 查询, 独立恢复和轮换, 不接受任意文件清单
    /// </summary>
    /// <param name="args">固定位置的命令参数</param>
    /// <param name="output">仅在授权验证完成后接收可读输出</param>
    /// <returns>成功返回零, 参数数量或命令不符返回二</returns>
    internal static async Task<int> RunAsync(string[] args, TextWriter output)
    {
        if (args is ["seal", var path, _, _, _, _])
        {
            var data = ArkFiles.Read(path, 1024 * 1024, ArkJson.Default.ArkSelection);
            data.Validate(true);
            using var files = await ArkReader.BuildAsync(data);
            ArkFiles.Seal(files, 1, args[2..]);
            await output.WriteLineAsync("归档已生成，请分开保管三份分片 / Sealed. Store shares separately.");
            return 0;
        }
        if (args is ["verify", _, _, _, _] or ["find" or "restore", _, _, _, _, _] or
            ["rotate", _, _, _, _, _, _, _, _])
        {
            var (data, payload, generation) = ArkFiles.Open(args[1], args[2], args[3], args[4]);
            using var verifiedFiles = payload;
            switch (args[0])
            {
                case "find":
                    if (string.IsNullOrWhiteSpace(args[5]) || args[5].Length > 512)
                    {
                        throw new InvalidDataException();
                    }
                    foreach (var item in data.Entries.Where(entry => entry.Text.Contains(args[5], StringComparison.OrdinalIgnoreCase)))
                    {
                        await output.WriteLineAsync($"{item.Id} · {item.Text}");
                    }
                    if (data.Closing.Contains(args[5], StringComparison.OrdinalIgnoreCase))
                    {
                        await output.WriteLineAsync(data.Closing);
                    }
                    break;
                case "restore":
                    await ArkReader.RestoreAsync(data, args[5]);
                    await output.WriteLineAsync("只读资料已重建 / Read-only files rebuilt.");
                    break;
                case "rotate":
                    ArkFiles.Seal(payload, checked(generation + 1), args[5..]);
                    await output.WriteLineAsync("已轮换，请单独处置旧归档和旧分片 / Retire old copies and shares separately.");
                    break;
                default:
                    await output.WriteLineAsync(FormattableString.Invariant(
                        $"OK · {data.Mode} · {data.Year} · {data.Entries.Length} · v{generation}"));
                    break;
            }
            return 0;
        }
        await output.WriteLineAsync("""
            MistyBerry Ark · 离线交接 / Offline handover
            seal    SELECTION NEW.mistyberry-ark SHARE1 SHARE2 SHARE3
            verify  ARK SHARE1 SHARE2 ID
            find    ARK SHARE1 SHARE2 ID TERM
            restore ARK SHARE1 SHARE2 ID NEW_DIRECTORY
            rotate  ARK SHARE1 SHARE2 ID NEW.mistyberry-ark NEW1 NEW2 NEW3
            ID = 原账号或指定收件人 / Source account or named recipient
            """);
        return 2;
    }
}
