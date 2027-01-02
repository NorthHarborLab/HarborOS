using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 注册仅面向已验证前台账号的历史重演和选择复盘
/// </summary>
internal static class MindCompanionEndpoints
{
    /// <summary>
    /// 为历史页提供按项目读取与受版本保护的动作接口
    /// </summary>
    /// <param name="app">已启用网关身份检查的宿主</param>
    /// <param name="store">私库和权限水位</param>
    /// <param name="cortex">共用的主脑服务, 离线重演不调用外部模型</param>
    internal static void Map(WebApplication app, MindStore store, MindCortexService cortex)
    {
        app.MapGet("/companion", async (HttpContext ctx, CancellationToken ct) =>
        {
            var project = MindCortexService.NormalizeProject(ctx.Request.Query["projectId"]);
            var state = await store.CompanionAsync(ctx.GetMistyBerryCaller().AccountId, project,
                MindLocalizer.PrefersEnglish(ctx), null, ct);
            return Results.Json(state, MindJsonContext.Default.JsonObject);
        });
        app.MapPost("/companion", async (HttpContext ctx, JsonObject body, CancellationToken ct) =>
        {
            var project = MindCortexService.NormalizeProject(body["projectId"]?.ToString());
            var state = await store.CompanionAsync(ctx.GetMistyBerryCaller().AccountId, project,
                MindLocalizer.PrefersEnglish(ctx), body, ct);
            return Results.Json(state, MindJsonContext.Default.JsonObject);
        });
    }
}
