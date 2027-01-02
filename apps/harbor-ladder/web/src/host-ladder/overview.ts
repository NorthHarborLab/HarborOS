import type { LadderConnection } from "@mistyberry/desktop-sdk";
import type { Application, Point } from "./definitions/types";

export const BANDWIDTH_SLOT_COUNT = 7;

export interface BandwidthSlot {
  slot: number;
  key: string;
  path: string;
  name: string;
  icon: string;
  down: number;
  up: number;
  totalBytes: number;
  placeholder: boolean;
}

export interface BandwidthBoardView {
  rows: BandwidthSlot[];
  ceiling: number;
}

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
export function appSpeeds(routes: NonNullable<Point["routes"]>, limit = BANDWIDTH_SLOT_COUNT) {
  const rates = new Map<string, { path: string; down: number; up: number }>();
  for (const { path, down, up } of routes) {
    const row = rates.get(path) ?? { path, down: 0, up: 0 };
    row.down += down;
    row.up += up;
    rates.set(path, row);
  }
  return [...rates.values()]
    .sort((a, b) => b.down + b.up - (a.down + a.up) || a.path.localeCompare(b.path))
    .slice(0, limit);
}

type CandidateApp = Pick<
  Application,
  "path" | "name" | "icon" | "total" | "count" | "processes" | "binding"
>;

interface TrackedAppState {
  samples: { down: number; up: number }[];
  down: number;
  up: number;
  rankScore: number;
  idleTicks: number;
}

// 固定容量应用带宽榜：3 秒滑动平均消除瞬时抖动，带迟滞稳定排序，空闲应用保留在榜且速率归零。
export function createAppBandwidthTracker(slotCount = BANDWIDTH_SLOT_COUNT) {
  const tracked = new Map<string, TrackedAppState>();
  const overtakeStreaks = new Map<string, number>();
  const slotPaths: string[] = [];
  let ceiling = 1024;

  function totalRate(path: string): number {
    const item = tracked.get(path);
    return item ? item.down + item.up : 0;
  }

  function scoreOf(path: string): number {
    return tracked.get(path)?.rankScore ?? 0;
  }

  function idleOf(path: string): number {
    return tracked.get(path)?.idleTicks ?? 99;
  }

  function reset() {
    tracked.clear();
    overtakeStreaks.clear();
    ceiling = 1024;
  }

  function update(
    routes: NonNullable<Point["routes"]>,
    candidates: readonly CandidateApp[],
    running = true,
    unnamedLabel = "未识别进程",
    advance = true,
  ): BandwidthBoardView {
    const live = new Map<string, { down: number; up: number }>();
    if (running && advance) {
      for (const { path, down, up } of routes) {
        const entry = live.get(path) ?? { down: 0, up: 0 };
        entry.down += Math.max(0, down);
        entry.up += Math.max(0, up);
        live.set(path, entry);
      }
    }

    if (!running) {
      for (const item of tracked.values()) {
        item.samples = [];
        item.down = 0;
        item.up = 0;
        item.rankScore = 0;
        item.idleTicks = 99;
      }
      overtakeStreaks.clear();
      ceiling = 1024;
    } else if (advance) {
      const universe = new Set<string>([...live.keys(), ...tracked.keys(), ...slotPaths]);
      for (const path of universe) {
        const raw = live.get(path) ?? { down: 0, up: 0 };
        const rawTotal = raw.down + raw.up;
        const state = tracked.get(path) ?? {
          samples: [],
          down: 0,
          up: 0,
          rankScore: 0,
          idleTicks: 0,
        };
        if (rawTotal > 0 || state.samples.length > 0) {
          state.samples.push(raw);
          if (state.samples.length > 3) {
            state.samples.shift();
          }
          const count = state.samples.length;
          let sumDown = 0;
          let sumUp = 0;
          for (const sample of state.samples) {
            sumDown += sample.down;
            sumUp += sample.up;
          }
          if (state.samples.every((sample) => sample.down === 0 && sample.up === 0)) {
            state.samples = [];
            state.down = 0;
            state.up = 0;
          } else {
            state.down = Math.round(sumDown / count);
            state.up = Math.round(sumUp / count);
          }
        } else {
          state.down = 0;
          state.up = 0;
        }
        const smoothed = state.down + state.up;
        if (smoothed === 0 && rawTotal === 0) {
          state.idleTicks = Math.min(99, state.idleTicks + 1);
          state.rankScore = state.rankScore > 16 ? state.rankScore * 0.72 : 0;
        } else {
          state.idleTicks = 0;
          state.rankScore = Math.max(smoothed, state.rankScore * 0.78);
        }
        if (smoothed === 0 && state.rankScore === 0 && !slotPaths.includes(path)) {
          tracked.delete(path);
        } else {
          tracked.set(path, state);
        }
      }
    }

    const activeUnranked = [...tracked.entries()]
      .filter(([path, item]) => item.down + item.up > 0 && !slotPaths.includes(path))
      .sort((a, b) => b[1].down + b[1].up - (a[1].down + a[1].up) || a[0].localeCompare(b[0]))
      .map(([path]) => path);

    for (const challenger of activeUnranked) {
      if (slotPaths.length < slotCount) {
        slotPaths.push(challenger);
        continue;
      }
      let idleReplaceIndex = -1;
      for (let i = slotPaths.length - 1; i >= 0; i--) {
        const current = slotPaths[i]!;
        if (totalRate(current) === 0 && idleOf(current) >= 2) {
          idleReplaceIndex = i;
          break;
        }
      }
      if (idleReplaceIndex >= 0) {
        slotPaths[idleReplaceIndex] = challenger;
        overtakeStreaks.delete("enter:" + challenger);
        continue;
      }
      const tail = slotPaths[slotCount - 1]!;
      const streakKey = "enter:" + challenger;
      if (scoreOf(challenger) > scoreOf(tail) * 1.25 + 512) {
        const streak = (overtakeStreaks.get(streakKey) ?? 0) + 1;
        if (streak >= 2) {
          slotPaths[slotCount - 1] = challenger;
          overtakeStreaks.delete(streakKey);
        } else {
          overtakeStreaks.set(streakKey, streak);
        }
      } else {
        overtakeStreaks.delete(streakKey);
      }
    }

    if (slotPaths.length < slotCount) {
      const orderedCandidates = [...candidates].sort(
        (a, b) =>
          b.total - a.total ||
          b.count - a.count ||
          Number(!!b.binding) - Number(!!a.binding) ||
          b.processes - a.processes ||
          a.name.localeCompare(b.name),
      );
      for (const app of orderedCandidates) {
        if (slotPaths.length >= slotCount) break;
        if (!slotPaths.includes(app.path)) {
          slotPaths.push(app.path);
        }
      }
    }

    for (let i = slotPaths.length - 1; i >= 1; i--) {
      const upper = slotPaths[i - 1]!;
      const lower = slotPaths[i]!;
      const upperRate = totalRate(upper);
      const lowerRate = totalRate(lower);
      const pairKey = upper + "\0" + lower;
      if (lowerRate === 0) {
        overtakeStreaks.delete(pairKey);
        continue;
      }
      if (upperRate === 0 && idleOf(upper) >= 3) {
        slotPaths[i - 1] = lower;
        slotPaths[i] = upper;
        overtakeStreaks.delete(pairKey);
        continue;
      }
      if (scoreOf(lower) > scoreOf(upper) * 1.25 + 256) {
        const streak = (overtakeStreaks.get(pairKey) ?? 0) + 1;
        if (streak >= 2) {
          slotPaths[i - 1] = lower;
          slotPaths[i] = upper;
          overtakeStreaks.delete(pairKey);
        } else {
          overtakeStreaks.set(pairKey, streak);
        }
      } else {
        overtakeStreaks.delete(pairKey);
      }
    }

    const byPath = new Map(candidates.map((app) => [app.path, app]));
    const rows: BandwidthSlot[] = slotPaths.slice(0, slotCount).map((path, slot) => {
      const meta = byPath.get(path);
      const state = tracked.get(path);
      const down = running ? (state?.down ?? 0) : 0;
      const up = running ? (state?.up ?? 0) : 0;
      const fallbackName = path ? path.split("/").pop() || path : unnamedLabel;
      return {
        slot,
        key: "app:" + path,
        path,
        name: meta?.name || fallbackName,
        icon: meta?.icon || meta?.name || (path ? fallbackName : ""),
        down,
        up,
        totalBytes: meta?.total ?? 0,
        placeholder: false,
      };
    });

    while (rows.length < slotCount) {
      const slot = rows.length;
      rows.push({
        slot,
        key: "placeholder:" + slot,
        path: "",
        name: "—",
        icon: "",
        down: 0,
        up: 0,
        totalBytes: 0,
        placeholder: true,
      });
    }

    let peak = 0;
    for (const row of rows) {
      peak = Math.max(peak, row.down + row.up);
    }
    const target = Math.max(1024, peak * 1.08);
    if (!running) {
      ceiling = 1024;
    } else if (advance) {
      ceiling = Math.max(target, ceiling * 0.85);
    } else {
      ceiling = Math.max(target, ceiling);
    }
    return { rows, ceiling };
  }

  return { update, reset };
}
