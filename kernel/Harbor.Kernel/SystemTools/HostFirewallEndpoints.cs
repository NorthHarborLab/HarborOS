using System.Text;
using System.Text.Json;
using Harbor.HostBridge;
using Harbor.Kernel.Contracts;

namespace Harbor.Kernel.Core;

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
            api.WithAccess("harbor-fw", () => api.HostResult(() => api.FirewallState("host.firewall.status")))));
        routes.MapPost("/system/host/firewall/rules", invoke(api =>
            api.WithSudoAccess("harbor-fw", api.SaveFirewallRule, "firewall.rule.created")));
        routes.MapPut("/system/host/firewall/rules/{id}", invoke(api =>
            api.WithSudoAccess("harbor-fw", api.SaveFirewallRule, "firewall.rule.updated")));
        routes.MapDelete("/system/host/firewall/rules/{id}", invoke(api =>
            api.WithSudoAccess("harbor-fw", api.DeleteFirewallRule, "firewall.rule.deleted")));
        routes.MapPost("/system/host/firewall/apply", invoke(api =>
            api.WithSudoAccess("harbor-fw", () => api.HostResult(() => api.FirewallState("host.firewall.apply")),
                "firewall.apply")));
        routes.MapPost("/system/host/firewall/confirm", invoke(api =>
            api.WithSudoAccess("harbor-fw", () => api.HostResult(() => api.FirewallState("host.firewall.confirm")),
                "firewall.confirm")));
        routes.MapPost("/system/host/firewall/rollback", invoke(api =>
            api.WithSudoAccess("harbor-fw", () => api.HostResult(() => api.FirewallState("host.firewall.rollback")),
                "firewall.rollback")));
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
}
