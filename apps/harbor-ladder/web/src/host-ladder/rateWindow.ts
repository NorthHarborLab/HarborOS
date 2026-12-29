import type { Point } from "./definitions/types";

export const defaultMinutes = 5;
export const maxMinutes = 60;
export const sampleInterval = 1000;
export const rateGap = 2500;

export function validMinutes(value: number) {
  return Number.isInteger(value) && value >= 1 && value <= maxMinutes;
}

// 保留上次视口左侧的相邻样本，让折线滑过裁剪边界后才移除，采样间隔以时间戳为准。
export function windowStart(points: Point[], start: number) {
  let lo = 0,
    hi = points.length;
  while (lo < hi) {
    const mid = (lo + hi) >>> 1;
    if (points[mid]!.at < start) lo = mid + 1;
    else hi = mid;
  }
  return Math.max(0, lo - 2);
}

// 只保留最新一帧的应用明细，历史采样只含时间以及上下行速率。
export function appendRate(points: Point[], next: Point): Point[] {
  const last = points.at(-1);
  if (!last || next.at < last.at) return [next];
  const start = windowStart(points, last.at - maxMinutes * 60_000);
  const buffer = points.slice(start, -1);
  if (last.at < next.at) buffer.push({ at: last.at, down: last.down, up: last.up });
  buffer.push(next);
  return buffer;
}

// 以固定的绝对时间分桶。窗口平移不重新分组，保留极值和最新端点，避免长时间窗抹平突发流量。
function thinRates(points: Point[], bucketMs: number) {
  if (!bucketMs || !points.length) return points;
  const kept: Point[] = [];
  for (let i = 0; i < points.length;) {
    const first = i;
    const end = (Math.floor(points[i]!.at / bucketMs) + 1) * bucketMs;
    let downMin = i,
      downMax = i,
      upMin = i,
      upMax = i;
    do {
      const p = points[i]!;
      if (p.down < points[downMin]!.down) downMin = i;
      if (p.down >= points[downMax]!.down) downMax = i;
      if (p.up < points[upMin]!.up) upMin = i;
      if (p.up >= points[upMax]!.up) upMax = i;
      i++;
    } while (i < points.length && points[i]!.at < end);
    // 两条线共用采样时刻，悬停时总能看到同一时刻的上下行数据。
    for (let j = first; j < i; j++) {
      if (
        j === 0 ||
        j === downMin ||
        j === downMax ||
        j === upMin ||
        j === upMax ||
        j === points.length - 1
      )
        kept.push(points[j]!);
    }
  }
  return kept;
}

// 收缩时逐步降低纵轴上界，避免历史尖峰离场的瞬间整张图上下跳动。
export function rateWindow(
  points: Point[],
  minutes: number,
  width: number,
  prior?: { end: number; ceiling: number },
  now?: number,
) {
  const span = minutes * 60_000;
  const end = now ?? points.at(-1)?.at ?? 0;
  const start = end - span;
  const elapsed = prior ? end - prior.end : 0;
  const animate = !!prior && elapsed > 0 && elapsed <= sampleInterval * 5;
  const buckets = Math.max(64, Math.min(320, Math.round(width / 2)));
  const bucketMs = span > buckets * 4 * sampleInterval ? Math.ceil(span / buckets) : 0;
  const left = (animate ? prior.end : end) - span;
  const from = left - bucketMs * 2;
  const raw = points.slice(windowStart(points, from));
  // 先在原始样本中判断断流。分桶后相邻点本就可能间隔十几秒，不能据此断开折线。
  const gaps = new Set<number>();
  const visible: Point[] = [];
  let begin = 0;
  let peak = 0;
  for (let i = 0; i < raw.length; i++) {
    const point = raw[i]!;
    if (i && point.at - raw[i - 1]!.at > rateGap) {
      gaps.add(point.at);
      visible.push(...thinRates(raw.slice(begin, i), bucketMs));
      begin = i;
    }
    if (point.at >= left) peak = Math.max(peak, point.down, point.up);
  }
  const target = Math.max(3, Math.ceil((peak * 1.08) / 3) * 3);
  const ceiling = animate
    ? Math.max(target, prior.ceiling * Math.pow(0.75, Math.min(1, elapsed / sampleInterval)))
    : target;
  const tail = thinRates(begin ? raw.slice(begin) : raw, bucketMs);
  if (begin) visible.push(...tail);
  return { start, end, ceiling, visible: begin ? visible : tail, gaps, animate };
}

export function rateLine(view: ReturnType<typeof rateWindow>, direction: "down" | "up") {
  const data: { id: string; value: [number, number | null] }[] = [];
  for (const [index, point] of view.visible.entries()) {
    if (view.gaps.has(point.at)) {
      const middle = (view.visible[index - 1]!.at + point.at) / 2;
      data.push({ id: "gap-" + point.at, value: [middle, null] });
    }
    data.push({ id: String(point.at), value: [point.at, point[direction]] });
  }
  return data;
}
