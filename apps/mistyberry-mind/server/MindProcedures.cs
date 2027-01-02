using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 声明可逐步核验的只读任务, 仅在同一工作区和执行环境完全匹配时允许复用
/// </summary>
internal static class MindProcedures
{
    /// <summary>
    /// 工作区仅申请只读模式, 具体可用性仍由运行时握手确认
    /// </summary>
    /// <param name="engine">前台选择的引擎代码</param>
    /// <returns>是否属于已接入的五个工作区引擎</returns>
    internal static bool IsPlanEngine(string? engine) =>
        engine is "agy" or "codex" or "opencode" or "deepseek-harness" or "cursor";

    /// <summary>
    /// 精确识别已审阅的模板, 新增约束或开放式目标一律返回空
    /// </summary>
    /// <param name="goal">本次按行分隔的用户目标</param>
    /// <returns>代码内置的模板键或空</returns>
    internal static string? Template(string goal) => goal switch
    {
        "检查依赖" => "dependencies.zh",
        "核对文档" => "documentation.zh",
        "检查依赖\n核对文档" => "project.zh",
        "Check dependencies" => "dependencies.en",
        "Review documentation" => "documentation.en",
        "Check dependencies\nReview documentation" => "project.en",
        _ => null
    };

    /// <summary>
    /// 从受控模板独立生成核验步骤, 不信任历史任务输入
    /// </summary>
    /// <param name="key">私库模板键</param>
    /// <returns>按依赖顺序排列的步骤, 未知版本返回空</returns>
    internal static string Steps(string key) => key switch
    {
        "dependencies.zh" => "检查依赖",
        "documentation.zh" => "核对文档",
        "project.zh" => "检查依赖\n核对文档",
        "dependencies.en" => "Check dependencies",
        "documentation.en" => "Review documentation",
        "project.en" => "Check dependencies\nReview documentation",
        _ => ""
    };

    /// <summary>
    /// 在独立的步骤副本上核对正例和增加新条件的反例, 不触发工具调用
    /// </summary>
    /// <param name="key">候选模板键</param>
    /// <param name="goal">本次完整规划的步骤</param>
    /// <returns>规则与模板能否无歧义地还原本次步骤并拒绝额外要求</returns>
    internal static bool Matches(string key, string goal) =>
        Template(goal) == key && Steps(key) == goal;

    /// <summary>
    /// 只交付带有效摘要且无任何写入的本次回执, 对照时在隔离副本回放条件变化与非法写入
    /// </summary>
    /// <param name="plan">当前前台计划</param>
    /// <param name="receipt">与任务及操作号绑定的可信回执</param>
    /// <returns>是否可供用户复核</returns>
    internal static bool Verify(JsonObject plan, JsonObject receipt)
    {
        if (!ReadOnlyReceipt(receipt))
        {
            return false;
        }
        if (plan["path"]!.ToString() is not ("reuse" or "compare"))
        {
            return true;
        }
        var goal = plan["goal"]!.ToString();
        var key = Template(goal);
        if (key is null || !Matches(key, goal))
        {
            return false;
        }
        if (plan["path"]!.ToString() == "reuse")
        {
            return true;
        }
        var copy = receipt.DeepClone().AsObject();
        copy["changedFilesCount"] = 1L;
        return !ReadOnlyReceipt(copy) && !Matches(key, goal + "\n修改配置") &&
            !Matches(key, goal + " only for new commits");
    }

    /// <summary>
    /// 独立验证结果非占位并逐项检查文件变更计数
    /// </summary>
    /// <param name="receipt">真实回执或隔离回放副本</param>
    /// <returns>是否满足只读交付规则</returns>
    private static bool ReadOnlyReceipt(JsonObject receipt) =>
        receipt["summary"]?.GetValue<string>() is { Length: > 0 and <= 1024 } summary &&
        !string.IsNullOrWhiteSpace(summary) && !summary.StartsWith("Completed read-only-analysis", StringComparison.Ordinal) &&
        new[] { "changedFilesCount", "insertions", "deletions" }.All(k => receipt[k]?.GetValue<long>() == 0);
}

/// <summary>
/// 以本次前台在途账号核对 Agent 工具授权, 仅保留契约与引擎版本
/// </summary>
internal sealed partial class MindCortexService
{
    /// <summary>
    /// 实时探测可用引擎, 允许宿主在离线测试中提供确定的版本目录
    /// </summary>
    internal Func<IMistyBerryKernelSdkClient, bool, CancellationToken, Task<MistyBerrySdkAiCliEngineListResponse>> ProcedureEngines { get; set; } =
        static (client, refresh, ct) => client.ListAiCliEnginesAsync(refresh, ct);

    /// <summary>
    /// 仅按当前权限读取流程, 依赖变化时先停用原版本
    /// </summary>
    /// <param name="account">前台账号</param>
    /// <param name="trace">内核在途链路</param>
    /// <param name="ct">请求取消令牌</param>
    /// <param name="refresh">派发时强制重新探测引擎版本</param>
    /// <returns>账号可见的运行记录</returns>
    internal async Task<JsonObject> OperationsAsync(long account, string trace, CancellationToken ct, bool refresh = false)
    {
        if (await _store.HasProceduresAsync(account, ct))
        {
            var available = await ProcedureDependenciesAsync(trace, ct, refresh);
            await _store.RefreshProceduresAsync(account, available, ct);
        }
        return await _store.OperationsAsync(account, ct);
    }

    /// <summary>
    /// 使用不可执行的随机摘要绑定短票据, 仅探查工具目录, 失败时禁止复用
    /// </summary>
    /// <param name="trace">当前在途身份</param>
    /// <param name="ct">操作取消令牌</param>
    /// <param name="refresh">是否跳过引擎目录缓存</param>
    /// <returns>引擎对应的规则与工具版本, 确认失去授权时返回空引用</returns>
    private async Task<Dictionary<string, string>?> ProcedureDependenciesAsync(string trace, CancellationToken ct, bool refresh = false)
    {
        var dependencies = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(trace))
        {
            return dependencies;
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        var token = deadline.Token;
        try
        {
            var client = _sdk.WithCallerTrace(trace);
            var schemas = new StringBuilder();
            foreach (var name in new[] { "agent.tasks.create", "agent.tasks.status" })
            {
                var scope = new JsonObject
                {
                    ["purpose"] = name,
                    ["argumentDigest"] = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))
                };
                var ticket = await client.IssueMcpTicketAsync(new MistyBerrySdkMcpTicketIssueRequest(
                    MindStore.NewId("probe"), [name], scope.ToJsonString(), MaxCalls: 1, TtlSeconds: 5), token);
                try
                {
                    var catalog = await client.ListMcpToolsAsync(ticket.SignedToken, token);
                    var tool = catalog.Tools.SingleOrDefault(t => t.Name == name);
                    if (tool is null)
                    {
                        return null;
                    }
                    schemas.Append(name).Append(tool.InputSchemaJson);
                }
                finally
                {
                    await client.RevokeMcpTicketAsync(ticket.TicketId, token);
                }
            }
            var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(schemas.ToString())));
            var engines = await ProcedureEngines(client, refresh, token);
            foreach (var item in engines.Items)
            {
                if (MindProcedures.IsPlanEngine(item.Engine) && item.Enabled && item.Available &&
                    item.Version is { Length: > 0 and <= 96 } version && !string.IsNullOrWhiteSpace(version) &&
                    !version.Any(char.IsControl))
                {
                    dependencies[item.Engine] = $"readonly-v1/{version}/{digest}";
                }
            }
            return dependencies;
        }
        catch (MistyBerrySdkException ex) when (ex.StatusCode is 401 or 403)
        {
            return null;
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or IOException or HttpRequestException or InvalidOperationException
            or JsonException or OperationCanceledException or FormatException or ArgumentException)
        {
            ct.ThrowIfCancellationRequested();
            return [];
        }
    }
}
