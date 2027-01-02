using MistyBerry.AppSdk;
using System.Text.Json.Nodes;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 绑定 SDK 前台身份并复核工作区授权, 不接受来自应用的宿主路径
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 调度交互控制与受限原生目录, 拒绝委托任务及过期轮次
    /// </summary>
    /// <param name="ctx">本次在途调用</param>
    /// <param name="identity">已认证的软件包</param>
    /// <returns>控制结果或稳定错误码</returns>
    private async Task<IResult> CodexControlAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var caller = supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers);
        if (aiCli is null || caller is not { AccountId: > 0 } || ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
            !await HasCapabilityAsync(identity.AppId, "workspaces.read", ctx.RequestAborted))
        {
            return Error(ctx, 403, "capability_denied");
        }
        var input = await Input(ctx, Sdk.MistyBerrySdkCodexRequest);
        if (!SystemTools.AiCliService.IsEngine(input.Engine) ||
            input.Engine != "codex" && input.Action is not ("list" or "read" or "fork" or "interrupt" or "approve" or "decline"))
        {
            return Error(ctx, 400, "unsupported_operation");
        }
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            var ct = timeout.Token;
            try
            {
                var workspace = await ResolveWorkspaceAsync(input.WorkspaceId, ctx, identity);
                if (workspace is null)
                {
                    return Error(ctx, 404, "workspace_not_found");
                }
                var writable = await HasCapabilityAsync(identity.AppId, "workspaces.rw", ct);
                var data = new JsonObject();
                if (input.Action is "steer" or "interrupt" or "answer" or "approve" or "decline")
                {
                    var key = new SystemTools.AiCliService.ControlKey(identity.AppId, caller.AccountId, workspace.Id, workspace.RootPath, input.ControlId ?? "");
                    await aiCli.ControlAsync(key, input, writable, ct);
                }
                else if (input.Action is "list" or "archived" or "read" or "fork" or "tools" or "archive" or "unarchive")
                {
                    if ((input.Action is "fork" or "archive" or "unarchive" && !writable) ||
                        (input.Action == "tools" && !await HasCapabilityAsync(identity.AppId, "mcp.invoke", ct)))
                    {
                        return Error(ctx, 403, "capability_denied");
                    }
                    var prepared = await aiCli.PrepareTurnAsync(caller.AccountId, caller.LinuxUid, false,
                        new MistyBerrySdkAiCliTurnRequest(input.Engine, input.Action, WorkspaceId: workspace.Id), ct);
                    if (!prepared.Ok)
                    {
                        return Error(ctx, prepared.ErrorStatus, prepared.ErrorCode ?? "invalid_request");
                    }
                    data = await aiCli.CodexCatalogAsync(prepared, workspace.RootPath, input, ct);
                }
                else
                {
                    return Error(ctx, 400, "invalid_request");
                }
                return Results.Json(new MistyBerrySdkCodexResponse(data), Sdk.MistyBerrySdkCodexResponse);
            }
            catch (UnauthorizedAccessException)
            {
                return Error(ctx, 403, "workspace_forbidden");
            }
            catch (InvalidOperationException)
            {
                return Error(ctx, 409, "state_changed");
            }
            catch (ArgumentException)
            {
                return Error(ctx, 400, "invalid_request");
            }
            catch (OperationCanceledException) when (!ctx.RequestAborted.IsCancellationRequested)
            {
                return Error(ctx, 504, "timeout");
            }
        }
    }
}
