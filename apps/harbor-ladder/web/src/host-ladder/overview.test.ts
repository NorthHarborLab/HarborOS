import { describe, expect, it } from "vitest";
import { activeOutbounds, BANDWIDTH_SLOT_COUNT, compactExitLabel, createAppBandwidthTracker } from "./overview";

describe("概览图表", () => {
  it("按实际出口统计连接数，小流量出口归入其他，未知出口不与其他混淆", () => {
    const connections = ["", "DIRECT", "a", "b", "c", "", "a", "a", "DIRECT"].map((outbound) => ({
      outbound,
    }));
    expect(activeOutbounds(connections)).toEqual([
      { id: "a", value: 3 },
      { id: "", value: 2 },
      { id: "DIRECT", value: 2 },
      { id: null, value: 2 },
    ]);
    expect(activeOutbounds([])).toEqual([]);
  });
  it("保留长节点名中用于区分出口的编号", () => {
    const names = ["subscription-42@example-1.org", "subscription-42@example-2.org", "DIRECT"];
    expect(names.map((name) => compactExitLabel(name, names))).toEqual([
      "…le-1.org",
      "…le-2.org",
      "DIRECT",
    ]);
  });
  it("应用带宽排行固定显示 7 项，流量归零不消失且具备抗抖动迟滞", () => {
    const tracker = createAppBandwidthTracker(BANDWIDTH_SLOT_COUNT);
    const candidates = Array.from({ length: 5 }, (_, i) => ({
      path: `/usr/bin/app-${i}`,
      name: `App ${i}`,
      icon: "",
      total: (5 - i) * 1024,
      count: 0,
      processes: 1,
      binding: "",
    }));

    // 候选不足 7 个时也始终补齐到 7 个槽位，无实时流量时速率均为 0
    const initial = tracker.update([], candidates, true);
    expect(initial.rows).toHaveLength(7);
    expect(initial.rows.slice(0, 5).map((r) => r.name)).toEqual([
      "App 0",
      "App 1",
      "App 2",
      "App 3",
      "App 4",
    ]);
    expect(initial.rows.every((r) => r.down === 0 && r.up === 0)).toBe(true);
    expect(initial.rows[5]!.placeholder).toBe(true);
    expect(initial.rows[6]!.placeholder).toBe(true);

    // 新活动应用进入槽位并平滑平均，单秒轻微波动不会立刻导致名次互换跳动
    const tick1 = tracker.update(
      [
        { path: "/usr/bin/codex", outbound: "n1", down: 12000, up: 3000 },
        { path: "/usr/bin/app-0", outbound: "n1", down: 9000, up: 1000 },
      ],
      candidates,
      true,
    );
    expect(tick1.rows).toHaveLength(7);
    expect(tick1.rows.some((r) => r.path === "/usr/bin/codex" && r.down === 12000)).toBe(true);

    // 流量停止后在滑动窗口结束时精确归零，但应用保留在 7 个位置中不会消失
    tracker.update([], candidates, true);
    tracker.update([], candidates, true);
    const idle = tracker.update([], candidates, true);
    expect(idle.rows).toHaveLength(7);
    expect(idle.rows.some((r) => r.path === "/usr/bin/codex")).toBe(true);
    expect(idle.rows.every((r) => r.down === 0 && r.up === 0)).toBe(true);
  });
});
