using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 用固定的合成样本在本地对低优提醒做最近邻判断
/// </summary>
internal sealed class WakeDecision : IAiCandidateAdapter
{
    /// <summary>
    /// 只接受打扰控制用途
    /// </summary>
    public AiCandidateChannel Channel { get; } = new("local.wake", "1", "decision", "local", 0, "call", Purposes: ["soma-wake"]);

    /// <summary>
    /// 样本随内核提供
    /// </summary>
    public bool Available => true;

    /// <summary>
    /// 三个离散特征依次为优先级, 近期打扰与高负载, 等距冲突时拒判
    /// </summary>
    /// <param name="input">脱敏特征</param>
    /// <param name="ct">取消信号</param>
    /// <returns>正常通知或仅延迟一次</returns>
    public Task<CandidateReceipt> InvokeAsync(CandidateInput input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var q = input.Query;
        if (q.Length != 3 || q[0] is < '1' or > '3' || q[1] is not ('0' or '1') || q[2] is not ('0' or '1') ||
            !input.Candidates.Select(c => c.Id).SequenceEqual(["notify", "defer"]))
        {
            return Task.FromResult(new CandidateReceipt([], true, 0));
        }
        string[] positive = ["100", "200", "300", "310"];
        string[] negative = ["110", "101", "111", "211", "301", "311"];
        var distances = positive.Concat(negative).Select(s =>
            (s[0] - q[0]) * (s[0] - q[0]) + 2 * Math.Abs(s[1] - q[1]) + 3 * Math.Abs(s[2] - q[2])).ToArray();
        var allow = distances.Take(positive.Length).Min();
        var delay = distances.Skip(positive.Length).Min();
        return Task.FromResult(new CandidateReceipt(allow == delay ? [] : [allow < delay ? "notify" : "defer"], allow == delay, 0));
    }
}
