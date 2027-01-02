import type { DesktopHostFirewallChain, DesktopHostFirewallRule } from "@mistyberry/desktop-sdk";
import { formatBytes } from "./formatters";

export type Verdict = "allow" | "block" | "other";
export type RuleFilter = "all" | Verdict;

export function verdict(target: string): Verdict {
  switch (target.toUpperCase()) {
    case "ACCEPT":
      return "allow";
    case "DROP":
    case "REJECT":
      return "block";
    default:
      return "other";
  }
}

export const sampleInterval = 5000;
export const windowMs = 60_000;

export interface RuleRate {
  bytes: number;
  packets: number;
}

export interface TrafficSample {
  time: number;
  rules: Map<string, RuleRate>;
  allow: RuleRate;
  block: RuleRate;
}

export function formatRate(bytes: number) {
  return bytes > 0 && bytes < 1 ? "<1 B/s" : formatBytes(bytes) + "/s";
}

// The agent reuses chain-index IDs. A changed rule must start a new series.
function sameRule(a: DesktopHostFirewallRule, b: DesktopHostFirewallRule | undefined) {
  return b && a.id === b.id && a.target === b.target && a.rawSpec === b.rawSpec;
}

export function sameConfiguration(
  before: DesktopHostFirewallChain[],
  after: DesktopHostFirewallChain[],
) {
  const byName = new Map(after.map((chain) => [chain.name, chain]));
  return (
    before.length === after.length &&
    before.every((chain) => {
      const next = byName.get(chain.name);
      return (
        next &&
        next.policy === chain.policy &&
        next.editable === chain.editable &&
        next.rules.length === chain.rules.length &&
        chain.rules.every((rule, index) => sameRule(rule, next.rules[index]))
      );
    })
  );
}

export function measureChain(
  before: DesktopHostFirewallChain,
  after: DesktopHostFirewallChain,
  elapsedMs: number,
  time: number,
): TrafficSample | undefined {
  if (
    elapsedMs <= 0 ||
    elapsedMs > sampleInterval * 3 ||
    before.name !== after.name ||
    before.rules.length !== after.rules.length
  )
    return;
  const sample: TrafficSample = {
    time,
    rules: new Map(),
    allow: { bytes: 0, packets: 0 },
    block: { bytes: 0, packets: 0 },
  };
  for (const [index, rule] of after.rules.entries()) {
    const prior = before.rules[index];
    if (
      !prior ||
      !sameRule(rule, prior) ||
      rule.bytes < prior.bytes ||
      rule.packets < prior.packets
    )
      return;
    const rate = {
      bytes: ((rule.bytes - prior.bytes) * 1000) / elapsedMs,
      packets: ((rule.packets - prior.packets) * 1000) / elapsedMs,
    };
    sample.rules.set(rule.id, rate);
    const kind = verdict(rule.target);
    if (kind !== "other") {
      sample[kind].bytes += rate.bytes;
      sample[kind].packets += rate.packets;
    }
  }
  return sample;
}
