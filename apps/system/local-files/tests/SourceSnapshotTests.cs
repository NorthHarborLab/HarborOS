using System.Text.Json.Nodes;
using Xunit;

namespace Harbor.Files.Server.Tests;

/// <summary>
/// 使用隔离目录验证大清单续页及文件节点生命周期
/// </summary>
public sealed partial class LocalFilesDataFixTests
{
    /// <summary>
    /// 跨过旧的单根上限后逐页核对完整性, 拒绝跨授权续页和新增隐私标记后的旧页
    /// </summary>
    [Fact]
    public void DirectoryPagesCheckCurrentPrivacyAndGrant()
    {
        var home = Path.Combine(_tempRoot, "large");
        var root = Directory.CreateDirectory(Path.Combine(home, "photos")).FullName;
        const int count = 32770;
        for (var i = 0; i < count; i++)
        {
            File.WriteAllBytes(Path.Combine(root, $"测试-{i}.jpg"), []);
        }
        var executor = CreateExecutor(home);
        using var index = new FileIndex(19, home, executor, false);
        var snapshot = executor.SourceSnapshot(root, default);
        var data = index.Changes("root", "start", snapshot["files"]!.AsArray(), default);
        var volume = snapshot["volume"]?.ToString();
        var page = HostLocalFileExecutor.FirstPage("root", data, volume);
        Assert.NotNull(page["nextPage"]);
        var seen = new HashSet<string>();
        while (true)
        {
            Assert.True(page.ToJsonString().Length < 8388608);
            foreach (var row in page["files"]!.AsArray())
            {
                Assert.True(seen.Add(row!["key"]!.ToString()));
            }
            if (page["nextPage"]?.ToString() is not { } next)
            {
                break;
            }
            Assert.Null(page["cursor"]);
            Assert.Throws<FileFault>(() => executor.ContinuePage(root, "another", next, default));
            page = executor.ContinuePage(root, "root", next, default);
            Assert.Throws<FileFault>(() => executor.ContinuePage(root, "root", next, default));
        }
        Assert.Equal(count, seen.Count);
        Assert.Equal(data["cursor"]!.ToString(), page["cursor"]!.ToString());
        var stale = HostLocalFileExecutor.FirstPage("root", data, volume);
        File.WriteAllBytes(Path.Combine(root, ".nomedia"), []);
        Assert.Throws<FileFault>(() => executor.ContinuePage(root, "root", stale["nextPage"]!.ToString(), default));
    }

    /// <summary>
    /// 同卷改名可验证原始节点, 相同时间和长度的替换或覆盖均使旧指纹失效
    /// </summary>
    [Fact]
    public void FileIdentitySeparatesRenamesFromReplacements()
    {
        var home = Path.Combine(_tempRoot, "nodes");
        var root = Directory.CreateDirectory(Path.Combine(home, "photos")).FullName;
        var executor = CreateExecutor(home);
        var source = Path.Combine(root, "1.jpg");
        var target = Path.Combine(root, "2.jpg");
        File.WriteAllText(source, "aaa");
        var now = File.GetLastWriteTimeUtc(source);
        var before = executor.SourceSnapshot(root, default)["files"]![0]!;
        File.Move(source, target);
        var after = executor.SourceSnapshot(root, default)["files"]![0]!;
        Assert.NotNull(before["identity"]);
        Assert.Equal(before["identity"]!.ToString(), after["identity"]!.ToString());
        Assert.NotEqual(FileIndex.Fingerprint(before), FileIndex.Fingerprint(after));
        File.WriteAllText(source, "bbb");
        File.SetLastWriteTimeUtc(source, now);
        File.Move(source, target, true);
        Assert.Null(executor.ResolveVersion(root, FileIndex.Fingerprint(after), default));
        var replacement = executor.SourceSnapshot(root, default)["files"]![0]!;
        Assert.NotEqual(after["identity"]!.ToString(), replacement["identity"]!.ToString());
        File.WriteAllText(target, "ccc");
        File.SetLastWriteTimeUtc(target, now);
        Assert.Null(executor.ResolveVersion(root, FileIndex.Fingerprint(replacement), default));
    }

    /// <summary>
    /// 文件管理收到候选列表后只解析当前账号库中的原件, 忽略注入路径并拒绝过期或重复的版本
    /// </summary>
    [Fact]
    public void ReviewChecksEachVersionAndCurrentGrantBeforeConfirmation()
    {
        var home = Path.Combine(_tempRoot, "review");
        var root = Directory.CreateDirectory(Path.Combine(home, "photos")).FullName;
        var executor = CreateExecutor(home);
        var path = Path.Combine(root, "original.heic");
        File.WriteAllText(path, "first");
        var row = executor.SourceSnapshot(root, default)["files"]![0]!;
        var key = FileIndex.Fingerprint(row);
        var file = new JsonObject { ["source"] = "one", ["key"] = key, ["path"] = "/foreign" };
        var files = new JsonArray { (JsonNode)file };
        LibraryRoot[] roots = [new("one", root, long.MaxValue)];
        Assert.Equal(path, FileApi.ReviewPaths(executor, roots, files, default)[0]!.ToString());
        Assert.Throws<FileFault>(() => FileApi.ReviewPaths(executor, [], files, default));
        Assert.Throws<FileFault>(() => FileApi.ReviewPaths(executor, [new("one", root, 1)], files, default));
        Assert.Throws<FileFault>(() => FileApi.ReviewPaths(executor, [new("other", root, long.MaxValue)], files, default));
        Assert.Throws<System.Text.Json.JsonException>(() =>
            FileApi.ReviewPaths(executor, roots, [file.DeepClone(), file.DeepClone()], default));
        File.WriteAllText(Path.Combine(root, ".nomedia"), "");
        Assert.Throws<FileFault>(() => FileApi.ReviewPaths(executor, roots, files, default));
        File.Delete(Path.Combine(root, ".nomedia"));
        File.WriteAllText(path, "changed");
        Assert.Throws<FileFault>(() => FileApi.ReviewPaths(executor, roots, files, default));
        Assert.Equal("changed", File.ReadAllText(path));
    }
}
