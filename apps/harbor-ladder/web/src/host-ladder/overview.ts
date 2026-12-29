import type { LadderConnection } from "@harbor/desktop-sdk";
import type { Point } from "./definitions/types";

export function activeOutbounds(connections: Pick<LadderConnection, "outbound">[]) {
  const counts = new Map<string, number>();
  for (const { outbound } of connections) {
    counts.set(outbound, (counts.get(outbound) ?? 0) + 1);
  }
  const ordered = Array.from(counts, ([id, value]) => ({ id, value })).sort(
    (a, b) => b.value - a.value || a.id.localeCompare(b.id),
  );
  // 空字符串代表未知出口，null 只用于合并的「其他」行。
  if (ordered.length <= 4) return ordered;
  return [
    ...ordered.slice(0, 3),
    { id: null, value: ordered.slice(3).reduce((sum, entry) => sum + entry.value, 0) },
  ];
}

// 同一订阅的长节点名常常只有中间编号不同，轴标签优先保留区别，提示框仍用完整名称。
export function compactExitLabel(name: string, names: string[]) {
  const characters = Array.from(name);
  let offset = 0;
  for (const other of names) {
    if (other === name) continue;
    const peer = Array.from(other);
    let common = 0;
    while (common < characters.length && characters[common] === peer[common]) common++;
    if (common >= 8) offset = Math.max(offset, common - 3);
  }
  return offset ? "…" + characters.slice(offset).join("") : name;
}

// 按活动连接统计可观察到的瞬时速率，与内核累计流量分开展示。
export function appSpeeds(routes: NonNullable<Point["routes"]>) {
  const rates = new Map<string, { path: string; down: number; up: number }>();
  for (const { path, down, up } of routes) {
    const row = rates.get(path) ?? { path, down: 0, up: 0 };
    row.down += down;
    row.up += up;
    rates.set(path, row);
  }
  return [...rates.values()]
    .sort((a, b) => b.down + b.up - (a.down + a.up) || a.path.localeCompare(b.path))
    .slice(0, 5);
}
