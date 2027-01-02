using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Xunit;

namespace MistyBerry.Files.Server.Tests;

/// <summary>
/// 用临时主目录验证原子更新, 授权目标绑定和隐私排除
/// </summary>
public sealed partial class LocalFilesDataFixTests
{
    /// <summary>
    /// 跨越分片边界替换并保留原始节点备份, 后续旧指纹不可再次使用
    /// </summary>
    /// <returns>隔离的文件服务验收任务</returns>
    [Fact]
    public async Task ReplacementRetainsBackupAndInvalidatesOldVersion()
    {
        var home = Path.Combine(_tempRoot, "writeback");
        var root = Directory.CreateDirectory(Path.Combine(home, "photos")).FullName;
        var path = Path.Combine(root, "original.jpg");
        var bytes = RandomNumberGenerator.GetBytes(196608);
        File.WriteAllBytes(path, bytes);
        var files = CreateExecutor(home);
        using var original = new LinuxFileNode(path);
        var uid = (uint)original.Stat.Uid;
        var key = FileIndex.Fingerprint(files.SourceSnapshot(root, default)["files"]![0]!);
        byte[] expected = [.. bytes[..65535], 5, 6, 7, .. bytes[131072..]];
        var patch = new JsonObject
        {
            ["offset"] = 65535, ["remove"] = 65537, ["insert"] = "BQYH",
            ["before"] = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            ["after"] = Convert.ToHexStringLower(SHA256.HashData(expected))
        };
        await Assert.ThrowsAsync<FileFault>(() => files.ReplaceVersionAsync(root, key, "other.jpg", patch, 9, uid, default, long.MaxValue));
        await Assert.ThrowsAsync<FileFault>(() => files.ReplaceVersionAsync(root, key, "original.jpg", patch, 9, uid + 1, default, long.MaxValue));
        await Assert.ThrowsAsync<FileFault>(() => files.ReplaceVersionAsync(root, key, "original.jpg", patch, 9, uid, default, 1));
        var invalid = patch.DeepClone().AsObject();
        invalid["after"] = new string('0', 64);
        await Assert.ThrowsAsync<FileFault>(() => files.ReplaceVersionAsync(root, key, "original.jpg", invalid, 9, uid, default, long.MaxValue));
        Assert.Single(Directory.GetFiles(root));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        var row = await files.ReplaceVersionAsync(root, key, "original.jpg", patch, 9, uid, default, long.MaxValue);
        Assert.Equal(expected, File.ReadAllBytes(path));
        var backupPath = Path.Combine(root, row["backup"]!.ToString());
        Assert.Equal(bytes, File.ReadAllBytes(backupPath));
        using var restored = new LinuxFileNode(backupPath);
        Assert.Equal(original.Stat.Inode, restored.Stat.Inode);
        Assert.Null(files.ResolveVersion(root, key, default));
        Assert.NotNull(files.ResolveVersion(root, row["key"]!.ToString(), default));
        await Assert.ThrowsAsync<FileFault>(() => files.ReplaceVersionAsync(root, key, "original.jpg", patch, 9, uid, default, long.MaxValue));
        Assert.Single(Directory.GetFiles(root, "*.bak"));
    }

    /// <summary>
    /// 即使已有快照, 新增排除标记, 外部覆盖和链接替换也不能发起交换
    /// </summary>
    /// <returns>拒绝路径验证任务</returns>
    [Fact]
    public async Task ReplacementRechecksVisibilityAndVersion()
    {
        var home = Path.Combine(_tempRoot, "stale");
        var root = Directory.CreateDirectory(Path.Combine(home, "photos")).FullName;
        var path = Path.Combine(root, "original.jpg");
        var bytes = "JPEG for replacement"u8.ToArray();
        File.WriteAllBytes(path, bytes);
        var files = CreateExecutor(home);
        using var original = new LinuxFileNode(path);
        var uid = (uint)original.Stat.Uid;
        var key = FileIndex.Fingerprint(files.SourceSnapshot(root, default)["files"]![0]!);
        var patch = new JsonObject
        {
            ["offset"] = 0, ["remove"] = 1, ["insert"] = "EA==",
            ["before"] = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            ["after"] = Convert.ToHexStringLower(SHA256.HashData((byte[])[16, .. bytes[1..]]))
        };
        var marker = Path.Combine(root, ".nomedia");
        File.WriteAllText(marker, "");
        await Assert.ThrowsAsync<FileFault>(() => files.ReplaceVersionAsync(root, key, "original.jpg", patch, 9, uid, default, long.MaxValue));
        File.Delete(marker);
        File.WriteAllText(path, "overwritten");
        await Assert.ThrowsAsync<FileFault>(() => files.ReplaceVersionAsync(root, key, "original.jpg", patch, 9, uid, default, long.MaxValue));
        var real = Path.Combine(root, "target.jpg");
        File.Move(path, real);
        File.CreateSymbolicLink(path, real);
        await Assert.ThrowsAsync<FileFault>(() => files.ReplaceVersionAsync(root, key, "original.jpg", patch, 9, uid, default, long.MaxValue));
        Assert.Equal("overwritten", File.ReadAllText(real));
        Assert.Empty(Directory.GetFiles(root, "*.bak"));
    }
}
