using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MistyBerry.HostBridge.Firewall;

/// <summary>
/// 解析完整的 iptables-save -c 多表多链 AST, 负责双向生成中文白话摘要, 无损保留非编辑表与 DOCKER 自定义链并执行防自锁死校验
/// </summary>
public static class HostIptablesEngine
{
    /// <summary>
    /// 定义允许用户更改默认策略与规则列表的受控内置链名称冻结集合
    /// </summary>
    private static readonly FrozenSet<string> EditableFilterChains = new[]
    {
        "INPUT",
        "OUTPUT",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// 定义允许用户输入的结构化规则动作目标白名单冻结集合
    /// </summary>
    private static readonly FrozenSet<string> AllowedRuleTargets = new[]
    {
        "ACCEPT",
        "DROP",
        "REJECT",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// 定义允许设置的内置链默认策略白名单冻结集合
    /// </summary>
    private static readonly FrozenSet<string> AllowedChainPolicies = new[]
    {
        "ACCEPT",
        "DROP",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// 定义允许用户输入的结构化协议白名单冻结集合
    /// </summary>
    private static readonly FrozenSet<string> AllowedProtocols = new[]
    {
        "all",
        "tcp",
        "udp",
        "icmp",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// 定义允许的连接跟踪状态白名单冻结集合
    /// </summary>
    private static readonly FrozenSet<string> AllowedConnectionStates = new[]
    {
        "NEW",
        "ESTABLISHED",
        "RELATED",
        "INVALID",
        "UNTRACKED",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// 解析完整的 iptables-save -c 文本快照为无损保留全部表的内存语法树文档
    /// </summary>
    /// <param name="iptablesSaveText">iptables-save -c 原始标准输出文本</param>
    /// <returns>无损结构化 iptables 快照文档</returns>
    public static ParsedIptablesDocument ParseSaveOutput(string? iptablesSaveText)
    {
        var tables = new List<ParsedIptablesTable>();
        if (string.IsNullOrWhiteSpace(iptablesSaveText))
        {
            tables.Add(CreateDefaultEmptyFilterTable());
            return new ParsedIptablesDocument(tables);
        }

        string? currentTableName = null;
        var currentRawLines = new List<string>();
        var currentChains = new List<ParsedChainBuilder>();
        var chainLookup = new Dictionary<string, ParsedChainBuilder>(StringComparer.Ordinal);

        void CommitCurrentTable()
        {
            if (string.IsNullOrEmpty(currentTableName))
            {
                return;
            }

            var materializedChains = currentChains
                .Select(static c => c.Build())
                .ToArray();
            tables.Add(new ParsedIptablesTable(
                currentTableName,
                currentRawLines.ToArray(),
                materializedChains));

            currentTableName = null;
            currentRawLines.Clear();
            currentChains.Clear();
            chainLookup.Clear();
        }

        foreach (var rawLine in iptablesSaveText.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            if (trimmed[0] == '*')
            {
                CommitCurrentTable();
                currentTableName = trimmed[1..].Trim();
                continue;
            }

            if (string.IsNullOrEmpty(currentTableName))
            {
                continue;
            }

            if (string.Equals(trimmed, "COMMIT", StringComparison.Ordinal))
            {
                CommitCurrentTable();
                continue;
            }

            currentRawLines.Add(line);

            if (trimmed[0] == ':')
            {
                if (TryParseChainHeader(trimmed, out var chainName, out var policy, out var pkts, out var bytes))
                {
                    var builder = new ParsedChainBuilder(chainName, policy, pkts, bytes);
                    currentChains.Add(builder);
                    chainLookup[chainName] = builder;
                }

                continue;
            }

            if (TryParseRuleLine(trimmed, currentTableName, chainLookup))
            {
                continue;
            }
        }

        CommitCurrentTable();

        if (!tables.Any(static t => string.Equals(t.TableName, "filter", StringComparison.Ordinal)))
        {
            tables.Insert(0, CreateDefaultEmptyFilterTable());
        }

        return new ParsedIptablesDocument(tables);
    }

    /// <summary>
    /// 从解析后的无损语法树文档生成宿主机防火墙全景状态响应契约
    /// </summary>
    /// <param name="document">已解析的 iptables 文档</param>
    /// <param name="available">本机是否安装了 iptables 工具</param>
    /// <param name="hostAgentConnected">特权守护进程是否已连接</param>
    /// <param name="detectedSshPorts">已探测到的 sshd 监听端口列表</param>
    /// <param name="pendingRollback">当前待确认自动回滚状态</param>
    /// <param name="lastAutoRollbackAtUtc">最近一次自动回滚时间</param>
    /// <returns>防火墙完整状态视图</returns>
    public static HostFirewallState BuildStateView(
        ParsedIptablesDocument document,
        bool available,
        bool hostAgentConnected,
        IReadOnlyList<int> detectedSshPorts,
        HostFirewallPendingRollback pendingRollback,
        DateTimeOffset? lastAutoRollbackAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var filterTable = document.Tables.FirstOrDefault(static t => string.Equals(t.TableName, "filter", StringComparison.Ordinal))
                          ?? CreateDefaultEmptyFilterTable();

        var inputPolicy = filterTable.Chains.FirstOrDefault(static c => c.Name == "INPUT")?.Policy ?? "ACCEPT";
        var forwardPolicy = filterTable.Chains.FirstOrDefault(static c => c.Name == "FORWARD")?.Policy ?? "ACCEPT";
        var outputPolicy = filterTable.Chains.FirstOrDefault(static c => c.Name == "OUTPUT")?.Policy ?? "ACCEPT";

        var tableSummaries = document.Tables
            .Select(static t => new HostFirewallTableSummary(
                t.TableName,
                t.Chains.Count,
                t.Chains.Sum(static c => c.Rules.Count),
                PreservedLosslessly: true))
            .ToArray();

        return new HostFirewallState(
            Available: available,
            HostAgentConnected: hostAgentConnected,
            Backend: "iptables",
            InputPolicy: inputPolicy,
            ForwardPolicy: forwardPolicy,
            OutputPolicy: outputPolicy,
            DetectedSshPorts: detectedSshPorts.Count > 0 ? detectedSshPorts : [22],
            FilterChains: filterTable.Chains,
            Tables: tableSummaries,
            PendingRollback: pendingRollback,
            LastAutoRollbackAtUtc: lastAutoRollbackAtUtc);
    }

    /// <summary>
    /// 为结构化规则输入双向编译安全的 -A 规则行并生成普通人易懂的中文白话摘要
    /// </summary>
    /// <param name="input">用户提交的结构化规则输入</param>
    /// <param name="index">从 1 开始的链内序号</param>
    /// <returns>编译并再次解析验证后的标准防火墙规则对象</returns>
    public static HostFirewallRule CompileRuleInput(HostFirewallRuleInput input, int index)
    {
        ArgumentNullException.ThrowIfNull(input);
        var chain = string.IsNullOrWhiteSpace(input.Chain) ? "INPUT" : input.Chain.Trim().ToUpperInvariant();
        if (!EditableFilterChains.Contains(chain))
        {
            throw new HostBridgeException(400, "firewall_chain_readonly", $"仅允许修改 INPUT 或 OUTPUT 链, 禁止直接篡改 '{chain}' 链");
        }

        if (!string.IsNullOrWhiteSpace(input.RawSpec))
        {
            var rawTrimmed = input.RawSpec.Trim();
            if (rawTrimmed.Contains('\n', StringComparison.Ordinal)
                || rawTrimmed.Contains('\r', StringComparison.Ordinal)
                || rawTrimmed.Contains('\0', StringComparison.Ordinal))
            {
                throw new HostBridgeException(400, "invalid_firewall_raw_rule", "原始规则表达式不能包含换行或空字节控制字符");
            }

            if (!rawTrimmed.StartsWith($"-A {chain} ", StringComparison.Ordinal))
            {
                throw new HostBridgeException(400, "invalid_firewall_raw_rule", $"原始规则必须归属于 {chain} 链");
            }

            return ParseSingleFilterRuleSpec(rawTrimmed, chain, index, packetCount: 0, byteCount: 0);
        }

        var target = (input.Target ?? string.Empty).Trim().ToUpperInvariant();
        if (!AllowedRuleTargets.Contains(target))
        {
            throw new HostBridgeException(400, "invalid_firewall_target", "防火墙规则动作仅支持 ACCEPT, DROP 或 REJECT");
        }

        var args = new List<string> { "-A", chain };

        AppendNegatableInterface(args, "-i", input.InInterface, chain == "INPUT");
        AppendNegatableInterface(args, "-o", input.OutInterface, chain == "OUTPUT");
        AppendNegatableAddress(args, "-s", input.Source, "源地址");
        AppendNegatableAddress(args, "-d", input.Destination, "目的地址");

        var normalizedProto = NormalizeProtocol(input.Protocol, input.DestinationPorts, input.SourcePorts);
        if (normalizedProto is not null && normalizedProto != "all")
        {
            args.Add("-p");
            args.Add(normalizedProto);
        }

        AppendPortMatch(args, normalizedProto, "--sport", "--sports", input.SourcePorts, "源端口");
        AppendPortMatch(args, normalizedProto, "--dport", "--dports", input.DestinationPorts, "目的端口");

        if (normalizedProto == "icmp" && !string.IsNullOrWhiteSpace(input.IcmpType))
        {
            var icmpType = ValidateSimpleToken(input.IcmpType, "ICMP 类型");
            args.Add("--icmp-type");
            args.Add(icmpType);
        }

        if (input.ConnectionStates is { Count: > 0 })
        {
            var validStates = new List<string>();
            foreach (var rawState in input.ConnectionStates)
            {
                foreach (var splitState in rawState.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var upper = splitState.ToUpperInvariant();
                    if (!AllowedConnectionStates.Contains(upper))
                    {
                        throw new HostBridgeException(400, "invalid_conntrack_state", $"不支持的连接跟踪状态: {splitState}");
                    }

                    if (!validStates.Contains(upper, StringComparer.Ordinal))
                    {
                        validStates.Add(upper);
                    }
                }
            }

            if (validStates.Count > 0)
            {
                args.Add("-m");
                args.Add("conntrack");
                args.Add("--ctstate");
                args.Add(string.Join(',', validStates));
            }
        }

        if (!string.IsNullOrWhiteSpace(input.Comment))
        {
            var cleanComment = SanitizeComment(input.Comment);
            args.Add("-m");
            args.Add("comment");
            args.Add("--comment");
            args.Add(FormatPossiblyQuotedArg(cleanComment));
        }

        args.Add("-j");
        args.Add(target);

        var compiledSpec = string.Join(' ', args);
        return ParseSingleFilterRuleSpec(compiledSpec, chain, index, packetCount: 0, byteCount: 0);
    }

    /// <summary>
    /// 基于当前无损快照应用 INPUT 与可选 OUTPUT 修改, 执行防自锁死校验并产出可直接喂入 iptables-restore 的无损快照文本
    /// </summary>
    /// <param name="baselineDocument">当前宿主机 iptables-save 解析出的基准文档</param>
    /// <param name="request">用户请求应用的防火墙规则集变更</param>
    /// <param name="detectedSshPorts">宿主机探测到的 sshd 监听端口集合</param>
    /// <returns>包含防锁死校验结论, 中文摘要与完整 restore 文本的预览结果</returns>
    public static HostFirewallPreviewResult CompileAndValidateChangeSet(
        ParsedIptablesDocument baselineDocument,
        HostFirewallChangeSetRequest request,
        IReadOnlyList<int>? detectedSshPorts = null)
    {
        ArgumentNullException.ThrowIfNull(baselineDocument);
        ArgumentNullException.ThrowIfNull(request);

        var inputPolicy = NormalizeChainPolicy(request.InputPolicy, "INPUT");
        var filterTable = baselineDocument.Tables.FirstOrDefault(static t => t.TableName == "filter")
                          ?? CreateDefaultEmptyFilterTable();
        var existingOutputChain = filterTable.Chains.FirstOrDefault(static c => c.Name == "OUTPUT");
        var outputPolicy = request.OutputPolicy is not null
            ? NormalizeChainPolicy(request.OutputPolicy, "OUTPUT")
            : NormalizeChainPolicy(existingOutputChain?.Policy ?? "ACCEPT", "OUTPUT");

        var protection = ResolveProtectionContext(request.Protection, detectedSshPorts);
        var effectiveInputInputs = new List<HostFirewallRuleInput>();
        if (request.AutoPrependAntiLockoutRules)
        {
            effectiveInputInputs.AddRange(BuildStandardAntiLockoutRuleInputs(protection));
        }

        if (request.InputRules is not null)
        {
            effectiveInputInputs.AddRange(request.InputRules);
        }

        var compiledInputRules = new List<HostFirewallRule>(effectiveInputInputs.Count);
        for (var i = 0; i < effectiveInputInputs.Count; i++)
        {
            var ruleInput = effectiveInputInputs[i] with { Chain = "INPUT" };
            compiledInputRules.Add(CompileRuleInput(ruleInput, i + 1));
        }

        IReadOnlyList<HostFirewallRule> compiledOutputRules;
        if (request.OutputRules is not null)
        {
            var outList = new List<HostFirewallRule>(request.OutputRules.Count);
            for (var i = 0; i < request.OutputRules.Count; i++)
            {
                var ruleInput = request.OutputRules[i] with { Chain = "OUTPUT" };
                outList.Add(CompileRuleInput(ruleInput, i + 1));
            }

            compiledOutputRules = outList;
        }
        else
        {
            compiledOutputRules = existingOutputChain?.Rules ?? [];
        }

        var violations = EvaluateAntiLockoutViolations(inputPolicy, compiledInputRules, protection);
        var warnings = new List<string>();
        if (inputPolicy == "ACCEPT" && compiledInputRules.Count == 0)
        {
            warnings.Add("当前 INPUT 链默认策略为 ACCEPT 且未配置拦截规则, 所有外部端口均处于开放状态");
        }

        var restoreBuilder = new StringBuilder(2048);
        var emittedFilter = false;

        foreach (var table in baselineDocument.Tables)
        {
            if (!string.Equals(table.TableName, "filter", StringComparison.Ordinal))
            {
                // 100% 逐行无损输出 nat, mangle, raw, security 等全部非 filter 表
                restoreBuilder.Append('*').Append(table.TableName).Append('\n');
                foreach (var rawLine in table.RawLines)
                {
                    restoreBuilder.Append(rawLine).Append('\n');
                }

                restoreBuilder.Append("COMMIT\n");
                continue;
            }

            emittedFilter = true;
            EmitUpdatedFilterTable(restoreBuilder, table, inputPolicy, compiledInputRules, outputPolicy, compiledOutputRules);
        }

        if (!emittedFilter)
        {
            EmitUpdatedFilterTable(
                restoreBuilder,
                CreateDefaultEmptyFilterTable(),
                inputPolicy,
                compiledInputRules,
                outputPolicy,
                compiledOutputRules);
        }

        return new HostFirewallPreviewResult(
            Valid: true,
            AntiLockoutPassed: violations.Count == 0,
            LockoutViolations: violations,
            Warnings: warnings,
            CompiledInputRules: compiledInputRules,
            CompiledRestoreText: restoreBuilder.ToString());
    }

    /// <summary>
    /// 为结构化规则对象生成面向普通管理员的中文白话描述摘要
    /// </summary>
    /// <param name="chain">链名称</param>
    /// <param name="target">规则目标动作</param>
    /// <param name="protocol">协议名</param>
    /// <param name="protocolNegated">协议是否取反</param>
    /// <param name="source">源地址</param>
    /// <param name="sourceNegated">源地址是否取反</param>
    /// <param name="destination">目的地址</param>
    /// <param name="destinationNegated">目的地址是否取反</param>
    /// <param name="inInterface">入站网卡</param>
    /// <param name="inInterfaceNegated">入站网卡是否取反</param>
    /// <param name="outInterface">出站网卡</param>
    /// <param name="outInterfaceNegated">出站网卡是否取反</param>
    /// <param name="sourcePorts">源端口</param>
    /// <param name="destinationPorts">目的端口</param>
    /// <param name="connectionStates">连接跟踪状态列表</param>
    /// <param name="icmpType">ICMP 类型</param>
    /// <param name="comment">备注说明</param>
    /// <returns>通俗准确的中文规则语义摘要</returns>
    public static string BuildHumanSummary(
        string chain,
        string target,
        string? protocol,
        bool protocolNegated,
        string? source,
        bool sourceNegated,
        string? destination,
        bool destinationNegated,
        string? inInterface,
        bool inInterfaceNegated,
        string? outInterface,
        bool outInterfaceNegated,
        string? sourcePorts,
        string? destinationPorts,
        IReadOnlyList<string> connectionStates,
        string? icmpType,
        string? comment)
    {
        var verb = target.ToUpperInvariant() switch
        {
            "ACCEPT" => "允许",
            "DROP" => "拦截",
            "REJECT" => "拒绝",
            "RETURN" => "返回上级链:",
            _ => $"跳转至 {target} 链处理",
        };

        var hasEstablishedRelated = connectionStates.Contains("ESTABLISHED", StringComparer.OrdinalIgnoreCase)
                                    && connectionStates.Contains("RELATED", StringComparer.OrdinalIgnoreCase);
        var isOnlyStateRule = string.IsNullOrEmpty(destinationPorts)
                              && string.IsNullOrEmpty(sourcePorts)
                              && IsWildcardAddress(source, sourceNegated)
                              && string.IsNullOrEmpty(inInterface);

        if (hasEstablishedRelated && isOnlyStateRule && string.Equals(target, "ACCEPT", StringComparison.OrdinalIgnoreCase))
        {
            return AppendOptionalComment("允许 已建立或关联的连接回包", comment);
        }

        if (connectionStates.Count == 1
            && string.Equals(connectionStates[0], "INVALID", StringComparison.OrdinalIgnoreCase)
            && isOnlyStateRule
            && target.ToUpperInvariant() is "DROP" or "REJECT")
        {
            return AppendOptionalComment($"{verb} 状态无效的异常数据包", comment);
        }

        if (string.Equals(inInterface, "lo", StringComparison.Ordinal)
            && !inInterfaceNegated
            && string.IsNullOrEmpty(destinationPorts)
            && IsWildcardAddress(source, sourceNegated))
        {
            return AppendOptionalComment($"{verb} 本机回环接口 (lo) 全部通信", comment);
        }

        if (string.Equals(outInterface, "lo", StringComparison.Ordinal)
            && !outInterfaceNegated
            && string.IsNullOrEmpty(destinationPorts))
        {
            return AppendOptionalComment($"{verb} 本机回环接口 (lo) 出站通信", comment);
        }

        var sourcePhrase = DescribeAddress(source, sourceNegated, isSource: true);
        var destPhrase = DescribeAddress(destination, destinationNegated, isSource: false);
        var protoUpper = string.IsNullOrWhiteSpace(protocol) || string.Equals(protocol, "all", StringComparison.OrdinalIgnoreCase)
            ? null
            : (protocolNegated ? $"非 {protocol.ToUpperInvariant()}" : protocol.ToUpperInvariant());

        var parts = new List<string>();
        if (!string.IsNullOrEmpty(inInterface))
        {
            parts.Add(inInterfaceNegated ? $"非 {inInterface} 网卡入站" : $"经 {inInterface} 网卡入站");
        }

        if (!string.IsNullOrEmpty(outInterface))
        {
            parts.Add(outInterfaceNegated ? $"非 {outInterface} 网卡出站" : $"经 {outInterface} 网卡出站");
        }

        string coreAction;
        if (string.Equals(protocol, "icmp", StringComparison.OrdinalIgnoreCase) && !protocolNegated)
        {
            var icmpDesc = string.IsNullOrWhiteSpace(icmpType) ? "ICMP Ping 与控制报文" : $"ICMP ({icmpType}) 报文";
            coreAction = $"{verb} {sourcePhrase} 发送 {icmpDesc}";
        }
        else if (!string.IsNullOrEmpty(destinationPorts))
        {
            var protoLabel = protoUpper ?? "TCP/UDP";
            var targetSubject = string.Equals(chain, "OUTPUT", StringComparison.OrdinalIgnoreCase)
                ? $"出站访问 {destPhrase} {protoLabel} {destinationPorts} 端口"
                : $"{sourcePhrase} 访问 {protoLabel} {destinationPorts} 端口";
            coreAction = $"{verb} {targetSubject}";
        }
        else if (!string.IsNullOrEmpty(sourcePorts))
        {
            var protoLabel = protoUpper ?? "TCP/UDP";
            coreAction = $"{verb} {sourcePhrase} 源端口 {protoLabel} {sourcePorts} 的流量";
        }
        else if (protoUpper is not null)
        {
            coreAction = $"{verb} {sourcePhrase} 的全部 {protoUpper} 协议流量";
        }
        else
        {
            coreAction = string.Equals(chain, "OUTPUT", StringComparison.OrdinalIgnoreCase) && !IsWildcardAddress(destination, destinationNegated)
                ? $"{verb} 访问 {destPhrase} 的全部流量"
                : $"{verb} {sourcePhrase} 的全部流量";
        }

        if (!IsWildcardAddress(destination, destinationNegated)
            && !string.Equals(chain, "OUTPUT", StringComparison.OrdinalIgnoreCase)
            && !coreAction.Contains(destination!, StringComparison.Ordinal))
        {
            parts.Add($"目的地址 {destination}");
        }

        if (connectionStates.Count > 0 && !(hasEstablishedRelated && isOnlyStateRule))
        {
            parts.Add($"状态 {string.Join(',', connectionStates)}");
        }

        var combined = parts.Count > 0
            ? $"{coreAction} ({string.Join(", ", parts)})"
            : coreAction;

        return AppendOptionalComment(combined, comment);
    }

    /// <summary>
    /// 从宿主机 /etc/ssh/sshd_config 与 /etc/ssh/sshd_config.d 探测当前配置的 sshd 监听端口集合, 未检出时回退默认 22
    /// </summary>
    /// <returns>去重后的有效 SSH 端口列表</returns>
    public static IReadOnlyList<int> DetectListeningSshPorts()
    {
        var ports = new List<int>();
        if (OperatingSystem.IsLinux())
        {
            TryCollectSshConfigPorts("/etc/ssh/sshd_config", ports);
            if (Directory.Exists("/etc/ssh/sshd_config.d"))
            {
                try
                {
                    foreach (var snippet in Directory.EnumerateFiles("/etc/ssh/sshd_config.d", "*.conf").OrderBy(static p => p, StringComparer.Ordinal))
                    {
                        TryCollectSshConfigPorts(snippet, ports);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        if (ports.Count == 0)
        {
            ports.Add(22);
        }

        return ports;
    }

    /// <summary>
    /// 按数据包自顶向下匹配顺序模拟验证回环接口, 已建立连接回包, SSH 端口与当前管理台连接不会被 INPUT 规则或默认 DROP 策略锁死
    /// </summary>
    /// <param name="inputPolicy">目标 INPUT 链默认策略</param>
    /// <param name="inputRules">目标 INPUT 链有序规则列表</param>
    /// <param name="protection">防锁死保护端口与地址上下文</param>
    /// <returns>违规原因列表, 为空表示通过防锁死验证</returns>
    public static IReadOnlyList<string> EvaluateAntiLockoutViolations(
        string inputPolicy,
        IReadOnlyList<HostFirewallRule> inputRules,
        ResolvedProtectionContext protection)
    {
        var violations = new List<string>();

        // 1. 本机回环接口 lo 必须放行 (保障 127.0.0.1 守护进程与本地健康探针不被打断)
        var loopbackProbe = new SimulatedPacket(
            InInterface: "lo",
            Protocol: "tcp",
            SourceIp: IPAddress.Loopback,
            DestinationIp: IPAddress.Loopback,
            DestinationPort: 80,
            ConnectionState: "NEW");
        if (!SimulatesToAccept(inputPolicy, inputRules, loopbackProbe))
        {
            violations.Add("防自锁死拦截: 本机回环接口 (lo) 通信在当前 INPUT 链下将被阻断, 必须保留允许 -i lo 的规则");
        }

        // 2. 已建立与关联连接回包 ESTABLISHED,RELATED 必须放行 (否则本机主动访问 DNS/APT/数据库的响应包会被丢弃)
        var establishedProbe = new SimulatedPacket(
            InInterface: "eth0",
            Protocol: "tcp",
            SourceIp: IPAddress.Parse("198.51.100.10"),
            DestinationIp: protection.LocalManagementIp,
            DestinationPort: 49152,
            ConnectionState: "ESTABLISHED");
        var relatedProbe = establishedProbe with { ConnectionState = "RELATED" };
        if (!SimulatesToAccept(inputPolicy, inputRules, establishedProbe)
            || !SimulatesToAccept(inputPolicy, inputRules, relatedProbe))
        {
            violations.Add("防自锁死拦截: 已建立或关联的连接回包 (ESTABLISHED,RELATED) 在当前 INPUT 链下将被阻断");
        }

        // 3. 当前监听的全部 sshd 端口必须对当前管理客户端 (或外部任意管理来源) 放行
        foreach (var sshPort in protection.SshPorts)
        {
            var sshProbe = new SimulatedPacket(
                InInterface: "eth0",
                Protocol: "tcp",
                SourceIp: protection.ClientIp,
                DestinationIp: protection.LocalManagementIp,
                DestinationPort: sshPort,
                ConnectionState: "NEW");
            if (!SimulatesToAccept(inputPolicy, inputRules, sshProbe))
            {
                var clientHint = protection.ClientIp is not null ? $" (当前管理源 IP {protection.ClientIp})" : string.Empty;
                violations.Add($"防自锁死拦截: SSH 远程登录端口 TCP {sshPort}{clientHint} 在当前 INPUT 链下将被阻断");
            }
        }

        // 4. 当前 MistyBerry 管理工作台与独立包资源端口 (如 81/82/83) 必须对当前管理连接放行
        foreach (var mgmtPort in protection.ManagementPorts)
        {
            var mgmtProbe = new SimulatedPacket(
                InInterface: "eth0",
                Protocol: "tcp",
                SourceIp: protection.ClientIp,
                DestinationIp: protection.LocalManagementIp,
                DestinationPort: mgmtPort,
                ConnectionState: "NEW");
            if (!SimulatesToAccept(inputPolicy, inputRules, mgmtProbe))
            {
                var clientHint = protection.ClientIp is not null ? $" (当前管理源 IP {protection.ClientIp})" : string.Empty;
                violations.Add($"防自锁死拦截: MistyBerry 管理台服务端口 TCP {mgmtPort}{clientHint} 在当前 INPUT 链下将被阻断, 将导致无法发送 30 秒确认信号");
            }
        }

        return violations;
    }

    /// <summary>
    /// 将保护上下文规范化并过滤回环客户端地址以避免 -i lo 假阳性掩盖外部管理网卡断联
    /// </summary>
    /// <param name="raw">原始保护上下文</param>
    /// <param name="detectedSshPorts">宿主机探测到的 SSH 端口列表</param>
    /// <returns>规范化后的保护上下文</returns>
    public static ResolvedProtectionContext ResolveProtectionContext(
        HostFirewallProtectionContext? raw,
        IReadOnlyList<int>? detectedSshPorts = null)
    {
        var sshPorts = new List<int>();
        var rawSsh = raw?.SshPorts is { Count: > 0 } ? raw.SshPorts : detectedSshPorts;
        if (rawSsh is not null)
        {
            foreach (var port in rawSsh)
            {
                if (port is > 0 and <= 65535 && !sshPorts.Contains(port))
                {
                    sshPorts.Add(port);
                }
            }
        }

        if (sshPorts.Count == 0)
        {
            sshPorts.Add(22);
        }

        var mgmtPorts = new List<int>();
        var rawMgmt = raw?.ManagementPorts is { Count: > 0 } ? raw.ManagementPorts : [81, 82, 83];
        foreach (var port in rawMgmt)
        {
            if (port is > 0 and <= 65535 && !mgmtPorts.Contains(port))
            {
                mgmtPorts.Add(port);
            }
        }

        var clientIp = TryParseNonLoopbackIpv4(raw?.CurrentClientIp);
        var localMgmtIp = TryParseNonLoopbackIpv4(raw?.CurrentLocalManagementIp);
        return new ResolvedProtectionContext(sshPorts, mgmtPorts, clientIp, localMgmtIp);
    }

    /// <summary>
    /// 构造标准防自锁死基础放行规则列表供一键保护模式前置注入
    /// </summary>
    /// <param name="protection">已解析的保护上下文</param>
    /// <returns>前置防自锁死规则输入集合</returns>
    private static IReadOnlyList<HostFirewallRuleInput> BuildStandardAntiLockoutRuleInputs(
        ResolvedProtectionContext protection)
    {
        var list = new List<HostFirewallRuleInput>
        {
            new(Chain: "INPUT", Target: "ACCEPT", InInterface: "lo", Comment: "mistyberry-anti-lockout-lo"),
            new(Chain: "INPUT", Target: "ACCEPT", ConnectionStates: ["RELATED", "ESTABLISHED"], Comment: "mistyberry-anti-lockout-established"),
        };

        var protectedPorts = protection.SshPorts
            .Concat(protection.ManagementPorts)
            .Distinct()
            .OrderBy(static p => p)
            .Select(static p => p.ToString(CultureInfo.InvariantCulture))
            .ToArray();
        if (protectedPorts.Length > 0)
        {
            list.Add(new HostFirewallRuleInput(
                Chain: "INPUT",
                Target: "ACCEPT",
                Protocol: "tcp",
                DestinationPorts: string.Join(',', protectedPorts),
                Comment: "mistyberry-anti-lockout-mgmt"));
        }

        return list;
    }

    /// <summary>
    /// 向 restore 缓冲区写出更新了 INPUT 与 OUTPUT 但 100% 原样无损保留 FORWARD 与 DOCKER 等所有其余链的 filter 表
    /// </summary>
    /// <param name="builder">目标文本构建器</param>
    /// <param name="baselineFilter">原 filter 表快照</param>
    /// <param name="inputPolicy">新 INPUT 默认策略</param>
    /// <param name="compiledInputRules">新 INPUT 规则集合</param>
    /// <param name="outputPolicy">新 OUTPUT 默认策略</param>
    /// <param name="compiledOutputRules">新 OUTPUT 规则集合</param>
    private static void EmitUpdatedFilterTable(
        StringBuilder builder,
        ParsedIptablesTable baselineFilter,
        string inputPolicy,
        IReadOnlyList<HostFirewallRule> compiledInputRules,
        string outputPolicy,
        IReadOnlyList<HostFirewallRule> compiledOutputRules)
    {
        builder.Append("*filter\n");

        var hasInputHeader = false;
        var hasForwardHeader = false;
        var hasOutputHeader = false;

        foreach (var chain in baselineFilter.Chains)
        {
            if (chain.Name == "INPUT")
            {
                hasInputHeader = true;
                builder.Append(":INPUT ").Append(inputPolicy)
                    .Append(" [").Append(chain.PolicyPacketCount.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(chain.PolicyByteCount.ToString(CultureInfo.InvariantCulture)).Append("]\n");
            }
            else if (chain.Name == "OUTPUT")
            {
                hasOutputHeader = true;
                builder.Append(":OUTPUT ").Append(outputPolicy)
                    .Append(" [").Append(chain.PolicyPacketCount.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(chain.PolicyByteCount.ToString(CultureInfo.InvariantCulture)).Append("]\n");
            }
            else
            {
                if (chain.Name == "FORWARD")
                {
                    hasForwardHeader = true;
                }

                builder.Append(':').Append(chain.Name).Append(' ').Append(chain.Policy)
                    .Append(" [").Append(chain.PolicyPacketCount.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(chain.PolicyByteCount.ToString(CultureInfo.InvariantCulture)).Append("]\n");
            }
        }

        if (!hasInputHeader)
        {
            builder.Append(":INPUT ").Append(inputPolicy).Append(" [0:0]\n");
        }

        if (!hasForwardHeader)
        {
            builder.Append(":FORWARD ACCEPT [0:0]\n");
        }

        if (!hasOutputHeader)
        {
            builder.Append(":OUTPUT ").Append(outputPolicy).Append(" [0:0]\n");
        }

        // 先写出新的 INPUT 规则
        foreach (var rule in compiledInputRules)
        {
            builder.Append(rule.RawSpec).Append('\n');
        }

        // 再 100% 原样无损写出所有非编辑链 (FORWARD, DOCKER, DOCKER-USER, DOCKER-ISOLATION-*, ufw-* 等) 的原始规则行
        foreach (var chain in baselineFilter.Chains)
        {
            if (chain.Name is "INPUT" or "OUTPUT")
            {
                continue;
            }

            foreach (var preservedRule in chain.Rules)
            {
                builder.Append(preservedRule.RawSpec).Append('\n');
            }
        }

        // 最后写出 OUTPUT 链规则
        foreach (var rule in compiledOutputRules)
        {
            builder.Append(rule.RawSpec).Append('\n');
        }

        builder.Append("COMMIT\n");
    }

    /// <summary>
    /// 模拟单个探测数据包在 INPUT 链中的逐条匹配过程并判断最终裁决是否为 ACCEPT
    /// </summary>
    /// <param name="inputPolicy">INPUT 链默认策略</param>
    /// <param name="rules">INPUT 链有序规则</param>
    /// <param name="packet">待测试的探测包</param>
    /// <returns>最终被 ACCEPT 时返回 true, 被 DROP 或 REJECT 时返回 false</returns>
    private static bool SimulatesToAccept(
        string inputPolicy,
        IReadOnlyList<HostFirewallRule> rules,
        SimulatedPacket packet)
    {
        foreach (var rule in rules)
        {
            if (!DoesRuleMatchPacket(rule, packet))
            {
                continue;
            }

            var target = rule.Target.ToUpperInvariant();
            if (target == "ACCEPT")
            {
                return true;
            }

            if (target is "DROP" or "REJECT")
            {
                return false;
            }
        }

        return string.Equals(inputPolicy, "ACCEPT", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判断单条 INPUT 链规则是否匹配给定的探测数据包, 对未知自定义扩展模块按保守策略处理防止漏报锁死
    /// </summary>
    /// <param name="rule">防火墙规则</param>
    /// <param name="packet">模拟数据包</param>
    /// <returns>规则命中时返回 true</returns>
    private static bool DoesRuleMatchPacket(HostFirewallRule rule, SimulatedPacket packet)
    {
        var isAcceptTarget = string.Equals(rule.Target, "ACCEPT", StringComparison.OrdinalIgnoreCase);
        if (!rule.IsEditable)
        {
            // 含有未建模高级扩展模块的规则: 对 ACCEPT 不盲目乐观放行, 对 DROP/REJECT 保守视作可能继续命中条件
            if (isAcceptTarget)
            {
                return false;
            }
        }

        if (!string.IsNullOrEmpty(rule.InInterface))
        {
            var ifaceMatch = InterfaceMatches(rule.InInterface, packet.InInterface);
            if (rule.InInterfaceNegated ? ifaceMatch : !ifaceMatch)
            {
                return false;
            }
        }

        if (!string.IsNullOrEmpty(rule.Protocol) && !string.Equals(rule.Protocol, "all", StringComparison.OrdinalIgnoreCase))
        {
            var protoMatch = string.Equals(rule.Protocol, packet.Protocol, StringComparison.OrdinalIgnoreCase);
            if (rule.ProtocolNegated ? protoMatch : !protoMatch)
            {
                return false;
            }
        }

        if (!MatchesSimulatedAddress(rule.Source, rule.SourceNegated, packet.SourceIp, isAcceptTarget))
        {
            return false;
        }

        if (!MatchesSimulatedAddress(rule.Destination, rule.DestinationNegated, packet.DestinationIp, isAcceptTarget))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(rule.DestinationPorts))
        {
            if (!PortSpecMatches(rule.DestinationPorts, packet.DestinationPort))
            {
                return false;
            }
        }

        if (!string.IsNullOrEmpty(rule.SourcePorts))
        {
            // 探测包使用随机高源端口 49152
            if (!PortSpecMatches(rule.SourcePorts, 49152))
            {
                return false;
            }
        }

        if (rule.ConnectionStates.Count > 0)
        {
            if (!rule.ConnectionStates.Contains(packet.ConnectionState, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 判断规则网卡模式如 eth+ 或精确名称是否匹配探测包网卡
    /// </summary>
    /// <param name="ruleInterface">规则网卡表达式</param>
    /// <param name="packetInterface">探测包网卡名</param>
    /// <returns>匹配时返回 true</returns>
    private static bool InterfaceMatches(string ruleInterface, string packetInterface)
    {
        if (ruleInterface.EndsWith('+'))
        {
            var prefix = ruleInterface[..^1];
            return packetInterface.StartsWith(prefix, StringComparison.Ordinal);
        }

        return string.Equals(ruleInterface, packetInterface, StringComparison.Ordinal);
    }

    /// <summary>
    /// 判断规则 CIDR 条件是否覆盖模拟探测包地址; 当未知具体管理 IP 时要求 ACCEPT 规则必须全局通配而不受窄网段限制
    /// </summary>
    /// <param name="ruleAddress">规则 CIDR 或 IP</param>
    /// <param name="negated">规则是否带 ! 取反</param>
    /// <param name="packetIp">已知的管理端或本机 IPv4 地址, 未知时为 null</param>
    /// <param name="isAcceptRule">当前规则是否为 ACCEPT 放行规则</param>
    /// <returns>视为命中时返回 true</returns>
    private static bool MatchesSimulatedAddress(
        string? ruleAddress,
        bool negated,
        IPAddress? packetIp,
        bool isAcceptRule)
    {
        if (IsWildcardAddress(ruleAddress, negated: false))
        {
            return !negated;
        }

        if (packetIp is null)
        {
            // 未传入具体客户端 IP 时: 窄网段 ACCEPT 不能保证当前连接不断开, 而窄网段或反选 DROP 可能阻断管理源
            return !isAcceptRule;
        }

        if (!TryParseIpv4Cidr(ruleAddress!, out var network, out var mask))
        {
            return !isAcceptRule;
        }

        var ipValue = ReadIpv4Uint32(packetIp);
        var inSubnet = (ipValue & mask) == (network & mask);
        return negated ? !inSubnet : inSubnet;
    }

    /// <summary>
    /// 判断端口或 multiport 端口范围列表如 80,443,8080:8090 是否包含目标端口
    /// </summary>
    /// <param name="portSpec">端口列表字符串</param>
    /// <param name="port">待匹配端口号</param>
    /// <returns>命中时返回 true</returns>
    private static bool PortSpecMatches(string portSpec, int port)
    {
        var negated = portSpec.StartsWith('!');
        var clean = negated ? portSpec[1..].Trim() : portSpec;
        var matched = false;

        foreach (var part in clean.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = part.IndexOf(':');
            if (colon > 0)
            {
                if (int.TryParse(part[..colon], NumberStyles.Integer, CultureInfo.InvariantCulture, out var low)
                    && int.TryParse(part[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var high)
                    && port >= low && port <= high)
                {
                    matched = true;
                    break;
                }
            }
            else if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var single) && single == port)
            {
                matched = true;
                break;
            }
        }

        return negated ? !matched : matched;
    }

    /// <summary>
    /// 解析 iptables-save 链声明头如 :INPUT ACCEPT [12:960]
    /// </summary>
    /// <param name="line">以冒号开头的链声明行</param>
    /// <param name="chainName">输出链名称</param>
    /// <param name="policy">输出默认策略或 -</param>
    /// <param name="packetCount">输出包计数</param>
    /// <param name="byteCount">输出字节计数</param>
    /// <returns>解析成功返回 true</returns>
    private static bool TryParseChainHeader(
        string line,
        out string chainName,
        out string policy,
        out long packetCount,
        out long byteCount)
    {
        chainName = string.Empty;
        policy = "-";
        packetCount = 0;
        byteCount = 0;

        var parts = line[1..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        chainName = parts[0].Trim();
        policy = parts[1].Trim();
        if (parts.Length >= 3)
        {
            TryParseCounterBracket(parts[2], out packetCount, out byteCount);
        }

        return chainName.Length > 0;
    }

    /// <summary>
    /// 解析 iptables-save 单条带可选计数前缀的规则行并归入所属链构建器
    /// </summary>
    /// <param name="trimmedLine">单条规则行</param>
    /// <param name="tableName">所属表名称</param>
    /// <param name="chainLookup">表内链构建器字典</param>
    /// <returns>属于规则行并成功登记时返回 true</returns>
    private static bool TryParseRuleLine(
        string trimmedLine,
        string tableName,
        Dictionary<string, ParsedChainBuilder> chainLookup)
    {
        long pkts = 0;
        long bytes = 0;
        var spec = trimmedLine;

        if (spec.StartsWith('['))
        {
            var closeIdx = spec.IndexOf(']');
            if (closeIdx > 0)
            {
                TryParseCounterBracket(spec[..(closeIdx + 1)], out pkts, out bytes);
                spec = spec[(closeIdx + 1)..].TrimStart();
            }
        }

        if (!spec.StartsWith("-A ", StringComparison.Ordinal))
        {
            return false;
        }

        var tokens = TokenizeRuleArguments(spec);
        if (tokens.Count < 2 || tokens[0] != "-A")
        {
            return false;
        }

        var chainName = tokens[1];
        if (!chainLookup.TryGetValue(chainName, out var chainBuilder))
        {
            chainBuilder = new ParsedChainBuilder(chainName, "-", 0, 0);
            chainLookup[chainName] = chainBuilder;
        }

        var ruleIndex = chainBuilder.Rules.Count + 1;
        var parsedRule = string.Equals(tableName, "filter", StringComparison.Ordinal)
            ? ParseFilterRuleTokens(tokens, spec, chainName, ruleIndex, pkts, bytes)
            : new HostFirewallRule(
                RuleId: $"{tableName}:{chainName}-{ruleIndex}",
                Chain: chainName,
                Index: ruleIndex,
                Target: ExtractJumpTarget(tokens),
                Protocol: null,
                ProtocolNegated: false,
                Source: null,
                SourceNegated: false,
                Destination: null,
                DestinationNegated: false,
                InInterface: null,
                InInterfaceNegated: false,
                OutInterface: null,
                OutInterfaceNegated: false,
                SourcePorts: null,
                DestinationPorts: null,
                ConnectionStates: [],
                IcmpType: null,
                Comment: null,
                PacketCount: pkts,
                ByteCount: bytes,
                HumanSummary: $"{tableName} 表 {chainName} 链原生规则",
                RawSpec: spec,
                IsEditable: false);

        chainBuilder.Rules.Add(parsedRule);
        return true;
    }

    /// <summary>
    /// 解析单条无前缀计数器的 filter 表 -A 规则表达式
    /// </summary>
    /// <param name="rawSpec">以 -A 开头的规则表达式</param>
    /// <param name="chainName">链名</param>
    /// <param name="index">链内序号</param>
    /// <param name="packetCount">包计数</param>
    /// <param name="byteCount">字节计数</param>
    /// <returns>结构化规则对象</returns>
    private static HostFirewallRule ParseSingleFilterRuleSpec(
        string rawSpec,
        string chainName,
        int index,
        long packetCount,
        long byteCount)
    {
        var tokens = TokenizeRuleArguments(rawSpec);
        return ParseFilterRuleTokens(tokens, rawSpec, chainName, index, packetCount, byteCount);
    }

    /// <summary>
    /// 将分词后的 filter 表规则参数序列解析为结构化 AST 节点与中文白话摘要
    /// </summary>
    /// <param name="tokens">分词后的参数列表</param>
    /// <param name="rawSpec">不含前缀计数器的原始 -A 规则行</param>
    /// <param name="chainName">所属链名</param>
    /// <param name="index">从 1 开始的序号</param>
    /// <param name="packetCount">已匹配包计数</param>
    /// <param name="byteCount">已匹配字节数</param>
    /// <returns>结构化防火墙规则对象</returns>
    private static HostFirewallRule ParseFilterRuleTokens(
        IReadOnlyList<string> tokens,
        string rawSpec,
        string chainName,
        int index,
        long packetCount,
        long byteCount)
    {
        var target = "RETURN";
        string? protocol = null;
        var protocolNegated = false;
        string? source = null;
        var sourceNegated = false;
        string? destination = null;
        var destinationNegated = false;
        string? inInterface = null;
        var inInterfaceNegated = false;
        string? outInterface = null;
        var outInterfaceNegated = false;
        string? sourcePorts = null;
        string? destinationPorts = null;
        var states = new List<string>();
        string? icmpType = null;
        string? comment = null;
        var hasUnsupportedExtension = false;

        var pendingNegation = false;
        for (var i = 2; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token == "!")
            {
                pendingNegation = !pendingNegation;
                continue;
            }

            var negated = pendingNegation;
            pendingNegation = false;

            switch (token)
            {
                case "-j" or "--jump" or "-g" or "--goto" when i + 1 < tokens.Count:
                    target = tokens[++i];
                    if (token is "-g" or "--goto")
                    {
                        hasUnsupportedExtension = true;
                    }

                    break;
                case "-p" or "--protocol" when i + 1 < tokens.Count:
                    protocol = ReadNextRespectingInlineNegation(tokens, ref i, ref negated).ToLowerInvariant();
                    protocolNegated = negated;
                    break;
                case "-s" or "--source" or "--src" when i + 1 < tokens.Count:
                    source = NormalizeParsedAddress(ReadNextRespectingInlineNegation(tokens, ref i, ref negated));
                    sourceNegated = negated;
                    break;
                case "-d" or "--destination" or "--dst" when i + 1 < tokens.Count:
                    destination = NormalizeParsedAddress(ReadNextRespectingInlineNegation(tokens, ref i, ref negated));
                    destinationNegated = negated;
                    break;
                case "-i" or "--in-interface" when i + 1 < tokens.Count:
                    inInterface = ReadNextRespectingInlineNegation(tokens, ref i, ref negated);
                    inInterfaceNegated = negated;
                    break;
                case "-o" or "--out-interface" when i + 1 < tokens.Count:
                    outInterface = ReadNextRespectingInlineNegation(tokens, ref i, ref negated);
                    outInterfaceNegated = negated;
                    break;
                case "--dport" or "--destination-port" or "--dports" or "--destination-ports" when i + 1 < tokens.Count:
                {
                    var portVal = ReadNextRespectingInlineNegation(tokens, ref i, ref negated);
                    destinationPorts = negated ? $"!{portVal}" : portVal;
                    break;
                }
                case "--sport" or "--source-port" or "--sports" or "--source-ports" when i + 1 < tokens.Count:
                {
                    var portVal = ReadNextRespectingInlineNegation(tokens, ref i, ref negated);
                    sourcePorts = negated ? $"!{portVal}" : portVal;
                    break;
                }
                case "--ctstate" or "--state" when i + 1 < tokens.Count:
                {
                    var rawStates = ReadNextRespectingInlineNegation(tokens, ref i, ref negated);
                    if (negated)
                    {
                        hasUnsupportedExtension = true;
                    }

                    foreach (var st in rawStates.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var upper = st.ToUpperInvariant();
                        if (!states.Contains(upper, StringComparer.Ordinal))
                        {
                            states.Add(upper);
                        }
                    }

                    break;
                }
                case "--icmp-type" when i + 1 < tokens.Count:
                    icmpType = ReadNextRespectingInlineNegation(tokens, ref i, ref negated);
                    if (negated)
                    {
                        hasUnsupportedExtension = true;
                    }

                    break;
                case "--comment" when i + 1 < tokens.Count:
                    comment = tokens[++i];
                    break;
                case "-c" or "--set-counters" when i + 2 < tokens.Count:
                {
                    if (long.TryParse(tokens[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var inlinePkts))
                    {
                        packetCount = inlinePkts;
                    }

                    if (long.TryParse(tokens[i + 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var inlineBytes))
                    {
                        byteCount = inlineBytes;
                    }

                    i += 2;
                    break;
                }
                case "-m" or "--match" when i + 1 < tokens.Count:
                {
                    var moduleName = tokens[++i].ToLowerInvariant();
                    if (moduleName is not ("tcp" or "udp" or "icmp" or "multiport" or "conntrack" or "state" or "comment"))
                    {
                        hasUnsupportedExtension = true;
                    }

                    break;
                }
                default:
                    hasUnsupportedExtension = true;
                    break;
            }
        }

        var isEditableChain = EditableFilterChains.Contains(chainName);
        var isEditable = isEditableChain
                         && !hasUnsupportedExtension
                         && AllowedRuleTargets.Contains(target.ToUpperInvariant());

        var humanSummary = BuildHumanSummary(
            chainName,
            target,
            protocol,
            protocolNegated,
            source,
            sourceNegated,
            destination,
            destinationNegated,
            inInterface,
            inInterfaceNegated,
            outInterface,
            outInterfaceNegated,
            sourcePorts,
            destinationPorts,
            states,
            icmpType,
            comment);

        return new HostFirewallRule(
            RuleId: $"{chainName}-{index.ToString(CultureInfo.InvariantCulture)}",
            Chain: chainName,
            Index: index,
            Target: target,
            Protocol: protocol,
            ProtocolNegated: protocolNegated,
            Source: source,
            SourceNegated: sourceNegated,
            Destination: destination,
            DestinationNegated: destinationNegated,
            InInterface: inInterface,
            InInterfaceNegated: inInterfaceNegated,
            OutInterface: outInterface,
            OutInterfaceNegated: outInterfaceNegated,
            SourcePorts: sourcePorts,
            DestinationPorts: destinationPorts,
            ConnectionStates: states,
            IcmpType: icmpType,
            Comment: comment,
            PacketCount: packetCount,
            ByteCount: byteCount,
            HumanSummary: humanSummary,
            RawSpec: rawSpec,
            IsEditable: isEditable);
    }

    /// <summary>
    /// 读取选项后的参数值并兼容旧式 -s ! 10.0.0.0/8 行内取反写法
    /// </summary>
    /// <param name="tokens">参数序列</param>
    /// <param name="index">当前下标引用</param>
    /// <param name="negated">取反标记引用</param>
    /// <returns>实际参数值</returns>
    private static string ReadNextRespectingInlineNegation(
        IReadOnlyList<string> tokens,
        ref int index,
        ref bool negated)
    {
        var next = tokens[++index];
        if (next == "!" && index + 1 < tokens.Count)
        {
            negated = !negated;
            next = tokens[++index];
        }

        return next;
    }

    /// <summary>
    /// 从非 filter 表规则参数序列中快速提取 -j 或 -g 动作目标名称
    /// </summary>
    /// <param name="tokens">分词后的参数列表</param>
    /// <returns>目标名称</returns>
    private static string ExtractJumpTarget(IReadOnlyList<string> tokens)
    {
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i] is "-j" or "--jump" or "-g" or "--goto")
            {
                return tokens[i + 1];
            }
        }

        return "RETURN";
    }

    /// <summary>
    /// 支持双引号与反斜杠转义的 iptables 规则行分词器
    /// </summary>
    /// <param name="spec">规则行字符串</param>
    /// <returns>剥离外层引号后的参数列表</returns>
    internal static List<string> TokenizeRuleArguments(string spec)
    {
        var tokens = new List<string>(16);
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < spec.Length; i++)
        {
            var ch = spec[i];
            if (inQuotes)
            {
                if (ch == '\\' && i + 1 < spec.Length)
                {
                    current.Append(spec[++i]);
                }
                else if (ch == '"')
                {
                    inQuotes = false;
                }
                else
                {
                    current.Append(ch);
                }

                continue;
            }

            if (ch == '"')
            {
                inQuotes = true;
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    /// <summary>
    /// 解析形如 [120:9840] 的包与字节计数器括号表达式
    /// </summary>
    /// <param name="bracketText">方括号文本</param>
    /// <param name="packets">输出包数</param>
    /// <param name="bytes">输出字节数</param>
    /// <returns>解析成功返回 true</returns>
    private static bool TryParseCounterBracket(string bracketText, out long packets, out long bytes)
    {
        packets = 0;
        bytes = 0;
        if (bracketText.Length < 5 || bracketText[0] != '[' || bracketText[^1] != ']')
        {
            return false;
        }

        var inner = bracketText[1..^1];
        var colon = inner.IndexOf(':');
        if (colon <= 0)
        {
            return false;
        }

        var okPkts = long.TryParse(inner[..colon], NumberStyles.Integer, CultureInfo.InvariantCulture, out packets);
        var okBytes = long.TryParse(inner[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out bytes);
        return okPkts && okBytes;
    }

    /// <summary>
    /// 校验内置链默认策略为 ACCEPT 或 DROP
    /// </summary>
    /// <param name="policy">策略字符串</param>
    /// <param name="chainName">链名称</param>
    /// <returns>大写规范化策略</returns>
    private static string NormalizeChainPolicy(string? policy, string chainName)
    {
        var upper = (policy ?? string.Empty).Trim().ToUpperInvariant();
        if (!AllowedChainPolicies.Contains(upper))
        {
            throw new HostBridgeException(400, "invalid_firewall_policy", $"{chainName} 链默认策略仅支持 ACCEPT 或 DROP");
        }

        return upper;
    }

    /// <summary>
    /// 规范化协议名称并在指定了端口条件但未填协议时默认回填 tcp
    /// </summary>
    /// <param name="protocol">输入协议</param>
    /// <param name="destinationPorts">目的端口</param>
    /// <param name="sourcePorts">源端口</param>
    /// <returns>规范化小写协议或 null</returns>
    private static string? NormalizeProtocol(string? protocol, string? destinationPorts, string? sourcePorts)
    {
        var hasPorts = !string.IsNullOrWhiteSpace(destinationPorts) || !string.IsNullOrWhiteSpace(sourcePorts);
        if (string.IsNullOrWhiteSpace(protocol))
        {
            return hasPorts ? "tcp" : null;
        }

        var lower = protocol.Trim().ToLowerInvariant();
        if (!AllowedProtocols.Contains(lower))
        {
            throw new HostBridgeException(400, "invalid_firewall_protocol", $"协议 '{protocol}' 不受支持, 仅允许 tcp, udp, icmp 或 all");
        }

        if (hasPorts && lower is not ("tcp" or "udp"))
        {
            throw new HostBridgeException(400, "firewall_port_requires_tcp_udp", "指定端口匹配条件时协议必须为 tcp 或 udp");
        }

        return lower;
    }

    /// <summary>
    /// 校验并将可选带 ! 取反前缀的网卡名称追加到 iptables 参数列表中
    /// </summary>
    /// <param name="args">目标参数列表</param>
    /// <param name="flag">网卡标志 -i 或 -o</param>
    /// <param name="rawInterface">输入网卡表达式</param>
    /// <param name="allowedInChain">当前链是否允许该方向网卡标志</param>
    private static void AppendNegatableInterface(List<string> args, string flag, string? rawInterface, bool allowedInChain)
    {
        if (string.IsNullOrWhiteSpace(rawInterface))
        {
            return;
        }

        if (!allowedInChain)
        {
            throw new HostBridgeException(400, "invalid_firewall_interface_direction", $"当前链不支持 {flag} 网卡方向条件");
        }

        var (negated, token) = SplitLeadingNegation(rawInterface);
        if (token.Length > 16 || !token.All(static ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' or '.' or '+'))
        {
            throw new HostBridgeException(400, "invalid_firewall_interface", $"网卡名称 '{rawInterface}' 格式不合法");
        }

        if (negated)
        {
            args.Add("!");
        }

        args.Add(flag);
        args.Add(token);
    }

    /// <summary>
    /// 校验并将可选带 ! 取反前缀的 IPv4 地址或 CIDR 网段追加到 iptables 参数列表中
    /// </summary>
    /// <param name="args">目标参数列表</param>
    /// <param name="flag">地址标志 -s 或 -d</param>
    /// <param name="rawAddress">输入地址文本</param>
    /// <param name="label">中文错误提示标签</param>
    private static void AppendNegatableAddress(List<string> args, string flag, string? rawAddress, string label)
    {
        if (string.IsNullOrWhiteSpace(rawAddress))
        {
            return;
        }

        var (negated, token) = SplitLeadingNegation(rawAddress);
        if (!negated && (string.Equals(token, "any", StringComparison.OrdinalIgnoreCase) || token is "0.0.0.0/0" or "*"))
        {
            return;
        }

        if (!TryParseIpv4Cidr(token, out _, out _))
        {
            throw new HostBridgeException(400, "invalid_firewall_address", $"{label} '{rawAddress}' 必须是有效的 IPv4 地址或 CIDR 网段");
        }

        if (negated)
        {
            args.Add("!");
        }

        args.Add(flag);
        args.Add(token);
    }

    /// <summary>
    /// 校验单端口, 端口区间或多端口表达式并自动选择单端口标志或 -m multiport 标志写入参数列表
    /// </summary>
    /// <param name="args">目标参数列表</param>
    /// <param name="protocol">已规范化协议</param>
    /// <param name="singleFlag">单端口标志如 --dport</param>
    /// <param name="multiFlag">多端口标志如 --dports</param>
    /// <param name="rawPorts">输入端口字符串</param>
    /// <param name="label">中文标签</param>
    private static void AppendPortMatch(
        List<string> args,
        string? protocol,
        string singleFlag,
        string multiFlag,
        string? rawPorts,
        string label)
    {
        if (string.IsNullOrWhiteSpace(rawPorts))
        {
            return;
        }

        if (protocol is not ("tcp" or "udp"))
        {
            throw new HostBridgeException(400, "firewall_port_requires_tcp_udp", $"配置{label}必须同时选择 tcp 或 udp 协议");
        }

        var (negated, clean) = SplitLeadingNegation(rawPorts);
        var normalizedClean = clean.Replace('-', ':');
        var parts = normalizedClean.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return;
        }

        var portSlotsUsed = 0;
        var canonicalParts = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            var colon = part.IndexOf(':');
            if (colon > 0)
            {
                if (!int.TryParse(part[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out var low)
                    || !int.TryParse(part[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var high)
                    || low is < 1 or > 65535
                    || high is < 1 or > 65535
                    || low > high)
                {
                    throw new HostBridgeException(400, "invalid_firewall_port_range", $"{label}范围 '{part}' 无效, 端口须在 1 至 65535 之间");
                }

                portSlotsUsed += 2;
                canonicalParts.Add($"{low.ToString(CultureInfo.InvariantCulture)}:{high.ToString(CultureInfo.InvariantCulture)}");
            }
            else
            {
                if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var single)
                    || single is < 1 or > 65535)
                {
                    throw new HostBridgeException(400, "invalid_firewall_port", $"{label} '{part}' 无效, 端口须在 1 至 65535 之间");
                }

                portSlotsUsed += 1;
                canonicalParts.Add(single.ToString(CultureInfo.InvariantCulture));
            }
        }

        if (canonicalParts.Count > 1 && portSlotsUsed > 15)
        {
            throw new HostBridgeException(400, "firewall_multiport_limit_exceeded", "单条 iptables multiport 规则最多容纳 15 个端口槽位 (区间占 2 个槽位)");
        }

        if (canonicalParts.Count == 1)
        {
            args.Add("-m");
            args.Add(protocol);
            if (negated)
            {
                args.Add("!");
            }

            args.Add(singleFlag);
            args.Add(canonicalParts[0]);
        }
        else
        {
            args.Add("-m");
            args.Add("multiport");
            if (negated)
            {
                args.Add("!");
            }

            args.Add(multiFlag);
            args.Add(string.Join(',', canonicalParts));
        }
    }

    /// <summary>
    /// 拆分可选前导 ! 取反符号与主体文本
    /// </summary>
    /// <param name="raw">原始输入</param>
    /// <returns>是否取反与去除空白的主体元组</returns>
    private static (bool Negated, string Value) SplitLeadingNegation(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith('!'))
        {
            return (true, trimmed[1..].Trim());
        }

        return (false, trimmed);
    }

    /// <summary>
    /// 校验简单标识符如 ICMP 类型仅含字母数字与连字符
    /// </summary>
    /// <param name="raw">原始输入</param>
    /// <param name="label">错误提示名称</param>
    /// <returns>合法标识符</returns>
    private static string ValidateSimpleToken(string raw, string label)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length is 0 or > 32
            || !trimmed.All(static ch => char.IsLetterOrDigit(ch) || ch is '-' or '/' or '_'))
        {
            throw new HostBridgeException(400, "invalid_firewall_field", $"{label} '{raw}' 格式不合法");
        }

        return trimmed;
    }

    /// <summary>
    /// 净化规则备注去除控制字符与双引号并截断至内核 xt_comment 255 字节上限内
    /// </summary>
    /// <param name="comment">原始备注</param>
    /// <returns>安全单行备注</returns>
    private static string SanitizeComment(string comment)
    {
        var sb = new StringBuilder(comment.Length);
        foreach (var ch in comment.Trim())
        {
            if (ch is '\r' or '\n' or '\0')
            {
                continue;
            }

            sb.Append(ch == '"' ? '\'' : ch);
            if (sb.Length >= 120)
            {
                break;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 为包含空白字符的参数添加双引号包裹以符合 iptables-restore 语法
    /// </summary>
    /// <param name="value">参数文本</param>
    /// <returns>必要时加引号的参数字符串</returns>
    private static string FormatPossiblyQuotedArg(string value) =>
        value.Any(char.IsWhiteSpace) ? $"\"{value}\"" : value;

    /// <summary>
    /// 规范化解析出的 IPv4 地址去除冗余的 /32 主机后缀或将 0.0.0.0/0 归一为 null 通配
    /// </summary>
    /// <param name="raw">原始地址字段</param>
    /// <returns>规范化地址或 null</returns>
    private static string? NormalizeParsedAddress(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed is "0.0.0.0/0" or "0.0.0.0/0.0.0.0")
        {
            return null;
        }

        if (trimmed.EndsWith("/32", StringComparison.Ordinal))
        {
            return trimmed[..^3];
        }

        return trimmed;
    }

    /// <summary>
    /// 判断地址条件是否等价于任意来源或任意目的通配
    /// </summary>
    /// <param name="address">地址文本</param>
    /// <param name="negated">是否取反</param>
    /// <returns>通配任意地址时返回 true</returns>
    private static bool IsWildcardAddress(string? address, bool negated) =>
        !negated && (string.IsNullOrWhiteSpace(address) || address is "0.0.0.0/0" or "any" or "*");

    /// <summary>
    /// 生成源或目的地址的中文自然语言短语
    /// </summary>
    /// <param name="address">地址或网段</param>
    /// <param name="negated">是否取反</param>
    /// <param name="isSource">是否为源地址</param>
    /// <returns>中文短语</returns>
    private static string DescribeAddress(string? address, bool negated, bool isSource)
    {
        if (IsWildcardAddress(address, negated))
        {
            return isSource ? "任意来源" : "任意目标";
        }

        var clean = string.IsNullOrWhiteSpace(address) ? "0.0.0.0/0" : address;
        if (negated)
        {
            return isSource ? $"除 {clean} 外的来源" : $"除 {clean} 外的目标";
        }

        return isSource ? $"来源 {clean}" : $"目标 {clean}";
    }

    /// <summary>
    /// 在存在用户备注且不为系统内部标记时追加中文括号备注提示
    /// </summary>
    /// <param name="summary">主体白话摘要</param>
    /// <param name="comment">可选备注</param>
    /// <returns>拼接后的白话摘要</returns>
    private static string AppendOptionalComment(string summary, string? comment)
    {
        if (string.IsNullOrWhiteSpace(comment)
            || comment.StartsWith("mistyberry-anti-lockout-", StringComparison.Ordinal))
        {
            return summary;
        }

        return $"{summary} [{comment.Trim()}]";
    }

    /// <summary>
    /// 解析 IPv4 单地址或 CIDR 网段为 32 位无符号网络号与子网掩码
    /// </summary>
    /// <param name="input">IPv4 或 CIDR 字符串</param>
    /// <param name="network">输出 32 位主机序网络整数</param>
    /// <param name="mask">输出 32 位主机序掩码整数</param>
    /// <returns>合法 IPv4 或 CIDR 时返回 true</returns>
    internal static bool TryParseIpv4Cidr(string input, out uint network, out uint mask)
    {
        network = 0;
        mask = uint.MaxValue;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var trimmed = input.Trim();
        var slash = trimmed.IndexOf('/');
        var ipPart = slash >= 0 ? trimmed[..slash] : trimmed;
        if (!IPAddress.TryParse(ipPart, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        // 确保为严格四段点分十进制而非单数字简写
        if (ipPart.Count(static c => c == '.') != 3)
        {
            return false;
        }

        if (slash >= 0)
        {
            var prefixPart = trimmed[(slash + 1)..];
            if (!int.TryParse(prefixPart, NumberStyles.None, CultureInfo.InvariantCulture, out var prefixLen)
                || prefixLen is < 0 or > 32)
            {
                return false;
            }

            mask = prefixLen == 0 ? 0u : uint.MaxValue << (32 - prefixLen);
        }

        network = ReadIpv4Uint32(ip) & mask;
        return true;
    }

    /// <summary>
    /// 解析非回环 IPv4 地址并在遇到 IPv4 映射 IPv6 或 127.0.0.0/8 回环时安全归一或返回 null
    /// </summary>
    /// <param name="rawIp">原始 IP 文本</param>
    /// <returns>非回环 IPv4 地址或 null</returns>
    private static IPAddress? TryParseNonLoopbackIpv4(string? rawIp)
    {
        if (string.IsNullOrWhiteSpace(rawIp))
        {
            return null;
        }

        var trimmed = rawIp.Trim();
        if (!IPAddress.TryParse(trimmed, out var parsed))
        {
            return null;
        }

        if (parsed.IsIPv4MappedToIPv6)
        {
            parsed = parsed.MapToIPv4();
        }

        if (parsed.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(parsed))
        {
            return null;
        }

        return parsed;
    }

    /// <summary>
    /// 将 IPv4 地址转换为大端无符号 32 位整数以便按位执行子网掩码运算
    /// </summary>
    /// <param name="ipv4">IPv4 地址实例</param>
    /// <returns>32 位无符号整数</returns>
    private static uint ReadIpv4Uint32(IPAddress ipv4)
    {
        Span<byte> bytes = stackalloc byte[4];
        _ = ipv4.TryWriteBytes(bytes, out _);
        return BinaryPrimitives.ReadUInt32BigEndian(bytes);
    }

    /// <summary>
    /// 从单个 sshd_config 配置文件中收集所有未注释的 Port 指令端口号
    /// </summary>
    /// <param name="path">配置文件路径</param>
    /// <param name="ports">端口输出集合</param>
    private static void TryCollectSshConfigPorts(string path, List<int> ports)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            foreach (var rawLine in File.ReadLines(path))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                var tokens = line.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length >= 2
                    && string.Equals(tokens[0], "Port", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(tokens[1], NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                    && port is > 0 and <= 65535
                    && !ports.Contains(port))
                {
                    ports.Add(port);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// 创建包含默认 ACCEPT 三条内置链的空白 filter 表节点
    /// </summary>
    /// <returns>默认空白 filter 表结构</returns>
    private static ParsedIptablesTable CreateDefaultEmptyFilterTable()
    {
        HostFirewallChain[] chains =
        [
            new("INPUT", "ACCEPT", 0, 0, IsBuiltIn: true, IsEditable: true, IsProtectedSystemChain: false, Rules: []),
            new("FORWARD", "ACCEPT", 0, 0, IsBuiltIn: true, IsEditable: false, IsProtectedSystemChain: true, Rules: []),
            new("OUTPUT", "ACCEPT", 0, 0, IsBuiltIn: true, IsEditable: true, IsProtectedSystemChain: false, Rules: []),
        ];
        string[] rawLines =
        [
            ":INPUT ACCEPT [0:0]",
            ":FORWARD ACCEPT [0:0]",
            ":OUTPUT ACCEPT [0:0]",
        ];
        return new ParsedIptablesTable("filter", rawLines, chains);
    }

    /// <summary>
    /// 判断链名称是否属于 DOCKER 或 CNI 等严禁人工破坏的受保护系统与容器网络链
    /// </summary>
    /// <param name="chainName">链名称</param>
    /// <returns>属于受保护链时返回 true</returns>
    private static bool IsProtectedChainName(string chainName) =>
        chainName == "FORWARD"
        || chainName.StartsWith("DOCKER", StringComparison.OrdinalIgnoreCase)
        || chainName.StartsWith("CNI-", StringComparison.OrdinalIgnoreCase)
        || chainName.StartsWith("KUBE-", StringComparison.OrdinalIgnoreCase)
        || chainName.StartsWith("cali-", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 表示防自锁死包路径模拟使用的虚拟入站探测数据包
    /// </summary>
    /// <param name="InInterface">入站网卡名</param>
    /// <param name="Protocol">传输协议名</param>
    /// <param name="SourceIp">可选源 IPv4 地址</param>
    /// <param name="DestinationIp">可选目的 IPv4 地址</param>
    /// <param name="DestinationPort">目的端口号</param>
    /// <param name="ConnectionState">conntrack 连接状态</param>
    private readonly record struct SimulatedPacket(
        string InInterface,
        string Protocol,
        IPAddress? SourceIp,
        IPAddress? DestinationIp,
        int DestinationPort,
        string ConnectionState);

    /// <summary>
    /// 在语法树解析期间收集单条链头与有序规则的可变构建器
    /// </summary>
    /// <param name="name">链名称</param>
    /// <param name="policy">默认策略或 -</param>
    /// <param name="policyPackets">策略包计数</param>
    /// <param name="policyBytes">策略字节计数</param>
    private sealed class ParsedChainBuilder(string name, string policy, long policyPackets, long policyBytes)
    {
        /// <summary>
        /// 获取链内累积解析的规则列表
        /// </summary>
        public List<HostFirewallRule> Rules { get; } = [];

        /// <summary>
        /// 构建不可变的防火墙链契约对象
        /// </summary>
        /// <returns>不可变防火墙链模型</returns>
        public HostFirewallChain Build() =>
            new(
                Name: name,
                Policy: policy,
                PolicyPacketCount: policyPackets,
                PolicyByteCount: policyBytes,
                IsBuiltIn: policy != "-",
                IsEditable: EditableFilterChains.Contains(name),
                IsProtectedSystemChain: IsProtectedChainName(name),
                Rules: Rules.ToArray());
    }
}

/// <summary>
/// 表示完整解析后的多表无损 iptables-save 内存语法树文档
/// </summary>
/// <param name="Tables">按原始出现顺序排列的全部表集合</param>
public sealed record ParsedIptablesDocument(IReadOnlyList<ParsedIptablesTable> Tables);

/// <summary>
/// 表示 iptables-save 中的单张表及其逐行原始快照与结构化链集合
/// </summary>
/// <param name="TableName">表名称如 filter, nat 或 mangle</param>
/// <param name="RawLines">表内不含 *table 与 COMMIT 的完整原始行数组以供 100% 无损回放</param>
/// <param name="Chains">表内解析出的链与规则集合</param>
public sealed record ParsedIptablesTable(
    string TableName,
    IReadOnlyList<string> RawLines,
    IReadOnlyList<HostFirewallChain> Chains);

/// <summary>
/// 表示已完成规范化与默认回退填充的防自锁死校验保护上下文
/// </summary>
/// <param name="SshPorts">必须放行的 SSH 端口集合</param>
/// <param name="ManagementPorts">必须放行的管理台端口集合</param>
/// <param name="ClientIp">非回环管理客户端源 IPv4 地址</param>
/// <param name="LocalManagementIp">非回环宿主机管理网卡 IPv4 地址</param>
public sealed record ResolvedProtectionContext(
    IReadOnlyList<int> SshPorts,
    IReadOnlyList<int> ManagementPorts,
    IPAddress? ClientIp,
    IPAddress? LocalManagementIp);
