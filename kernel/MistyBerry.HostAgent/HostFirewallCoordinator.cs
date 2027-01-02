using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using MistyBerry.HostBridge;

namespace MistyBerry.HostAgent;

/// <summary>
/// 串行管理过滤表下发和防失联回滚
/// </summary>
internal sealed class HostFirewallCoordinator
{
    /// <summary>
    /// 守护进程共享的防火墙事务管理器
    /// </summary>
    public static HostFirewallCoordinator Shared { get; } = new();

    /// <summary>
    /// 串行化状态切换及系统工具调用
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// 当前规则和待确认期限
    /// </summary>
    private HostFirewallDaemonStatusPayload _status = new("managed-preview", "", null);

    /// <summary>
    /// 上次下发前的规则和对应恢复工具
    /// </summary>
    private (string? Tool, string Rules)? _snapshot;

    /// <summary>
    /// 当前回滚任务的取消源
    /// </summary>
    private CancellationTokenSource? _timer;

    /// <summary>
    /// 当前协调世界时毫秒数
    /// </summary>
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>
    /// 校验端口区间与协议组合并限制来源参数字符
    /// </summary>
    /// <param name="rule">待验证规则</param>
    /// <returns>规则是否可安全写入过滤表</returns>
    private static bool ValidFirewallRule(HostFirewallRulePayload rule)
    {
        if (rule is null || rule.Direction is not ("INPUT" or "OUTPUT") ||
            rule.Action is not ("ACCEPT" or "DROP" or "REJECT") ||
            rule.Protocol is not ("tcp" or "udp" or "icmp" or "all") ||
            rule.SourceCidr is null || rule.SourceCidr.Any(c => !char.IsAsciiHexDigit(c) && c is not ('.' or ':' or '/')) ||
            rule.PortRange is null)
        {
            return false;
        }
        if (rule.PortRange.Length == 0)
        {
            return true;
        }
        var parts = rule.PortRange.Split(':');
        return rule.Protocol is "tcp" or "udp" && parts.Length <= 2 &&
            parts.All(p => p.Length is >= 1 and <= 5 && p.All(char.IsAsciiDigit)) &&
            ushort.TryParse(parts[0], out var start) && start > 0 &&
            (parts.Length == 1 || ushort.TryParse(parts[1], out var end) && end >= start);
    }

    /// <summary>
    /// 生成优先保护管理连接的过滤表
    /// </summary>
    /// <param name="payload">策略和规则</param>
    /// <returns>可由恢复工具直接读取的文本</returns>
    private static string CompileFirewall(HostFirewallApplyPayload payload)
    {
        if (payload.DefaultInputPolicy is not ("ACCEPT" or "DROP") ||
            payload.ProtectedPorts is null || payload.ProtectedPorts.Any(p => p is < 1 or > 65535) ||
            payload.Rules is null || payload.Rules.Any(r => r is null || r.Enabled && !ValidFirewallRule(r)))
        {
            throw new HostBridgeException(400, "validation_failed", "防火墙规则无效");
        }

        var text = new StringBuilder("*filter\n:INPUT ").Append(payload.DefaultInputPolicy)
            .Append(" [0:0]\n:FORWARD ACCEPT [0:0]\n:OUTPUT ACCEPT [0:0]\n")
            .Append("-A INPUT -i lo -j ACCEPT\n")
            .Append("-A INPUT -m conntrack --ctstate RELATED,ESTABLISHED -j ACCEPT\n");
        foreach (var port in payload.ProtectedPorts.Distinct())
        {
            text.Append("-A INPUT -p tcp --dport ").Append(port).Append(" -j ACCEPT\n");
        }
        foreach (var rule in payload.Rules.Where(r => r.Enabled).OrderBy(r => r.Priority))
        {
            text.Append("-A ").Append(rule.Direction).Append(" -p ").Append(rule.Protocol);
            if (rule.SourceCidr.Length > 0)
            {
                text.Append(" -s ").Append(rule.SourceCidr);
            }
            if (rule.PortRange.Length > 0)
            {
                text.Append(" --dport ").Append(rule.PortRange);
            }
            text.Append(" -j ").Append(rule.Action).Append('\n');
        }
        return text.Append("COMMIT\n").ToString();
    }

    /// <summary>
    /// 只从系统管理目录查找固定工具
    /// </summary>
    /// <param name="name">工具名称</param>
    /// <returns>可用的绝对路径</returns>
    private static string? Tool(string name) =>
        new[] { "/usr/sbin/" + name, "/sbin/" + name }.FirstOrDefault(File.Exists);

    /// <summary>
    /// 限时保存或恢复过滤表并避免经过命令解释器
    /// </summary>
    /// <param name="tool">系统工具路径</param>
    /// <param name="rules">恢复文本, 空值表示保存</param>
    /// <returns>成功时的标准输出或失败时的空值</returns>
    private static async Task<string?> RunAsync(string tool, string? rules)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(tool, rules is null ? "-t filter" : "")
            {
                UseShellExecute = false,
                RedirectStandardInput = rules != null,
                RedirectStandardOutput = true
            }
        };
        try
        {
            HostEnvironmentSanitizer.Sanitize(process.StartInfo);
            process.Start();
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                if (rules != null)
                {
                    await process.StandardInput.WriteAsync(rules.AsMemory(), timeout.Token);
                    process.StandardInput.Close();
                }
                await process.WaitForExitAsync(timeout.Token);
                var result = await output;
                return process.ExitCode == 0 ? result : null;
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or OperationCanceledException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// 保存旧规则并启动限时确认窗口
    /// </summary>
    /// <param name="payload">下发策略</param>
    /// <returns>新规则及确认期限</returns>
    public async Task<HostFirewallDaemonStatusPayload> ApplyAsync(HostFirewallApplyPayload payload)
    {
        var rules = CompileFirewall(payload);
        await _gate.WaitAsync();
        try
        {
            if (_status.PendingConfirmation is { } pending && pending.ExpiresAtMs <= Now)
            {
                await RestoreAsync();
            }

            var restore = LinuxPeerCredentials.GetCurrentEffectiveUid() == 0 ? Tool("iptables-restore") : null;
            var saved = restore != null && Tool("iptables-save") is { } save ? await RunAsync(save, null) : null;
            if (string.IsNullOrWhiteSpace(saved))
            {
                if (_status.LiveBackend == "iptables")
                {
                    throw new HostBridgeException(502, "host_command_failed", "无法备份过滤表");
                }
                restore = null;
                saved = _status.GeneratedRuleset;
            }
            else if (restore != null && await RunAsync(restore, rules) is null)
            {
                throw new HostBridgeException(502, "host_command_failed", "无法应用过滤表");
            }

            CancelTimer();
            _snapshot = (restore, saved);
            var seconds = Math.Clamp(payload.RollbackSeconds, 5, 120);
            var change = new HostFirewallPendingPayload(Guid.NewGuid().ToString("N")[..12], Now + seconds * 1000, seconds);
            _status = new(restore == null ? "managed-preview" : "iptables", rules, change);
            _timer = new CancellationTokenSource();
            _ = ExpireAsync(change, _timer.Token);
            return _status;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 到期后在锁内复核事务标识并恢复快照
    /// </summary>
    /// <param name="change">本次变更</param>
    /// <param name="token">取消信号</param>
    /// <returns>到期处理任务</returns>
    private async Task ExpireAsync(HostFirewallPendingPayload change, CancellationToken token)
    {
        try
        {
            while (change.ExpiresAtMs - Now is var delay && delay > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(delay, 120000)), token);
            }
            await _gate.WaitAsync(token);
            try
            {
                if (_status.PendingConfirmation == change)
                {
                    await RestoreAsync();
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (HostBridgeException)
        {
            // 恢复失败已写入状态并保留快照供人工重试
        }
    }

    /// <summary>
    /// 取消旧计时任务并释放资源
    /// </summary>
    private void CancelTimer()
    {
        _timer?.Cancel();
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>
    /// 读取实时倒计时
    /// </summary>
    /// <returns>当前防火墙状态</returns>
    public HostFirewallDaemonStatusPayload GetStatus()
    {
        _gate.Wait();
        try
        {
            var backend = LinuxPeerCredentials.GetCurrentEffectiveUid() == 0 && Tool("iptables-restore") != null
                ? "iptables" : "managed-preview";
            var status = _status with { LiveBackend = backend };
            var pending = status.PendingConfirmation;
            return pending == null ? status : status with
            {
                PendingConfirmation = pending with
                {
                    RemainingSeconds = (int)Math.Max(0, (pending.ExpiresAtMs - Now + 999) / 1000)
                }
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 确认尚未超时的规则
    /// </summary>
    /// <returns>确认后的防火墙状态</returns>
    public HostFirewallDaemonStatusPayload Confirm()
    {
        _gate.Wait();
        try
        {
            if (_status.PendingConfirmation is not { } pending || pending.ExpiresAtMs <= Now)
            {
                throw new HostBridgeException(409, "firewall_no_pending_change", "无待确认变更");
            }
            CancelTimer();
            return _status = _status with { PendingConfirmation = null };
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 手动回滚最近一次下发
    /// </summary>
    /// <returns>恢复后的防火墙状态</returns>
    public async Task<HostFirewallDaemonStatusPayload> RollbackAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await RestoreAsync();
            return _status;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 在持有门锁时恢复过滤表并结束确认窗口
    /// </summary>
    /// <returns>恢复任务</returns>
    private async Task RestoreAsync()
    {
        if (_snapshot is not { } snapshot)
        {
            throw new HostBridgeException(409, "firewall_no_pending_change", "无可回滚快照");
        }
        CancelTimer();
        _status = _status with { PendingConfirmation = null };
        if (snapshot.Tool != null && await RunAsync(snapshot.Tool, snapshot.Rules) is null)
        {
            _status = _status with { LastError = "firewall_rollback_failed" };
            throw new HostBridgeException(502, "host_command_failed", "恢复过滤表失败");
        }
        _status = _status with { GeneratedRuleset = snapshot.Rules, LastError = null };
        _snapshot = null;
    }
}
