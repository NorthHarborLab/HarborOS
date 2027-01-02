using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 限制浏览器单次交互, 不接收可执行代码或任意定位器
/// </summary>
/// <param name="Kind">可见性, 点击, 填写或文本断言</param>
/// <param name="Target">单个标签, 标识, 类名或测试标识</param>
/// <param name="Value">仅填写和文本断言允许的内容</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record VerificationStep(string Kind, string Target, string? Value = null);

/// <summary>
/// 绑定一次前台验证的工作区与不可扩展的操作范围
/// </summary>
/// <param name="WorkspaceId">已授权工作区标识</param>
/// <param name="RunId">单次授权编号</param>
/// <param name="Port">用户核对的开发服务端口</param>
/// <param name="Path">同源起始路径</param>
/// <param name="Screenshot">是否返回本轮图像</param>
/// <param name="Steps">用户核对后的有序步骤</param>
/// <param name="SessionId">与审阅绑定的编程会话, 手工检查时可省略</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed partial record VerificationPlan(string WorkspaceId, string RunId, int Port, string Path,
    bool Screenshot, VerificationStep[] Steps, string? SessionId = null)
{
    /// <summary>
    /// 仅允许简单选择器, 不支持组合器, 伪类和任意属性
    /// </summary>
    /// <returns>完整选择器校验器</returns>
    [GeneratedRegex(@"\A(?:[.#]?[A-Za-z_][A-Za-z0-9_-]*|\[data-testid=[A-Za-z_][A-Za-z0-9_-]*\])\z")]
    private static partial Regex Selector();

    /// <summary>
    /// 在签发票据和创建沙箱前拒绝越界目标与隐式动作
    /// </summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(WorkspaceId) || WorkspaceId.Length > 128 || !Guid.TryParseExact(RunId, "N", out _) ||
            SessionId is { Length: > 128 } || Port is < 1024 or > 65535 || !PreviewChannel.AllowedPath(Path) || Steps is not { Length: <= 12 } ||
            Steps.Any(step => step is null || step.Target is not { Length: > 0 and <= 128 } || !Selector().IsMatch(step.Target) ||
                step.Kind switch
                {
                    "visible" or "click" => step.Value is not null,
                    "expect" or "fill" => string.IsNullOrWhiteSpace(step.Value) || step.Value.Length > 512 || step.Value.Any(char.IsControl),
                    _ => true
                }))
        {
            throw new BrowserApiException(400, "invalid_plan", "请核对开发端口, 路径及操作步骤", "Check port, path and steps");
        }
    }
}

/// <summary>
/// 仅注册开发验证所需的请求与固定结构报告
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(VerificationPlan))]
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class VerificationJson : JsonSerializerContext;
