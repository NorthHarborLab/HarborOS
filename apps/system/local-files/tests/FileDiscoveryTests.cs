using System.Text.Json.Nodes;
using Xunit;

namespace MistyBerry.Files.Server.Tests;

/// <summary>
/// 使用临时目录核对工具查询的隐私边界, 版本和一次性定位
/// </summary>
public sealed partial class LocalFilesDataFixTests
{
    /// <summary>
    /// 隐藏和忽略文件不得出现在结果, 定位在原账号中只能兑换一次, 文件变化立即失效
    /// </summary>
    [Fact]
    public void DiscoveryDoesNotDisclosePathsAndRechecksVersions()
    {
        var home = Path.Combine(_tempRoot, "discovery");
        var root = Directory.CreateDirectory(Path.Combine(home, "granted")).FullName;
        var executor = CreateExecutor(home);
        var path = Path.Combine(root, "Sample.txt");
        File.WriteAllText(path, "test");
        File.WriteAllText(Path.Combine(root, ".sample.txt"), "hidden");
        File.WriteAllText(Path.Combine(root, "sample-private.txt"), "private");
        File.WriteAllText(Path.Combine(root, ".gitignore"), "sample-private.txt\n");
        File.WriteAllText(Path.Combine(home, "other-sample.txt"), "outside");
        var query = new JsonObject { ["action"] = "files.search", ["query"] = "sample", ["limit"] = 20 };
        var items = FileDiscovery.Query(executor, 1, root, query, default)["items"]!.AsArray();
        var key = Assert.Single(items)!["key"]!.GetValue<string>();
        Assert.DoesNotContain(home, items.ToJsonString());
        var data = new JsonObject { ["action"] = "files.stat", ["key"] = key };
        var stat = FileDiscovery.Query(executor, 1, root, data, default);
        Assert.Equal("Sample.txt", stat["name"]!.GetValue<string>());
        Assert.Equal(4, stat["size"]!.GetValue<long>());
        data["action"] = "files.locate";
        data["until"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000;
        var token = FileDiscovery.Query(executor, 1, root, data, default)["reference"]!.GetValue<string>();
        Assert.Throws<UnauthorizedAccessException>(() => FileDiscovery.Reveal(executor, 2, token, default));
        Assert.Equal(path, FileDiscovery.Reveal(executor, 1, token, default)["path"]!.GetValue<string>());
        Assert.Throws<UnauthorizedAccessException>(() => FileDiscovery.Reveal(executor, 1, token, default));
        var stale = FileDiscovery.Query(executor, 1, root, data, default)["reference"]!.GetValue<string>();
        File.WriteAllText(path, "changed");
        Assert.Throws<UnauthorizedAccessException>(() => FileDiscovery.Reveal(executor, 1, stale, default));
        Assert.Throws<UnauthorizedAccessException>(() => FileDiscovery.Query(executor, 1, root, data, default));
    }
}
