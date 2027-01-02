using System.Text.Json.Nodes;
using Xunit;

namespace MistyBerry.Files.Server.Tests;

/// <summary>
/// 用临时主目录验证批量变更在临界点中断后只按已批准版本恢复
/// </summary>
public sealed partial class LocalFilesDataFixTests
{
    /// <summary>
    /// 构造两个原件的移动或回收清单, 返回测试持有的私有操作号
    /// </summary>
    /// <param name="trash">是否操作回收站</param>
    /// <returns>执行器, 操作记录目录, 选定原件, 目标目录, 审批参数和操作号</returns>
    private (HostLocalFileExecutor Fs, string State, string[] Paths, string Target, JsonObject Binding, string Id)
        PrepareFilesReview(bool trash)
    {
        var home = Directory.CreateDirectory(Path.Combine(_tempRoot, "account")).FullName;
        var target = Directory.CreateDirectory(Path.Combine(home, "target")).FullName;
        var state = Directory.CreateDirectory(Path.Combine(_tempRoot, "private")).FullName;
        var fs = CreateExecutor(home);
        var paths = new[] { Path.Combine(home, "first.txt"), Path.Combine(home, "second.txt") };
        foreach (var path in paths)
        {
            File.WriteAllText(path, Path.GetFileName(path));
        }
        var binding = new JsonObject { ["account"] = 7, ["destination"] = trash ? null : target };
        var id = FileApi.PrepareReview(fs, state, Path.Combine(home, ".mistyberry", "trash", "7"),
            new JsonArray(paths[0], paths[1]), binding);
        return (fs, state, paths, target, binding, id);
    }

    /// <summary>
    /// 重命名前已持久化整批清单, 记账前后异常退出都不重复移动, 撤销中断可以继续
    /// </summary>
    /// <param name="trash">移动或移入回收站</param>
    /// <param name="stop">模拟中断的检查点</param>
    [Theory]
    [InlineData(false, "moved")]
    [InlineData(false, "recorded")]
    [InlineData(true, "moved")]
    [InlineData(true, "recorded")]
    public void InterruptedReviewCanOnlyResumeCompensation(bool trash, string stop)
    {
        var (fs, state, paths, _, binding, id) = PrepareFilesReview(trash);
        Assert.Throws<InvalidOperationException>(() => FileApi.RunReview(fs, state, id, binding, "approve", default, phase =>
        {
            if (phase == stop)
            {
                throw new InvalidOperationException();
            }
        }));
        Assert.False(File.Exists(paths[0]));
        Assert.True(File.Exists(paths[1]));
        Assert.Equal("running", FileApi.RunReview(fs, state, id, binding, "approve", default)["status"]!.ToString());
        Assert.True(File.Exists(paths[1]));
        Assert.Throws<InvalidOperationException>(() => FileApi.RunReview(fs, state, id, binding, "undo", default,
            _ => throw new InvalidOperationException()));
        var recovered = CreateExecutor(Path.GetDirectoryName(paths[0])!);
        Assert.Equal("rolled_back", FileApi.RunReview(recovered, state, id, binding, "undo", default)["status"]!.ToString());
        Assert.All(paths, path => Assert.Equal(Path.GetFileName(path), File.ReadAllText(path)));
        Assert.Empty(Directory.EnumerateFiles(state, "item-*.json"));
    }

    /// <summary>
    /// 目标被改写或原位置被复用后整批转人工, 不反向覆盖其他用户写入
    /// </summary>
    /// <param name="conflict">是否在原位置重新创建文件</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReusedOrChangedTargetsStopAllRecovery(bool conflict)
    {
        var (fs, state, paths, target, binding, id) = PrepareFilesReview(false);
        var other = binding.DeepClone().AsObject();
        other["account"] = 8;
        Assert.Throws<UnauthorizedAccessException>(() => FileApi.RunReview(fs, state, id, other, "approve", default));
        Assert.Equal("completed", FileApi.RunReview(fs, state, id, binding, "approve", default)["status"]!.ToString());
        Assert.Equal("completed", FileApi.RunReview(fs, state, id, binding, "approve", default)["status"]!.ToString());
        var changed = conflict ? paths[0] : Path.Combine(target, "first.txt");
        File.WriteAllText(changed, "changed by user");
        Assert.Equal("manual_review", FileApi.RunReview(fs, state, id, binding, "undo", default)["status"]!.ToString());
        Assert.Equal("changed by user", File.ReadAllText(changed));
        Assert.False(File.Exists(paths[1]));
        Assert.True(File.Exists(Path.Combine(target, "second.txt")));
    }

    /// <summary>
    /// 回收清单正常恢复不会留下回收项, 模拟写入失败时只回退已移动部分
    /// </summary>
    /// <param name="fail">是否在原件移动后注入写入异常</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TrashRestoresOriginalsAfterApprovalOrWriteFault(bool fail)
    {
        var (fs, state, paths, _, binding, id) = PrepareFilesReview(true);
        var result = FileApi.RunReview(fs, state, id, binding, "approve", default, phase =>
        {
            if (phase == "moved" && fail)
            {
                throw new IOException();
            }
        });
        Assert.Equal(fail ? "rolled_back" : "completed", result["status"]!.ToString());
        Assert.Equal(fail ? 0 : 2, Directory.EnumerateFiles(state, "item-*.json").Count());
        Assert.Equal("rolled_back", FileApi.RunReview(fs, state, id, binding, "undo", default)["status"]!.ToString());
        Assert.Empty(Directory.EnumerateFiles(state, "item-*.json"));
        Assert.All(paths, path => Assert.Equal(Path.GetFileName(path), File.ReadAllText(path)));
    }

    /// <summary>
    /// 原件变化拒绝确认, 主动拒绝或撤权不会生成任何移动结果
    /// </summary>
    [Fact]
    public void InvalidatedApprovalNeverMovesAnyItem()
    {
        var (fs, state, paths, _, binding, id) = PrepareFilesReview(false);
        Assert.Throws<UnauthorizedAccessException>(() => FileApi.RunReview(fs, state, id, binding, "approve", default,
            reauthorize: () => throw new UnauthorizedAccessException()));
        File.WriteAllText(paths[1], "new version");
        Assert.Throws<FileFault>(() => FileApi.RunReview(fs, state, id, binding, "approve", default));
        Assert.Equal("rejected", FileApi.RunReview(fs, state, id, binding, "reject", default)["status"]!.ToString());
        Assert.Equal("rejected", FileApi.RunReview(fs, state, id, binding, "approve", default)["status"]!.ToString());
        Assert.All(paths, path => Assert.True(File.Exists(path)));
    }
}
