using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证工具票据只能申请和查阅本应用操作
/// </summary>
public sealed partial class KernelBusMcpAndSdkTests
{
    /// <summary>
    /// 使用真实 SDK 套接字验证申请, 单次校验, 状态, 脱敏审计和操作回执
    /// </summary>
    /// <param name="sdk">带在途身份的 SDK 客户端</param>
    /// <returns>隔离调用结果</returns>
    private static async Task VerifyGovernanceToolsAsync(MistyBerryKernelSdkClient sdk)
    {
        var id = Guid.NewGuid().ToString("N");
        var query = new JsonObject { ["operationId"] = id };
        var request = query.DeepClone().AsObject();
        request["operationKind"] = "proxy.write";
        request["targetVersion"] = "POST https://example.invalid/item";
        request["inputDigest"] = new string('a', 64);
        request["costMicros"] = 0;
        request["ttlSeconds"] = 120;
        string? approval = null;
        foreach (var tool in new[] { "approvals.request", "approvals.request", "approvals.status", "audit.query", "operations.receipt" })
        {
            var args = tool == "approvals.request" ? request : query;
            var ticket = await sdk.IssueMcpTicketAsync(SingleCall(tool, args));
            var altered = args.DeepClone().AsObject();
            altered["operationId"] = Guid.NewGuid().ToString("N");
            await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdk.CallMcpToolAsync(ticket.SignedToken, tool, altered));
            var response = await sdk.CallMcpToolAsync(ticket.SignedToken, tool, args.DeepClone().AsObject());
            var body = Assert.Single(response.Content).Text;
            Assert.False(response.IsError, body);
            Assert.DoesNotContain("example.invalid", body);
            Assert.DoesNotContain("inputDigest", body);
            var receipt = JsonNode.Parse(body)!;
            Assert.Equal("pending", receipt["status"]!.ToString());
            approval ??= receipt["consentId"]!.ToString();
            Assert.Equal(approval, receipt["consentId"]!.ToString());
            Assert.Equal(tool == "audit.query", receipt["events"] is not null);
            await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdk.CallMcpToolAsync(ticket.SignedToken, tool, args.DeepClone().AsObject()));
        }
        await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdk.IssueMcpTicketAsync(SingleCall("approvals.approve", query)));
    }
}
