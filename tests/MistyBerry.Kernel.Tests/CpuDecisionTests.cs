using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证可选离线渠道在无模型主机上的边界, 独立准备真实工作器联调目录
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 隔离复制权重供破坏性用例使用, 仅复用只读的运行库
    /// </summary>
    /// <returns>临时内核的模型目录</returns>
    private string StageDecisionModels()
    {
        var source = Environment.GetEnvironmentVariable("MISTYBERRY_DECISION_STAGE") ?? throw new InvalidOperationException();
        var target = Directory.CreateDirectory(Path.Combine(_tempDir, "decision-models")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(target, "ort"), Path.GetFullPath(Path.Combine(source, "ort")));
        foreach (var file in new[] { "scope-1.json", "scope-2.json", "worker.mjs" })
        {
            File.Copy(Path.Combine(source, file), Path.Combine(target, file));
        }
        return target;
    }

    /// <summary>
    /// 未装权重及篡改场景只能按显式顺序退回本地规则, 不改变指定逻辑模型的限制
    /// </summary>
    [Fact]
    public void CpuDecisionRejectsUnknownTaskAndDamagedArtifacts()
    {
        using var workers = new CpuDecisionWorkers();
        var adapter = new CpuDecisionAdapter(_tempDir, "2", workers, new TidalExecutionGate());
        var rule = new ExactCandidateRule("decision");
        var routes = new IAiCandidateAdapter[] { adapter, rule }.ToDictionary(a => a.Channel.Key);
        var policy = new AiCandidatePolicy("ai-playground", "1", "decision", "playground",
            [adapter.Channel.Key, rule.Channel.Key], "order", false, 0, true, 1);
        var request = ExampleRequest();
        var fallback = AiCandidateRouter.Select(policy, request, routes, false);
        Assert.Same(rule, fallback.Adapter);
        Assert.Equal("weights_missing", fallback.Reason);
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(Path.Combine(_tempDir, "scope-2.json"), "{}");
        var named = request with { LogicalName = adapter.Channel.Model };
        var rejected = AiCandidateRouter.Select(policy, named, routes, false);
        Assert.Null(rejected.Adapter);
        Assert.Equal("weights_invalid", rejected.Reason);
        Assert.Equal("unsupported_purpose", AiCandidateRouter.Select(policy, named with { Purpose = "card-order" }, routes, false).Reason);
        Assert.Equal(0, workers.Pool.GetDiagnostics().ActiveWorkers);
    }
}
