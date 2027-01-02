using System.Collections.Concurrent;
using System.Text;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 只在前台用户核对计划后调用独立浏览器, 不接受模型直接发起验证
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 用户显式请求建议时才附加的单轮格式说明, 不表示已经授权执行
    /// </summary>
    private const string PlanInstruction = """


        Propose a MistyBerry Browser check for the requested local development page. Do not run it or claim success.
        End with a fenced code block labelled mistyberry-browser containing JSON only. Example:
        {"port":5173,"path":"/","steps":[{"kind":"visible","target":"#app"},{"kind":"expect","target":"h1","value":"Hello"}]}
        Use a development port from the project or ask if unknown. Only GET resources on this port load.
        Use at most 12 visible/click/fill/expect steps with single tag, .class, #id or [data-testid=name] selectors.
        Only fill/expect need value. Use harmless sample data. Never include credentials.
        """;

    /// <summary>
    /// 只允许在调用账号及原工作区中取消一次在途验证
    /// </summary>
    private static readonly ConcurrentDictionary<(string Owner, string Workspace, string Id), CancellationTokenSource> PageChecks = new();

    /// <summary>
    /// 按账号和工作区读取最近的无内容验证摘要
    /// </summary>
    /// <param name="workspace">已经核权的工作区</param>
    /// <returns>按完成时间倒序的记录</returns>
    private JsonArray VerificationLog(string workspace) =>
        db.Find(owner, "verification", workspace)?["items"]?.DeepClone().AsArray() ?? new JsonArray();

    /// <summary>
    /// 核对账号与会话后请求浏览器审阅或执行, 只在执行时提供取消入口
    /// </summary>
    /// <param name="action">读取, 清除, 审阅, 取消或执行</param>
    /// <param name="body">工作区, 原始计划与可选审阅凭据</param>
    /// <returns>核权后的记录, 审阅凭据或执行报告</returns>
    public async Task<JsonNode> VerificationAsync(string action, JsonObject body)
    {
        var workspace = body.Need("workspaceId");
        if (action == "cancel")
        {
            var cancelled = PageChecks.TryGetValue((owner, workspace, body.Need("runId")), out var running);
            if (running is not null)
            {
                try
                {
                    await running.CancelAsync();
                }
                catch (ObjectDisposedException)
                {
                    cancelled = false;
                }
            }
            return new JsonObject { ["cancelled"] = cancelled };
        }

        await Resolve(workspace);
        if (action == "history")
        {
            return VerificationLog(workspace);
        }
        if (action == "clear")
        {
            db.Delete(owner, "verification", workspace);
            return new JsonArray();
        }
        if (action is not ("review" or "run") || body["plan"] is not JsonObject plan || plan.Count != 4 ||
            plan["port"] is not JsonValue number || !number.TryGetValue<int>(out var port) || port is < 1024 or > 65535 ||
            plan["steps"] is not JsonArray { Count: <= 12 } steps ||
            plan["screenshot"]?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False) ||
            plan["path"] is not JsonValue page || !page.TryGetValue<string>(out var path) || path is not { Length: <= 2048 } ||
            !path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal))
        {
            throw new ArgumentException();
        }
        var session = body.Str("sessionId");
        if (session != "")
        {
            var row = Get("session", session);
            Check(row.Str("workspaceId") == workspace && row.Str("apiMode") != "direct" && !row.Flag("archived"));
        }
        plan["workspaceId"] = workspace;
        if (session.Length > 0)
        {
            plan["sessionId"] = session;
        }
        if (action == "review")
        {
            var grant = await InvokeBrowserAsync(action, plan, ct);
            Check(Guid.TryParseExact(grant.Str("runId"), "N", out _));
            return new JsonObject { ["runId"] = grant.Str("runId"), ["expires"] = grant["expires"]!.GetValue<long>() };
        }
        var id = body.Need("runId");
        if (!Guid.TryParseExact(id, "N", out _))
        {
            throw new MistyBerrySdkException(409, "state_changed", "Review required");
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(29));
        Check(PageChecks.TryAdd((owner, workspace, id), deadline));
        try
        {
            plan["runId"] = id;
            var report = await InvokeBrowserAsync(action, plan, deadline.Token);
            Check(report.Str("workspaceId") == workspace && report.Str("runId") == id);
            var summary = VerificationSummary(report, steps, port, session);
            deadline.Token.ThrowIfCancellationRequested();
            await Resolve(workspace);
            db.Atomic(() =>
            {
                var log = VerificationLog(workspace);
                log.Insert(0, summary.DeepClone());
                while (log.Count > 24)
                {
                    log.RemoveAt(log.Count - 1);
                }
                return db.Save(owner, "verification", workspace, new JsonObject { ["items"] = log });
            });
            if (plan.Flag("screenshot"))
            {
                summary["before"] = report["before"]?.DeepClone();
                summary["after"] = report["after"]?.DeepClone();
            }
            return summary;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new JsonObject { ["runId"] = id, ["code"] = "cancelled" };
        }
        finally
        {
            PageChecks.TryRemove((owner, workspace, id), out _);
        }
    }

    /// <summary>
    /// 使用当前账号的请求链调用浏览器, 分别限制凭据与图像报告的大小
    /// </summary>
    /// <param name="action">审阅或执行</param>
    /// <param name="plan">已关联工作区与会话的计划</param>
    /// <param name="token">请求断开与主动撤销信号</param>
    /// <returns>短时凭据或本轮报告</returns>
    private async Task<JsonObject> InvokeBrowserAsync(string action, JsonObject plan, CancellationToken token)
    {
        using var content = new StringContent(Encode(plan), Encoding.UTF8, "application/json");
        using var response = await sdk.InvokeAppServiceAsync("mistyberry-browser", "dev-verify", HttpMethod.Post,
            action, content, HttpCompletionOption.ResponseHeadersRead, token);
        await response.Content.LoadIntoBufferAsync(action == "review" ? 1024 : 1500000, token);
        return Decode(await response.Content.ReadAsStringAsync(token));
    }

    /// <summary>
    /// 仅记录固定状态, 步骤种类和数值, 不信任服务提供的自由文本
    /// </summary>
    /// <param name="report">经服务总线返回的报告</param>
    /// <param name="steps">本轮已确认的计划步骤</param>
    /// <param name="port">目标开发端口</param>
    /// <param name="session">可选的编程会话</param>
    /// <returns>允许持久化的摘要</returns>
    private static JsonObject VerificationSummary(JsonObject report, JsonArray steps, int port, string session)
    {
        var code = report.Need("code");
        Check(code is "ok" or "loading" or "navigation" or "ambiguous" or "missing" or "changed" or "hidden" or
            "covered" or "restricted" or "mismatch" or "capture");
        var results = report["results"]!.AsArray();
        Check(results.Count <= steps.Count && (code != "ok" || results.Count == steps.Count));
        var rows = new JsonArray();
        for (var i = 0; i < results.Count; ++i)
        {
            var kind = steps[i]!.Need("kind");
            var status = results[i]!.Need("code");
            Check(kind is "visible" or "fill" or "click" or "expect");
            Check(status == "ok" || (status == code && i == results.Count - 1));
            rows.Add((JsonNode)new JsonObject { ["kind"] = kind, ["code"] = status, ["elapsedMs"] = results[i]!.Num("elapsedMs") });
        }
        var network = report["network"]!;
        var console = report["console"]!;
        return new JsonObject
        {
            ["runId"] = report.Str("runId"), ["workspaceId"] = report.Str("workspaceId"), ["sessionId"] = session,
            ["createdAt"] = Now, ["port"] = port, ["code"] = code, ["elapsedMs"] = report.Num("elapsedMs"),
            ["total"] = steps.Count, ["results"] = rows,
            ["network"] = new JsonObject
            {
                ["requests"] = network.Num("requests"), ["blocked"] = network.Num("blocked"),
                ["errors"] = network.Num("errors"), ["bytes"] = network.Num("bytes")
            },
            ["console"] = new JsonObject { ["warnings"] = console.Num("warnings"), ["errors"] = console.Num("errors") }
        };
    }
}
