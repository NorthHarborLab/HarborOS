import type { DesktopAuditStats } from "@mistyberry/desktop-sdk";
import { expect, it } from "vitest";
import { auditChart, auditDrillFilters, auditKpis, auditFilterChips } from "./analytics";
import { emptyAuditFilters, toAuditFilters } from "./filters";

const data: DesktopAuditStats = {
  from: "2026-09-30T16:00:00Z",
  to: "2026-10-07T16:00:00Z",
  total: 4,
  readableFields: [
    "occurredAtUtc",
    "category",
    "outcome",
    "actorId",
    "actorName",
    "operation",
    "sourceService",
    "targetResource",
  ],
  outcomes: { succeeded: 2, failed: 1, denied: 1 },
  dailyTrend: [{ date: "2026-10-06", total: 4, succeeded: 2, failed: 1, denied: 1 }],
  categories: [{ key: "login", count: 4 }],
  topActors: [{ key: "123", label: "负责人", count: 4 }],
  topOperations: [{ key: "user.login", count: 4 }],
  topResources: [{ key: "user", count: 4 }],
  topServices: [{ key: "identity", count: 4 }],
};

it("clips Beijing days to the effective interval and preserves other filters", () => {
  const chart = auditChart(data, "occurredAtUtc");
  if (typeof chart === "string") throw new Error(chart);
  const filters = { ...emptyAuditFilters(), actorId: "123" };
  expect(toAuditFilters(auditDrillFilters(data, filters, chart, 0)!)).toEqual({
    actorId: "123",
    from: "2026-10-05T16:00:00.000Z",
    to: "2026-10-06T16:00:00.000Z",
  });
  expect(
    auditDrillFilters({ ...data, from: "2026-10-06T03:10:00Z" }, filters, chart, 0)?.from,
  ).toBe("2026-10-06T11:10:00");
  expect(auditDrillFilters(data, filters, chart, 1)).toBeUndefined();
});

it("drills into original keys instead of translated labels or actor names", () => {
  for (const [field, value] of [
    ["category", "login"],
    ["outcome", "Succeeded"],
    ["actorId", "123"],
    ["operation", "user.login"],
    ["sourceService", "identity"],
    ["targetResource", "user"],
  ] as const) {
    const chart = auditChart(data, field);
    if (typeof chart === "string") throw new Error(chart);
    const filters = auditDrillFilters(data, emptyAuditFilters(), chart, 0)!;
    expect(filters[field]).toBe(value);
    expect(filters.to).toBe("2026-10-08T00:00:00");
  }
  expect(auditFilterChips({ ...emptyAuditFilters(), category: "login" })[0]?.value).toBe("登录");
});

it("distinguishes empty results, restricted fields and the top-eight lower bound", () => {
  const restricted: DesktopAuditStats = { ...data, readableFields: ["occurredAtUtc"] };
  expect(auditChart(restricted, "occurredAtUtc")).toMatchObject({ outcomes: false });
  expect(auditChart(restricted, "sourceService")).toBe("无查看来源服务统计的权限");
  expect(auditChart({ ...data, readableFields: [] }, "occurredAtUtc")).toBe(
    "无查看发生时间统计的权限",
  );
  expect(auditChart({ ...data, total: 0 }, "operation")).toContain("暂无");
  expect(auditKpis(restricted, "system")[1]?.value).toBe("无权查看");
  expect(auditKpis(data, "person")[1]?.caption).toBe("成功率 50.0%");
  expect(auditKpis(data, "person")[4]?.label).toBe("活跃操作主体");
  expect(
    auditKpis(
      { ...data, topServices: Array.from({ length: 8 }, (_, i) => ({ key: String(i), count: 1 })) },
      "system",
    )[4]?.value,
  ).toBe("≥ 8");
});
