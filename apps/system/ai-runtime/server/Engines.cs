using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 将可用操作和本机配置格式绑定到相同的引擎注册项
/// </summary>
internal sealed partial class RuntimeSession
{
    /// <summary>
    /// 声明静态引擎适配器, 仅分派已明确支持的操作
    /// </summary>
    /// <param name="Definition">共享的引擎协议与能力定义</param>
    /// <param name="Handlers">操作到处理函数的静态映射</param>
    internal sealed record EngineAdapter(EngineDefinition Definition,
        IReadOnlyDictionary<string, Func<RuntimeSession, JsonObject, CancellationToken, Task<JsonObject>>> Handlers);

    /// <summary>
    /// 各协议能力与实现的唯一入口, 不扫描程序集或按输入加载插件
    /// </summary>
    internal static readonly EngineAdapter[] Engines =
    [
        new(EngineDefinition.Resolve("codex"),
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
        .. EngineDefinition.Engines.Where(item => item.Transport == "acp").Select(AcpAdapter),
        new(EngineDefinition.Resolve("api"),
            new Dictionary<string, Func<RuntimeSession, JsonObject, CancellationToken, Task<JsonObject>>>
            {
                ["chat"] = static (s, input, ct) => s.ChatAsync(input, ct),
                ["embedding"] = static (s, input, ct) => s.EmbeddingAsync(input, ct),
                ["speech"] = static (_, input, _) => Task.FromResult(Speech(input)),
                ["transcription"] = static (s, input, ct) => s.TranscribeAsync(input, ct)
            })
    ];

    /// <summary>
    /// 所有 ACP 引擎共享工作区操作, 仅 agy 提供独立的只读执行和订阅查询
    /// </summary>
    /// <param name="engine">静态平台能力</param>
    /// <returns>可分派的服务端操作</returns>
    private static EngineAdapter AcpAdapter(EngineDefinition engine)
    {
        var handlers = new Dictionary<string, Func<RuntimeSession, JsonObject, CancellationToken, Task<JsonObject>>>
        {
            ["turn"] = static (s, input, ct) => s.AcpTurnAsync(input, ct),
            ["control"] = static (s, input, ct) => s.ControlAsync(input, ct),
            ["catalog"] = static (s, input, ct) => s.AcpCatalogAsync(input, ct),
            ["discovery"] = static (s, input, ct) => DiscoverAsync(input,
                (cwd, captured, token) => s.DiscoverAcpAsync(input["engine"]!.ToString(), cwd, captured, token), ct)
        };
        if (engine.Id == "agy")
        {
            handlers["complete"] = static (s, input, ct) => CompleteTextAsync(input, s.RunAgyTextAsync, ct);
            handlers["quotas"] = static (_, input, _) =>
                Task.FromResult(QuotaResult(AiCliParsers.ParseAgyUsage(input["usage"]!.ToString()), null, false, null));
        }
        return new(engine, handlers);
    }

    /// <summary>
    /// 查询引擎, 对未知标识拒绝回退
    /// </summary>
    /// <param name="id">受控引擎名称</param>
    /// <returns>已注册的原生适配器</returns>
    internal static EngineAdapter Resolve(string id) =>
        Engines.FirstOrDefault(engine => engine.Definition.Id == id) ?? throw new ArgumentException("unsupported_engine");

    /// <summary>
    /// 为管理工具提供与实际分派一致的能力清单
    /// </summary>
    /// <returns>公开的协议和配置范围</returns>
    internal static JsonArray Capabilities() => new(Engines.Select(engine =>
    {
        var entry = engine.Definition.Describe();
        entry["operations"] = new JsonArray(engine.Handlers.Keys.Select(item => (JsonNode)item).ToArray());
        return entry;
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
