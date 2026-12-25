import type {
  DesktopHostFirewallApplyResult,
  DesktopHostFirewallChain,
  DesktopHostFirewallConfirmResult,
  DesktopHostFirewallPendingRollback,
  DesktopHostFirewallPreviewResult,
  DesktopHostFirewallRollbackResult,
  DesktopHostFirewallRule,
  DesktopHostFirewallState,
} from "@desktop/contracts";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("防火墙管理响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("防火墙管理响应字符串字段无效");
  return value;
}

function asNumber(value: unknown): number {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    throw new Error("防火墙管理响应数值字段无效");
  }
  return value;
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("防火墙管理响应布尔字段无效");
  return value;
}

function asNullableString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asString(value);
}

export function parseHostFirewallRule(value: unknown): DesktopHostFirewallRule {
  const r = asRecord(value);
  return {
    id:
      r.id === undefined ? `${String(r.chain ?? "INPUT")}-${String(r.index ?? 0)}` : asString(r.id),
    chain: asString(r.chain),
    index: asNumber(r.index),
    target: asString(r.target),
    protocol: r.protocol === undefined ? "all" : asString(r.protocol),
    source: asNullableString(r.source),
    destination: asNullableString(r.destination),
    inInterface: asNullableString(r.inInterface),
    outInterface: asNullableString(r.outInterface),
    sourcePorts: asNullableString(r.sourcePorts),
    destinationPorts: asNullableString(r.destinationPorts),
    connectionStates: Array.isArray(r.connectionStates) ? r.connectionStates.map(asString) : [],
    comment: asNullableString(r.comment),
    rawSpec: r.rawSpec === undefined ? "" : asString(r.rawSpec),
    packets: r.packets === undefined ? 0 : asNumber(r.packets),
    bytes: r.bytes === undefined ? 0 : asNumber(r.bytes),
    editable:
      r.editable !== undefined
        ? asBool(r.editable)
        : r.managed !== undefined
          ? asBool(r.managed)
          : true,
    protected: r.protected === undefined ? false : asBool(r.protected),
    humanSummary: asString(r.humanSummary),
  };
}

export function parseHostFirewallChain(value: unknown): DesktopHostFirewallChain {
  const r = asRecord(value);
  if (!Array.isArray(r.rules)) throw new Error("防火墙链规则列表无效");
  return {
    name: asString(r.name),
    table: r.table === undefined ? "filter" : asString(r.table),
    policy: asNullableString(r.policy),
    packets: r.packets === undefined ? 0 : asNumber(r.packets),
    bytes: r.bytes === undefined ? 0 : asNumber(r.bytes),
    editable: r.editable === undefined ? true : asBool(r.editable),
    rules: r.rules.map(parseHostFirewallRule),
  };
}

function parsePendingRollback(value: unknown): DesktopHostFirewallPendingRollback {
  if (value === null || value === undefined) {
    return {
      active: false,
      rollbackToken: null,
      expiresAt: null,
      remainingSeconds: 0,
    };
  }
  const r = asRecord(value);
  return {
    active: asBool(r.active),
    rollbackToken: asNullableString(r.rollbackToken),
    expiresAt: asNullableString(r.expiresAt),
    remainingSeconds: r.remainingSeconds === undefined ? 0 : asNumber(r.remainingSeconds),
  };
}

export function parseHostFirewallState(value: unknown): DesktopHostFirewallState {
  const r = asRecord(value);
  if (!Array.isArray(r.chains)) throw new Error("防火墙状态链列表无效");
  return {
    hostAgentConnected: r.hostAgentConnected === undefined ? true : asBool(r.hostAgentConnected),
    available: r.available === undefined ? true : asBool(r.available),
    backend: r.backend === undefined ? "iptables" : asString(r.backend),
    canManage: r.canManage === undefined ? false : asBool(r.canManage),
    protectedPorts: Array.isArray(r.protectedPorts) ? r.protectedPorts.map(asNumber) : [],
    managementClientIp: asNullableString(r.managementClientIp),
    preservedTables: Array.isArray(r.preservedTables) ? r.preservedTables.map(asString) : [],
    preservedChains: Array.isArray(r.preservedChains) ? r.preservedChains.map(asString) : [],
    pendingRollback: parsePendingRollback(r.pendingRollback),
    chains: r.chains.map(parseHostFirewallChain),
    ...(typeof r.revision === "string" ? { revision: r.revision } : {}),
  };
}

export function parseHostFirewallPreview(value: unknown): DesktopHostFirewallPreviewResult {
  const r = asRecord(value);
  return {
    valid: asBool(r.valid),
    antiLockoutPassed:
      r.antiLockoutPassed === undefined ? asBool(r.valid) : asBool(r.antiLockoutPassed),
    warnings: Array.isArray(r.warnings) ? r.warnings.map(asString) : [],
    blockingReasons: Array.isArray(r.blockingReasons) ? r.blockingReasons.map(asString) : [],
    humanSummaries: Array.isArray(r.humanSummaries) ? r.humanSummaries.map(asString) : [],
    compiledRestoreText: r.compiledRestoreText === undefined ? "" : asString(r.compiledRestoreText),
    ...(Array.isArray(r.chains) ? { chains: r.chains.map(parseHostFirewallChain) } : {}),
  };
}

export function parseHostFirewallApply(value: unknown): DesktopHostFirewallApplyResult {
  const r = asRecord(value);
  return {
    applied: r.applied === undefined ? true : asBool(r.applied),
    rollbackToken: asString(r.rollbackToken),
    expiresAt: asString(r.expiresAt),
    timeoutSeconds: r.timeoutSeconds === undefined ? 30 : asNumber(r.timeoutSeconds),
    warnings: Array.isArray(r.warnings) ? r.warnings.map(asString) : [],
    state: parseHostFirewallState(r.state),
  };
}

export function parseHostFirewallConfirm(value: unknown): DesktopHostFirewallConfirmResult {
  const r = asRecord(value);
  return {
    confirmed: r.confirmed === undefined ? true : asBool(r.confirmed),
    rollbackToken: r.rollbackToken === undefined ? "" : asString(r.rollbackToken),
    ...(r.state === undefined || r.state === null
      ? {}
      : { state: parseHostFirewallState(r.state) }),
  };
}

export function parseHostFirewallRollback(value: unknown): DesktopHostFirewallRollbackResult {
  const r = asRecord(value);
  return {
    rolledBack: r.rolledBack === undefined ? true : asBool(r.rolledBack),
    ...(r.state === undefined || r.state === null
      ? {}
      : { state: parseHostFirewallState(r.state) }),
  };
}
