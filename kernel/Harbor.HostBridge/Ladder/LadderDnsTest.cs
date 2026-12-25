using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Harbor.HostBridge.Ladder;

/// <summary>
/// 在固定工具内短暂开启单次 DNS 查询, 不复用正式内核的状态
/// </summary>
internal static class LadderDnsTest
{
    /// <summary>
    /// 只传入 DNS 依赖, 禁用自动健康检查和代理入口
    /// </summary>
    /// <param name="request">草稿与待测域名</param>
    /// <param name="ct">用户取消信号</param>
    /// <returns>有限的地址列表及耗时</returns>
    internal static async Task<LadderResult> RunAsync(LadderRequest request, CancellationToken ct)
    {
        const string helper = "/opt/harbor/ladder/dns-test";
        if (!File.Exists(helper) || !File.Exists("/opt/harbor/ladder/mihomo"))
        {
            throw new HostBridgeException(503, "ladder_install", "缺少独立 DNS 测试工具或内核");
        }

        var host = LadderPolicyPlan.Domain(request.Target);
        var compiled = LadderPolicyCompiler.Compile(request);
        var dns = compiled["dns"]!.DeepClone();
        dns["listen"] = "127.0.0.1:1053";
        dns["enhanced-mode"] = "redir-host";
        var groups = new JsonArray();
        foreach (var original in compiled["proxy-groups"]!.AsArray())
        {
            groups.Add((JsonNode)new JsonObject
            {
                ["type"] = "select", ["name"] = original!["name"]!.DeepClone(),
                ["proxies"] = original["proxies"]!.DeepClone()
            });
        }

        var config = new JsonObject
        {
            ["dns"] = dns, ["proxies"] = compiled["proxies"]!.DeepClone(), ["proxy-groups"] = groups,
            ["rule-providers"] = compiled["rule-providers"]!.DeepClone(), ["log-level"] = "silent"
        };
        using var process = Process.Start(new ProcessStartInfo(helper)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true
        }) ?? throw new HostBridgeException(503, "ladder_dns", "无法启动测试工具");
        var timer = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await process.StandardInput.WriteLineAsync(host.AsMemory(), timeout.Token);
            await process.StandardInput.WriteAsync(config.ToJsonString().AsMemory(), timeout.Token);
            process.StandardInput.Close();
            var lines = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode != 0)
            {
                throw new HostBridgeException(409, "ladder_dns",
                    process.ExitCode == 10 ? "回环端口 1053 已占用" : "独立 DNS 测试未返回地址, 请检查上游和内核");
            }

            return new LadderResult(new LadderRuntime(true, false, false, "", "", 0, 0, 0, [], [], [], ""),
                lines.Split('\n', StringSplitOptions.RemoveEmptyEntries), (int)timer.ElapsedMilliseconds);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }
}
