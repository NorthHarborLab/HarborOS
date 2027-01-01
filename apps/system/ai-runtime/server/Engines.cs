using System.Text.Json;
using System.Text.Json.Nodes;
using Harbor.AppSdk;

namespace Harbor.AiRuntime;

/// <summary>
/// 将可用操作和本机配置格式绑定到相同的引擎注册项
/// </summary>
internal sealed partial class RuntimeSession
{
    /// <summary>
    /// 声明静态引擎适配器, 仅分派已明确支持的操作
    /// </summary>
    /// <param name="Id">引擎稳定标识</param>
    /// <param name="Transport">原生协议</param>
    /// <param name="Skills">用户技能目录</param>
    /// <param name="Mcp">原生配置格式</param>
    /// <param name="Features">附加能力</param>
    /// <param name="Handlers">操作到处理函数的静态映射</param>
    internal sealed record EngineAdapter(string Id, string Transport, string? Skills, McpFormat? Mcp, string[] Features,
        IReadOnlyDictionary<string, Func<RuntimeSession, JsonObject, CancellationToken, Task<JsonObject>>> Handlers);

    /// <summary>
    /// 各协议能力与实现的唯一入口, 不扫描程序集或按输入加载插件
    /// </summary>
    internal static readonly EngineAdapter[] Engines =
    [
        new("codex", "app-server", ".codex/skills", new CodexMcp(),
            ["workspace", "cleanroom", "resume", "history", "archive", "fork", "steer", "interrupt", "approval", "userInput", "tools", "plugins", "hooks"],
            new Dictionary<string, Func<RuntimeSession, JsonObject, CancellationToken, Task<JsonObject>>>
            {
                ["turn"] = static (s, input, ct) => s.CodexTurnAsync(input, ct),
                ["complete"] = static (s, input, ct) => CompleteTextAsync(input, s.RunCodexTextAsync, ct),
                ["discovery"] = static (s, input, ct) => DiscoverAsync(input, s.DiscoverCodexAsync, ct),
                ["control"] = static (s, input, ct) => s.ControlAsync(input, ct),
                ["catalog"] = static (s, input, ct) => s.CodexCatalogAsync(input, ct),
                ["quotas"] = static (s, input, ct) => s.CodexQuotaAsync(ct),
                ["extensions"] = static (s, input, ct) => s.ExtensionsAsync(input, ct)
            }),
        new("agy", "stream-json/acp", ".gemini/config/skills", new AgyMcp(),
            ["workspace", "cleanroom", "resume", "availableCommands", "modes", "plugins", "hooks.read"],
            new Dictionary<string, Func<RuntimeSession, JsonObject, CancellationToken, Task<JsonObject>>>
            {
                ["turn"] = static (s, input, ct) => s.AgyTurnAsync(input, ct),
                ["complete"] = static (s, input, ct) => CompleteTextAsync(input, s.RunAgyTextAsync, ct),
                ["discovery"] = static (s, input, ct) => DiscoverAsync(input, s.DiscoverAgyAsync, ct),
                ["quotas"] = static (_, input, _) => Task.FromResult(QuotaResult(AiCliParsers.ParseAgyUsage(input["usage"]!.ToString()), null, false, null))
            }),
        new("api", "openai-compatible", null, null, ["stream", "tools", "explicitMessages"],
            new Dictionary<string, Func<RuntimeSession, JsonObject, CancellationToken, Task<JsonObject>>>
            {
                ["chat"] = static (s, input, ct) => s.ChatAsync(input, ct),
                ["embedding"] = static (s, input, ct) => s.EmbeddingAsync(input, ct),
                ["speech"] = static (_, input, _) => Task.FromResult(Speech(input)),
                ["transcription"] = static (s, input, ct) => s.TranscribeAsync(input, ct)
            })
    ];

    /// <summary>
    /// 查询引擎, 对未知标识拒绝回退
    /// </summary>
    /// <param name="id">受控引擎名称</param>
    /// <returns>已注册的原生适配器</returns>
    internal static EngineAdapter Resolve(string id) =>
        Engines.FirstOrDefault(engine => engine.Id == id) ?? throw new ArgumentException("unsupported_engine");

    /// <summary>
    /// 为管理工具提供与实际分派一致的能力清单
    /// </summary>
    /// <returns>公开的协议和配置范围</returns>
    internal static JsonArray Capabilities() => new(Engines.Select(engine => new JsonObject
    {
        ["id"] = engine.Id, ["protocol"] = engine.Transport, ["skills"] = engine.Skills,
        ["mcp"] = engine.Mcp?.Path, ["bearerTokenEnv"] = engine.Mcp?.Bearer ?? false,
        ["operations"] = new JsonArray(engine.Handlers.Keys.Select(item => (JsonNode)item).ToArray()),
        ["features"] = new JsonArray(engine.Features.Select(item => (JsonNode)item).ToArray())
    }).ToArray());

    /// <summary>
    /// 兼容第一版内核省略引擎名的专用消息, 显式标识必须匹配操作
    /// </summary>
    /// <param name="input">私有协议帧</param>
    /// <param name="ct">断开信号</param>
    /// <returns>本次调用的终态</returns>
    internal Task<JsonObject> DispatchAsync(JsonObject input, CancellationToken ct)
    {
        var op = input["operation"]?.ToString() ?? throw new ArgumentException();
        var requested = input["engine"]?.ToString();
        if (op == "structured" && requested is null)
        {
            return Task.FromResult(Structured(input["payload"]!.AsObject()));
        }
        if (op == "engines" && requested is null)
        {
            return Task.FromResult(new JsonObject { ["engines"] = Capabilities() });
        }
        var id = requested ?? op switch
        {
            "control" or "catalog" or "extensions" => "codex",
            "chat" or "embedding" or "speech" or "transcription" => "api",
            _ => throw new ArgumentException()
        };
        return Resolve(id).Handlers.TryGetValue(op, out var handler)
            ? handler(this, input, ct)
            : throw new ArgumentException("unsupported_operation");
    }
}
