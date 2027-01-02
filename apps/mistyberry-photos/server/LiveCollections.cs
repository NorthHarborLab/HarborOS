using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 在独立后台上下文中按需同步共享, 读者的请求身份无法用于修改发布者的权限或目录
/// </summary>
/// <param name="store">相册私有索引</param>
/// <param name="sdk">受认证的内核连接</param>
internal sealed class LiveCollections(PhotoStore store, MistyBerryKernelSdkClient sdk) : BackgroundService
{
    /// <summary>
    /// 收到共享列表请求后才刷新, 限制等待队列且不传递请求头或用户传入的成员
    /// </summary>
    private readonly Channel<(long Account, TaskCompletionSource Ready, CancellationToken Cancel)> pending =
        Channel.CreateBounded<(long, TaskCompletionSource, CancellationToken)>(8);

    /// <summary>
    /// 等待后台重新核验涉及当前账号的动态集合
    /// </summary>
    /// <param name="account">打开共享的在途账号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>刷新完成任务</returns>
    internal async Task RefreshAsync(long account, CancellationToken ct)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await pending.Writer.WriteAsync((account, ready, ct), ct);
        await ready.Task.WaitAsync(ct);
    }

    /// <summary>
    /// 串行处理限量的共享刷新, 未能重新计算时拒绝交付历史清单
    /// </summary>
    /// <param name="stoppingToken">应用停止信号</param>
    /// <returns>后台同步任务</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var work in pending.Reader.ReadAllAsync(stoppingToken))
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(work.Cancel, stoppingToken);
            var ct = linked.Token;
            try
            {
                using var current = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get,
                    "collections/live/" + work.Account, ct: ct);
                foreach (var rule in JsonNode.Parse(await current.Content.ReadAsStringAsync(ct))!.AsArray())
                {
                    var members = await store.LiveMembersAsync(rule!.AsObject(), ct);
                    using var body = new StringContent(members.ToJsonString(), Encoding.UTF8, "application/json");
                    using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post,
                        "collections/live/" + rule["id"], body, ct: ct);
                }
                work.Ready.TrySetResult();
            }
            catch (Exception ex)
            {
                work.Ready.TrySetException(ex);
            }
        }
    }
}
