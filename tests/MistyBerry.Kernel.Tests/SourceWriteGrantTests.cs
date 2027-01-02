using MistyBerry.Kernel.Packages;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证按版本替换的授权必须来自同一应用, 账号和单文件选择
/// </summary>
public sealed class SourceWriteGrantTests
{
    /// <summary>
    /// 拒绝越界, 目录, 只读, 已过期和新建令牌, 有效授权至多被一次提交消费
    /// </summary>
    [Fact]
    public void OnlyAnExistingWritableFileInScopeCanBeConsumedOnce()
    {
        var grants = new FileGrantStore();
        const string root = "/home/demo/images";
        const string app = "editor";
        var file = new FileGrantStore.Grant(app, "17", 501, "/home/demo", root + "/a/b.jpg", false, true, long.MaxValue);
        var token = grants.Issue(file);
        Assert.Null(grants.ConsumeWrite(token, app, 18, 501, root));
        Assert.Null(grants.ConsumeWrite(token, app, 0, 501, root));
        Assert.Null(grants.ConsumeWrite(token, "other", 17, 501, root));
        Assert.Null(grants.ConsumeWrite(token, app, 17, 502, root));
        Assert.Null(grants.ConsumeWrite(token, app, 17, 501, root + "2"));
        foreach (var denied in new[]
        {
            file with { Writable = false }, file with { IsDirectory = true }, file with { NewFile = true },
            file with { ExpiresAtMs = 1 }, file with { TargetPath = root + "/../outside.jpg" }
        })
        {
            Assert.Null(grants.ConsumeWrite(grants.Issue(denied), app, 17, 501, root));
        }
        Assert.Equal(("a/b.jpg", long.MaxValue), grants.ConsumeWrite(token, app, 17, 501, root));
        Assert.Null(grants.ConsumeWrite(token, app, 17, 501, root));
        Assert.Null(grants.Resolve(token, app));
    }
}
