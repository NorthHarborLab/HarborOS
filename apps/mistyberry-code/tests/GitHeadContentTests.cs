using System.Text.Json;
using Xunit;

namespace MistyBerry.Code.Server.Tests;

/// <summary>
/// 验证 HEAD 文件大小限制及客户端差异状态
/// </summary>
public sealed class GitHeadContentTests
{
    /// <summary>
    /// 验证工作区内的短文本不会掩盖历史文件的实际字节数
    /// </summary>
    /// <param name="extraBytes">超过读取上限的字节数</param>
    /// <returns>异步验证任务</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task BoundsHeadBlobBeforeDiffing(int extraBytes)
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var file = Path.Combine(root, "sample.txt");
            var original = new string('x', 2 * 1024 * 1024 + extraBytes);
            await File.WriteAllTextAsync(file, original);
            await GitAsync(root, "init", "-q");
            await GitAsync(root, "add", "sample.txt");
            // ls-tree 可直接读取树对象, 无需创建提交或依赖用户身份配置
            var tree = await GitAsync(root, "write-tree");
            await File.WriteAllTextAsync(Path.Combine(root, ".git", "HEAD"), tree);
            await File.WriteAllTextAsync(file, "short");
            var result = await GitService.GetHeadContentAsync(root, "sample.txt", CancellationToken.None);
            Assert.True(result.IsGitRepository);
            Assert.True(result.ExistsInHead);
            Assert.Equal(extraBytes > 0, result.IsTooLarge);
            Assert.Equal(extraBytes > 0 ? string.Empty : original, result.Content);
            var response = JsonSerializer.SerializeToElement(result, CodeJsonContext.Default.CodeGitHeadContentDto);
            Assert.Equal(result.IsTooLarge, response.GetProperty("isTooLarge").GetBoolean());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// 在独立的临时仓库中构建测试文件树
    /// </summary>
    /// <param name="root">临时仓库目录</param>
    /// <param name="arguments">命令参数</param>
    /// <returns>命令标准输出</returns>
    private static async Task<string> GitAsync(string root, params string[] arguments)
    {
        var result = await HostProcessRunner.RunAsync("git", arguments, root, TimeSpan.FromSeconds(10));
        Assert.True(result.ExitCode == 0, result.Stderr);
        return result.Stdout;
    }
}
