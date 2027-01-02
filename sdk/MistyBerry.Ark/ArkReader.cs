using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MistyBerry.Sqlite;

namespace MistyBerry.Ark;

/// <summary>
/// 从允许的记忆字段构建自包含离线材料, 不连接原主机, 模型或任何应用私库
/// </summary>
internal static class ArkReader
{
    /// <summary>
    /// 限定交接文件集合, 不允许载入脚本, 许可证或原设备授权
    /// </summary>
    private static readonly string[] Allowed = ["selection.json", "snapshot.db", "reader.html", "notes.md", "schema.txt"];

    /// <summary>
    /// 封装版式, 检索副本, 出处及逐文件摘要
    /// </summary>
    /// <param name="data">已授权的结构化条目</param>
    /// <returns>不含任何分片的资料和清单, 调用方使用后释放</returns>
    internal static async Task<ArkPayload> BuildAsync(ArkSelection data)
    {
        var title = FormattableString.Invariant($"MistyBerry {data.Mode} · {data.Year}");
        var lines = new List<string> { title, data.Closing };
        lines.AddRange(data.Entries.Select(item =>
            FormattableString.Invariant($"{DateTimeOffset.FromUnixTimeSeconds(item.UpdatedAt):u} · {item.Id} v{item.Version}\n{item.Text}")));
        var plain = string.Join("\n\n", lines);
        var markdown = "    " + plain.ReplaceLineEndings("\n    ") + "\n";
        var html = """
            <!doctype html><html lang="zh-CN"><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>MistyBerry Ark</title>
            <style>:root{color-scheme:light dark}body{margin:3rem auto;max-width:48rem;padding:1rem;font:1.1rem/1.75 system-ui}
            pre{white-space:pre-wrap;overflow-wrap:anywhere;font:inherit}</style>
            <p>只读副本 · 按 Ctrl + F 搜索 / Read only · Find with Ctrl + F</p>
            <pre>
            """ + System.Net.WebUtility.HtmlEncode(plain) + "</pre></html>";
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["selection.json"] = JsonSerializer.SerializeToUtf8Bytes(data, ArkJson.Default.ArkSelection),
            ["snapshot.db"] = await SnapshotAsync(data),
            ["reader.html"] = Encoding.UTF8.GetBytes(html),
            ["notes.md"] = Encoding.UTF8.GetBytes(markdown),
            ["schema.txt"] = Encoding.UTF8.GetBytes("""
                MistyBerry Ark v1 · UTF-8
                entries(id TEXT, version INTEGER, text TEXT, updated_at INTEGER)
                id = 记录标识 / entry id, version = 源版本 / source version
                text = 授权摘录 / selected text, updated_at = UTC 秒 / Unix seconds
                selection.json = 导出时的条目、年度、结语及交接标识 / snapshot metadata and entries
                manifest.json = 模式、年份、条数及文件摘要 / mode, year, count and SHA-256 digests
                不含可复用的授权 / No previous device grants are transferred
                """)
        };
        var hashes = files.ToDictionary(file => file.Key, file => Digest(file.Value), StringComparer.Ordinal);
        return new ArkPayload(new ArkManifest("mistyberry-ark-files-v1", data.Year, data.Mode, data.Entries.Length, hashes), files);
    }

    /// <summary>
    /// 在私有临时目录建立全新数据表, 使用统一写门控导出无旁路日志的一致副本
    /// </summary>
    /// <param name="data">已校验的选择范围</param>
    /// <returns>仅有授权条目表的数据库字节</returns>
    private static async Task<byte[]> SnapshotAsync(ArkSelection data)
    {
        var temporary = Directory.CreateTempSubdirectory("mistyberry-ark-");
        try
        {
            await using var db = new SqliteDatabase(Path.Combine(temporary.FullName, "staging.db"));
            await db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
            {
                await tx.ExecuteAsync("""
                    CREATE TABLE entries(id TEXT PRIMARY KEY,version INTEGER NOT NULL,
                        text TEXT NOT NULL,updated_at INTEGER NOT NULL) STRICT;
                    """, null, ct);
                foreach (var row in data.Entries)
                {
                    await tx.ExecuteAsync("INSERT INTO entries VALUES($id,$version,$text,$time);", p =>
                    {
                        p.AddWithValue("$id", row.Id);
                        p.AddWithValue("$version", row.Version);
                        p.AddWithValue("$text", row.Text);
                        p.AddWithValue("$time", row.UpdatedAt);
                    }, ct);
                }
            });
            var path = Path.Combine(temporary.FullName, "snapshot.db");
            await db.VacuumIntoAsync(path);
            return await File.ReadAllBytesAsync(path);
        }
        finally
        {
            temporary.Delete(true);
        }
    }

    /// <summary>
    /// 核对清单, 文件集合, 逐项摘要和选择内容的一致性
    /// </summary>
    /// <param name="payload">已认证解密的归档载荷</param>
    /// <returns>仅包含支持字段的历史选择</returns>
    internal static ArkSelection Verify(ArkPayload payload)
    {
        var manifest = payload.Manifest;
        if (manifest.Format != "mistyberry-ark-files-v1" || payload.Files.Count != Allowed.Length ||
            manifest.Sha256.Count != Allowed.Length)
        {
            throw new InvalidDataException();
        }
        foreach (var name in Allowed)
        {
            if (!payload.Files.TryGetValue(name, out var file) || file is not { Length: > 0 } ||
                !manifest.Sha256.TryGetValue(name, out var digest) || Digest(file) != digest)
            {
                throw new InvalidDataException();
            }
        }
        var selected = JsonSerializer.Deserialize(payload.Files["selection.json"], ArkJson.Default.ArkSelection)
            ?? throw new InvalidDataException();
        selected.Validate(false);
        if (manifest.Year != selected.Year || manifest.Count != selected.Entries.Length || manifest.Mode != selected.Mode)
        {
            throw new InvalidDataException();
        }
        return selected;
    }

    /// <summary>
    /// 计算离线核对用的十六进制文件摘要
    /// </summary>
    /// <param name="bytes">完整文件字节</param>
    /// <returns>小写摘要</returns>
    private static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>
    /// 仅在新目录重建资料, 不直接运行归档内网页, SQL 或程序
    /// </summary>
    /// <param name="selection">通过摘要和交接身份核对的选择</param>
    /// <param name="destination">尚未创建的独立目标目录</param>
    /// <returns>目录发布和只读权限设置完成的任务</returns>
    internal static async Task RestoreAsync(ArkSelection selection, string destination)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException();
        }
        var target = Path.GetFullPath(destination);
        var parent = Path.GetDirectoryName(target);
        if (parent is null || !Directory.Exists(parent) || Directory.Exists(target) || File.Exists(target))
        {
            throw new IOException();
        }
        using var payload = await BuildAsync(selection);
        var temp = Path.Combine(parent, ".ark-" + Guid.NewGuid().ToString("N"));
        var mode = UnixFileMode.UserRead | UnixFileMode.UserExecute;
        Directory.CreateDirectory(temp, mode | UnixFileMode.UserWrite);
        try
        {
            foreach (var name in Allowed)
            {
                ArkFiles.Create(Path.Combine(temp, name), payload.Files[name]);
            }
            ArkFiles.Create(Path.Combine(temp, "manifest.json"),
                JsonSerializer.SerializeToUtf8Bytes(payload.Manifest, ArkJson.Default.ArkManifest));
            File.SetUnixFileMode(temp, mode);
            Directory.Move(temp, target);
        }
        catch
        {
            File.SetUnixFileMode(temp, mode | UnixFileMode.UserWrite);
            Directory.Delete(temp, true);
            throw;
        }
    }
}
