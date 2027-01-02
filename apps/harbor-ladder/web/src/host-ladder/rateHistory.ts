import type { LadderRuntime } from "@mistyberry/desktop-sdk";
import { shallowRef } from "vue";
import type { Point } from "./definitions/types";
import { appendRate, maxMinutes, rateGap, windowStart } from "./rateWindow";

type RecordTuple = [at: number, down: number, up: number];
export type RateFeed = { now: number; rates: RecordTuple[] | null };
type Traffic = Partial<RateFeed>;
type Snapshot = Pick<LadderRuntime, "running"> & { traffic?: Traffic };

function samples(data: RecordTuple[]) {
  const byTime = new Map<number, Point>();
  for (const row of data) {
    if (
      !Array.isArray(row) ||
      row.length !== 3 ||
      !row.every((value) => Number.isSafeInteger(value) && value >= 0)
    )
      continue;
    const [at, down, up] = row;
    byTime.set(at, { at, down, up });
  }
  return [...byTime.values()].sort((a, b) => a.at - b.at);
}

function retainedStart(points: Point[], start: number) {
  // 只保留紧邻视口左侧、对裁剪仍有用的两个样本。休眠超过一小时会淘汰全部过期数据。
  let index = windowStart(points, start);
  while (index < points.length && points[index]!.at < start - rateGap * 2) index++;
  return index;
}

// 补齐历史时也保留请求发出后已收到的增量。合并只复制引用，不逐秒重建一小时的对象。
function merge(older: Point[], newer: Point[], now: number) {
  const start = now - maxMinutes * 60_000;
  let i = retainedStart(older, start);
  let j = retainedStart(newer, start);
  const offset = older.length - newer.length;
  if (
    !i &&
    !j &&
    offset >= 0 &&
    newer.every((p, index) => {
      const previous = older[index + offset]!;
      return previous.at === p.at && previous.down === p.down && previous.up === p.up;
    })
  )
    return older;
  const result: Point[] = [];
  while (i < older.length || j < newer.length) {
    const a = older[i];
    const b = newer[j];
    if (a && (!b || a.at < b.at)) {
      result.push(a);
      i++;
    } else if (b) {
      if (a?.at === b.at) i++;
      result.push(b);
      j++;
    }
  }
  return result;
}

export function useRateHistory(load: () => Promise<RateFeed>) {
  const points = shallowRef<Point[]>([]);
  const serverNow = shallowRef<number>();
  let pending: number | undefined;
  let needsHistory = true;
  let retryAfter = 0;
  let disposed = false;
  let observed = 0;
  let observedNow = 0;
  let generation = 0;

  function resetTimeline() {
    generation++;
    serverNow.value = undefined;
    points.value = [];
    needsHistory = false;
    retryAfter = 0;
  }

  function useServerTime(now: number, incoming: Point[], full: boolean) {
    const previous = serverNow.value;
    if (previous === undefined) {
      // 本地回退使用 performance.now，不能与服务端 Unix 毫秒混用。
      points.value = [];
    } else if (!full) {
      const last = points.value.at(-1)?.at ?? previous;
      const first = incoming[0]?.at;
      if (first !== undefined && first > last && (first - last > rateGap || now - previous > 8_000))
        needsHistory = true;
    }
    // 旧的全量响应不能倒退时间，也不能覆盖已显示的同一秒增量。
    if (previous === undefined || now >= previous) {
      serverNow.value = now;
      observedNow = now;
      observed = performance.now();
    }
    const end = serverNow.value!;
    points.value = full ? merge(incoming, points.value, end) : merge(points.value, incoming, end);
  }

  async function refresh() {
    if (pending === generation || !needsHistory || performance.now() < retryAfter) return;
    pending = generation;
    needsHistory = false;
    const current = generation;
    try {
      const data = await load();
      if (disposed || generation !== current) return;
      if (Array.isArray(data.rates) && Number.isSafeInteger(data.now)) {
        useServerTime(data.now, samples(data.rates), true);
        return;
      }
    } catch {
      // 兼容未提供历史接口的旧后端，保留现有曲线。
    } finally {
      if (pending === current) pending = undefined;
    }
    if (!disposed && current === generation && serverNow.value !== undefined) {
      needsHistory = true;
      retryAfter = performance.now() + 15_000;
    }
  }

  function receive(runtime: Snapshot, local?: Point, reset = false) {
    if (disposed) return;
    const traffic = runtime.traffic;
    const elapsed = performance.now() - observed;
    if (
      Array.isArray(traffic?.rates) &&
      typeof traffic.now === "number" &&
      Number.isSafeInteger(traffic.now)
    ) {
      // 轮询快照串行返回。宿主机大幅校时后重取历史，避免旧时间线上的未来点冻结窗口。
      if (serverNow.value !== undefined && traffic.now < serverNow.value - rateGap) resetTimeline();
      if (serverNow.value === undefined && pending !== generation) needsHistory = true;
      useServerTime(traffic.now, samples(traffic.rates), false);
    } else if (serverNow.value !== undefined && (!runtime.running || elapsed <= rateGap)) {
      // 暂时没有统计摘要时，沿用上次服务端时刻和本地单调时差，不使用浏览器墙钟。
      serverNow.value = observedNow + elapsed;
      points.value = points.value.slice(
        retainedStart(points.value, serverNow.value - maxMinutes * 60_000),
      );
    } else {
      if (serverNow.value !== undefined) resetTimeline();
      if (reset) points.value = [];
      else if (local) points.value = appendRate(points.value, local);
    }
    void refresh();
  }
  return {
    points,
    serverNow,
    receive,
    dispose: () => {
      disposed = true;
    },
  };
}
