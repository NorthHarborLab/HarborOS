using System.Text.Json.Nodes;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 已核验当前授权与来源版本的一条关联记录, 仅在事务内解密
/// </summary>
/// <param name="Id">历史关联标识</param>
/// <param name="Created">记录创建时间</param>
/// <param name="Title">当前笔记标题</param>
/// <param name="Updated">当前笔记修改时间</param>
/// <param name="Replay">只读重演参数</param>
/// <param name="Prediction">密封的事先预测</param>
/// <param name="Decision">用户实际决定密文</param>
/// <param name="Decided">决定时间</param>
internal sealed record MindCompanionEntry(string Id, long Created, string Title, long Updated, MindCompanionReplay Replay,
    string? Prediction, string? Decision, long? Decided)
{
    /// <summary>
    /// 生成分隔用途的加密上下文, 防止在不同记录和账号间挪用密文
    /// </summary>
    /// <param name="scope">账号, 授权代次和项目</param>
    /// <returns>唯一的记录前缀</returns>
    internal string Context(string scope) => FormattableString.Invariant($"{scope}/{Id}/{Created}/");

    /// <summary>
    /// 在当前项目中按提高或降低并发分组, 对同类已复盘的选择做在线误差修正
    /// </summary>
    /// <param name="scope">当前账号, 授权代次和项目</param>
    /// <param name="previous">已复核来源的项目历史</param>
    /// <param name="journal">本次事务使用的选择日记</param>
    /// <returns>预测是否采用替代方案</returns>
    internal bool Predict(string scope, List<MindCompanionEntry> previous, MindCompanionShadow journal)
    {
        var baseline = Replay.Run(Replay.Original);
        var alternative = Replay.Run(Replay.Alternative);
        var prior = (int)alternative["late"]! < (int)baseline["late"]! ||
            ((int)alternative["late"]! == (int)baseline["late"]! && Replay.Alternative < Replay.Original);
        var score = prior ? 1 : -1;
        foreach (var entry in previous)
        {
            if (entry.Decision is null || entry.Prediction is null || entry.Decided > Created ||
                (entry.Replay.Alternative > entry.Replay.Original) != (Replay.Alternative > Replay.Original))
            {
                continue;
            }
            var predicted = journal.Open(entry.Context(scope) + "prior", entry.Prediction);
            var actual = journal.Open(entry.Context(scope) + "choice", entry.Decision);
            score += (actual ? 1 : -1) * (actual == predicted ? 1 : 2);
        }
        return score == 0 ? prior : score > 0;
    }

    /// <summary>
    /// 重演两份独立副本, 只向已完成选择的记录揭示事先预测
    /// </summary>
    /// <param name="scope">账号, 授权代次和项目</param>
    /// <param name="journal">密钥可用时的选择日记</param>
    /// <returns>人工复核用对比结果</returns>
    internal JsonObject Snapshot(string scope, MindCompanionShadow? journal)
    {
        var row = new JsonObject
        {
            ["id"] = Id, ["created"] = Created, ["memoryId"] = Replay.Memory, ["memoryVersion"] = Replay.Version,
            ["title"] = Title, ["updated"] = Updated, ["commit"] = Replay.Commit, ["committed"] = Replay.Committed,
            ["incident"] = Replay.Incident, ["occurred"] = Replay.Occurred, ["samples"] = string.Join(',', Replay.Samples),
            ["original"] = Replay.Original, ["alternative"] = Replay.Alternative, ["deadline"] = Replay.Deadline,
            ["a"] = Replay.Run(Replay.Original), ["b"] = Replay.Run(Replay.Alternative)
        };
        if (Prediction is not null && journal is not null)
        {
            var prior = journal.Open(Context(scope) + "prior", Prediction);
            row["pending"] = Decision is null;
            if (Decision is not null)
            {
                row["decided"] = Decided;
                row["predicted"] = prior;
                row["chosen"] = journal.Open(Context(scope) + "choice", Decision);
            }
        }
        return row;
    }
}
