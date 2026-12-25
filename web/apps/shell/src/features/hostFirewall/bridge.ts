import type { DesktopHostFirewall } from "@desktop/contracts";
import type {
  DesktopHostFirewallState,
  DesktopHostFirewallMutationInput,
} from "@desktop/contracts";
import { nativeClient, required } from "../hostServices/native";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { canUseModulePermission } from "../desktop/moduleAccess";
export function canUseHostFirewall(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.hostFirewall === true &&
    installed.hostFirewall === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "host.firewall/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

interface RuleInput {
  priority: number;
  direction: string;
  action: string;
  protocol: string;
  portRange: string;
  sourceCidr: string;
  comment: string;
  enabled: boolean;
}
interface State {
  defaultInputPolicy: string;
  protectedPorts: number[];
  rules: (RuleInput & { id: string; summaryEn: string; summaryZh: string })[];
  liveBackend: string;
  generatedRuleset: string;
  pendingConfirmation?: { changeId: string; expiresAtMs: number; remainingSeconds: number } | null;
}

// The kernel accepts individual rules, while the desktop submits whole chains.
function plan(s: State, input: DesktopHostFirewallMutationInput) {
  const policy = input.chains.find((c) => c.name === "INPUT")?.policy ?? s.defaultInputPolicy;
  const errors: string[] = [];
  const touched = new Set<string>(),
    ids = new Set<string>();
  const rows: { id?: string; body: RuleInput }[] = [];
  for (const c of input.chains) {
    if (
      touched.has(c.name) ||
      !["INPUT", "OUTPUT"].includes(c.name) ||
      (c.name === "OUTPUT" && c.policy === "DROP")
    )
      errors.push("unsupported_chain");
    touched.add(c.name);
    for (const r of c.rules) {
      const protocol = r.protocol || "all",
        portRange = r.destinationPorts || "",
        sourceCidr = r.source || "";
      if (
        r.destination ||
        r.inInterface ||
        r.outInterface ||
        r.sourcePorts ||
        r.connectionStates?.length ||
        r.rawSpec ||
        !["ACCEPT", "DROP", "REJECT"].includes(r.target) ||
        !["tcp", "udp", "icmp", "all"].includes(protocol) ||
        !/^[a-fA-F0-9.:/]*$/.test(sourceCidr)
      )
        errors.push("unsupported_rule");
      const [start = 0, end = start] = portRange.split(":").map(Number);
      if (
        portRange &&
        (!["tcp", "udp"].includes(protocol) ||
          !/^\d{1,5}(:\d{1,5})?$/.test(portRange) ||
          start < 1 ||
          end < start ||
          end > 65535)
      )
        errors.push("invalid_port_range");
      if (r.id) {
        if (ids.has(r.id) || !s.rules.some((old) => old.id === r.id && old.enabled))
          errors.push("stale_rule");
        ids.add(r.id);
      }
      rows.push({
        id: r.id,
        body: {
          priority: rows.length + 1,
          direction: c.name,
          action: r.target,
          protocol,
          portRange,
          sourceCidr,
          comment: r.comment ?? "",
          enabled: true,
        },
      });
    }
  }
  const remove = s.rules.filter((r) => r.enabled && touched.has(r.direction) && !ids.has(r.id));
  const active = [
    ...s.rules.filter((r) => r.enabled && !touched.has(r.direction)),
    ...rows.map((r) => r.body),
  ].sort((a, b) => a.priority - b.priority);
  const lines = active.map(
    (r) =>
      "-A " +
      r.direction +
      " -p " +
      r.protocol +
      (r.sourceCidr ? " -s " + r.sourceCidr : "") +
      (r.portRange ? " --dport " + r.portRange : "") +
      " -j " +
      r.action,
  );
  const text = [
    "*filter",
    ":INPUT " + policy + " [0:0]",
    ":FORWARD ACCEPT [0:0]",
    ":OUTPUT ACCEPT [0:0]",
    "-A INPUT -i lo -j ACCEPT",
    "-A INPUT -m conntrack --ctstate RELATED,ESTABLISHED -j ACCEPT",
    ...s.protectedPorts.map((p) => "-A INPUT -p tcp --dport " + p + " -j ACCEPT"),
    ...lines,
    "COMMIT",
    "",
  ].join("\n");
  return { policy, errors, rows, remove, lines, text };
}
export function createHostFirewallBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
}): DesktopHostFirewall {
  const api = nativeClient(options, "host.firewall");
  const root = "/api/system/host/firewall";
  const read = () => api.get<State>(root);
  let saving = false;
  let lastRules: string | undefined;
  const revision = (s: State) => JSON.stringify([s.defaultInputPolicy, s.rules]);
  function checkRevision(s: State) {
    if (lastRules !== undefined && lastRules !== revision(s))
      throw Object.assign(new Error("stale_rule"), { code: "CONFLICT", status: 409 });
  }
  function state(s: State): DesktopHostFirewallState {
    lastRules = revision(s);
    const p = s.pendingConfirmation;
    return {
      hostAgentConnected: s.liveBackend !== "managed-preview",
      available: true,
      backend: s.liveBackend,
      canManage: api.can("manage"),
      protectedPorts: s.protectedPorts,
      managementClientIp: null,
      preservedTables: [],
      preservedChains: [],
      pendingRollback: {
        active: !!p,
        rollbackToken: p?.changeId ?? null,
        expiresAt: p ? new Date(p.expiresAtMs).toISOString() : null,
        remainingSeconds: p?.remainingSeconds ?? 0,
      },
      chains: ["INPUT", "OUTPUT"].map((name) => ({
        name,
        table: "filter",
        policy: name === "INPUT" ? s.defaultInputPolicy : "ACCEPT",
        packets: 0,
        bytes: 0,
        editable: true,
        rules: s.rules
          .filter((r) => r.direction === name && r.enabled)
          .map((r) => ({
            id: r.id,
            chain: name,
            index: r.priority,
            target: r.action,
            protocol: r.protocol,
            source: r.sourceCidr || null,
            destination: null,
            inInterface: null,
            outInterface: null,
            sourcePorts: null,
            destinationPorts: r.portRange || null,
            connectionStates: [],
            comment: r.comment || null,
            rawSpec: "",
            packets: 0,
            bytes: 0,
            editable: true,
            protected: false,
            humanSummary: globalThis.navigator?.language?.startsWith("zh")
              ? r.summaryZh
              : r.summaryEn,
          })),
      })),
    };
  }
  async function finish(action: "confirm" | "rollback", token?: string) {
    api.check("manage");
    if (saving) throw Object.assign(new Error("busy"), { code: "BUSY", status: 409 });
    saving = true;
    try {
      if (token && (await read()).pendingConfirmation?.changeId !== token)
        throw new Error("firewall_no_pending_change");
      return state(await api.write<State>(root + "/" + action));
    } finally {
      saving = false;
    }
  }
  return {
    async state() {
      return state(await read());
    },
    async preview(input) {
      const current = await read();
      checkRevision(current);
      lastRules = revision(current);
      const draft = plan(current, input);
      return {
        valid: !draft.errors.length,
        antiLockoutPassed: !draft.errors.length,
        warnings: [],
        blockingReasons: draft.errors,
        humanSummaries: draft.lines,
        compiledRestoreText: draft.text,
      };
    },
    async apply(input) {
      api.check("manage");
      if (saving) throw Object.assign(new Error("busy"), { code: "BUSY", status: 409 });
      saving = true;
      try {
        const current = await read();
        checkRevision(current);
        const draft = plan(current, input);
        if (draft.errors.length || current.pendingConfirmation)
          throw new Error(draft.errors[0] ?? "firewall_pending_change");
        const rules = root + "/rules";
        for (const { id, body } of draft.rows) {
          const old = current.rules.find((r) => r.id === id);
          if (!old) await api.write(rules, body);
          else if ((Object.keys(body) as (keyof RuleInput)[]).some((k) => body[k] !== old[k]))
            await api.write(rules + "/" + encodeURIComponent(old.id), body, "manage", "PUT");
        }
        for (const r of draft.remove)
          await api.write(rules + "/" + encodeURIComponent(r.id), undefined, "manage", "DELETE");
        const result = await api.write<State>(root + "/apply", {
          defaultInputPolicy: draft.policy,
        });
        const p = required(result.pendingConfirmation ?? undefined);
        return {
          applied: true,
          rollbackToken: p.changeId,
          expiresAt: new Date(p.expiresAtMs).toISOString(),
          timeoutSeconds: p.remainingSeconds,
          warnings: [],
          state: state(result),
        };
      } finally {
        saving = false;
      }
    },
    async confirm(rollbackToken) {
      return { confirmed: true, rollbackToken, state: await finish("confirm", rollbackToken) };
    },
    async rollback(token) {
      return { rolledBack: true, state: await finish("rollback", token) };
    },
  };
}
