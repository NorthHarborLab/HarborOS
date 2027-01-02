using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 隔离 Docker 与内核的外部依赖, 会话管理器统一执行授权校验和审计
/// </summary>
internal interface ISelkiesRuntime
{
    /// <summary>
    /// 获取当前本地镜像和随包策略的完整规格
    /// </summary>
    /// <param name="scoped">当前请求的 SDK 客户端</param>
    /// <param name="ct">查询取消信号</param>
    /// <returns>等待批准或核对的规格</returns>
    Task<SelkiesContainer.Template> ResolveAsync(IMistyBerryKernelSdkClient scoped, CancellationToken ct);

    /// <summary>
    /// 仅在前台确认后执行签名包中的构建和自检
    /// </summary>
    /// <param name="scoped">当前已提权请求的内核客户端</param>
    /// <param name="ct">前台请求取消信号</param>
    /// <returns>通过自检的本机镜像编号</returns>
    Task<string> BuildAsync(IMistyBerryKernelSdkClient scoped, CancellationToken ct);

    /// <summary>
    /// 仅在授权匹配后实例化当前会话
    /// </summary>
    /// <param name="container">仅管理单个会话的容器资源</param>
    /// <param name="template">已复核的固定规格</param>
    /// <param name="bridge">内核准备的桥接目录</param>
    /// <param name="width">屏幕宽度</param>
    /// <param name="height">屏幕高度</param>
    /// <param name="ct">启动取消信号</param>
    /// <returns>容器启动任务</returns>
    Task StartAsync(SelkiesContainer container, SelkiesContainer.Template template,
        string bridge, int width, int height, CancellationToken ct);
}

/// <summary>
/// 将固定规格交给内核代理, 回环开发模式只允许预览配置且摘要与真实镜像隔离
/// </summary>
/// <param name="sandbox">由宿主构造的隔离环境</param>
internal sealed class SelkiesRuntime(ISandboxUnitClient sandbox) : ISelkiesRuntime
{
    /// <summary>
    /// 在真实宿主上读取本地镜像的不可变编号
    /// </summary>
    /// <param name="scoped">绑定当前追踪标识的客户端</param>
    /// <param name="ct">查询取消信号</param>
    /// <returns>可供校验的启动规格</returns>
    public Task<SelkiesContainer.Template> ResolveAsync(IMistyBerryKernelSdkClient scoped, CancellationToken ct) =>
        sandbox.IsRealKernelSandbox
            ? SelkiesContainer.ResolveAsync(scoped.ProxyDockerAsync, ct)
            : Task.FromResult(new SelkiesContainer.Template("preview", "[]"));

    /// <summary>
    /// 使用受控 Docker 代理执行构建, 拒绝从回环开发环境调用真实引擎
    /// </summary>
    /// <param name="scoped">已绑定追踪标识的客户端</param>
    /// <param name="ct">操作取消信号</param>
    /// <returns>通过验收的本机镜像编号</returns>
    public Task<string> BuildAsync(IMistyBerryKernelSdkClient scoped, CancellationToken ct) =>
        sandbox.IsRealKernelSandbox
            ? new SelkiesImageBuilder(scoped.ProxyDockerAsync, scoped.OpenDockerStreamAsync).BuildAsync(ct)
            : throw SelkiesContainer.Unavailable();

    /// <summary>
    /// 拒绝在模拟桥接目录中创建实际容器
    /// </summary>
    /// <param name="container">会话资源</param>
    /// <param name="template">已核准的启动规格</param>
    /// <param name="bridge">会话桥接目录</param>
    /// <param name="width">屏幕宽度</param>
    /// <param name="height">屏幕高度</param>
    /// <param name="ct">启动取消信号</param>
    /// <returns>完成受限启动的任务</returns>
    public Task StartAsync(SelkiesContainer container, SelkiesContainer.Template template,
        string bridge, int width, int height, CancellationToken ct) =>
        sandbox.IsRealKernelSandbox
            ? container.StartAsync(template, bridge, width, height, ct)
            : throw SelkiesContainer.Unavailable();
}
