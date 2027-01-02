import { describe, expect, it } from "vitest";
import {
  appendRate,
  defaultMinutes,
  maxMinutes,
  rateLine,
  rateWindow,
  validMinutes,
} from "./rateWindow";
import type { Point } from "./definitions/types";

function point(at: number, down = 100, up = 10): Point {
  return { at, down, up };
}

describe("网络速率时间区间", () => {
  it("默认五分钟，只允许 1 至 60 的整数", () => {
    expect(defaultMinutes).toBe(5);
    expect(maxMinutes).toBe(60);
    expect([1, 5, 17, 60].every(validMinutes)).toBe(true);
    for (const n of [-1, 0, 1.5, 61, NaN, Infinity]) expect(validMinutes(n)).toBe(false);
  });
  it("基于真实时间截取，保留跨出边界的线段供动画裁剪", () => {
    const points = [0, 10_000, 67_500, 70_000].map((at) => point(at));
    const view = rateWindow(points, 1, 600);
    expect(view.start).toBe(10_000);
    expect(view.visible.filter((p) => p.at >= view.start).map((p) => p.at - view.end)).toEqual([
      -60_000, -2_500, 0,
    ]);
    const next = rateWindow([...points, point(72_450)], 1, 600, view);
    expect(next.animate).toBe(true);
    expect(next.visible.map((p) => p.at)).toContain(10_000);
    expect(next.start).toBe(12_450);
    expect(rateWindow([], 1, 600).visible).toEqual([]);
    expect(rateWindow([...points, point(200_000)], 1, 600, view).animate).toBe(false);
  });
  it("最高点完全滑出后逐步缩小纵轴，不会让整条线跳变", () => {
    const points = [point(1000, 9_000_000), point(2000, 1), point(61_000)];
    const full = rateWindow(points, 1, 520);
    points.push(point(62_000));
    const leaving = rateWindow(points, 1, 520, full);
    expect(leaving.ceiling).toBe(full.ceiling);
    const after = rateWindow([...points, point(63_000)], 1, 520, leaving);
    expect(after.ceiling).toBeCloseTo(full.ceiling * 0.75);
  });
  it("保留一小时速率及裁剪余量，旧采样不驻留连接明细", () => {
    const rates = Array.from({ length: 3900 }, (_, i) => point(i * 1000));
    const routes = [{ path: "a", outbound: "Auto", down: 90, up: 2 }];
    rates.at(-1)!.routes = routes;
    const buffer = appendRate(rates, { ...point(3_900_000), routes });
    expect(buffer.length).toBe(3604);
    expect(buffer.at(-2)?.routes).toBeUndefined();
    expect(buffer.at(-1)?.routes).toBe(routes);
    for (const n of [1, 5, 60, 17, 1]) {
      const view = rateWindow(buffer, n, 460);
      expect(view.end - view.start).toBe(n * 60_000);
      expect(view.visible[0]!.at).toBeLessThanOrEqual(view.start);
      expect(view.visible.at(-1)?.at).toBe(view.end);
    }
    expect(appendRate(buffer, point(3_900_000)).length).toBeLessThanOrEqual(buffer.length);
    expect(appendRate(buffer, point(1))).toEqual([point(1)]);
  });
  it("长区间按固定时间分桶，保留双向尖峰并保持时间顺序", () => {
    const samples = Array.from({ length: 3601 }, (_, i) =>
      point(i * 1000, (i % 3) + 1, (i % 13) + 1),
    );
    samples[1811]!.up = 200_000;
    samples[1810]!.down = 4_000_000;
    const full = rateWindow(samples, 60, 480);
    const next = rateWindow([...samples, point(3_601_000)], 60, 480, full);
    for (const view of [full, next]) {
      expect(view.visible.length).toBeLessThanOrEqual(970);
      expect(view.visible).toContain(samples[1810]);
      expect(view.visible).toContain(samples[1811]);
      expect(view.visible.every((v, i, a) => !i || a[i - 1]!.at < v.at)).toBe(true);
      expect(view.ceiling).toBeGreaterThanOrEqual(4_000_000);
    }
    expect(next.visible.filter((p) => p.at < 3_580_000)).toEqual(
      full.visible.filter((p) => p.at < 3_580_000),
    );
  });
});

describe("采样空档", () => {
  it("严格大于 2.5 秒的空档断开，服务器时间独立于末点推进", () => {
    const pts = [point(1000), point(3500), point(6001), point(7000)];
    const view = rateWindow(pts, 1, 600, undefined, 7500);
    expect(view.end).toBe(7500);
    expect(view.start).toBe(-52500);
    for (const direction of ["down", "up"] as const) {
      const line = rateLine(view, direction);
      expect(line.map((p) => p.value[1] === null)).toEqual([false, false, true, false, false]);
      expect(line[2]!.value[0]).toBe(4750.5);
    }
    const next = rateWindow(pts, 1, 600, view, 8500);
    expect(next.end).toBe(8500);
    expect(next.animate).toBe(true);
    expect(rateWindow([], 5, 600, undefined, 8500).end).toBe(8500);
  });
  it("一小时降采样保留真实断点和两侧端点，不把采样桶间隔当作断流", () => {
    const pts = Array.from({ length: 3601 }, (_, i) =>
      point(i * 1000, (i % 17) + 1, (i % 7) + 1),
    ).filter((p) => p.at <= 1001000 || p.at >= 1303000);
    const view = rateWindow(pts, 60, 240);
    const down = rateLine(view, "down"),
      up = rateLine(view, "up");
    expect(down.filter((p) => p.value[1] === null)).toHaveLength(1);
    const gap = down.findIndex((p) => p.value[1] === null);
    expect(down[gap - 1]!.value[0]).toBe(1001000);
    expect(down[gap + 1]!.value[0]).toBe(1303000);
    expect(down.map((p) => p.value[0])).toEqual(up.map((p) => p.value[0]));
    expect(up[gap]!.value[1]).toBeNull();
  });
});
