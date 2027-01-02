using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 验证私库跨实例写事务, 重启持久化与取消语义
/// </summary>
public sealed class LadderStoreTests
{
    /// <summary>
    /// 在两个独立存储实例间竞争版本并取消后续写入, 重启后仅保留已提交的数据
    /// </summary>
    /// <returns>临时目录已清理的异步测试任务</returns>
    [Fact]
    public async Task StaleAndCancelledWritesPreserveCommittedStateAsync()
    {
        var root = Directory.CreateTempSubdirectory("ladder-store-");
        try
        {
            using (var first = new LadderStore(root.FullName))
            {
                using var second = new LadderStore(root.FullName);
                await first.InitializeAsync(default);
                await second.InitializeAsync(default);
                var original = await first.ReadProfileAsync(default);
                Assert.Equal(0, original.Version);
                var writes = new[] { first, second }.Select(store => Task.Run(async () =>
                {
                    try
                    {
                        await store.SaveProfileAsync(0, original, default);
                        return true;
                    }
                    catch (InvalidOperationException ex) when (ex.Message == "ladder_conflict")
                    {
                        return false;
                    }
                }));
                Assert.Single(await Task.WhenAll(writes), success => success);
                var input = new LadderRefreshScheduleUpdateRequest(true, "interval", 900, null, "UTC", "0");
                await first.SaveScheduleAsync(input, default);
                var conflict = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    second.SaveScheduleAsync(input, default));
                Assert.Equal("ladder_schedule_conflict", conflict.Message);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    first.SaveProfileAsync(1, original, new CancellationToken(true)));
            }

            using var reopened = new LadderStore(root.FullName);
            await reopened.InitializeAsync(default);
            Assert.Equal(1, (await reopened.ReadProfileAsync(default)).Version);
            Assert.Equal("1", (await reopened.ReadScheduleAsync(default)).Revision);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
