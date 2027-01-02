using System.Runtime.CompilerServices;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 统一模型流结束判定和工具状态, 仅持久化可展示字段
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 每个模型往返必须收到成功结束帧, 断流与错误不能作为成功历史
    /// </summary>
    /// <param name="session">运行中的会话</param>
    /// <param name="request">已通过校验的逻辑模型请求</param>
    /// <param name="token">取消信号</param>
    /// <returns>按原顺序转发的模型块</returns>
    private async IAsyncEnumerable<MistyBerrySdkAiStreamChunk> ModelStream(JsonObject session, MistyBerrySdkAiChatRequest request,
        [EnumeratorCancellation] CancellationToken token)
    {
        await foreach (var chunk in sdk.StreamChatCompletionAsync(request, token))
        {
            if (chunk.FinishReason is "error" or "length" or "content_filter")
            {
                throw new InvalidOperationException("model_incomplete");
            }
            yield return chunk;
            if (chunk.Done)
            {
                if (chunk.PromptTokens is not null || chunk.CompletionTokens is not null)
                {
                    db.Atomic(() => db.Append(Get("session", session.Need("id")), "tool",
                        $"{chunk.PromptTokens} → {chunk.CompletionTokens}", "Tokens", new JsonObject
                        {
                            ["type"] = "usage_update",
                            ["total"] = new JsonObject { ["inputTokens"] = chunk.PromptTokens, ["outputTokens"] = chunk.CompletionTokens }
                        }));
                }
                yield break;
            }
        }
        throw new InvalidOperationException("model_stream_incomplete");
    }

    /// <summary>
    /// 通过调用编号关联工具的开始和完成, 不记录原始参数和文件内容
    /// </summary>
    /// <param name="session">所属会话</param>
    /// <param name="call">工具调用</param>
    /// <param name="state">工具状态</param>
    /// <param name="detail">允许展示的信息</param>
    private void ToolState(JsonObject session, MistyBerrySdkAiToolCall call, string state, string detail) =>
        db.Atomic(() => db.Append(Get("session", session.Need("id")), "tool", detail, call.Name,
            new JsonObject { ["type"] = "function", ["status"] = state, ["toolCallId"] = call.Id }));
}
