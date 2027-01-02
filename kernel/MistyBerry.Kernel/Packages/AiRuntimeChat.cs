using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 仅转发对话协议正文, 将上游地址, 模型和预算固定到已批准的路由
/// </summary>
public sealed partial class AppProcessSupervisor
{
    /// <summary>
    /// 为 SDK 和系统调试界面提供相同的运行时对话处理
    /// </summary>
    /// <param name="input">应用提供的对话输入</param>
    /// <param name="policy">受信的上游参数</param>
    /// <param name="send">绑定目标与身份的单次派发</param>
    /// <param name="emit">可选的流式输出回调</param>
    /// <param name="ct">取消信号</param>
    /// <param name="requireUsage">调试请求要求上游提供完整用量</param>
    /// <returns>回复, 用量, 工具, 完成原因及是否已流式输出</returns>
    internal async Task<(string, UpstreamUsage, IReadOnlyList<MistyBerrySdkAiToolCall>?, string?, bool)> ChatRuntimeAsync(
        MistyBerrySdkAiChatRequest input, JsonObject policy, Func<JsonObject, Task<HttpResponseMessage>> send,
        Func<string, Task>? emit, CancellationToken ct, bool requireUsage = false)
    {
        var events = false;
        var command = new JsonObject
        {
            ["operation"] = "chat",
            ["request"] = JsonSerializer.SerializeToNode(input, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiChatRequest)
        };
        var result = await InvokeRuntimeAsync(command, async channel =>
        {
            var payload = (await channel.ReadAsync(ct))["post"]?.AsObject() ?? throw new InvalidDataException();
            policy["messages"] = payload["messages"]?.AsArray().DeepClone() ?? throw new InvalidDataException();
            if (payload["tools"] is JsonArray tools)
            {
                policy["tools"] = tools.DeepClone();
            }
            using var response = await send(policy);
            response.EnsureSuccessStatusCode();
            events = response.Content.Headers.ContentType?.MediaType == "text/event-stream";
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
            while (true)
            {
                var data = events ? await reader.ReadLineAsync(ct) : await reader.ReadToEndAsync(ct);
                await channel.SendAsync(new JsonObject { ["events"] = events, ["data"] = data }, ct);
                var frame = await channel.ReadAsync(ct);
                if (frame["result"] is JsonObject reply)
                {
                    return reply;
                }
                if (!events || data is null || frame["next"] is null)
                {
                    throw new InvalidDataException();
                }
                if (emit is not null && frame["delta"] is JsonValue delta)
                {
                    await emit(delta.ToString());
                }
            }
        }, ct);
        var prompt = result["promptTokens"]?.GetValue<int>();
        var completion = result["completionTokens"]?.GetValue<int>();
        if ((requireUsage && (prompt is null || completion is null)) || prompt < 0 || completion < 0)
        {
            throw new InvalidDataException();
        }
        var calls = result["calls"]?.AsArray() ?? throw new InvalidDataException();
        return (result["text"]!.ToString(), new UpstreamUsage(prompt ?? 0, completion ?? 0),
            calls.Count == 0 ? null : calls.Select(call => new MistyBerrySdkAiToolCall(
                call!["id"]!.ToString(), call["name"]!.ToString(), call["arguments"]!.ToString())).ToArray(),
            result["reason"]?.ToString(), events && emit is not null);
    }
}
