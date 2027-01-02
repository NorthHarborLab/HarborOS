using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using MistyBerry.HostBridge;
using MistyBerry.HostBridge.Firewall;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 管理防火墙配置和宿主机限时确认事务
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册防火墙读取和提权变更接口
    /// </summary>
    /// <param name="routes">路由组</param>
    /// <param name="invoke">请求处理器</param>
    internal static void MapHostFirewall(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/host/firewall", invoke(api =>
            api.WithAccess("mistyberry-fw", () => api.HostResult(() => api.FirewallState("host.firewall.status")))));
        routes.MapPost("/system/host/firewall/rules", invoke(api =>
            api.WithSudoAccess("mistyberry-fw", api.SaveFirewallRule, "firewall.rule.created")));
        routes.MapPut("/system/host/firewall/rules/{id}", invoke(api =>
            api.WithSudoAccess("mistyberry-fw", api.SaveFirewallRule, "firewall.rule.updated")));
        routes.MapDelete("/system/host/firewall/rules/{id}", invoke(api =>
            api.WithSudoAccess("mistyberry-fw", api.DeleteFirewallRule, "firewall.rule.deleted")));
        routes.MapPost("/system/host/firewall/apply", invoke(api =>
            api.WithSudoAccess("mistyberry-fw", () => api.HostResult(() => api.FirewallState("host.firewall.apply")),
                "firewall.apply")));
        routes.MapPost("/system/host/firewall/confirm", invoke(api =>
            api.WithSudoAccess("mistyberry-fw", () => api.HostResult(() => api.FirewallState("host.firewall.confirm")),
                "firewall.confirm")));
        routes.MapPost("/system/host/firewall/rollback", invoke(api =>
            api.WithSudoAccess("mistyberry-fw", () => api.HostResult(() => api.FirewallState("host.firewall.rollback")),
                "firewall.rollback")));
        routes.MapGet("/host/firewall/state", invoke(api =>
            api.WithAccess("mistyberry-fw", () => api.LiveFirewallResult(api.GetLiveFirewallState))));
        routes.MapPost("/host/firewall/preview", invoke(api =>
            api.WithAccess("mistyberry-fw", () => api.LiveFirewallResult(api.PreviewLiveFirewall))));
        routes.MapPost("/host/firewall/apply", invoke(api =>
            api.WithSudoAccess("mistyberry-fw", () => api.LiveFirewallResult(api.ApplyLiveFirewall),
                "host.firewall.apply")));
        routes.MapPost("/host/firewall/confirm", invoke(api =>
            api.WithSudoAccess("mistyberry-fw", () => api.LiveFirewallResult(api.ConfirmLiveFirewall),
                "host.firewall.confirm")));
        routes.MapPost("/host/firewall/rollback", invoke(api =>
            api.WithSudoAccess("mistyberry-fw", () => api.LiveFirewallResult(api.RollbackLiveFirewall),
                "host.firewall.rollback")));
    }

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
    /// 为规则补充中英文可读摘要
    /// </summary>
    /// <param name="rule">规则载荷</param>
    /// <param name="updated">更新时间</param>
    /// <returns>双语规则详情</returns>
    private static FirewallRuleDto DescribeFirewallRule(HostFirewallRulePayload rule, long updated)
    {
        var (zh, en) = rule.Action switch
        {
            "ACCEPT" => ("允许", "Allow"),
            "DROP" => ("丢弃", "Drop"),
            _ => ("拒绝", "Reject")
        };
        var inbound = rule.Direction == "INPUT";
        var any = rule.SourceCidr is "" or "0.0.0.0/0";
        var protocol = rule.Protocol.ToUpperInvariant();
        var port = rule.PortRange.Length == 0 ? "" : $" port {rule.PortRange}";
        var summaryZh = $"{zh}来自 {(any ? "任意来源" : rule.SourceCidr)} 的 {protocol} {rule.PortRange}".TrimEnd()
            + (inbound ? " 入站连接" : " 出站连接");
        var summaryEn = $"{en} {(inbound ? "inbound" : "outbound")} {protocol}{port} from {(any ? "anywhere" : rule.SourceCidr)}";
        return new(rule.Id, rule.Priority, rule.Direction, rule.Action, rule.Protocol, rule.PortRange,
            rule.SourceCidr, rule.Comment, rule.Enabled, summaryZh, summaryEn, updated);
    }

    /// <summary>
    /// 新建或替换一条防火墙配置
    /// </summary>
    /// <returns>保存后的规则</returns>
    private async Task<IResult> SaveFirewallRule()
    {
        var input = await Read(KernelJsonContext.Default.FirewallRuleInput);
        var create = HttpMethods.IsPost(context.Request.Method);
        var id = AuditTarget = create ? NewId() : TargetId;
        var rule = new HostFirewallRulePayload(id, input.Priority, input.Direction, input.Action, input.Protocol,
            input.PortRange ?? "", input.SourceCidr ?? "", input.Comment ?? "", input.Enabled);
        if (!ValidFirewallRule(rule))
        {
            return Error();
        }

        var now = Now;
        var changed = await Ops.ExecuteWriteAsync(create ? """
            INSERT INTO firewall_rules(id,priority,direction,action,protocol,port_range,source_cidr,comment,enabled,created_at_ms,updated_at_ms)
            VALUES($id,$priority,$direction,$action,$protocol,$port,$source,$comment,$enabled,$now,$now)
            """ : """
            UPDATE firewall_rules SET priority=$priority,direction=$direction,action=$action,protocol=$protocol,
                port_range=$port,source_cidr=$source,comment=$comment,enabled=$enabled,updated_at_ms=$now WHERE id=$id
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$priority", rule.Priority);
            p.AddWithValue("$direction", rule.Direction);
            p.AddWithValue("$action", rule.Action);
            p.AddWithValue("$protocol", rule.Protocol);
            p.AddWithValue("$port", rule.PortRange);
            p.AddWithValue("$source", rule.SourceCidr);
            p.AddWithValue("$comment", rule.Comment);
            p.AddWithValue("$enabled", rule.Enabled);
            p.AddWithValue("$now", now);
        }, Ct);
        return changed == 0 ? Error(404, "not_found") : Results.Json(DescribeFirewallRule(rule, now),
            KernelJsonContext.Default.FirewallRuleDto, statusCode: create ? 201 : 200);
    }

    /// <summary>
    /// 删除指定防火墙配置
    /// </summary>
    /// <returns>删除结果</returns>
    private async Task<IResult> DeleteFirewallRule()
    {
        var id = AuditTarget = TargetId;
        var changed = await Ops.ExecuteWriteAsync("DELETE FROM firewall_rules WHERE id=$id",
            p => p.AddWithValue("$id", id), Ct);
        return changed == 0 ? Error(404, "not_found") : Results.NoContent();
    }

    /// <summary>
    /// 合并持久配置和宿主代理实时状态
    /// </summary>
    /// <param name="operation">受控防火墙操作</param>
    /// <returns>防火墙配置及确认窗口</returns>
    private async Task<IResult> FirewallState(string operation)
    {
        var connected = HostBridge.IsSocketPresent;
        if (!connected && operation != "host.firewall.status")
        {
            return Error(503, "host_bridge_unavailable");
        }
        var apply = operation == "host.firewall.apply";
        var policy = apply ? (await Read(KernelJsonContext.Default.FirewallApplyInput)).DefaultInputPolicy :
            await Ops.QueryScalarStringAsync("SELECT default_input_policy FROM firewall_settings WHERE singleton_id=1",
                cancellationToken: Ct) ?? "ACCEPT";
        if (policy is not ("ACCEPT" or "DROP"))
        {
            return Error();
        }

        int[] ports = [22, options.ShellPort, options.PackagePort, options.DevPreviewPort];
        var rows = await Ops.QueryListAsync("""
            SELECT id,priority,direction,action,protocol,port_range,source_cidr,comment,enabled,updated_at_ms
            FROM firewall_rules ORDER BY priority,id
            """, r => (Rule: new HostFirewallRulePayload(r.GetString(0), r.GetInt32(1), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.GetBoolean(8)), Updated: r.GetInt64(9)),
            cancellationToken: Ct);
        var payload = new HostFirewallApplyPayload(policy, ports, rows.Select(r => r.Rule).ToArray());
        var json = HostBridgeJsonContext.Default;
        HostFirewallDaemonStatusPayload status;
        try
        {
            status = connected ? await HostBridge.InvokeAsync(operation,
                apply ? JsonSerializer.Serialize(payload, json.HostFirewallApplyPayload) : null,
                json.HostFirewallDaemonStatusPayload, Ct) : new("managed-preview", CompileFirewall(payload), null);
        }
        catch (HostBridgeException ex) when (ex.StatusCode == 409)
        {
            return Error(409, "firewall_no_pending_change");
        }

        if (apply)
        {
            await Ops.ExecuteWriteAsync("""
                UPDATE firewall_settings SET default_input_policy=$policy,updated_at_ms=$now WHERE singleton_id=1
                """, p =>
            {
                p.AddWithValue("$policy", policy);
                p.AddWithValue("$now", Now);
            }, Ct);
        }
        var rules = rows.Select(row => DescribeFirewallRule(row.Rule, row.Updated)).ToArray();
        return Results.Json(new FirewallStateDto(policy, ports, rules, status.LiveBackend, status.GeneratedRuleset,
            status.PendingConfirmation), KernelJsonContext.Default.FirewallStateDto);
    }

    /// <summary>
    /// 统一捕获宿主机防火墙桥接异常并原样透传错误码与中文提示
    /// </summary>
    /// <param name="handler">防火墙业务操作</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> LiveFirewallResult(Func<Task<IResult>> handler)
    {
        try
        {
            return await handler();
        }
        catch (HostBridgeException ex)
        {
            var status = ex.StatusCode is >= 400 and <= 599 ? ex.StatusCode : 502;
            var message = string.IsNullOrWhiteSpace(ex.Message) ? "防火墙操作失败" : ex.Message;
            return Results.Json(
                new KernelErrorResponse(ex.ErrorCode, message),
                KernelJsonContext.Default.KernelErrorResponse,
                statusCode: status);
        }
        catch (System.Net.Sockets.SocketException)
        {
            return Error(503, "host_bridge_unavailable");
        }
    }

    /// <summary>
    /// 读取宿主机实时多表 iptables 防火墙状态快照
    /// </summary>
    /// <returns>防火墙完整状态 DTO</returns>
    private async Task<IResult> GetLiveFirewallState()
    {
        var (clientIp, localIp, mgmtPorts) = ResolveCurrentManagementConnection();
        if (!HostBridge.IsSocketPresent)
        {
            var fallback = HostIptablesEngine.BuildStateView(
                HostIptablesEngine.ParseSaveOutput(null),
                available: File.Exists("/usr/sbin/iptables-save") || File.Exists("/sbin/iptables-save"),
                hostAgentConnected: false,
                detectedSshPorts: HostIptablesEngine.DetectListeningSshPorts(),
                pendingRollback: new HostFirewallPendingRollback(Active: false));
            return Results.Json(
                ToFirewallStateDto(fallback, User.Profile.AllowSudo, clientIp ?? localIp, mgmtPorts, activeToken: null),
                KernelJsonContext.Default.DesktopHostFirewallStateDto);
        }

        var state = await HostBridge.InvokeAsync(
            "host.firewall.live.state",
            null,
            HostBridgeJsonContext.Default.HostFirewallState,
            Ct);
        return Results.Json(
            ToFirewallStateDto(state, User.Profile.AllowSudo, clientIp ?? localIp, mgmtPorts, activeToken: null),
            KernelJsonContext.Default.DesktopHostFirewallStateDto);
    }

    /// <summary>
    /// 结合当前管理连接防锁死上下文编译预览防火墙规则变更
    /// </summary>
    /// <returns>预览与防自锁死校验响应</returns>
    private async Task<IResult> PreviewLiveFirewall()
    {
        var request = await Read(KernelJsonContext.Default.HostFirewallMutationRequest);
        if (!HostBridge.IsSocketPresent)
        {
            return Error(503, "host_bridge_unavailable");
        }

        var json = HostBridgeJsonContext.Default;
        var currentState = await HostBridge.InvokeAsync("host.firewall.live.state", null, json.HostFirewallState, Ct);
        var changeSet = BuildLiveChangeSetRequest(request, currentState);
        var preview = await HostBridge.InvokeAsync(
            "host.firewall.live.preview",
            JsonSerializer.Serialize(changeSet, json.HostFirewallChangeSetRequest),
            json.HostFirewallPreviewResult,
            Ct);
        var compiledInputChain = new DesktopHostFirewallChainDto(
            Name: "INPUT",
            Table: "filter",
            Policy: changeSet.InputPolicy,
            Packets: 0,
            Bytes: 0,
            Editable: true,
            Rules: preview.CompiledInputRules.Select(static r => ToFirewallRuleDto(r, isProtectedChain: false)).ToArray());

        return Results.Json(
            new DesktopHostFirewallPreviewResultDto(
                Valid: preview.Valid && preview.AntiLockoutPassed,
                AntiLockoutPassed: preview.AntiLockoutPassed,
                Warnings: preview.Warnings.ToArray(),
                BlockingReasons: preview.LockoutViolations.ToArray(),
                HumanSummaries: preview.CompiledInputRules.Select(static r => r.HumanSummary).ToArray(),
                CompiledRestoreText: preview.CompiledRestoreText,
                Chains: [compiledInputChain]),
            KernelJsonContext.Default.DesktopHostFirewallPreviewResultDto);
    }

    /// <summary>
    /// 原子加载新防火墙规则并启动 30 秒死人开关自动回滚倒计时
    /// </summary>
    /// <returns>携带确认令牌与应用后状态的结果</returns>
    private async Task<IResult> ApplyLiveFirewall()
    {
        var request = await Read(KernelJsonContext.Default.HostFirewallMutationRequest);
        if (!HostBridge.IsSocketPresent)
        {
            return Error(503, "host_bridge_unavailable");
        }

        var json = HostBridgeJsonContext.Default;
        var currentState = await HostBridge.InvokeAsync("host.firewall.live.state", null, json.HostFirewallState, Ct);
        var changeSet = BuildLiveChangeSetRequest(request, currentState);
        var applied = await HostBridge.InvokeAsync(
            "host.firewall.live.apply",
            JsonSerializer.Serialize(changeSet, json.HostFirewallChangeSetRequest),
            json.HostFirewallApplyResult,
            Ct);
        var (clientIp, localIp, mgmtPorts) = ResolveCurrentManagementConnection();
        return Results.Json(
            new DesktopHostFirewallApplyResultDto(
                Applied: applied.Applied,
                RollbackToken: applied.RollbackToken,
                ExpiresAt: applied.ExpiresAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                TimeoutSeconds: applied.TimeoutSeconds,
                Warnings: [],
                State: ToFirewallStateDto(applied.State, true, clientIp ?? localIp, mgmtPorts, applied.RollbackToken)),
            KernelJsonContext.Default.DesktopHostFirewallApplyResultDto);
    }

    /// <summary>
    /// 确认保留当前处于倒计时中的防火墙变更
    /// </summary>
    /// <returns>确认结果与最新状态</returns>
    private async Task<IResult> ConfirmLiveFirewall()
    {
        var request = await Read(KernelJsonContext.Default.ConfirmHostFirewallRequest);
        if (string.IsNullOrWhiteSpace(request.RollbackToken))
        {
            return Error(400, "firewall_token_required");
        }

        if (!HostBridge.IsSocketPresent)
        {
            return Error(503, "host_bridge_unavailable");
        }

        var token = request.RollbackToken.Trim();
        var json = HostBridgeJsonContext.Default;
        var confirmed = await HostBridge.InvokeAsync(
            "host.firewall.live.confirm",
            JsonSerializer.Serialize(new HostFirewallConfirmPayload(token), json.HostFirewallConfirmPayload),
            json.HostFirewallRollbackActionResult,
            Ct);
        var (clientIp, localIp, mgmtPorts) = ResolveCurrentManagementConnection();
        return Results.Json(
            new DesktopHostFirewallConfirmResultDto(
                Confirmed: confirmed.Success,
                RollbackToken: token,
                State: ToFirewallStateDto(confirmed.State, true, clientIp ?? localIp, mgmtPorts, activeToken: null)),
            KernelJsonContext.Default.DesktopHostFirewallConfirmResultDto);
    }

    /// <summary>
    /// 手动立即回滚当前挂起的防火墙变更并兼容空请求体
    /// </summary>
    /// <returns>回滚结果与恢复后状态</returns>
    private async Task<IResult> RollbackLiveFirewall()
    {
        RollbackHostFirewallRequest? request = null;
        if (context.Request.ContentLength is > 0)
        {
            request = await JsonSerializer.DeserializeAsync(
                context.Request.Body,
                KernelJsonContext.Default.RollbackHostFirewallRequest,
                Ct);
        }

        if (!HostBridge.IsSocketPresent)
        {
            return Error(503, "host_bridge_unavailable");
        }

        var token = string.IsNullOrWhiteSpace(request?.RollbackToken) ? null : request.RollbackToken.Trim();
        var json = HostBridgeJsonContext.Default;
        var rolledBack = await HostBridge.InvokeAsync(
            "host.firewall.live.rollback",
            JsonSerializer.Serialize(new HostFirewallRollbackPayload(token), json.HostFirewallRollbackPayload),
            json.HostFirewallRollbackActionResult,
            Ct);
        var (clientIp, localIp, mgmtPorts) = ResolveCurrentManagementConnection();
        return Results.Json(
            new DesktopHostFirewallRollbackResultDto(
                RolledBack: rolledBack.Success,
                State: ToFirewallStateDto(rolledBack.State, true, clientIp ?? localIp, mgmtPorts, activeToken: null)),
            KernelJsonContext.Default.DesktopHostFirewallRollbackResultDto);
    }

    /// <summary>
    /// 将前端按链组织的防火墙变更请求合成为宿主机桥接层变更请求
    /// </summary>
    /// <param name="request">前端变更请求</param>
    /// <param name="currentState">当前生效状态</param>
    /// <returns>带防锁死上下文的桥接层变更请求</returns>
    private HostFirewallChangeSetRequest BuildLiveChangeSetRequest(
        HostFirewallMutationRequest request,
        HostFirewallState currentState)
    {
        var inputChain = request.Chains?.FirstOrDefault(
            static c => string.Equals(c.Name, "INPUT", StringComparison.OrdinalIgnoreCase));
        var outputChain = request.Chains?.FirstOrDefault(
            static c => string.Equals(c.Name, "OUTPUT", StringComparison.OrdinalIgnoreCase));

        var rawInputPolicy = inputChain?.Policy ?? request.InputPolicy ?? currentState.InputPolicy;
        var inputPolicy = string.IsNullOrWhiteSpace(rawInputPolicy)
            ? "ACCEPT"
            : rawInputPolicy.Trim().ToUpperInvariant();
        if (inputPolicy is not ("ACCEPT" or "DROP"))
        {
            throw new HostBridgeException(400, "invalid_firewall_policy", "INPUT 链默认策略仅支持 ACCEPT 或 DROP");
        }

        var rawInputRules = inputChain?.Rules ?? request.InputRules;
        if (rawInputRules is null)
        {
            var existingInput = currentState.FilterChains.FirstOrDefault(
                static c => string.Equals(c.Name, "INPUT", StringComparison.OrdinalIgnoreCase));
            rawInputRules = existingInput?.Rules
                .Select(static r => new HostFirewallRuleMutationDto(
                    Id: r.RuleId,
                    Chain: "INPUT",
                    Target: r.Target,
                    Protocol: r.Protocol,
                    Source: FormatNegatedAddress(r.Source, r.SourceNegated),
                    Destination: FormatNegatedAddress(r.Destination, r.DestinationNegated),
                    InInterface: FormatNegatedAddress(r.InInterface, r.InInterfaceNegated),
                    OutInterface: FormatNegatedAddress(r.OutInterface, r.OutInterfaceNegated),
                    SourcePorts: r.SourcePorts,
                    DestinationPorts: r.DestinationPorts,
                    ConnectionStates: r.ConnectionStates.ToArray(),
                    Comment: r.Comment,
                    RawSpec: r.IsEditable ? null : r.RawSpec))
                .ToArray() ?? [];
        }

        var inputRuleInputs = rawInputRules
            .Select(static r => MapToBridgeRuleInput("INPUT", r))
            .ToArray();

        string? outputPolicy = null;
        IReadOnlyList<HostFirewallRuleInput>? outputRuleInputs = null;
        if (outputChain is not null)
        {
            if (!string.IsNullOrWhiteSpace(outputChain.Policy))
            {
                outputPolicy = outputChain.Policy.Trim().ToUpperInvariant();
                if (outputPolicy is not ("ACCEPT" or "DROP"))
                {
                    throw new HostBridgeException(400, "invalid_firewall_policy", "OUTPUT 链默认策略仅支持 ACCEPT 或 DROP");
                }
            }

            if (outputChain.Rules is not null)
            {
                outputRuleInputs = outputChain.Rules
                    .Select(static r => MapToBridgeRuleInput("OUTPUT", r))
                    .ToArray();
            }
        }

        var (clientIp, localIp, mgmtPorts) = ResolveCurrentManagementConnection();
        var sshPorts = currentState.DetectedSshPorts.Count > 0
            ? currentState.DetectedSshPorts.ToArray()
            : [22];
        var protection = new HostFirewallProtectionContext(
            SshPorts: sshPorts,
            ManagementPorts: mgmtPorts,
            CurrentClientIp: clientIp,
            CurrentLocalManagementIp: localIp);

        var timeoutSeconds = Math.Clamp(request.TimeoutSeconds ?? 30, 5, 300);
        return new HostFirewallChangeSetRequest(
            InputPolicy: inputPolicy,
            InputRules: inputRuleInputs,
            OutputPolicy: outputPolicy,
            OutputRules: outputRuleInputs,
            Protection: protection,
            AutoPrependAntiLockoutRules: request.EnsureAntiLockout == true,
            RollbackTimeoutSeconds: timeoutSeconds);
    }

    /// <summary>
    /// 提取当前管理 HTTP 请求命中的客户端 IP, 本机管理 IP 与受保护端口集合
    /// </summary>
    /// <returns>客户端 IP, 本机管理 IP 与受保护端口数组</returns>
    private (string? ClientIp, string? LocalManagementIp, int[] ProtectedPorts) ResolveCurrentManagementConnection()
    {
        var clientIp = NormalizeIpAddress(context.Connection.RemoteIpAddress);
        var localIp = NormalizeIpAddress(context.Connection.LocalIpAddress);
        if (localIp is null && !string.IsNullOrWhiteSpace(context.Request.Host.Host))
        {
            if (IPAddress.TryParse(context.Request.Host.Host, out var hostHeaderIp))
            {
                localIp = NormalizeIpAddress(hostHeaderIp);
            }
        }

        var ports = new HashSet<int> { options.ShellPort, options.PackagePort, options.DevPreviewPort };
        if (context.Connection.LocalPort is > 0 and <= 65535)
        {
            ports.Add(context.Connection.LocalPort);
        }

        if (context.Request.Host.Port is > 0 and <= 65535)
        {
            ports.Add(context.Request.Host.Port.Value);
        }

        return (clientIp, localIp, ports.Order().ToArray());
    }

    /// <summary>
    /// 规范化 IPAddress 为纯 IPv4 或 IPv6 字符串并剥离 IPv4-mapped IPv6 前缀
    /// </summary>
    /// <param name="address">连接地址实例</param>
    /// <returns>规范化地址文本或空值</returns>
    private static string? NormalizeIpAddress(IPAddress? address)
    {
        if (address is null)
        {
            return null;
        }

        var effective = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return effective.ToString();
    }

    /// <summary>
    /// 将单条前端规则输入项映射为桥接层规则编译契约
    /// </summary>
    /// <param name="chainName">目标链名称</param>
    /// <param name="item">前端规则输入项</param>
    /// <returns>桥接层规则输入对象</returns>
    private static HostFirewallRuleInput MapToBridgeRuleInput(string chainName, HostFirewallRuleMutationDto item) =>
        new(
            Chain: chainName,
            Target: string.IsNullOrWhiteSpace(item.Target) ? "ACCEPT" : item.Target.Trim().ToUpperInvariant(),
            Protocol: string.IsNullOrWhiteSpace(item.Protocol) || string.Equals(item.Protocol, "all", StringComparison.OrdinalIgnoreCase)
                ? null
                : item.Protocol.Trim().ToLowerInvariant(),
            Source: string.IsNullOrWhiteSpace(item.Source) ? null : item.Source.Trim(),
            Destination: string.IsNullOrWhiteSpace(item.Destination) ? null : item.Destination.Trim(),
            InInterface: string.IsNullOrWhiteSpace(item.InInterface) ? null : item.InInterface.Trim(),
            OutInterface: string.IsNullOrWhiteSpace(item.OutInterface) ? null : item.OutInterface.Trim(),
            DestinationPorts: string.IsNullOrWhiteSpace(item.DestinationPorts) ? null : item.DestinationPorts.Trim(),
            SourcePorts: string.IsNullOrWhiteSpace(item.SourcePorts) ? null : item.SourcePorts.Trim(),
            ConnectionStates: item.ConnectionStates?.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim().ToUpperInvariant()).ToArray(),
            IcmpType: null,
            Comment: string.IsNullOrWhiteSpace(item.Comment) ? null : item.Comment.Trim(),
            RawSpec: string.IsNullOrWhiteSpace(item.RawSpec) ? null : item.RawSpec.Trim());

    /// <summary>
    /// 将桥接层防火墙状态转换为前端完整状态 DTO
    /// </summary>
    /// <param name="state">桥接层状态</param>
    /// <param name="canManage">是否具备管理资格</param>
    /// <param name="managementIp">当前管理连接 IP</param>
    /// <param name="managementPorts">当前受保护管理端口</param>
    /// <param name="activeToken">可选刚签发的回滚令牌</param>
    /// <returns>前端防火墙状态 DTO</returns>
    private static DesktopHostFirewallStateDto ToFirewallStateDto(
        HostFirewallState state,
        bool canManage,
        string? managementIp,
        int[] managementPorts,
        string? activeToken)
    {
        var protectedPorts = state.DetectedSshPorts
            .Concat(managementPorts)
            .Distinct()
            .Order()
            .ToArray();

        var preservedTables = state.Tables
            .Where(static t => !string.Equals(t.TableName, "filter", StringComparison.OrdinalIgnoreCase) && t.PreservedLosslessly)
            .Select(static t => t.TableName)
            .ToArray();

        var preservedChains = state.FilterChains
            .Where(static c => c.IsProtectedSystemChain || !c.IsEditable)
            .Select(static c => c.Name)
            .ToArray();

        var chains = new DesktopHostFirewallChainDto[state.FilterChains.Count];
        for (var index = 0; index < state.FilterChains.Count; index++)
        {
            var chain = state.FilterChains[index];
            var policy = chain.IsBuiltIn && !string.Equals(chain.Policy, "-", StringComparison.Ordinal)
                ? chain.Policy
                : null;
            var rules = chain.Rules
                .Select(r => ToFirewallRuleDto(r, chain.IsProtectedSystemChain || !chain.IsEditable))
                .ToArray();

            chains[index] = new DesktopHostFirewallChainDto(
                Name: chain.Name,
                Table: "filter",
                Policy: policy,
                Packets: chain.PolicyPacketCount,
                Bytes: chain.PolicyByteCount,
                Editable: chain.IsEditable && !chain.IsProtectedSystemChain,
                Rules: rules);
        }

        var pending = new DesktopHostFirewallPendingRollbackDto(
            Active: state.PendingRollback.Active,
            RollbackToken: state.PendingRollback.Active ? activeToken : null,
            ExpiresAt: state.PendingRollback.ExpiresAtUtc?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            RemainingSeconds: state.PendingRollback.RemainingSeconds);

        return new DesktopHostFirewallStateDto(
            HostAgentConnected: state.HostAgentConnected,
            Available: state.Available,
            Backend: state.Backend,
            CanManage: canManage,
            ProtectedPorts: protectedPorts,
            ManagementClientIp: managementIp,
            PreservedTables: preservedTables,
            PreservedChains: preservedChains,
            PendingRollback: pending,
            Chains: chains);
    }

    /// <summary>
    /// 将单条桥接层防火墙规则转换为前端规则 DTO
    /// </summary>
    /// <param name="rule">桥接层规则对象</param>
    /// <param name="isProtectedChain">所属链是否为受保护系统链</param>
    /// <returns>前端规则 DTO</returns>
    private static DesktopHostFirewallRuleDto ToFirewallRuleDto(HostFirewallRule rule, bool isProtectedChain)
    {
        var isAntiLockoutRule = string.Equals(rule.InInterface, "lo", StringComparison.Ordinal)
                                || (rule.ConnectionStates.Contains("ESTABLISHED", StringComparer.OrdinalIgnoreCase)
                                    && string.Equals(rule.Target, "ACCEPT", StringComparison.OrdinalIgnoreCase));

        return new DesktopHostFirewallRuleDto(
            Id: rule.RuleId,
            Chain: rule.Chain,
            Index: rule.Index,
            Target: rule.Target,
            Protocol: string.IsNullOrWhiteSpace(rule.Protocol) ? "all" : rule.Protocol,
            Source: FormatNegatedAddress(rule.Source, rule.SourceNegated),
            Destination: FormatNegatedAddress(rule.Destination, rule.DestinationNegated),
            InInterface: FormatNegatedAddress(rule.InInterface, rule.InInterfaceNegated),
            OutInterface: FormatNegatedAddress(rule.OutInterface, rule.OutInterfaceNegated),
            SourcePorts: rule.SourcePorts,
            DestinationPorts: rule.DestinationPorts,
            ConnectionStates: rule.ConnectionStates.ToArray(),
            Comment: rule.Comment,
            RawSpec: rule.RawSpec,
            Packets: rule.PacketCount,
            Bytes: rule.ByteCount,
            Editable: rule.IsEditable && !isProtectedChain,
            Protected: isProtectedChain || isAntiLockoutRule,
            HumanSummary: rule.HumanSummary);
    }

    /// <summary>
    /// 将带取反标记的网络地址或接口字段格式化为可选前导感叹号表达式
    /// </summary>
    /// <param name="value">字段值</param>
    /// <param name="negated">是否取反</param>
    /// <returns>格式化文本或空值</returns>
    private static string? FormatNegatedAddress(string? value, bool negated)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return negated ? $"! {value}" : value;
    }
}
