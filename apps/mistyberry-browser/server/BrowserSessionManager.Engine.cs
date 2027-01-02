using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 对同一账号的配置与普通会话启动执行同一套授权规则
/// </summary>
internal sealed partial class BrowserSessionManager
{
    /// <summary>
    /// 仅接受前台配置请求, 授权与撤销和启动互斥, 不持久化提权凭据
    /// </summary>
    /// <param name="caller">内核校验的前台身份</param>
    /// <param name="preference">引擎选择及可选的桌面规格</param>
    /// <param name="ct">配置取消信号</param>
    /// <param name="expected">刚通过验收的镜像编号, 直接授权已有镜像时为空</param>
    /// <returns>已保存的引擎选择</returns>
    public async Task<EnginePreference> ConfigureEngineAsync(
        MistyBerryCallerIdentity caller, EnginePreference preference, CancellationToken ct, string? expected = null)
    {
        if (preference.Engine is not ("native" or "selkies"))
        {
            throw new BrowserApiException(400, "invalid_engine", "不支持的浏览器引擎", "Unsupported browser engine");
        }
        var enable = preference.Engine == "selkies";
        if (enable && !caller.SudoActive)
        {
            throw new BrowserApiException(403, "sudo_elevation_required",
                "授权当前账号使用容器桌面需要短时提权", "Temporary elevation is required to authorize container desktops");
        }

        await _lifecycle.WaitAsync(ct);
        try
        {
            var scoped = _sdk.WithCallerTrace(caller.TraceId);
            if (expected is not null && Interlocked.Read(ref _buildingAccount) != caller.AccountId)
            {
                throw new BrowserApiException(409, "selkies_preference_changed",
                    "构建期间已更改引擎设置，保留最新选择", "Engine settings changed during the build. Your latest choice was kept");
            }
            var options = enable
                ? (preference.Desktop ?? (await _store.GetEngineAsync(caller.AccountId, ct)).Desktop ?? new DesktopOptions()).Validate()
                : null;
            var template = options is null ? null : (await _selkies.ResolveAsync(scoped, ct)).Configure(options);
            if (expected is not null && template?.Matches(expected) != true)
            {
                throw new BrowserApiException(409, "selkies_image_changed",
                    "镜像在验收后已变更，请重新检查", "Image changed after verification. Check again");
            }
            var spec = template?.Fingerprint(caller.AccountId);
            var action = enable ? "browser.authorize" : "browser.revoke";
            await scoped.WriteAuditAsync(new("host.docker", action, $"account:{caller.AccountId}",
                Detail: spec ?? "native"), ct);
            await _store.SetEngineAsync(caller.AccountId, spec, options, ct);
            if (expected is null)
            {
                Interlocked.CompareExchange(ref _buildingAccount, -1, caller.AccountId);
            }
            return new EnginePreference(preference.Engine, options);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 在生命周期锁内为桌面或主脑新会话复核配置, 拒绝无授权或规格已改变的容器
    /// </summary>
    /// <param name="account">已验证的会话仓所有者</param>
    /// <param name="scoped">绑定本次请求的内核客户端</param>
    /// <param name="ct">查询取消信号</param>
    /// <returns>当前获批的规格, 选择系统沙箱时为空</returns>
    private async Task<SelkiesContainer.Template?> ApprovedTemplateAsync(
        long account, IMistyBerryKernelSdkClient scoped, CancellationToken ct)
    {
        var setting = await _store.GetEngineAsync(account, ct);
        if (setting.Engine == "native")
        {
            return null;
        }
        var template = (await _selkies.ResolveAsync(scoped, ct)).Configure(setting.Desktop ?? new DesktopOptions());
        if (setting.ApprovedSpec != template.Fingerprint(account))
        {
            await scoped.WriteAuditAsync(new("host.docker", "browser.start", $"account:{account}", "denied"), ct);
            throw new BrowserApiException(409, "selkies_approval_required",
                "请在会话仓与代理中重新授权 Docker + Selkies",
                "Reauthorize Docker + Selkies in Profiles & Proxy");
        }
        return template;
    }
}
