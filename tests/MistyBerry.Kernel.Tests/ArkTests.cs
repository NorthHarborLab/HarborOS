using System.Security.Cryptography;
using System.Text.Json;
using MistyBerry.Ark;
using MistyBerry.Sqlite;
using Xunit;
using ArkCli = MistyBerry.Ark.Program;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 在临时目录用合成数据检验分持恢复和离线交接, 不接触原机授权或生产目录
/// </summary>
public sealed class ArkTests : IDisposable
{
    /// <summary>
    /// 仅供单个用例使用的临时分持和恢复目录
    /// </summary>
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("mistyberry-ark-case-");

    /// <summary>
    /// 将测试用相对文件名限定在当前用例目录中
    /// </summary>
    /// <param name="name">测试材料文件名</param>
    /// <returns>独立的临时路径</returns>
    private string Local(string name) => Path.Combine(_root.FullName, name);

    /// <summary>
    /// 构造历史条目和本次有效的授权选择
    /// </summary>
    /// <param name="mode">本次交接用途</param>
    /// <returns>不含生产标识的合成选择</returns>
    private static ArkSelection Sample(string mode)
    {
        var now = DateTimeOffset.UtcNow;
        return new ArkSelection("mind-selection-v1", mode, now.Year, 123, "故乡", now.ToUnixTimeSeconds(),
            mode == "amber" ? "年度结语" : "", mode == "heirloom" ? "reader-2" : "",
            [new ArkEntry("mem_0123456789abcdef1234", 3, "旧事 <script>void 0</script>", now.AddYears(-1).ToUnixTimeSeconds())]);
    }

    /// <summary>
    /// 写入一次已核验选择并通过实际命令生成新分持归档
    /// </summary>
    /// <param name="mode">交接范围</param>
    /// <returns>封存验证任务</returns>
    private async Task SealAsync(string mode)
    {
        var selection = Local("selection.json");
        await File.WriteAllBytesAsync(selection, JsonSerializer.SerializeToUtf8Bytes(Sample(mode), ArkJson.Default.ArkSelection));
        Assert.Equal(0, await ArkCli.RunAsync(["seal", selection, Local("x.mistyberry-ark"), Local("a"), Local("b"), Local("c")], TextWriter.Null));
        File.Delete(selection);
    }

    /// <summary>
    /// 模拟丢失任意一张分片并搬到空目录, 核验所有交接用途的检索和只读重建
    /// </summary>
    /// <param name="mode">交接范围</param>
    /// <param name="identity">经线下复核的目标标识</param>
    /// <param name="first">第一张有效分片名</param>
    /// <param name="second">第二张有效分片名</param>
    /// <param name="lost">遗失分片名</param>
    /// <returns>完整读取和只读重建验证任务</returns>
    [Theory]
    [InlineData("amber", "123", "a", "b", "c")]
    [InlineData("archive", "123", "b", "c", "a")]
    [InlineData("heirloom", "reader-2", "a", "c", "b")]
    public async Task Ark_OfflineReadAfterOneShareIsLost(string mode, string identity, string first, string second, string lost)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }
        await SealAsync(mode);
        File.Delete(Local(lost));
        var device = Directory.CreateDirectory(Local("device"));
        string[] args = [Local("x.mistyberry-ark"), Local(first), Local(second), identity];
        for (var i = 0; i < 3; i++)
        {
            var path = Path.Combine(device.FullName, Path.GetFileName(args[i]));
            File.Move(args[i], path);
            args[i] = path;
        }
        Assert.Equal(0, await ArkCli.RunAsync(["verify", .. args], TextWriter.Null));
        using var results = new StringWriter();
        Assert.Equal(0, await ArkCli.RunAsync(["find", .. args, "旧事"], results));
        Assert.Contains("旧事", results.ToString());
        if (mode == "amber")
        {
            Assert.Equal(0, await ArkCli.RunAsync(["find", .. args, "结语"], results));
            Assert.Contains("年度结语", results.ToString());
        }

        var destination = Local("read");
        Assert.Equal(0, await ArkCli.RunAsync(["restore", .. args, destination], TextWriter.Null));
        await Assert.ThrowsAsync<IOException>(() => ArkCli.RunAsync(["restore", .. args, destination], TextWriter.Null));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserExecute, File.GetUnixFileMode(destination));
        var manifest = ArkFiles.Read(Path.Combine(destination, "manifest.json"), 8192, ArkJson.Default.ArkManifest);
        Assert.Equal(mode, manifest.Mode);
        Assert.Equal(5, manifest.Sha256.Count);
        foreach (var file in manifest.Sha256)
        {
            var path = Path.Combine(destination, file.Key);
            Assert.Equal(UnixFileMode.UserRead, File.GetUnixFileMode(path));
            var bytes = await File.ReadAllBytesAsync(path);
            Assert.Equal(file.Value, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }
        var html = await File.ReadAllTextAsync(Path.Combine(destination, "reader.html"));
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<script>", html);
        await using var db = new SqliteDatabase(Path.Combine(destination, "snapshot.db"), readOnly: true);
        Assert.Equal("entries", await db.QueryScalarStringAsync("SELECT group_concat(name) FROM sqlite_schema WHERE type='table';"));
        Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM entries WHERE instr(text,'旧事')>0 AND version=3;"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            ArkCli.RunAsync(["restore", args[0], args[1], args[2], mode == "heirloom" ? "123" : "other", Local("wrong")], TextWriter.Null));
        Assert.False(Directory.Exists(Local("wrong")));
    }

    /// <summary>
    /// 验证重复分片被拒绝, 轮换后新归档拒绝旧分片且不会隐式擦除旧归档
    /// </summary>
    /// <returns>分区密钥生命周期验证任务</returns>
    [Fact]
    public async Task Ark_RotationDoesNotReuseKeysOrOverwriteExistingFiles()
    {
        await SealAsync("archive");
        var x = Local("x.mistyberry-ark");
        var y = Local("y.mistyberry-ark");
        var a = Local("a");
        var b = Local("b");
        var d = Local("d");
        var e = Local("e");
        Assert.Throws<CryptographicException>(() => ArkFiles.Open(x, a, a, "123"));
        await Assert.ThrowsAsync<IOException>(() =>
            ArkCli.RunAsync(["rotate", x, a, b, "123", y, d, e, a], TextWriter.Null));
        Assert.False(File.Exists(y));
        Assert.False(File.Exists(d));
        Assert.False(File.Exists(e));
        Assert.Equal(0, await ArkCli.RunAsync(["rotate", x, a, b, "123", y, d, e, Local("f")], TextWriter.Null));
        var oldVersion = ArkFiles.Open(x, a, b, "123");
        using var payload = oldVersion.Payload;
        var rotated = ArkFiles.Open(y, d, e, "123");
        using var rotatedFiles = rotated.Payload;
        Assert.Equal(1, oldVersion.Generation);
        Assert.Equal(2, rotated.Generation);
        Assert.Equal(payload.Files["selection.json"], rotatedFiles.Files["selection.json"]);
        Assert.Equal(8, _root.GetFiles().Length);
        Assert.Empty(_root.GetDirectories());
        foreach (var file in _root.GetFiles())
        {
            var text = await File.ReadAllTextAsync(file.FullName);
            Assert.DoesNotContain("selection.json", text);
            Assert.DoesNotContain("reader.html", text);
            Assert.DoesNotContain("mem_0123456789abcdef1234", text);
            if (OperatingSystem.IsLinux())
            {
                Assert.Equal(UnixFileMode.UserRead, File.GetUnixFileMode(file.FullName));
            }
        }
        Assert.Throws<InvalidDataException>(() => ArkFiles.Open(y, a, b, "123"));
        Assert.Throws<InvalidDataException>(() => ArkFiles.Open(y, d, a, "123"));
        var tampered = ArkFiles.Read(x, 1024 * 1024, ArkJson.Default.ArkEnvelope);
        tampered.Ciphertext[0] ^= 1;
        ArkFiles.Create(Local("corrupt"), JsonSerializer.SerializeToUtf8Bytes(tampered, ArkJson.Default.ArkEnvelope));
        Assert.ThrowsAny<CryptographicException>(() => ArkFiles.Open(Local("corrupt"), a, b, "123"));
        payload.Files["reader.html"][0] ^= 1;
        Assert.Throws<InvalidDataException>(() => ArkReader.Verify(payload));
        payload.Files.Remove("snapshot.db");
        Assert.Throws<InvalidDataException>(() => ArkReader.Verify(payload));
    }

    /// <summary>
    /// 过期选择和额外授权字段不能进入新归档, 重复编号或混合用途同样拒绝
    /// </summary>
    [Fact]
    public void Ark_OnlyFreshAndExplicitlyScopedSelectionsCanBeSealed()
    {
        var original = Sample("archive");
        var text = JsonSerializer.Serialize(original, ArkJson.Default.ArkSelection);
        foreach (var field in new[] { "\"grant\":true", "\"mode\":\"archive\"", "\"secret\":1" })
        {
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("{" + field + "," + text[1..], ArkJson.Default.ArkSelection));
        }
        var entry = original.Entries[0];
        ArkSelection[] invalid =
        [
            original with { CreatedAt = original.CreatedAt - 901 },
            original with { Mode = "amber" },
            original with { Year = original.Year - 1 },
            original with { Mode = "heirloom" },
            original with { Recipient = "other" },
            original with { ProjectId = "../personal" },
            original with { Entries = [entry, entry] },
            original with { Entries = [entry with { UpdatedAt = original.CreatedAt + 1 }] },
            original with { Entries = [entry with { Text = "\u001b[2J" }] }
        ];
        foreach (var item in invalid)
        {
            Assert.Throws<InvalidDataException>(() => item.Validate(true));
        }
    }

    /// <summary>
    /// 清理当前用例的临时材料, 不触及测试以外的目录
    /// </summary>
    public void Dispose()
    {
        if (OperatingSystem.IsLinux() && Directory.Exists(Local("read")))
        {
            File.SetUnixFileMode(Local("read"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        _root.Delete(true);
    }
}
