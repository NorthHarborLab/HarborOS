import type { LadderNode, LadderRuntime } from "@mistyberry/desktop-sdk";
import { createTranslator } from "@mistyberry/desktop-sdk/ui/locale";

export const healthText = createTranslator({
  available: { "zh-CN": "可用", "en-US": "Online" },
  offline: { "zh-CN": "暂时停用", "en-US": "Offline" },
  pending: { "zh-CN": "等待测速", "en-US": "Pending" },
  removed: { "zh-CN": "订阅已失效", "en-US": "Removed from subscription" },
  stopped: { "zh-CN": "未测速", "en-US": "Not tested" },
  schedule: {
    "zh-CN": "每 30 秒测速，3 秒超时。故障按分流策略处理，恢复后重新参与选择。",
    "en-US":
      "Checks every 30s, 3s timeout. Failures follow routing policies. Recovered nodes rejoin automatically.",
  },
  allDown: {
    "zh-CN": "所有已测节点均不可用，按已发布的故障策略处理。",
    "en-US": "All tested proxies are offline. Published failure policies apply.",
  },
});

type Node = Pick<LadderNode, "id" | "available">;
type HealthState = { nodes: Node[]; runtime: Pick<LadderRuntime, "running" | "delays"> };

export function nodeStatus(node: Node, state: HealthState) {
  if (!node.available) return healthText("removed");
  if (!state.runtime.running) return healthText("stopped");
  const delay = state.runtime.delays[node.id];
  if (delay === undefined) return healthText("pending");
  return delay > 0 ? delay + " ms" : healthText("offline");
}

export function nodeSummary(state: HealthState) {
  const totals = { available: 0, offline: 0, pending: 0 };
  for (const node of state.nodes) {
    if (!node.available) continue;
    const delay = state.runtime.delays[node.id];
    if (delay === undefined) totals.pending++;
    else if (delay > 0) totals.available++;
    else totals.offline++;
  }
  return totals;
}
