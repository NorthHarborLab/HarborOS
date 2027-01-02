using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 使用当前账号的前台提权请求准备本机镜像, 不长时间阻塞其他会话
/// </summary>
internal sealed partial class BrowserSessionManager
{
    /// <summary>
    /// 当前唯一构建请求的账号, 零为空闲, 负值表示构建期间用户已另行保存设置
    /// </summary>
    private long _buildingAccount;

    /// <summary>
    /// 区分允许构建的镜像缺失与访问受拒或宿主故障
    /// </summary>
    /// <param name="caller">当前前台身份</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>可用于决定授权或构建的状态</returns>
    internal async Task<DesktopImageState> ImageStateAsync(MistyBerryCallerIdentity caller, CancellationToken ct)
    {
        try
        {
            await _selkies.ResolveAsync(_sdk.WithCallerTrace(caller.TraceId), ct);
            return new(SelkiesContainer.Image, true);
        }
        catch (BrowserApiException error) when (error.ErrorCode == "selkies_image_missing")
        {
            return new(SelkiesContainer.Image, false);
        }
    }

    /// <summary>
    /// 用独立的临时容器检查本机镜像, 与正式会话及账号配置隔离
    /// </summary>
    /// <param name="caller">已验证的桌面请求身份</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>临时镜像的渲染能力摘要</returns>
    internal async Task<DesktopProbe> ProbeImageAsync(MistyBerryCallerIdentity caller, CancellationToken ct)
    {
        if (!caller.SudoActive)
        {
            throw new BrowserApiException(403, "sudo_elevation_required",
                "容器自检需要短时提权", "Temporary elevation is required for the desktop check");
        }
        if (Interlocked.CompareExchange(ref _buildingAccount, -1, 0) != 0)
        {
            throw new BrowserApiException(409, "selkies_build_busy", "镜像构建或自检进行中", "An image build or check is running");
        }
        try
        {
            var scoped = _sdk.WithCallerTrace(caller.TraceId);
            var template = await _selkies.ResolveAsync(scoped, ct);
            if (!_sandboxClient.IsRealKernelSandbox)
            {
                throw SelkiesContainer.Unavailable();
            }
            await scoped.WriteAuditAsync(new("host.docker", "browser.check", SelkiesContainer.Image), ct);
            var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "selkies-check.sh"), ct);
            var builder = new SelkiesImageBuilder(scoped.ProxyDockerAsync, scoped.OpenDockerStreamAsync);
            return await builder.CheckAsync(template.ImageId, script, ct, report: true) ?? throw SelkiesContainer.Unavailable();
        }
        catch (Exception error) when (!ct.IsCancellationRequested && error is
            IOException or HttpRequestException or MistyBerrySdkException or JsonException or OperationCanceledException)
        {
            throw new BrowserApiException(503, "selkies_check_failed", "无法完成镜像自检，请检查 Docker 服务和镜像",
                "The image check could not finish. Check Docker and the local image");
        }
        finally
        {
            Interlocked.Exchange(ref _buildingAccount, 0);
        }
    }

    /// <summary>
    /// 用户确认后检查固定标签, 仅在缺失时构建并校验, 授权时再次比较镜像编号
    /// </summary>
    /// <param name="caller">内核校验的当前前台用户</param>
    /// <param name="begin">启动长请求响应的回调</param>
    /// <param name="options">构建后拟授权的可选桌面配置</param>
    /// <param name="ct">用户断开信号</param>
    /// <returns>已准备并完成账号授权的引擎设置</returns>
    internal async Task<EnginePreference> BuildImageAsync(MistyBerryCallerIdentity caller, Func<Task> begin, DesktopOptions? options, CancellationToken ct)
    {
        if (!caller.SudoActive)
        {
            throw new BrowserApiException(403, "sudo_elevation_required",
                "构建容器镜像需要短时提权", "Temporary elevation is required to build a container image");
        }
        options?.Validate();
        if (Interlocked.CompareExchange(ref _buildingAccount, caller.AccountId, 0) != 0)
        {
            throw new BrowserApiException(409, "selkies_build_busy",
                "已有镜像构建正在进行，请稍后重新检查", "An image build is already in progress. Check again later");
        }
        try
        {
            var state = await ImageStateAsync(caller, ct);
            if (state.Ready)
            {
                throw new BrowserApiException(409, "selkies_image_exists",
                    "镜像已存在，请直接授权 Docker + Selkies", "Image already exists. Authorize Docker + Selkies");
            }
            var scoped = _sdk.WithCallerTrace(caller.TraceId);
            await scoped.WriteAuditAsync(new("host.docker", "browser.build.request", state.Image), ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));
            string image;
            try
            {
                await begin();
                image = await _selkies.BuildAsync(scoped, timeout.Token);
            }
            catch
            {
                await scoped.WriteAuditAsync(new("host.docker", "browser.build", state.Image, "failed"), CancellationToken.None);
                throw;
            }
            await scoped.WriteAuditAsync(new("host.docker", "browser.build", state.Image, Detail: image), ct);
            return await ConfigureEngineAsync(caller, new("selkies", options), ct, image);
        }
        catch (Exception error) when (!ct.IsCancellationRequested && error is
            IOException or HttpRequestException or MistyBerrySdkException or JsonException or OperationCanceledException)
        {
            throw SelkiesImageBuilder.Failed();
        }
        finally
        {
            Interlocked.Exchange(ref _buildingAccount, 0);
        }
    }
}
