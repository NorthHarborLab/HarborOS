using System.Text;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 用本次候选作为独立语料计算 BM25, 无网络与跨请求状态, 不将相似度作为校准置信度
/// </summary>
internal sealed class LexicalReranker : IAiCandidateAdapter
{
    /// <summary>
    /// 仅支持本地零费有界重排
    /// </summary>
    public AiCandidateChannel Channel { get; } = new("local.lexical", "1", "rerank", "local", 0, "call");

    /// <summary>
    /// 词法通道不需要额外权重
    /// </summary>
    public bool Available => true;

    /// <summary>
    /// 规范化英文词, 为中文等连续文字保留单字与相邻双字, 不跨标点拼接
    /// </summary>
    /// <param name="text">有界查询或单个标签</param>
    /// <returns>含词频的本轮词表</returns>
    private static Dictionary<string, int> Terms(string text)
    {
        var terms = new Dictionary<string, int>(StringComparer.Ordinal);
        var latin = new StringBuilder();
        string? prior = null;
        foreach (var rune in (text.Normalize(NormalizationForm.FormKC) + " ").EnumerateRunes())
        {
            if (rune.IsAscii && Rune.IsLetterOrDigit(rune))
            {
                latin.Append((char)Rune.ToLowerInvariant(rune).Value);
                prior = null;
                continue;
            }
            if (latin.Length > 0)
            {
                var key = latin.ToString();
                terms[key] = terms.GetValueOrDefault(key) + 1;
                latin.Clear();
            }
            if (!Rune.IsLetterOrDigit(rune))
            {
                prior = null;
                continue;
            }
            var single = rune.ToString();
            terms[single] = terms.GetValueOrDefault(single) + 1;
            if (prior is not null)
            {
                var pair = prior + single;
                terms[pair] = terms.GetValueOrDefault(pair) + 1;
            }
            prior = single;
        }
        return terms;
    }

    /// <summary>
    /// 过滤零匹配项, 同分按输入顺序, 最多返回调用方申请的条数
    /// </summary>
    /// <param name="input">已核权的候选快照</param>
    /// <param name="ct">请求截止与取消信号</param>
    /// <returns>有序编号子集, 无匹配时成功返回空集</returns>
    public Task<CandidateReceipt> InvokeAsync(CandidateInput input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var query = Terms(input.Query);
        // 多字查询需有相邻词组证据, 避免仅因共享一个常用字而命中。
        if (query.Keys.Any(k => k.EnumerateRunes().Count() == 2 && !char.IsAscii(k[0])))
        {
            foreach (var word in query.Keys.Where(k => !char.IsAscii(k[0]) && k.EnumerateRunes().Count() == 1).ToArray())
            {
                query.Remove(word);
            }
        }
        var docs = input.Candidates.Select(c => (c.Id, Words: Terms(c.Label))).ToArray();
        var average = Math.Max(1, docs.Sum(d => d.Words.Values.Sum()) / (double)Math.Max(1, docs.Length));
        var frequency = docs.SelectMany(d => d.Words.Keys).Where(query.ContainsKey)
            .GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());
        var scores = new List<(string Id, double Value)>();
        foreach (var doc in docs)
        {
            ct.ThrowIfCancellationRequested();
            var norm = 1.2 * (0.25 + 0.75 * doc.Words.Values.Sum() / average);
            double score = 0;
            foreach (var (word, count) in doc.Words)
            {
                if (frequency.TryGetValue(word, out var hits))
                {
                    score += Math.Log(1 + (docs.Length - hits + 0.5) / (hits + 0.5)) * count * 2.2 / (count + norm);
                }
            }
            if (score > 0)
            {
                scores.Add((doc.Id, score));
            }
        }
        var ids = scores.OrderByDescending(s => s.Value).Take(input.Limit).Select(s => s.Id).ToArray();
        return Task.FromResult(new CandidateReceipt(ids, false, 0));
    }
}
