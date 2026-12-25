import type {
  DesktopHostFirewall,
  DesktopHostFirewallChainInput,
  DesktopHostFirewallMethod,
  DesktopHostFirewallMutationInput,
  DesktopHostFirewallPolicy,
  DesktopHostFirewallRuleInput,
} from "@desktop/contracts";

const validPolicies = new Set<DesktopHostFirewallPolicy>(["ACCEPT", "DROP"]);
const chainNamePattern = /^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$/;
const tokenPattern = /^[A-Za-z0-9._:-]{1,256}$/;

function invalid(): Error {
  return Object.assign(new Error("防火墙管理请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

function record(value: unknown): Record<string, unknown> {
  if (value === undefined) return {};
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function exact(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}

function integer(value: unknown, minimum: number, maximum: number): number {
  if (!Number.isSafeInteger(value) || (value as number) < minimum || (value as number) > maximum)
    throw invalid();
  return value as number;
}

function optionalNullableText(value: unknown, maxLength: number): string | null | undefined {
  if (value === undefined) return undefined;
  if (value === null) return null;
  if (typeof value !== "string" || value.length > maxLength || /[\0\r\n]/.test(value))
    throw invalid();
  return value;
}

function parseRuleInput(value: unknown): DesktopHostFirewallRuleInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, [
    "id",
    "chain",
    "target",
    "protocol",
    "source",
    "destination",
    "inInterface",
    "outInterface",
    "sourcePorts",
    "destinationPorts",
    "connectionStates",
    "comment",
    "rawSpec",
  ]);
  if (
    typeof source.target !== "string" ||
    !source.target.trim() ||
    source.target.length > 64 ||
    /[\0\r\n\s]/.test(source.target)
  )
    throw invalid();
  const rule: DesktopHostFirewallRuleInput = { target: source.target };
  if (source.id !== undefined) {
    if (typeof source.id !== "string" || !source.id || source.id.length > 128) throw invalid();
    rule.id = source.id;
  }
  if (source.chain !== undefined) {
    if (typeof source.chain !== "string" || !chainNamePattern.test(source.chain)) throw invalid();
    rule.chain = source.chain;
  }
  if (source.protocol !== undefined) {
    if (
      typeof source.protocol !== "string" ||
      !source.protocol ||
      source.protocol.length > 32 ||
      /[\0\r\n\s]/.test(source.protocol)
    )
      throw invalid();
    rule.protocol = source.protocol;
  }
  for (const field of [
    "source",
    "destination",
    "inInterface",
    "outInterface",
    "sourcePorts",
    "destinationPorts",
  ] as const) {
    const parsed = optionalNullableText(source[field], 128);
    if (parsed !== undefined) rule[field] = parsed;
  }
  if (source.connectionStates !== undefined) {
    if (
      !Array.isArray(source.connectionStates) ||
      source.connectionStates.length > 16 ||
      source.connectionStates.some(
        (item) => typeof item !== "string" || !/^[A-Z_]{1,32}$/.test(item),
      )
    )
      throw invalid();
    rule.connectionStates = [...source.connectionStates];
  }
  const comment = optionalNullableText(source.comment, 256);
  if (comment !== undefined) rule.comment = comment;
  const rawSpec = optionalNullableText(source.rawSpec, 1024);
  if (rawSpec !== undefined) rule.rawSpec = rawSpec;
  return rule;
}

function parseChainInput(value: unknown): DesktopHostFirewallChainInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["name", "policy", "rules"]);
  if (typeof source.name !== "string" || !chainNamePattern.test(source.name)) throw invalid();
  if (!Array.isArray(source.rules) || source.rules.length > 1000) throw invalid();
  const chain: DesktopHostFirewallChainInput = {
    name: source.name,
    rules: source.rules.map(parseRuleInput),
  };
  if (source.policy !== undefined) {
    if (
      source.policy !== null &&
      (typeof source.policy !== "string" ||
        !validPolicies.has(source.policy as DesktopHostFirewallPolicy))
    )
      throw invalid();
    chain.policy = source.policy as DesktopHostFirewallPolicy | null;
  }
  return chain;
}

function parseMutationInput(value: unknown): DesktopHostFirewallMutationInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, ["chains", "timeoutSeconds", "ensureAntiLockout"]);
  if (!Array.isArray(source.chains) || source.chains.length === 0 || source.chains.length > 64)
    throw invalid();
  const result: DesktopHostFirewallMutationInput = {
    chains: source.chains.map(parseChainInput),
  };
  if (source.timeoutSeconds !== undefined) {
    result.timeoutSeconds = integer(source.timeoutSeconds, 10, 300);
  }
  if (source.ensureAntiLockout !== undefined) {
    if (typeof source.ensureAntiLockout !== "boolean") throw invalid();
    result.ensureAntiLockout = source.ensureAntiLockout;
  }
  return result;
}

function parseRollbackToken(value: unknown): string {
  if (typeof value !== "string" || !tokenPattern.test(value)) throw invalid();
  return value;
}

export async function dispatchHostFirewall(
  method: DesktopHostFirewallMethod,
  raw: unknown,
  capability?: DesktopHostFirewall,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明宿主机防火墙管理能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "hostFirewall.state":
      exact(params, []);
      return capability.state();
    case "hostFirewall.preview":
      exact(params, ["input"]);
      return capability.preview(parseMutationInput(params.input));
    case "hostFirewall.apply":
      exact(params, ["input"]);
      return capability.apply(parseMutationInput(params.input));
    case "hostFirewall.confirm":
      exact(params, ["rollbackToken"]);
      return capability.confirm(parseRollbackToken(params.rollbackToken));
    case "hostFirewall.rollback": {
      exact(params, ["rollbackToken"]);
      if (params.rollbackToken === undefined) return capability.rollback();
      return capability.rollback(parseRollbackToken(params.rollbackToken));
    }
    default:
      throw invalid();
  }
}
