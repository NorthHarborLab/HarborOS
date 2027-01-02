using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 跨相册的只读工具只交换短期引用和经过白名单重建的模型状态, 不代理路径与任意请求
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 使用已经按参数摘要核销的单工具票调用固定的相册服务
    /// </summary>
    /// <param name="ctx">带前台轨迹的套接字请求</param>
    /// <param name="identity">当前应用身份</param>
    /// <param name="call">通过目录和票据核验的工具请求</param>
    /// <param name="ct">调用取消信号</param>
    /// <returns>媒体短期引用或者只读模型摘要</returns>
    private async Task<string> McpMediaModelsAsync(HttpContext ctx, MistyBerrySdkContextResponse identity, McpToolCall call, CancellationToken ct) =>
        await SearchMediaAsync(ctx, identity, call.Account, call.TicketId, call.Arguments, ct, call.Name);

    /// <summary>
    /// 严格限定相册的路由和参数, 禁止将任意地址, 账号, 模型路径或调用方传给受信提供方
    /// </summary>
    /// <param name="tool">静态目录中的工具名</param>
    /// <param name="args">已完成摘要核对的参数</param>
    /// <param name="caller">来自本机套接字的身份</param>
    /// <returns>去除服务提供方字段后的应用请求</returns>
    internal static JsonObject PhotoToolInput(string tool, JsonObject args, string caller)
    {
        if (args["provider"]?.GetValue<string>() != "mistyberry-photos")
        {
            throw new ArgumentException();
        }
        var request = new JsonObject { ["caller"] = caller };
        switch (tool)
        {
            case "media.search" when args.Count == 2 && args["query"]?.GetValue<string>().Trim() is { Length: > 0 and <= 120 } term && !term.Any(char.IsControl):
                request["query"] = term;
                return request;
            case "media.timeline" when args.Count == 3 && args["from"]?.GetValue<long>() is { } from &&
                args["to"]?.GetValue<long>() is { } to && from >= 0 && to > from && to - from <= 366L * 86400000:
                request["from"] = from;
                request["to"] = to;
                break;
            case "media.locate" when args.Count == 2 && args["album"]?.GetValue<string>() is { Length: 32 } id && id.All(char.IsAsciiHexDigitLower):
                request["album"] = id;
                break;
            case "models.status" when args.Count == 2 && args["model"]?.GetValue<string>() is "tiny" or "ssd" or "landmark" or "recognition" or "privacy" or "clip":
                request["model"] = args["model"]!.DeepClone();
                break;
            case "media.albums" or "models.list" or "models.capabilities" when args.Count == 1:
                break;
            default:
                throw new ArgumentException();
        }
        request["tool"] = tool;
        return request;
    }

    /// <summary>
    /// 只从已知模型读取布尔状态, 支持的能力由内核重新白名单校验, 不回送提供方的额外正文
    /// </summary>
    /// <param name="tool">请求的模型工具</param>
    /// <param name="input">经核验的提供方请求</param>
    /// <param name="response">大小已限制的应用响应</param>
    /// <returns>模型编号, 用途或指定状态的紧凑结果</returns>
    internal static string PhotoModelOutput(string tool, JsonObject input, JsonObject response)
    {
        if (response["models"] is not JsonArray models || models.Count != (tool == "models.status" ? 1 : 6))
        {
            throw new InvalidDataException();
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var items = new JsonArray();
        foreach (var model in models)
        {
            var id = model?["id"]?.GetValue<string>();
            if (id is not ("tiny" or "ssd" or "landmark" or "recognition" or "privacy" or "clip") || !seen.Add(id))
            {
                throw new InvalidDataException();
            }
            var row = new JsonObject { ["id"] = id };
            if (tool == "models.status")
            {
                if (input["model"]?.GetValue<string>() != id ||
                    model!["status"]?.GetValue<string>() is not ("invalid" or "missing" or "partial" or "verified" or "unreadable"))
                {
                    throw new InvalidDataException();
                }
                row["status"] = model["status"]!.DeepClone();
                row["installed"] = model["installed"]!.GetValue<bool>();
                row["enabled"] = model["enabled"]!.GetValue<bool>();
                row["available"] = model["available"]!.GetValue<bool>();
            }
            else if (tool == "models.capabilities")
            {
                row["available"] = model!["available"]!.GetValue<bool>();
                if (model["capabilities"] is not JsonArray { Count: > 0 and <= 2 } capabilities ||
                    capabilities.Any(x => x?.GetValue<string>() is not
                        ("face.detect" or "face.landmarks" or "face.embedding" or "privacy.nudity" or "image.search" or "image.classify")))
                {
                    throw new InvalidDataException();
                }
                row["capabilities"] = capabilities.DeepClone();
            }
            else if (tool != "models.list")
            {
                throw new InvalidDataException();
            }
            items.Add((JsonNode)row);
        }
        return new JsonObject { ["models"] = items }.ToJsonString();
    }
}
