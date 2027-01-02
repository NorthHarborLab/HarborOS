using MistyBerry.AppSdk;
using Xunit;

namespace MistyBerry.Files.Server.Tests;

/// <summary>
/// 验证忽略规则短路, 隐私盲区隔离与内容摘要去重及重命名继承行为
/// </summary>
public sealed partial class LocalFilesDataFixTests : IDisposable
{
    /// <summary>
    /// 隔离测试使用的临时根目录
    /// </summary>
    private readonly string _tempRoot;

    /// <summary>
    /// 初始化测试临时主目录与服务数据目录
    /// </summary>
    public LocalFilesDataFixTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "mistyberry-files-tests-" + Guid.NewGuid().ToString("N"));
        var dataDir = Path.Combine(_tempRoot, "app-data");
        Directory.CreateDirectory(dataDir);
        Environment.SetEnvironmentVariable(MistyBerryAppHost.EnvAppDataDir, dataDir);
    }

    /// <summary>
    /// 清理临时目录
    /// </summary>
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, true);
            }
        }
        catch (IOException)
        {
        }
    }

    /// <summary>
    /// 创建指向指定测试主目录的文件执行器
    /// </summary>
    /// <param name="home">测试主目录</param>
    /// <returns>受控文件执行器</returns>
    private static HostLocalFileExecutor CreateExecutor(string home) => new(new HostFileOperationRequest
    {
        HomeDirectory = home,
        Operation = HostFileOperationKind.List,
        ShowHidden = true,
        Sudo = false
    });

    /// <summary>
    /// 对视频按片取流, 校验尾片边界和原件变动后的拒绝访问
    /// </summary>
    [Fact]
    public void MediaPartsFollowPrivacyAndVersion()
    {
        var home = Path.Combine(_tempRoot, "media");
        var root = Directory.CreateDirectory(Path.Combine(home, "videos")).FullName;
        var path = Path.Combine(root, "movie.mp4");
        var data = new byte[1048578];
        "ftypisom"u8.CopyTo(data.AsSpan(4));
        data[^1] = 99;
        File.WriteAllBytes(path, data);
        var executor = CreateExecutor(home);
        var key = FileIndex.Fingerprint(executor.SourceSnapshot(root, default)["files"]![0]!);
        var last = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.FileContentHttpResult>(
            executor.MediaPart(root, key, "1", default));
        Assert.Equal("video/mp4", last.ContentType);
        Assert.Equal(new byte[] { 0, 99 }, last.FileContents.ToArray());
        Assert.Throws<FileFault>(() => executor.MediaPart(root, key, "2", default));
        File.WriteAllText(Path.Combine(root, ".nomedia"), "");
        Assert.Throws<FileFault>(() => executor.MediaPart(root, key, "0", default));
        File.Delete(Path.Combine(root, ".nomedia"));
        File.AppendAllText(path, "changed");
        Assert.Throws<FileFault>(() => executor.MediaPart(root, key, "info", default));
        using (var file = File.OpenWrite(path))
        {
            file.Position = 150L * 1048576;
            file.WriteByte(77);
        }
        key = FileIndex.Fingerprint(executor.SourceSnapshot(root, default)["files"]![0]!);
        Assert.Throws<FileFault>(() => executor.MediaPart(root, key, "150", default));
        var tail = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.FileContentHttpResult>(
            executor.MediaPart(root, key, "150", default, true));
        Assert.Equal(new byte[] { 77 }, tail.FileContents.ToArray());
    }

    /// <summary>
    /// 只读委托排除祖先标记, 物理盲区和符号链接并拒绝跨越主目录
    /// </summary>
    [Fact]
    public void SourceSnapshotsRespectPrivacyAndHomeBoundary()
    {
        var home = Path.Combine(_tempRoot, "home");
        var photos = Directory.CreateDirectory(Path.Combine(home, "photos")).FullName;
        File.WriteAllText(Path.Combine(photos, "sample.jpg"), "sample");
        File.CreateSymbolicLink(Path.Combine(photos, "link.jpg"), "/etc/hosts");
        var executor = CreateExecutor(home);
        var initial = executor.SourceSnapshot(photos, default)["files"]!.AsArray();
        Assert.Single(initial);
        using var index = new FileIndex(25, home, executor, false);
        var first = index.Changes("grant", "start", initial, default);
        Assert.Null(first["removed"]);
        var second = index.Changes("grant", first["cursor"]!.ToString(), initial, default);
        Assert.Empty(second["files"]!.AsArray());
        var deleted = index.Changes("grant", second["cursor"]!.ToString(), [], default);
        Assert.Single(deleted["removed"]!.AsArray());
        Assert.Null(index.Changes("grant", first["cursor"]!.ToString(), initial, default)["removed"]);
        Assert.Throws<FileFault>(() => executor.SourceSnapshot(_tempRoot, default));
        foreach (var marker in new[] { ".mistyberryignore", ".nomedia" })
        {
            var path = Path.Combine(home, marker);
            File.WriteAllText(path, "");
            Assert.Empty(executor.SourceSnapshot(photos, default)["files"]!.AsArray());
            File.WriteAllText(path, "ignore");
            Assert.Empty(executor.SourceSnapshot(photos, default)["files"]!.AsArray());
            File.Delete(path);
        }
        try
        {
            HostLocalFileExecutor.ActivePrivacyExclusions.Value = [photos];
            Assert.Empty(executor.SourceSnapshot(photos, default)["files"]!.AsArray());
        }
        finally
        {
            HostLocalFileExecutor.ActivePrivacyExclusions.Value = null;
        }
    }

    /// <summary>
    /// 验证零字节 .mistyberryignore 即使在关闭 respectGitignore 时仍无条件排除整棵子树
    /// </summary>
    [Fact]
    public void EmptyMistyBerryIgnore_ShortCircuitsSubtreeEvenWhenRespectGitignoreIsFalse()
    {
        var dir = Path.Combine(_tempRoot, "empty-ignore");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, ".mistyberryignore"), []);
        File.WriteAllText(Path.Combine(dir, "secret.txt"), "hidden");

        var rootMatcher = GitIgnoreMatcher.Parse("");
        var childMatcher = rootMatcher.ExtendForDirectory(dir, "empty-ignore", respectGitignore: false);

        Assert.True(childMatcher.IsSubtreeExcluded);
        Assert.True(childMatcher.IsIgnored("empty-ignore/secret.txt", isDirectory: false));
    }

    /// <summary>
    /// 验证 .nomedia 标记即使在关闭 respectGitignore 时仍无条件排除整棵子树
    /// </summary>
    [Fact]
    public void NoMediaMarker_ShortCircuitsSubtreeUnconditionally()
    {
        var dir = Path.Combine(_tempRoot, "media-off");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ".nomedia"), "");
        File.WriteAllText(Path.Combine(dir, "photo.jpg"), "bytes");

        var rootMatcher = GitIgnoreMatcher.Parse("");
        var childMatcher = rootMatcher.ExtendForDirectory(dir, "media-off", respectGitignore: false);

        Assert.True(childMatcher.IsSubtreeExcluded);
        Assert.True(childMatcher.IsIgnored("media-off/photo.jpg", isDirectory: false));
    }

    /// <summary>
    /// 在已有文件的祖先目录新增非空标记后, 不依赖普通忽略规则或旧索引拒绝访问
    /// </summary>
    /// <param name="marker">无条件排除标记名称</param>
    /// <param name="respect">是否同时启用普通忽略规则</param>
    [Theory]
    [InlineData(".mistyberryignore", true)]
    [InlineData(".mistyberryignore", false)]
    [InlineData(".nomedia", true)]
    [InlineData(".nomedia", false)]
    public void MarkerOverridesRulesAndStaleAccess(string marker, bool respect)
    {
        var root = Path.Combine(_tempRoot, "marked");
        var nested = Directory.CreateDirectory(Path.Combine(root, "child"));
        var path = Path.Combine(nested.FullName, "readme.txt");
        File.WriteAllText(path, "fixture");
        Assert.False(FileIndex.IsPathExcluded(path, []));
        File.WriteAllText(Path.Combine(root, marker), "!readme.txt");
        Assert.True(GitIgnoreMatcher.Parse("").ExtendForDirectory(root, "marked", respect).IsSubtreeExcluded);
        Assert.True(FileIndex.IsPathExcluded(path, []));
        File.Delete(Path.Combine(root, marker));
        Assert.False(FileIndex.IsPathExcluded(path, []));
        Assert.True(FileIndex.IsPathExcluded(path, [root]));
    }

    /// <summary>
    /// 验证新增隐私盲区会立即清除既有索引行并拒绝列表与路径访问
    /// </summary>
    [Fact]
    public void PrivacyExclusion_PurgesExistingIndexRowsAndBlocksAccess()
    {
        var home = Path.Combine(_tempRoot, "home-privacy");
        var secretDir = Path.Combine(home, "private");
        var publicDir = Path.Combine(home, "docs");
        Directory.CreateDirectory(secretDir);
        Directory.CreateDirectory(publicDir);
        var secretFile = Path.Combine(secretDir, "diary.txt");
        var publicFile = Path.Combine(publicDir, "notes.txt");
        File.WriteAllText(secretFile, "top secret");
        File.WriteAllText(publicFile, "hello");

        var executor = CreateExecutor(home);
        using var index = new FileIndex(42, home, executor, sudo: false);
        index.Scan(home, watch: false, CancellationToken.None);

        Assert.NotNull(index.ReadEntryMeta(secretFile));
        Assert.NotNull(index.ReadEntryMeta(publicFile));

        var added = index.AddPrivacyExclusion(secretDir, "personal");
        Assert.True(added["purgedEntries"]!.GetValue<long>() >= 1);
        Assert.Null(index.ReadEntryMeta(secretFile));
        Assert.NotNull(index.ReadEntryMeta(publicFile));

        var checkedExec = new HostLocalFileExecutor(new HostFileOperationRequest
        {
            HomeDirectory = home,
            Operation = HostFileOperationKind.ReadContent,
            Path = secretFile,
            ShowHidden = true
        }, index);
        var fault = Assert.Throws<FileFault>(() => checkedExec.Execute());
        Assert.Equal("file_privacy_excluded", fault.ErrorCode);

        var listing = new HostLocalFileExecutor(new HostFileOperationRequest
        {
            HomeDirectory = home,
            Operation = HostFileOperationKind.List,
            Path = home,
            ShowHidden = true
        }, index).Execute();
        Assert.DoesNotContain(listing.List!.Items, item => item.Path == secretDir);
        Assert.Contains(listing.List!.Items, item => item.Path == publicDir);
    }

    /// <summary>
    /// 验证未变更文件跳过 SHA-256 重算且重命名后可通过 content_sha256 继承元数据
    /// </summary>
    [Fact]
    public void ContentSha256_SkipsUnchangedRehashAndCarriesMetadataOnRename()
    {
        var home = Path.Combine(_tempRoot, "home-sha");
        Directory.CreateDirectory(home);
        var originalPath = Path.Combine(home, "report.txt");
        File.WriteAllText(originalPath, "deterministic content for hash test");

        var executor = CreateExecutor(home);
        using var index = new FileIndex(7, home, executor, sudo: false);

        index.Scan(home, watch: false, CancellationToken.None);
        var firstMeta = index.ReadEntryMeta(originalPath);
        Assert.NotNull(firstMeta);
        Assert.NotNull(firstMeta.Value.ContentSha256);
        Assert.Equal(1, index.LastScanHashesComputed);
        Assert.Equal(0, index.LastScanHashesSkipped);

        index.SetEntryMetadata(originalPath, """{"tag":"important"}""");

        // 未改变大小和修改时间时应直接跳过重算
        index.Scan(home, watch: false, CancellationToken.None);
        Assert.Equal(0, index.LastScanHashesComputed);
        Assert.Equal(1, index.LastScanHashesSkipped);

        // 重命名文件后应通过 content_sha256 继承既有元数据
        var renamedPath = Path.Combine(home, "report-final.txt");
        File.Move(originalPath, renamedPath);
        index.Scan(home, watch: false, CancellationToken.None);
        var renamedMeta = index.ReadEntryMeta(renamedPath);
        Assert.NotNull(renamedMeta);
        Assert.Equal(firstMeta.Value.ContentSha256, renamedMeta.Value.ContentSha256);
        Assert.Equal("""{"tag":"important"}""", renamedMeta.Value.MetadataJson);
        Assert.Equal(1, index.LastScanRenamesMatched);
    }

    /// <summary>
    /// 文件库只能列出可见的第一层文件与目录, 不借由来源路径或链接越过主目录和隐私规则
    /// </summary>
    [Fact]
    public void FileLibraryRespectsBoundariesAndMissingSources()
    {
        var home = Directory.CreateDirectory(Path.Combine(_tempRoot, "home")).FullName;
        var source = Directory.CreateDirectory(Path.Combine(home, "album")).FullName;
        var child = Directory.CreateDirectory(Path.Combine(source, "travel")).FullName;
        var hidden = Directory.CreateDirectory(Path.Combine(source, "private")).FullName;
        File.WriteAllText(Path.Combine(child, "nested.jpg"), "nested");
        File.WriteAllText(Path.Combine(hidden, ".mistyberryignore"), "");
        File.WriteAllText(Path.Combine(source, "note.txt"), "original");
        File.WriteAllText(Path.Combine(source, ".hidden"), "hidden");
        Directory.CreateSymbolicLink(Path.Combine(source, "link"), _tempRoot);
        var executor = new HostLocalFileExecutor(new() { HomeDirectory = home, Operation = HostFileOperationKind.List });
        LibraryRoot[] roots = [new("one", source, long.MaxValue), new("two", _tempRoot, long.MaxValue),
            new("three", Path.Combine(home, "missing"), long.MaxValue)];
        var page = FileApi.LibraryPage(executor, roots, "", 1, 10, CancellationToken.None);
        Assert.Equal(2, page["unavailable"]!.GetValue<int>());
        Assert.Equal(2, page["total"]!.GetValue<int>());
        Assert.Equal("travel", page["items"]![0]!["name"]!.GetValue<string>());
        Assert.Equal("note.txt", page["items"]![1]!["name"]!.GetValue<string>());
        var previous = HostLocalFileExecutor.ActivePrivacyExclusions.Value;
        try
        {
            HostLocalFileExecutor.ActivePrivacyExclusions.Value = [source];
            var blocked = FileApi.LibraryPage(executor, roots, "", 1, 10, CancellationToken.None);
            Assert.Empty(blocked["items"]!.AsArray());
        }
        finally
        {
            HostLocalFileExecutor.ActivePrivacyExclusions.Value = previous;
        }
    }

    /// <summary>
    /// 新应用可声明多个库, 不同应用提供的同一库只产生一个入口
    /// </summary>
    [Fact]
    public void LibraryDiscoveryGroupsByKeyAndRequiresCapability()
    {
        const string capability = "service.files.libraries";
        var service = new MistyBerrySdkAppServiceInfo("editor", "library-development", "开发", null, capability, true);
        var groups = FileApi.GroupLibraries([service, service, service with { AppId = "agent" },
            service with { ServiceId = "library-work" }, service with { ServiceId = "library-../escape" },
            service with { ServiceId = "library-disabled", HasBackend = false },
            service with { ServiceId = "library-invalid", RequiredCapability = "unrelated" }]);
        Assert.Equal(2, groups.Count);
        Assert.Equal(["agent", "editor"], groups["development"].Select(p => p.AppId));
        Assert.Single(groups["work"]);
    }
}
