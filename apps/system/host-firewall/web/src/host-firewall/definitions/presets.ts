import {
  buildClientHumanSummary,
  compilePreviewRawSpec,
  isValidAddressOrCidr,
  isValidPortExpression,
  nextDraftRuleId,
  reindexChainRules,
} from "./formatters";
import type {
  FirewallChainDraft,
  FirewallRuleRow,
  RulePlacement,
  ScenarioPresetId,
  ScenarioPresetParams,
} from "./types";

export interface BuiltPresetOutcome {
  targetChain: "INPUT" | "DOCKER-USER";
  placement: RulePlacement;
  rules: FirewallRuleRow[];
  validationError?: string;
}

function makeDraftRule(input: {
  chain: "INPUT" | "DOCKER-USER";
  target: "ACCEPT" | "DROP" | "REJECT";
  protocol: "all" | "tcp" | "udp" | "icmp";
  source?: string | null;
  destination?: string | null;
  inInterface?: string | null;
  destinationPorts?: string | null;
  connectionStates?: string[];
  comment: string;
}): FirewallRuleRow {
  const states = input.connectionStates ?? [];
  const spec = {
    chain: input.chain,
    target: input.target,
    protocol: input.protocol,
    source: input.source ?? null,
    destination: input.destination ?? null,
    inInterface: input.inInterface ?? null,
    outInterface: null,
    sourcePorts: null,
    destinationPorts: input.destinationPorts ?? null,
    connectionStates: states,
    comment: input.comment,
  };
  const isProtected =
    input.inInterface === "lo" || (states.includes("ESTABLISHED") && input.target === "ACCEPT");

  return {
    id: nextDraftRuleId(input.chain),
    chain: input.chain,
    index: 1,
    target: input.target,
    protocol: input.protocol,
    source: input.source ?? null,
    destination: input.destination ?? null,
    inInterface: input.inInterface ?? null,
    outInterface: null,
    sourcePorts: null,
    destinationPorts: input.destinationPorts ?? null,
    connectionStates: states,
    comment: input.comment,
    rawSpec: compilePreviewRawSpec(spec),
    packets: 0,
    bytes: 0,
    editable: true,
    protected: isProtected,
    humanSummary: buildClientHumanSummary(spec),
    origin: "draft-added",
    dirty: true,
  };
}

export function buildScenarioPresetRules(
  presetId: ScenarioPresetId,
  params: ScenarioPresetParams,
): BuiltPresetOutcome {
  switch (presetId) {
    case "web-services": {
      return {
        targetChain: "INPUT",
        placement: "append",
        rules: [
          makeDraftRule({
            chain: "INPUT",
            target: "ACCEPT",
            protocol: "tcp",
            destinationPorts: "80,443",
            comment: "场景向导: 放行 Web 服务 (HTTP/HTTPS)",
          }),
        ],
      };
    }

    case "subnet-port": {
      const cidr = params.subnetCidr.trim();
      const ports = params.targetPort.trim();
      if (!isValidAddressOrCidr(cidr)) {
        return {
          targetChain: "INPUT",
          placement: "append",
          rules: [],
          validationError: "请输入有效的内网/VPN IP 或 CIDR 网段（如 10.99.0.0/24）",
        };
      }
      if (!isValidPortExpression(ports)) {
        return {
          targetChain: "INPUT",
          placement: "append",
          rules: [],
          validationError: "请输入有效的目标端口或范围（如 5432 或 8000:8010）",
        };
      }
      const rules: FirewallRuleRow[] = [
        makeDraftRule({
          chain: "INPUT",
          target: "ACCEPT",
          protocol: params.protocol,
          source: cidr,
          destinationPorts: ports,
          comment: `场景向导: 允许内网 ${cidr} 访问端口 ${ports}`,
        }),
      ];
      if (params.dropOtherSources) {
        rules.push(
          makeDraftRule({
            chain: "INPUT",
            target: "DROP",
            protocol: params.protocol,
            destinationPorts: ports,
            comment: `场景向导: 拦截非授权网段访问端口 ${ports}`,
          }),
        );
      }
      return {
        targetChain: "INPUT",
        placement: "append",
        rules,
      };
    }

    case "block-ip": {
      const suspicious = params.suspiciousSource.trim();
      const ports = params.suspiciousPorts.trim();
      if (!isValidAddressOrCidr(suspicious)) {
        return {
          targetChain: "INPUT",
          placement: "prepend",
          rules: [],
          validationError: "请输入需要封禁的可疑 IP 或 CIDR 网段（如 203.0.113.45）",
        };
      }
      if (ports && !isValidPortExpression(ports)) {
        return {
          targetChain: "INPUT",
          placement: "prepend",
          rules: [],
          validationError: "限制封禁端口格式无效，留空表示整机封禁该 IP 所有端口",
        };
      }
      return {
        targetChain: "INPUT",
        placement: "prepend",
        rules: [
          makeDraftRule({
            chain: "INPUT",
            target: "DROP",
            protocol: ports ? "tcp" : "all",
            source: suspicious,
            destinationPorts: ports || null,
            comment: `场景向导: 置顶封禁可疑来源 ${suspicious}`,
          }),
        ],
      };
    }

    case "loopback-established": {
      return {
        targetChain: "INPUT",
        placement: "prepend",
        rules: [
          makeDraftRule({
            chain: "INPUT",
            target: "ACCEPT",
            protocol: "all",
            inInterface: "lo",
            comment: "场景向导: 允许本机回环接口通信",
          }),
          makeDraftRule({
            chain: "INPUT",
            target: "ACCEPT",
            protocol: "all",
            connectionStates: ["RELATED", "ESTABLISHED"],
            comment: "场景向导: 允许已建立与关联连接回包",
          }),
        ],
      };
    }

    case "docker-user-restrict": {
      const subnet = params.dockerAllowedSubnet.trim();
      const extIface = params.dockerExternalInterface.trim();
      const ports = params.dockerContainerPorts.trim();
      if (!isValidAddressOrCidr(subnet)) {
        return {
          targetChain: "DOCKER-USER",
          placement: "prepend",
          rules: [],
          validationError: "请输入允许访问 Docker 映射端口的受信内网/VPN 网段（如 10.99.0.0/24）",
        };
      }
      if (extIface && !/^[A-Za-z0-9_.+-]{1,32}$/.test(extIface)) {
        return {
          targetChain: "DOCKER-USER",
          placement: "prepend",
          rules: [],
          validationError: "外部网卡名称格式不正确（如 eth0、ens3，留空则按非内网来源拦截）",
        };
      }
      if (ports && !isValidPortExpression(ports)) {
        return {
          targetChain: "DOCKER-USER",
          placement: "prepend",
          rules: [],
          validationError: "容器端口范围格式无效，留空表示保护全部 Docker 映射端口",
        };
      }

      const rules: FirewallRuleRow[] = [
        makeDraftRule({
          chain: "DOCKER-USER",
          target: "ACCEPT",
          protocol: "all",
          connectionStates: ["RELATED", "ESTABLISHED"],
          comment: "场景向导: 允许容器已建立连接数据回包",
        }),
        makeDraftRule({
          chain: "DOCKER-USER",
          target: "ACCEPT",
          protocol: ports ? "tcp" : "all",
          source: subnet,
          destinationPorts: ports || null,
          comment: `场景向导: 允许受信内网 ${subnet} 访问容器映射端口`,
        }),
        makeDraftRule({
          chain: "DOCKER-USER",
          target: "DROP",
          protocol: ports ? "tcp" : "all",
          source: extIface ? null : `! ${subnet}`,
          inInterface: extIface || null,
          destinationPorts: ports || null,
          comment: extIface
            ? `场景向导: 拦截公网网卡 ${extIface} 外部直连容器映射端口`
            : `场景向导: 拦截非 ${subnet} 外部直连容器映射端口`,
        }),
      ];

      return {
        targetChain: "DOCKER-USER",
        placement: "prepend",
        rules,
      };
    }
  }
}

export function applyPresetToChains(
  chains: readonly FirewallChainDraft[],
  outcome: BuiltPresetOutcome,
): { chains: FirewallChainDraft[]; addedCount: number } {
  let addedCount = 0;

  const updated = chains.map((chain) => {
    if (chain.name !== outcome.targetChain) return chain;

    // Deduplicate identical rawSpecs (especially for loopback & ESTABLISHED rules)
    const existingSpecs = new Set(chain.rules.map((r) => r.rawSpec.trim()));
    const freshRules = outcome.rules.filter((rule) => !existingSpecs.has(rule.rawSpec.trim()));
    addedCount = freshRules.length;
    if (freshRules.length === 0) return chain;

    const merged =
      outcome.placement === "prepend"
        ? [...freshRules, ...chain.rules]
        : [...chain.rules, ...freshRules];

    return {
      ...chain,
      rules: reindexChainRules(merged, chain.name),
    };
  });

  return { chains: updated, addedCount };
}
