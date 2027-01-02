using MistyBerry.AppSdk;
using System.Diagnostics;
using System.Text.Json.Nodes;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 在固定工具内短暂开启单次 DNS 查询, 不复用正式内核的状态
/// </summary>
internal static class LadderDnsTest
{
    /// <summary>
    /// 管理员预装的独立 DNS 测试工具路径
    /// </summary>
    public const string HelperPath = "/opt/mistyberry/ladder/dns-test";

    /// <summary>
    /// 管理员预装的分流内核路径
    /// </summary>
    public const string CorePath = "/opt/mistyberry/ladder/mihomo";

    /// <summary>
    /// 判断本机是否已安装独立 DNS 测试工具与内核
    /// </summary>
    public static bool IsInstalled => File.Exists(HelperPath) && File.Exists(CorePath);

    /// <summary>
    /// 只传入 DNS 依赖, 禁用自动健康检查和代理入口
    /// </summary>
    /// <param name="request">草稿与待测域名</param>
    /// <param name="sdk">内核 SDK 客户端</param>
    /// <param name="ct">用户取消信号</param>
    /// <returns>有限的地址列表及耗时</returns>
    internal static async Task<LadderResult> RunAsync(LadderRequest request, IMistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        if (!IsInstalled)
        {
            throw new LadderException(503, "ladder_install", "缺少独立 DNS 测试工具或内核");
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
        var timer = Stopwatch.StartNew();
        var (exitCode, stdout, _) = await LadderProcessBridge.RunWithStdinAsync(
            sdk,
            "/usr/bin/sudo",
            ["-n", "--", HelperPath],
            host + "\n" + config.ToJsonString(),
            timeoutSeconds: 15,
            ct).ConfigureAwait(false);

        if (exitCode != 0)
        {
            throw new LadderException(409, "ladder_dns",
                exitCode == 10 ? "回环端口 1053 已占用" : "独立 DNS 测试未返回地址, 请检查上游和内核");
        }

        return new LadderResult(
            new LadderRuntime(true, false, false, "", "", 0, 0, 0, [], [], [], ""),
            stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            (int)timer.ElapsedMilliseconds);
    }
}
