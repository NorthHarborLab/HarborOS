using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 校验应用层临时并发档位, 续期和匿名重复诊断
/// </summary>
public sealed class MediaScheduleTests
{
    /// <summary>
    /// 同一波前台读取只降一档, 持续交互降至单路, 恢复时避免突发占满
    /// </summary>
    [Fact]
    public void BurstsBackOffAndRecoverGradually()
    {
        long now = 0;
        var schedule = new MediaSchedule(() => now);
        Assert.Equal(4, schedule.Limit);
        for (var i = 0; i < 40; i++)
        {
            schedule.Observe(false);
        }
        Assert.Equal(3, schedule.Limit);
        Assert.Equal(1, MediaSchedule.Apply(2, schedule.Limit));
        now = 749;
        schedule.Observe(false);
        Assert.Equal(3, schedule.Limit);
        now = 750;
        schedule.Observe(false);
        Assert.Equal(2, schedule.Limit);
        now = 1500;
        schedule.Observe(false);
        Assert.Equal(1, schedule.Limit);
        now = 3499;
        schedule.Observe(true);
        Assert.Equal(1, schedule.Limit);
        now++;
        schedule.Observe(true);
        Assert.Equal(2, schedule.Limit);
        schedule.Observe(true);
        Assert.Equal(2, schedule.Limit);
        now += 2000;
        schedule.Observe(true);
        Assert.Equal(3, schedule.Limit);
        now += 2000;
        schedule.Observe(true);
        Assert.Equal(4, schedule.Limit);
        Assert.Equal(2, MediaSchedule.Apply(2, schedule.Limit));
    }

    /// <summary>
    /// 慢续期触发并发退让, 未拒绝的续期不能计入暂停
    /// </summary>
    [Fact]
    public void SlowRenewalDoesNotReportDenial()
    {
        var metrics = new MediaMetrics();
        metrics.Gate(true, 150);
        Assert.Equal(3, metrics.Schedule.Limit);
        Assert.False(metrics.Snapshot(1, false)["permitPause"]!["active"]!.GetValue<bool>());
    }

    /// <summary>
    /// 区分未提交重试与已提交阶段再运行, 不把初始扩容或一次性命令视为重启
    /// </summary>
    [Fact]
    public void RepeatedWorkAndWorkerRestartsAreScopedToStageAndOwner()
    {
        var metrics = new MediaMetrics();
        var job = new RenderJob(1, "private-source", "private-fingerprint", 128, 1);
        for (var n = 0; n < 3; n++)
        {
            using var attempt = metrics.Begin(job, Environment.TickCount64);
            attempt.Renewal(150);
            MediaMetrics.Model(false, 2);
            MediaMetrics.Model(false);
            MediaMetrics.Commit(n > 0);
        }
        using (metrics.Begin(job with { Revision = 2 }, Environment.TickCount64))
        {
            MediaMetrics.Model(true, 2);
        }
        using (metrics.Begin(job with { Account = 2 }, Environment.TickCount64))
        {
            MediaMetrics.Model(false, 2);
        }
        var first = metrics.Snapshot(1, false)["privacy"]!;
        Assert.Equal(2, first["repeatedAttempts"]!.GetValue<double>());
        Assert.Equal(1, first["repeatedCommitted"]!.GetValue<double>());
        Assert.Equal(1, first["modelRestartsMin"]!.GetValue<double>());
        Assert.Equal(6, first["modelStarts"]!.GetValue<double>());
        Assert.Equal(3, first["renewals"]!.GetValue<double>());
        Assert.Equal(450, first["renewalMs"]!.GetValue<double>());
        Assert.Equal(3, first["slowRenewals"]!.GetValue<double>());
        Assert.DoesNotContain("private-", first.ToJsonString());
        var second = metrics.Snapshot(2, false)["privacy"]!;
        Assert.Null(second["repeatedAttempts"]);
        Assert.Equal(0, second["modelRestartsMin"]!.GetValue<double>());
    }
}
