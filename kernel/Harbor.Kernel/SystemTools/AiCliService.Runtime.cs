using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Harbor.AppSdk;

namespace Harbor.Kernel.SystemTools;

/// <summary>
/// 在内核已授权的单次执行范围内转发编程引擎输入输出
/// </summary>
public sealed partial class AiCliService
{
    /// <summary>
    /// 控制请求必须与已授权流的完整身份和目录匹配
    /// </summary>
    /// <param name="App">调用应用标识</param>
    /// <param name="Owner">在途账号编号</param>
    /// <param name="Workspace">登记的共享工作区</param>
    /// <param name="Root">已解析的绝对路径</param>
    /// <param name="Id">随机轮次编号</param>
    internal sealed record ControlKey(string App, long Owner, string Workspace, string Root, string Id);

    /// <summary>
    /// 由内核生成不能跨账号, 应用或目录复用的轮次键
    /// </summary>
    /// <param name="key">完整身份与轮次</param>
    /// <returns>不暴露账号的绑定摘要</returns>
    private static string ControlBinding(ControlKey key) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            new JsonArray(key.App, key.Owner, key.Workspace, key.Root, key.Id).ToJsonString())));

    /// <summary>
    /// 对仍在运行的同一工作区轮次执行控制, 授权撤销后只能停止或拒绝
    /// </summary>
    /// <param name="key">已校验的绑定键</param>
    /// <param name="request">操作参数</param>
    /// <param name="canWrite">当前仍持有工作区写能力</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>控制确认任务</returns>
    internal Task ControlAsync(ControlKey key, HarborSdkCodexRequest request, bool canWrite, CancellationToken ct)
    {
        return _supervisor.InvokeRuntimeAsync(new JsonObject
        {
            ["operation"] = "control", ["key"] = ControlBinding(key), ["canWrite"] = canWrite,
            ["request"] = JsonSerializer.SerializeToNode(request, HarborAppSdkJsonContext.Default.HarborSdkCodexRequest)
        }, null, ct);
    }

    /// <summary>
    /// 只执行目录白名单方法, 校验线程所属目录后才允许分叉或归档
    /// </summary>
    /// <param name="prepared">已通过可用性检查的 CLI</param>
    /// <param name="root">由内核解析的工作区</param>
    /// <param name="input">受限的目录操作</param>
    /// <param name="ct">前台请求超时或取消</param>
    /// <returns>受限的历史或工具结果</returns>
    internal Task<JsonObject> CodexCatalogAsync(AiCliTurnPreparation prepared, string root, HarborSdkCodexRequest input, CancellationToken ct)
    {
        return RpcAsync(new JsonObject
        {
            ["operation"] = "catalog", ["cwd"] = root,
            ["request"] = JsonSerializer.SerializeToNode(input, HarborAppSdkJsonContext.Default.HarborSdkCodexRequest)
        }, prepared.Actor!, prepared.ExecutablePath!, ["app-server", "--stdio"], root, ct);
    }

    /// <summary>
    /// 仅转发中间事件, 终态必须由内核在记账后产生
    /// </summary>
    /// <param name="frame">运行时事件帧</param>
    /// <param name="emit">前台事件接收者</param>
    /// <param name="ct">取消信号</param>
    /// <returns>事件发送任务</returns>
    private static Task ForwardEventAsync(JsonObject frame, Func<HarborSdkAiCliTurnEvent, CancellationToken, Task>? emit, CancellationToken ct)
    {
        if (emit is null || frame["event"].Deserialize(HarborAppSdkJsonContext.Default.HarborSdkAiCliTurnEvent) is not { Done: false } item ||
            item.Kind == "done")
        {
            throw new InvalidDataException();
        }
        return emit(item, ct);
    }

    /// <summary>
    /// 将引擎请求绑定到唯一的子进程, 断线即释放进程
    /// </summary>
    /// <param name="command">受限的运行时输入</param>
    /// <param name="actor">执行身份</param>
    /// <param name="executable">经内核核验的绝对路径</param>
    /// <param name="args">由内核限定的启动参数</param>
    /// <param name="cwd">受信执行目录</param>
    /// <param name="emit">流式事件回调</param>
    /// <param name="ct">取消信号</param>
    /// <param name="dispatch">实际派发前的预算登记</param>
    /// <returns>本次执行的结果</returns>
    private Task<JsonObject> RpcAsync(JsonObject command, AiCliActor actor, string executable, string[] args, string cwd,
        CancellationToken ct, Func<HarborSdkAiCliTurnEvent, CancellationToken, Task>? emit = null, Func<Task>? dispatch = null)
    {
        return _supervisor.InvokeRuntimeAsync(command, async channel =>
        {
            if (dispatch is not null)
            {
                await dispatch();
            }
            await using var rpc = await AiCliRpcClient.StartAsync(_options.HostAgentSocketPath, actor, executable, args, cwd,
                (frame, token) => channel.SendAsync(new JsonObject { ["rpc"] = JsonNode.Parse(frame.GetRawText()) }, token), ct);
            var exited = false;
            while (true)
            {
                var reading = channel.ReadAsync(ct);
                if (!exited && await Task.WhenAny(reading, rpc.Completion) == rpc.Completion)
                {
                    exited = true;
                    await channel.SendAsync(new JsonObject { ["exit"] = true }, ct);
                }
                var frame = await reading;
                if (frame["result"] is JsonObject result)
                {
                    return result;
                }
                if (frame["rpc"] is JsonObject outbound)
                {
                    await rpc.SendFrameAsync(writer => outbound.WriteTo(writer), ct);
                }
                else
                {
                    await ForwardEventAsync(frame, emit, ct);
                }
            }
        }, ct);
    }

    /// <summary>
    /// 使用限定的参数启动工作区进程, 逐行等待运行时消费以控制背压
    /// </summary>
    /// <param name="command">受限的运行时输入</param>
    /// <param name="actor">执行身份</param>
    /// <param name="executable">经内核核验的绝对路径</param>
    /// <param name="cwd">受信执行目录</param>
    /// <param name="emit">流式事件回调</param>
    /// <param name="ct">取消信号</param>
    /// <param name="dispatch">实际派发前的预算登记</param>
    /// <returns>本次执行的结果</returns>
    private Task<JsonObject> AgyLinesAsync(JsonObject command, AiCliActor actor, string executable, string cwd,
        Func<HarborSdkAiCliTurnEvent, CancellationToken, Task> emit, CancellationToken ct, Func<Task>? dispatch)
    {
        var externalSessionId = command["thread"]?.ToString();
        var mode = command["mode"]!.ToString();
        var model = command["model"]!.ToString();
        var effort = command["effort"]?.ToString();
        var prompt = command["prompt"]!.ToString();
        var args = new List<string> { "-p", prompt, "--output-format", "stream-json" };
        if (!string.IsNullOrWhiteSpace(externalSessionId))
        {
            args.Add("--conversation");
            args.Add(externalSessionId.Trim());
        }

        if (!string.IsNullOrWhiteSpace(mode))
        {
            args.Add("--mode");
            args.Add(mode);
        }

        if (!string.IsNullOrWhiteSpace(model) && !string.Equals(model, "default", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("--model");
            args.Add(model);
        }

        var normalizedEffort = (effort ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedEffort is "low" or "medium" or "high" or "xhigh" or "max")
        {
            args.Add("--effort");
            args.Add(normalizedEffort);
        }

        return _supervisor.InvokeRuntimeAsync(command, async channel =>
        {
            if (dispatch is not null)
            {
                await dispatch();
            }
            var (code, error) = await AiCliRpcClient.StreamLinesAsync(_options.HostAgentSocketPath, actor,
                executable, args.ToArray(), cwd, async (line, token) =>
                {
                    await channel.SendAsync(new JsonObject { ["line"] = line }, token);
                    JsonObject frame;
                    while ((frame = await channel.ReadAsync(token))["next"] is null)
                    {
                        await ForwardEventAsync(frame, emit, token);
                    }
                }, ct);
            await channel.SendAsync(new JsonObject { ["code"] = code, ["stderr"] = error }, ct);
            return await channel.ResultAsync(ct);
        }, ct);
    }
}
