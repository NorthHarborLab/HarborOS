using System.Text.Json.Nodes;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 在原生会话, 管理命令和应用预览之间共享可用协议与目标目录
/// </summary>
/// <param name="Id">引擎稳定标识</param>
/// <param name="Transport">原生协议</param>
/// <param name="Skills">用户技能目录</param>
/// <param name="Mcp">原生配置格式</param>
/// <param name="Features">附加能力</param>
internal sealed record EngineDefinition(string Id, string Transport, string? Skills, McpFormat? Mcp, string[] Features)
{
    /// <summary>
    /// 可注册的引擎及配置策略
    /// </summary>
    internal static readonly EngineDefinition[] Engines =
    [
        new("codex", "app-server", ".codex/skills", new CodexMcp(),
            ["workspace", "cleanroom", "resume", "history", "archive", "fork", "steer", "interrupt", "approval", "userInput", "tools", "plugins", "hooks"]),
        new("agy", "acp", ".gemini/config/skills", new JsonMcp("agy", ".gemini/config/mcp_config.json"),
            ["workspace", "cleanroom", "resume", "history", "fork", "interrupt", "approval", "availableCommands", "modes", "plugins", "hooks.read"]),
        new("opencode", "acp", ".config/opencode/skills", new JsonMcp("opencode", ".config/opencode/opencode.json"),
            ["workspace", "resume", "history", "fork", "interrupt", "approval", "availableCommands", "modes"]),
        new("deepseek-harness", "acp", ".dsh/skills", new JsonMcp("deepseek-harness", ".config/mistyberry-ai-runtime/deepseek-harness.json"),
            ["workspace", "resume", "interrupt", "approval"]),
        new("cursor", "acp", ".cursor/skills", new JsonMcp("cursor", ".cursor/mcp.json"),
            ["workspace", "resume", "history", "interrupt", "approval", "modes"]),
        new("api", "openai-compatible", null, null, ["stream", "tools", "explicitMessages"])
    ];

    /// <summary>
    /// 查询受支持的平台并拒绝未知目标
    /// </summary>
    /// <param name="id">引擎代码</param>
    /// <returns>静态能力定义</returns>
    internal static EngineDefinition Resolve(string id) =>
        Engines.FirstOrDefault(engine => engine.Id == id) ?? throw new ArgumentException("unsupported_engine");

    /// <summary>
    /// 为应用界面和原生命令生成一致的能力说明
    /// </summary>
    /// <returns>不包含用户配置的能力对象</returns>
    internal JsonObject Describe() => new()
    {
        ["id"] = Id, ["protocol"] = Transport, ["skills"] = Skills,
        ["mcp"] = Mcp?.Path, ["bearerTokenEnv"] = Mcp?.Bearer ?? false,
        ["features"] = new JsonArray(Features.Select(item => (JsonNode)item).ToArray())
    };
}
