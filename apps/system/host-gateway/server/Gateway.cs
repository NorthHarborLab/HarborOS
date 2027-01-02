using System.ComponentModel;
using System.Diagnostics;
using MistyBerry.AppSdk;

namespace MistyBerry.Gateway.Server;

/// <summary>
/// 管理引擎状态, 上游探测和配置发布
/// </summary>
/// <param name="store">私有数据库</param>
/// <param name="sdk">系统能力客户端</param>
/// <param name="http">专用探测客户端</param>
/// <param name="directory">配置目录</param>
/// <param name="tlsFolder">证书目录</param>
internal sealed class Gateway(GatewayStore store, IMistyBerryKernelSdkClient sdk, HttpClient http, string directory, string tlsFolder)
{
    /// <summary>
    /// 防止并行发布覆盖已验证的配置
    /// </summary>
    private readonly SemaphoreSlim applyLock = new(1, 1);

    /// <summary>
    /// 仅在预定义系统目录内查找命令
    /// </summary>
    /// <param name="engine">程序名称</param>
    /// <returns>可执行程序路径</returns>
    private static string? Binary(string engine) =>
        new[] { "/usr/bin", "/usr/sbin", "/usr/local/bin", "/usr/local/sbin" }
            .Select(dir => Path.Combine(dir, engine)).FirstOrDefault(File.Exists);

    /// <summary>
    /// 以独立参数执行只读状态查询并限制等待时间
    /// </summary>
    /// <param name="path">程序路径</param>
    /// <param name="args">只读参数</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>成功时的标准输出或错误流</returns>
    private static async Task<string?> InspectAsync(string? path, string[] args, CancellationToken ct)
    {
        if (path == null)
        {
            return null;
        }
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.Environment.Clear();
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            using (var proc = new Process { StartInfo = start })
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    proc.Start();
                    var output = proc.StandardOutput.ReadToEndAsync(timeout.Token);
                    var error = proc.StandardError.ReadToEndAsync(timeout.Token);
                    await proc.WaitForExitAsync(timeout.Token);
                    var value = ((await output) + (await error)).Trim();
                    return proc.ExitCode == 0 ? value : null;
                }
                catch (OperationCanceledException)
                {
                    proc.Kill();
                    ct.ThrowIfCancellationRequested();
                    return null;
                }
                catch (Exception ex) when (ex is Win32Exception or IOException)
                {
                    return null;
                }
            }
        }
    }

    /// <summary>
    /// 汇总站点, 服务状态与授权密钥元数据
    /// </summary>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>桌面网关总览</returns>
    internal async Task<Overview> OverviewAsync(CancellationToken ct)
    {
        var caddy = Binary("caddy");
        var nginx = Binary("nginx");
        var ctl = Binary("systemctl");
        var cv = InspectAsync(caddy, ["version"], ct);
        var nv = InspectAsync(nginx, ["-v"], ct);
        var ca = InspectAsync(caddy == null ? null : ctl, ["is-active", "caddy"], ct);
        var na = InspectAsync(nginx == null ? null : ctl, ["is-active", "nginx"], ct);
        SecretOption[] secrets = [];
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                var data = await sdk.ListSecretsAsync(timeout.Token);
                secrets = data.Items.Select(item => new SecretOption(item.SecretKey,
                    string.IsNullOrEmpty(item.Name) ? item.SecretKey : item.Name, item.SecretKey)).ToArray();
            }
            catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
            }
        }
        var caddyActive = await ca == "active";
        var nginxActive = await na == "active";
        return new Overview(File.Exists("/run/mistyberry/host-agent.sock"), true, $".NET {Environment.Version} Kestrel",
            false, [], caddy != null, await cv, caddyActive, nginx != null, await nv, nginxActive,
            nginxActive ? "nginx" : caddyActive ? "caddy" : "builtin", true, store.Sites(), store.Certificates(), secrets);
    }

    /// <summary>
    /// 读取源站响应头, 不转发凭据或追随重定向
    /// </summary>
    /// <param name="site">探测站点</param>
    /// <param name="ct">请求取消令牌</param>
    /// <param name="url">可选的额外源站</param>
    /// <returns>健康状态与延迟</returns>
    internal async Task<ProbeResult> ProbeAsync(Site site, CancellationToken ct, string? url = null)
    {
        var timer = Stopwatch.StartNew();
        var status = 0;
        try
        {
            using (var response = await http.GetAsync(url ?? site.UpstreamUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                status = (int)response.StatusCode;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
        }
        var ms = timer.ElapsedMilliseconds;
        var result = new ProbeResult(site.Id, status is >= 200 and < 500, status, ms,
            status == 0 ? "unreachable" : $"HTTP {status} ({ms} ms)");
        if (url == null || url == site.UpstreamUrl)
        {
            store.RecordHealth(site, result);
        }
        return result;
    }

    /// <summary>
    /// 渲染启用站点的配置
    /// </summary>
    /// <param name="engine">目标引擎</param>
    /// <returns>配置预览</returns>
    internal Preview Render(string engine) => ConfigRenderer.Render(engine,
        store.Sites().Where(s => s.Enabled).ToArray(), store.Certificates(), tlsFolder);

    /// <summary>
    /// 校验提权并探测当前配置的全部上游
    /// </summary>
    /// <param name="engine">引擎名称</param>
    /// <param name="caller">已核验的会话身份</param>
    /// <param name="english">是否使用英文消息</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>真实的发布与重载状态</returns>
    internal async Task<ApplyResult> ApplyAsync(string engine, MistyBerryCallerIdentity caller, bool english, CancellationToken ct)
    {
        ConfigRenderer.Engine(engine);
        if (engine != "builtin" && !caller.SudoActive)
        {
            await AuditAsync(engine, caller.AccountId, "denied");
            throw new GatewayError(403, "sudo_elevation_required", "请先完成短时提权", "Sudo elevation required");
        }
        await applyLock.WaitAsync(ct);
        var outcome = "failed";
        try
        {
            var sites = store.Sites().Where(s => s.Enabled).ToArray();
            var preview = ConfigRenderer.Render(engine, sites, store.Certificates(), tlsFolder);
            var probes = sites.SelectMany(s => s.ExtraUpstreams!.Prepend(s.UpstreamUrl)
                .Concat(s.Routes!.SelectMany(r => r.Upstreams)).Distinct().Select(url => (Site: s, Url: url))).ToArray();
            var healthy = 0;
            await Parallel.ForEachAsync(probes, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct },
                async (target, token) =>
                {
                    if ((await ProbeAsync(target.Site, token, target.Url)).Healthy)
                    {
                        Interlocked.Increment(ref healthy);
                    }
                });
            var summary = english ? $"Healthy upstreams {healthy}/{probes.Length}" : $"可达上游 {healthy}/{probes.Length}";
            if (engine == "builtin")
            {
                outcome = "probe_only";
                return new ApplyResult(engine, false, false, summary + (english
                    ? ". Probe only, no built-in proxy listener is running" : ", 仅完成探测, 内置代理未监听"));
            }
            var binary = Binary(engine);
            if (binary == null)
            {
                return new ApplyResult(engine, false, false, summary + (english ? ". Engine is not installed" : ", 引擎未安装"));
            }
            if (preview != Render(engine))
            {
                throw GatewayError.Conflict();
            }
            var result = await ReloadAsync(preview, binary, english, ct);
            outcome = result.Reloaded ? "success" : "failed";
            return result with { Message = summary + "\n" + result.Message };
        }
        finally
        {
            applyLock.Release();
            await AuditAsync(engine, caller.AccountId, outcome);
        }
    }

    /// <summary>
    /// 通过内核执行限定的配置验证或服务重载
    /// </summary>
    /// <param name="binary">已发现的程序</param>
    /// <param name="args">固定命令参数</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>命令是否执行成功</returns>
    private async Task<bool> ExecuteAsync(string binary, string[] args, CancellationToken ct)
    {
        var result = await sdk.ExecHostCommandAsync(new MistyBerrySdkHostExecRequest(binary, args,
            TimeoutSeconds: 10, RunAsCallerUid: false), ct);
        return result is { ExitCode: 0, TimedOut: false };
    }

    /// <summary>
    /// 在私有目录验证配置并重载, 失败时还原之前的文件
    /// </summary>
    /// <param name="preview">配置快照</param>
    /// <param name="binary">引擎路径</param>
    /// <param name="english">是否返回英文消息</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>外部引擎执行结果</returns>
    private async Task<ApplyResult> ReloadAsync(Preview preview, string binary, bool english, CancellationToken ct)
    {
        var engine = preview.Engine;
        var caddy = engine == "caddy";
        var path = Path.Combine(directory, preview.ConfigFileTarget);
        var candidate = path + "." + Guid.NewGuid().ToString("N");
        var original = File.Exists(path) ? await File.ReadAllBytesAsync(path, ct) : null;
        var replaced = false;
        var reloaded = false;
        try
        {
            await File.WriteAllTextAsync(candidate, preview.Content, ct);
            if (!await ExecuteAsync(binary, caddy ? ["validate", "--adapter", "caddyfile", "--config", candidate]
                : ["-t", "-c", candidate], ct))
            {
                return new ApplyResult(engine, false, false, english ? "Configuration validation failed" : "配置校验失败");
            }
            if (!caddy && File.ResolveLinkTarget("/etc/nginx/nginx.conf", false)?.FullName != path)
            {
                return new ApplyResult(engine, false, false, english
                    ? $"Validated. Nginx must use {path} as its configuration before reload"
                    : $"校验通过, 请先将 Nginx 主配置链接到 {path}");
            }
            File.Move(candidate, path, true);
            replaced = true;
            reloaded = await ExecuteAsync(binary, caddy ? ["reload", "--adapter", "caddyfile", "--config", path]
                : ["-s", "reload", "-c", path], ct);
            return new ApplyResult(engine, reloaded, reloaded, reloaded
                ? (english ? "Configuration reloaded" : "配置已重载")
                : (english ? "Reload failed" : "重载失败"));
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or IOException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return new ApplyResult(engine, false, false, english ? "Host operation failed" : "宿主机操作失败");
        }
        finally
        {
            File.Delete(candidate);
            if (replaced && !reloaded)
            {
                if (original == null)
                {
                    File.Delete(path);
                }
                else
                {
                    File.WriteAllBytes(path, original);
                }
            }
        }
    }

    /// <summary>
    /// 限时提交审计, 审计不可用时保留原操作结果
    /// </summary>
    /// <param name="engine">目标引擎</param>
    /// <param name="account">操作账号</param>
    /// <param name="outcome">操作结果</param>
    /// <returns>审计提交任务</returns>
    private async Task AuditAsync(string engine, long account, string outcome)
    {
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
        {
            try
            {
                await sdk.WriteAuditAsync(new MistyBerrySdkAuditWriteRequest("gateway", "gateway.apply", engine,
                    outcome, $"account={account}"), timeout.Token);
            }
            catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or OperationCanceledException)
            {
                return;
            }
        }
    }
}
