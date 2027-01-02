using System.Net;
using System.Text;
using MistyBerry.AppSdk;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 只处理前台用户原文的记忆意图, 本地模型仅可缩小候选范围
/// </summary>
internal sealed partial class MindCortexService
{
    /// <summary>
    /// 统一手动录入与对话的项目键, 不将无效项目降级到个人范围
    /// </summary>
    /// <param name="value">可空的项目名称</param>
    /// <returns>大小写敏感的项目键, 空串表示个人范围</returns>
    internal static string NormalizeProject(string? value)
    {
        var key = value?.Trim() ?? "";
        if (key.EnumerateRunes().Count() > 64 ||
            key.EnumerateRunes().Any(c => !Rune.IsLetterOrDigit(c) && c.Value is not ('-' or '_' or '.')))
        {
            throw new MindApiException(400, "invalid_project", "项目名限 64 个字母、数字、中文或 -_.", "Invalid project key");
        }
        return key;
    }

    /// <summary>
    /// 阻断敏感资料自动提取, 由用户另行选择仅本地的保存范围
    /// </summary>
    /// <param name="lower">已转小写的候选文本</param>
    /// <returns>是否需要单独许可</returns>
    private static bool NeedsConsent(string lower) =>
        ContainsAny(lower, ["密码", "密钥", "身份证", "银行卡", "病历", "血压", "病史", "病情", "诊断结果", "健康档案",
            "家庭住址", "验证码", "令牌", "password", "secret", "api key", "token", "medical history", "blood pressure"]);

    /// <summary>
    /// 优先识别禁止保存, 只处理句首指令, 未知意图默认不写也不取
    /// </summary>
    /// <param name="text">本轮去首尾空白后的用户输入</param>
    /// <returns>只影响本轮的分类或明确的记忆动作</returns>
    internal static string ClassifyMemory(string text)
    {
        var lower = text.ToLowerInvariant();
        if (ContainsAny(lower, ["不要记", "别记", "不许记", "不要保存", "不留记录", "do not save", "don't save",
            "don't remember", "do not remember", "off the record", "密码是", "密钥是", "password=", "token=", "api_key="]))
        {
            return "private";
        }
        var temporary = ContainsAny(lower, ["这次", "本次", "这一次", "仅本轮", "暂时", "just this", "this time", "for now"]);
        var command = lower.Split(['：', ':'], 2)[0].Trim();
        var action = command switch
        {
            "忘掉" or "遗忘" or "忘记" or "forget" => "forget",
            "查记忆" or "查询记忆" or "回忆" or "recall" or "查阅记忆" => "recall",
            "纠正" or "更正" or "纠错" or "correct" => "correct",
            "记住" or "请记住" or "remember" or "保存记忆" => "save",
            _ => null,
        };
        if (action is not null)
        {
            if (action is "save" or "correct" && NeedsConsent(lower))
            {
                return "private";
            }
            return action == "save" && temporary ? "once" : action;
        }
        if (temporary)
        {
            return "once";
        }
        if (ContainsAny(lower, ["还记得", "你记住了什么", "我的记忆", "what do you remember"]))
        {
            return "recall";
        }
        if (ContainsAny(lower, ["我的偏好", "按我的", "我的习惯", "上次", "之前", "我的项目", "本项目的",
            "my preference", "last time", "as before", "my project"]))
        {
            return "context";
        }
        if (text.Length <= 128 && text.IndexOfAny(['?', '？', '\n']) == -1 &&
            (lower.StartsWith("今后", StringComparison.Ordinal) || lower.StartsWith("以后", StringComparison.Ordinal) ||
             lower.StartsWith("我喜欢", StringComparison.Ordinal) || lower.StartsWith("我偏好", StringComparison.Ordinal) ||
             lower.StartsWith("本项目默认", StringComparison.Ordinal) || lower.StartsWith("i prefer ", StringComparison.Ordinal) ||
             lower.StartsWith("from now on ", StringComparison.Ordinal)))
        {
            return NeedsConsent(lower) ? "private" : "suggest";
        }
        return "ignore";
    }

    /// <summary>
    /// 提取明确的属性和值, 保持同一项目的语言偏好可比较
    /// </summary>
    /// <param name="body">去除动作前缀的正文</param>
    /// <param name="project">用户选定的项目</param>
    /// <param name="suggest">是否仅供用户确认</param>
    /// <returns>标题与正文分离的候选</returns>
    internal static MindUpsertMemoryRequest MemoryInput(string body, string project, bool suggest)
    {
        var lower = body.ToLowerInvariant();
        var parts = body.Split(['：', ':', '='], 2, StringSplitOptions.TrimEntries);
        var language = ContainsAny(lower, ["用中文", "用英文", "用英语", "用汉语", "use english", "use chinese"]);
        var title = parts.Length == 2 ? parts[0] : language ? "语言偏好" : Shorten(body, 60);
        var content = parts.Length == 2 ? parts[1] : body;
        var kind = ContainsAny(lower, ["昨天", "今天", "曾经", "yesterday", "today"]) ? "episodic" :
            suggest || language || ContainsAny(lower, ["喜欢", "偏好", "默认", "总是", "prefer", "always"]) ? "preference" : "fact";
        return new(kind, title, content, Locked: !suggest, ProjectId: project, Action: suggest ? "suggest" : "upsert");
    }

    /// <summary>
    /// 按用户明确意图在当前项目处理命令, 筛选建议在推理后复查提交代次
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="sourceTurn">预分配来源轮次标识</param>
    /// <param name="trace">前台在途调用身份</param>
    /// <param name="project">当前项目</param>
    /// <param name="text">用户原文</param>
    /// <param name="policy">本地规则分类</param>
    /// <param name="en">是否使用英语</param>
    /// <param name="ct">取消本轮未提交操作</param>
    /// <returns>已完成的本地答复或交给普通对话处理的空值</returns>
    private async Task<string?> HandleMemoryAsync(long account, string sourceTurn, string? trace, string project,
        string text, string policy, bool en, CancellationToken ct)
    {
        if (policy is "ignore" or "once" or "context")
        {
            return null;
        }
        if (policy == "private")
        {
            return en ? "Private message withheld. Use a local-only entry to save sensitive information."
                : "本次原文未保存或发给模型。敏感资料如需保存，请在记忆页选择「仅本地」。";
        }
        var separator = text.IndexOfAny(['：', ':']);
        var body = policy == "suggest" ? text : separator < 0 ? "" : text[(separator + 1)..].Trim();
        if (policy == "recall")
        {
            if (separator < 0 && text.Contains("还记得", StringComparison.Ordinal))
            {
                body = text[(text.IndexOf("还记得", StringComparison.Ordinal) + 3)..].Trim(' ', '吗', '？', '?', '。');
            }
            var matches = await RecallAsync(account, trace, project, body, en, ct);
            if (matches.Length == 0)
            {
                return en ? "No current matches in this scope. Check the memory panel."
                    : "当前范围没有可用的匹配记忆。可在记忆页核对项目、有效期和待确认项。";
            }
            return string.Join("\n", matches.Select(m => $"{m.Title} · v{m.Version} · {m.SourceRef}\n{m.Content}"));
        }
        if (body.Length is 0 or > 2000)
        {
            return en ? "Provide 1–2000 characters after the colon." : "请在冒号后提供 1 至 2000 字的内容。";
        }
        if (project.Length == 0 && ContainsAny(body.ToLowerInvariant(), ["本项目", "这个项目", "this project"]))
        {
            return en ? "Select a project before saving this preference." : "请先在记忆页选择项目，再保存这条项目偏好。";
        }
        var revision = await _store.MemoryRevisionAsync(account, ct);
        var suggest = policy == "suggest";
        var input = MemoryInput(body, project, suggest);
        if (policy is "forget" or "correct")
        {
            var all = await _store.ListMemoriesAsync(account, en, ct);
            var target = all.Where(m => m.ProjectId == project && m.Purpose == "chat" &&
                (policy == "forget" ? m.Title.Contains(body, StringComparison.OrdinalIgnoreCase) ||
                    m.Content.Contains(body, StringComparison.OrdinalIgnoreCase) :
                    m.Status == "active" && m.Title.Equals(input.Title, StringComparison.OrdinalIgnoreCase))).ToArray();
            if (target.Length != 1)
            {
                return en ? "No unique match. Select the entry in Memories." : "未找到唯一匹配项，请在记忆页选择具体条目。";
            }
            var match = target[0];
            if (policy == "forget")
            {
                var removed = await _store.ForgetMemoryAsync(account, match.MemoryId, ct, match.Version);
                return removed ? (en ? "Entry forgotten." : "已遗忘该条记忆。") : (en ? "Entry not found." : "该记忆已不存在。");
            }
            input = input with { MemoryId = match.MemoryId, ExpectedVersion = match.Version, Action = "correct",
                Kind = match.Kind, Sensitivity = match.Sensitivity, Locked = match.Locked };
        }
        if (suggest)
        {
            var verdict = await LocalChoiceAsync(trace, new MistyBerryAiCandidateRequest(Guid.NewGuid(), "decision", "preference-scope",
                text, [new("once", "仅本轮"), new("project", "项目偏好"), new("review", "待确认")], TimeoutMs: 500), ct);
            if (verdict is ["once"])
            {
                return null;
            }
        }
        var source = (suggest ? "suggestion:" : "explicit-chat:") + sourceTurn;
        var saved = await _store.CommitChatMemoryAsync(account, input, source, revision, ct);
        if (saved is null)
        {
            return en ? "Memory changed. Review before retrying." : "记忆或权限已变动，本次未写入，请核对后重试。";
        }
        if (saved.Status == "pending")
        {
            return en ? "Pending your confirmation in Memories." : "已列入记忆页的待确认项，确认前不会用于回答。";
        }
        return en ? $"Saved to Memories (v{saved.Version})." : $"已保存到透明记忆水晶墙（第 {saved.Version} 版）。";
    }

    /// <summary>
    /// 本地免费路由具有独立时限, 禁止渠道替换及候选增补
    /// </summary>
    /// <param name="trace">用户调用链标识</param>
    /// <param name="request">已核权的候选请求</param>
    /// <param name="ct">用户取消时停止本轮</param>
    /// <returns>通过集合检查的建议编号, 不可用或拒判时为空</returns>
    private async Task<string[]> LocalChoiceAsync(string? trace, MistyBerryAiCandidateRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(trace))
        {
            return [];
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(request.TimeoutMs);
        try
        {
            var result = await _sdk.WithCallerTrace(trace).RouteCandidatesAsync(request, deadline.Token).WaitAsync(deadline.Token);
            if (result is { Status: "success", Location: "local", CostUsd: null or 0, Ids: { Length: > 0 } ids } &&
                ids.Length <= request.Limit && ids.Distinct().Count() == ids.Length &&
                ids.All(id => request.Candidates.Any(c => c.Id == id)))
            {
                return ids;
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is OperationCanceledException or TimeoutException or
            MistyBerrySdkException or HttpRequestException or IOException or System.Text.Json.JsonException or InvalidOperationException)
        {
            // 不可用时保持本地筛选结果, 不切到其他供应商。
        }
        return [];
    }

    /// <summary>
    /// 裁剪候选时避免截断代理字符对
    /// </summary>
    /// <param name="value">待裁剪文本</param>
    /// <param name="limit">最大字符数</param>
    /// <returns>完整的字符前缀</returns>
    private static string Shorten(string value, int limit) =>
        value.Length <= limit ? value : value[..(char.IsHighSurrogate(value[limit - 1]) ? limit - 1 : limit)];

    /// <summary>
    /// 将来源和内容装入独立数据行, 转义边界字符以免污染提示结构
    /// </summary>
    /// <param name="item">已核权的记忆</param>
    /// <returns>模型可追溯的引用</returns>
    private static string ContextLine(MindMemoryItemDto item) =>
        WebUtility.HtmlEncode($"[{item.MemoryId} v{item.Version} {item.SourceRef}] {item.Title}: {item.Content}")
            .ReplaceLineEndings(" ");

    /// <summary>
    /// 先在同一可见集合内匹配直接证据, 仅扩展一跳有关联的当前版本
    /// </summary>
    /// <param name="items">当前账号未过期且已核对来源的记忆</param>
    /// <param name="text">查询关键词, 空串仅供明确列出记忆的请求使用</param>
    /// <param name="project">项目或个人范围</param>
    /// <returns>按直接匹配优先和独立关系去重的候选</returns>
    private static MindMemoryItemDto[] Candidates(MindMemoryItemDto[] items, string text, string project)
    {
        var visible = items.Where(m => m.ProjectId == project && m.Purpose == "chat" && m.Status == "active" &&
            m.Sensitivity == "normal").ToArray();
        var lower = text.ToLowerInvariant();
        var language = ContainsAny(lower, ["语言", "语种", "language"]);
        var preferences = ContainsAny(lower, ["我的偏好", "我的习惯", "my preference"]);
        var direct = visible.Where(m => text.Length == 0 ||
            text.Contains(m.Title, StringComparison.OrdinalIgnoreCase) ||
            text.Length >= 2 && (m.Title.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                m.Content.Contains(text, StringComparison.OrdinalIgnoreCase)) ||
            m.Title == "语言偏好" && language ||
            m.Kind == "preference" && (preferences || text == "偏好"))
            .OrderByDescending(m => m.Title.Equals(text, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(m => m.Locked).ThenByDescending(m => m.UpdatedAtMs).Take(32).ToArray();
        var related = direct.SelectMany(m => m.RelatedIds ?? []).ToHashSet(StringComparer.Ordinal);
        return direct.Concat(visible.Where(m => related.Contains(m.MemoryId))).DistinctBy(m => m.MemoryId).Take(32).ToArray();
    }

    /// <summary>
    /// 保留八条以内的完整证据, 按转义后的实际长度限制上下文
    /// </summary>
    /// <param name="ordered">按相关性排列的可见证据</param>
    /// <returns>含来源与换行最多 2400 字符的记录</returns>
    private static MindMemoryItemDto[] FitContext(IEnumerable<MindMemoryItemDto> ordered)
    {
        var selected = new List<MindMemoryItemDto>();
        var remaining = 2400;
        foreach (var item in ordered)
        {
            var size = ContextLine(item).Length + Environment.NewLine.Length;
            if (size <= remaining)
            {
                remaining -= size;
                selected.Add(item);
                if (selected.Count == 8)
                {
                    break;
                }
            }
        }
        return selected.ToArray();
    }

    /// <summary>
    /// 无模型时保留个人范围内的有界本地匹配
    /// </summary>
    /// <param name="items">本账号当前未过期的记忆</param>
    /// <param name="text">本轮非空输入</param>
    /// <returns>当前允许注入的个人记忆</returns>
    internal static MindMemoryItemDto[] SelectContext(MindMemoryItemDto[] items, string text) =>
        string.IsNullOrWhiteSpace(text) ? [] : FitContext(Candidates(items, text, ""));

    /// <summary>
    /// 在模型外完成集合授权和二次核权, 在途变动时放弃旧结果并重新本地匹配
    /// </summary>
    /// <param name="account">本轮账号</param>
    /// <param name="trace">在途身份</param>
    /// <param name="project">用户显式选择的项目键</param>
    /// <param name="text">查询内容</param>
    /// <param name="en">初始化语言</param>
    /// <param name="ct">取消本次查询</param>
    /// <returns>未越过上下文预算的最新记忆版本</returns>
    private async Task<MindMemoryItemDto[]> RecallAsync(long account, string? trace, string project, string text, bool en, CancellationToken ct)
    {
        var revision = await _store.MemoryRevisionAsync(account, ct);
        var items = await _store.ListMemoriesAsync(account, en, ct);
        var initial = Candidates(items, text, project);
        if (initial.Length < 2 || text.Length == 0)
        {
            return FitContext(initial);
        }
        var request = new MistyBerryAiCandidateRequest(Guid.NewGuid(), "rerank", "memory-recall", Shorten(text, 2048),
            initial.Select(m => new MistyBerryAiCandidate(m.MemoryId, Shorten($"{m.Title} {m.Content}", 512))).ToArray(),
            Limit: initial.Length, TimeoutMs: 500);
        var order = await LocalChoiceAsync(trace, request, ct);
        var current = Candidates(await _store.ListMemoriesAsync(account, en, ct), text, project);
        if (order.Length == 0 || revision != await _store.MemoryRevisionAsync(account, ct) ||
            !initial.Select(m => (m.MemoryId, m.Version)).SequenceEqual(current.Select(m => (m.MemoryId, m.Version))))
        {
            return FitContext(current);
        }
        // 明确点名的条目始终优先, 不允许精排在预算边界挤掉它。
        return FitContext(current.OrderByDescending(m => m.Title.Equals(text, StringComparison.OrdinalIgnoreCase))
            .ThenBy(m => Array.IndexOf(order, m.MemoryId) is >= 0 and var index ? index : int.MaxValue));
    }
}
