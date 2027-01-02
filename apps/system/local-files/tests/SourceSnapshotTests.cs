using System.Text.Json.Nodes;
using Xunit;

namespace MistyBerry.Files.Server.Tests;

/// <summary>
/// 使用隔离目录验证大清单续页及文件节点生命周期
/// </summary>
public sealed partial class LocalFilesDataFixTests
{
    /// <summary>
    /// JPEG 和 PNG 误后缀只影响授权媒体的类型判断, 独立的严格预览仍需同时匹配后缀与文件头
    /// </summary>
    /// <param name="name">误命名的文件</param>
    /// <param name="expected">按原件内容识别的类型</param>
    [Theory]
    [InlineData("copy.png", "image/jpeg")]
    [InlineData("copy.jpg", "image/png")]
    [InlineData("copy.JPEG", "image/png")]
    public void MediaPartCorrectsOnlyJpegAndPng(string name, string expected)
    {
        var home = Path.Combine(_tempRoot, "media");
        var root = Directory.CreateDirectory(Path.Combine(home, "photos")).FullName;
        var executor = CreateExecutor(home);
        var bytes = Convert.FromBase64String(expected == "image/jpeg"
            ? "/9j/4AAQSkZJRgABAgAAAQABAAD//gAQTGF2YzYyLjExLjEwMAD/2wBDAAgEBAQEBAUFBQUFBQYGBgYGBgYGBgYGBgYHBwcICAgHBwcGBgcHCAgICAkJCQgICAgJCQoKCgwMCwsODg4RERT/xABLAAEBAAAAAAAAAAAAAAAAAAAACAEBAAAAAAAAAAAAAAAAAAAAABABAAAAAAAAAAAAAAAAAAAAABEBAAAAAAAAAAAAAAAAAAAAAP/AABEIACAAIAMBIgACEQADEQD/2gAMAwEAAhEDEQA/AJ/AAAAAAAB//9k="
            : "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/p9sAAAAASUVORK5CYII=");
        File.WriteAllBytes(Path.Combine(root, name), bytes);
        var row = executor.SourceSnapshot(root, default)["files"]![0]!;
        var key = FileIndex.Fingerprint(row);
        var info = Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IValueHttpResult>(executor.MediaPart(root, key, "info", default));
        Assert.Equal(expected, Assert.IsType<JsonObject>(info.Value)["type"]!.ToString());
        var part = Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.IContentTypeHttpResult>(executor.MediaPart(root, key, "0", default));
        Assert.Equal(expected, part.ContentType);
        Assert.Throws<FileFault>(() => executor.Preview(root, key, default));
    }

    /// <summary>
    /// 非 JPEG 或 PNG 的伪装, 未知格式和视频后缀不能获取媒体信息或分片
    /// </summary>
    /// <param name="name">受测文件名</param>
    /// <param name="header">文件头的十六进制表示</param>
    [Theory]
    [InlineData("copy.webp", "FFD8FF")]
    [InlineData("copy.mp4", "89504E470D0A1A0A")]
    [InlineData("copy.jpeg", "47494638")]
    [InlineData("copy.png", "0000000000000000")]
    public void MediaPartRejectsUnrelatedFormats(string name, string header)
    {
        var home = Path.Combine(_tempRoot, "media");
        var root = Directory.CreateDirectory(Path.Combine(home, "photos")).FullName;
        var executor = CreateExecutor(home);
        File.WriteAllBytes(Path.Combine(root, name), Convert.FromHexString(header.PadRight(32, '0')));
        var row = executor.SourceSnapshot(root, default)["files"]![0]!;
        var key = FileIndex.Fingerprint(row);
        Assert.Throws<FileFault>(() => executor.MediaPart(root, key, "info", default));
        Assert.Throws<FileFault>(() => executor.MediaPart(root, key, "0", default));
        Assert.Throws<FileFault>(() => executor.Preview(root, key, default));
    }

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
