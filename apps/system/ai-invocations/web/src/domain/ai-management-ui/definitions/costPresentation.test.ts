import type { DesktopAiInvocation, DesktopAiUsageSummary } from "@mistyberry/desktop-sdk";
import { expect, it } from "vitest";
import {
  formatCurrencyCosts,
  formatNumericBillingFigures,
  invocationCostDetails,
  invocationCostHeadline,
  invocationPricingDetails,
  invocationTokenCostRows,
  invocationUsageDetails,
  modelUsageHeadline,
  overviewFieldReadable,
  pricingPeriodLabel,
  resolveActiveCliEngineGauge,
  summarizeCliEngineQuota,
  usageCostBreakdowns,
  usageFieldReadable,
  usageMetrics,
  usageUnknownCostCount,
} from "./costPresentation";

it("preserves decimal strings including zero in usage and invocation presentation", () => {
  const summary = {
    id: "summary",
    requestCount: "0",
    totalTokens: "12",
    costUnknownCount: "0",
  } satisfies DesktopAiUsageSummary;
  const invocation = {
    id: "invocation.one",
    createdAt: "2026-10-17T00:00:00Z",
    costAmount: "0",
    costCurrency: "USD",
    costStatus: "calculated",
  } satisfies DesktopAiInvocation;

  expect(usageMetrics(summary)).toEqual([
    { key: "requestCount", label: "请求数", value: "0" },
    { key: "totalTokens", label: "总 Token", value: "12" },
  ]);
  expect(usageUnknownCostCount(summary)).toBe("0");
  expect(invocationCostHeadline(invocation, new Set(["costAmount", "costCurrency"]))).toBe("0 USD");
});

it("keeps readable null usage metrics visible and labels unknown results separately", () => {
  const summary = {
    id: "summary",
    requestCount: "13",
    succeededCount: "12",
    failedCount: "0",
    totalTokens: null,
    unknownCount: "1",
    readableFields: [
      "requestCount",
      "succeededCount",
      "failedCount",
      "totalTokens",
      "unknownCount",
    ],
  } satisfies DesktopAiUsageSummary;

  expect(usageMetrics(summary)).toEqual([
    { caption: "1 笔结果未知", key: "requestCount", label: "请求数", value: "13" },
    { key: "succeededCount", label: "成功请求", value: "12" },
    { key: "failedCount", label: "失败请求", value: "0" },
    { key: "totalTokens", label: "总 Token", value: "—" },
  ]);
});

it("explains missing cache splits without exposing unreadable cost fields", () => {
  const invocation = {
    id: "invocation.two",
    createdAt: "2026-10-17T00:00:00Z",
    cacheHitInputTokens: null,
    cacheMissInputTokens: null,
    costAmount: null,
    costCurrency: null,
    costStatus: "unknown",
    costReason: "cache-breakdown-missing",
    inputCost: "should-not-leak",
    source: "ai",
  } satisfies DesktopAiInvocation;
  const readable = new Set([
    "source",
    "cacheHitInputTokens",
    "cacheMissInputTokens",
    "costAmount",
    "costCurrency",
    "costStatus",
    "costReason",
  ]);

  expect(invocationCostHeadline(invocation, readable)).toBe("成本未知");
  expect(invocationCostDetails(invocation, readable)).toEqual([
    ["未提供缓存拆分"],
    ["未提供缓存拆分，且命中价与未命中价不同"],
  ]);
  expect(invocationCostDetails(invocation, readable).flat().join(" ")).not.toContain(
    "should-not-leak",
  );
});

it("does not show unknown reasons on calculated costs or cache hints on video rows", () => {
  const invocation = {
    id: "invocation.video",
    createdAt: "2026-10-17T00:00:00Z",
    source: "video",
    cacheHitInputTokens: null,
    cacheMissInputTokens: null,
    costAmount: "0.001250",
    costCurrency: "USD",
    costStatus: "calculated",
    costReason: "fixture-should-be-ignored",
  } satisfies DesktopAiInvocation;
  const readable = new Set([
    "source",
    "cacheHitInputTokens",
    "cacheMissInputTokens",
    "costAmount",
    "costCurrency",
    "costStatus",
    "costReason",
  ]);

  expect(invocationCostHeadline(invocation, readable)).toBe("0.001250 USD");
  expect(invocationCostDetails(invocation, readable)).toEqual([]);
});

it("shows the backend-selected schedule name and hides pricing details from video rows", () => {
  const invocation = {
    id: "invocation.scheduled",
    createdAt: "2026-10-17T00:00:00Z",
    source: "ai",
    pricingPeriod: "scheduled",
    pricingPeriodName: "工作日晚高峰",
    pricingEvaluatedAt: "2026-10-17T01:30:00Z",
    pricingCalendarVersion: null,
  } satisfies DesktopAiInvocation;
  const readable = new Set([
    "source",
    "pricingPeriod",
    "pricingPeriodName",
    "pricingEvaluatedAt",
    "pricingCalendarVersion",
  ]);

  expect(invocationPricingDetails(invocation, readable)[0]).toBe("计价时段 工作日晚高峰");
  expect(invocationPricingDetails(invocation, readable)[1]).toMatch(/^计价时刻 /);
  expect(invocationPricingDetails({ ...invocation, source: "video" }, readable)).toEqual([]);
});

it("labels current and legacy server pricing periods without client-side time inference", () => {
  expect([
    pricingPeriodLabel("scheduled", "周末"),
    pricingPeriodLabel("scheduled"),
    pricingPeriodLabel("default"),
    pricingPeriodLabel("standard"),
    pricingPeriodLabel("peak"),
    pricingPeriodLabel("off-peak"),
    pricingPeriodLabel("unknown"),
  ]).toEqual(["周末", "已匹配时段", "默认价格", "固定价格", "高峰", "空闲", "无法判定"]);
});

it("translates an unavailable pricing calendar only for unknown costs", () => {
  const invocation = {
    id: "invocation.unknown-calendar",
    createdAt: "2026-10-17T00:00:00Z",
    source: "ai",
    costStatus: "unknown",
    costReason: "pricing-calendar-unavailable",
    pricingPeriod: "unknown",
  } satisfies DesktopAiInvocation;
  const readable = new Set(["source", "costStatus", "costReason", "pricingPeriod"]);

  expect(invocationPricingDetails(invocation, readable)).toEqual(["计价时段 无法判定"]);
  expect(invocationCostDetails(invocation, readable)).toEqual([
    ["计价日历不可用，无法判定高峰或空闲时段"],
  ]);
});

it("keeps server cost categories separate and treats an omitted breakdown as unreadable", () => {
  const restricted = {
    id: "summary",
    readableFields: ["requestCount"],
  } satisfies DesktopAiUsageSummary;
  expect(usageCostBreakdowns(restricted)).toEqual([]);
  expect(usageFieldReadable(restricted, "costBreakdowns")).toBe(false);
  expect(
    usageCostBreakdowns({
      id: "summary",
      costBreakdowns: [
        {
          aiAmount: "1.25",
          aiCalculatedCount: "2",
          currency: "CNY",
          videoConfirmedAmount: "3.5",
          videoConfirmedCount: "1",
          videoEstimatedAmount: "4.75",
          videoEstimatedCount: "2",
        },
      ],
    }),
  ).toEqual([
    {
      aiAmount: "1.25",
      aiCalculatedCount: "2",
      currency: "CNY",
      videoConfirmedAmount: "3.5",
      videoConfirmedCount: "1",
      videoEstimatedAmount: "4.75",
      videoEstimatedCount: "2",
    },
  ]);
  expect(
    usageFieldReadable(
      {
        id: "summary",
        costBreakdowns: [],
        readableFields: ["costBreakdowns"],
      },
      "costBreakdowns",
    ),
  ).toBe(true);
});

it("builds cost rows from readable server totals without calculating them in the browser", () => {
  const invocation = {
    id: "invocation.pricing",
    createdAt: "2026-10-17T00:00:00Z",
    cacheHitInputCost: "0",
    cacheHitInputTokens: "12",
    cacheMissInputTokens: "7",
    costAmount: "9.75",
    pricingCurrency: "CNY",
    pricingInputCacheHitPerMillion: "0",
    pricingInputCacheMissPerMillion: "1",
    pricingOutputPerMillion: "2",
    totalTokens: "99",
  } satisfies DesktopAiInvocation;

  expect(
    invocationTokenCostRows(
      invocation,
      new Set([
        "cacheHitInputCost",
        "cacheHitInputTokens",
        "cacheMissInputTokens",
        "costAmount",
        "pricingInputCacheHitPerMillion",
        "totalTokens",
      ]),
    ),
  ).toEqual([
    {
      cost: "无查看权限",
      key: "cache-miss",
      label: "输入（缓存未命中）",
      rate: "无查看权限",
      tokens: "7",
      total: false,
    },
    {
      cost: "0",
      key: "cache-hit",
      label: "输入（缓存命中）",
      rate: "0",
      tokens: "12",
      total: false,
    },
    {
      cost: "9.75",
      key: "total",
      label: "总计",
      rate: "—",
      tokens: "99",
      total: true,
    },
  ]);
});

it("shows actual vector and 3D token usage without inventing cache splits or leaking fields", () => {
  const invocation = {
    id: "invocation.embedding",
    createdAt: "2026-10-18T00:00:00Z",
    inputTokens: "17",
    totalTokens: "17",
    outputTokens: "private",
  } satisfies DesktopAiInvocation;
  expect(invocationUsageDetails(invocation, new Set(["inputTokens", "totalTokens"]))).toEqual([
    { label: "输入 Token", value: "17" },
    { label: "总 Token", value: "17" },
  ]);
});

it("shows exact image and billed-character measurements without converting to floating point", () => {
  expect(modelUsageHeadline({ images: "2" })).toBe("2 张图片");
  expect(modelUsageHeadline({ characters: "9223372036854775807" })).toBe(
    "9223372036854775807 个计费字符",
  );
  expect(modelUsageHeadline({ images: null, characters: null })).toBe("用量未知");
  expect(modelUsageHeadline({ characters: "100" }, new Set(["totalTokens"]))).toBe("用量未知");
  const row = {
    id: "speech",
    createdAt: "",
    source: "speech",
    characters: "25",
    images: null,
  } satisfies DesktopAiInvocation;
  expect(invocationUsageDetails(row, new Set(["characters"]))).toEqual([
    { label: "配音计费字符", value: "25" },
  ]);
  expect(invocationUsageDetails(row, new Set(["images"]))).toEqual([]);
});

it("omits model cost and token columns when only image counts are readable", async () => {
  const { modelSummaryColumns } = await import("./columns");
  const fields = modelSummaryColumns(new Set(["requestCount", "images"])).map(
    (column) => column.field,
  );
  expect(fields).toContain("images");
  expect(fields).toContain("requestCount");
  expect(fields).not.toContain("costs");
  expect(fields).not.toContain("totalTokens");
  expect(fields).not.toContain("costUnknownCount");
  expect(modelSummaryColumns(new Set(["costs"])).some((column) => column.field === "costs")).toBe(
    true,
  );
});

it("keeps currency costs separated and never fakes missing CLI quotas as zero", () => {
  expect(
    formatCurrencyCosts([
      { currency: "USD", amount: "1234.56" },
      { currency: "CNY", amount: "88.5" },
    ]),
  ).toEqual([
    { currency: "CNY", amount: "88.5" },
    { currency: "USD", amount: "1,234.56" },
  ]);
  expect(
    overviewFieldReadable(
      { id: "overview", readableFields: ["today", "allTime", "costs"] },
      "costs",
    ),
  ).toBe(true);
  expect(
    summarizeCliEngineQuota({
      engine: "agy",
      displayName: "Antigravity CLI",
      enabled: true,
      available: false,
      version: null,
      accountType: null,
      loginRequired: false,
      quotas: [],
      capturedAt: "2026-12-24T00:00:00Z",
      fromCache: false,
      warnings: ["未安装"],
    }),
  ).toMatchObject({ badgeLabel: "未就绪", compassTone: "orange", tone: "warning" });
  expect(
    summarizeCliEngineQuota({
      engine: "codex",
      displayName: "Codex CLI",
      enabled: true,
      available: true,
      version: "0.9.0",
      accountType: "Plus",
      loginRequired: false,
      quotas: [
        { label: "5h 窗口", remainingPercent: 84.2, resetsAt: null },
        { label: "周窗口", remainingPercent: 18.5, resetsAt: "2026-12-28T00:00:00Z" },
      ],
      capturedAt: "2026-12-24T00:00:00Z",
      fromCache: true,
      warnings: [],
    }),
  ).toMatchObject({
    badgeLabel: "18.5%",
    tone: "warning",
    primaryQuota: { label: "周窗口", remainingPercent: 18.5 },
  });
});

it("prioritizes native Gemini pools for Antigravity default gauge and supports multi-quota switching plus numeric zero billing", () => {
  const agyMultiPool = {
    engine: "agy" as const,
    displayName: "Antigravity CLI",
    enabled: true,
    available: true,
    version: "1.9.2",
    accountType: "Team",
    loginRequired: false,
    quotas: [
      { label: "Gemini · 5h 额度", remainingPercent: 44.5, resetsAt: "2026-12-24T11:22:01Z" },
      { label: "Gemini · 周额度", remainingPercent: 62.4, resetsAt: "2026-12-30T01:32:03Z" },
      { label: "Claude/GPT · 周额度", remainingPercent: 0, resetsAt: "2026-12-25T06:03:33Z" },
    ],
    capturedAt: "2026-12-24T09:00:00Z",
    fromCache: false,
    warnings: [],
  };

  expect(summarizeCliEngineQuota(agyMultiPool)).toMatchObject({
    badgeLabel: "44.5%",
    tone: "positive",
    primaryQuota: { label: "Gemini · 5h 额度", remainingPercent: 44.5 },
  });

  const defaultGauge = resolveActiveCliEngineGauge(agyMultiPool);
  expect(defaultGauge.canSwitch).toBe(true);
  expect(defaultGauge.activeIndex).toBe(0);
  expect(defaultGauge.valueText).toBe("44.5%");
  expect(defaultGauge.options.map((opt) => opt.shortLabel)).toEqual([
    "Gemini 5h",
    "Gemini 周",
    "Claude/GPT 周",
  ]);

  const switchedWeekly = resolveActiveCliEngineGauge(agyMultiPool, "Gemini · 周额度");
  expect(switchedWeekly.activeIndex).toBe(1);
  expect(switchedWeekly.valueText).toBe("62.4%");
  expect(switchedWeekly.resetTooltip).toContain("重置时刻 2026-12-30 09:32:03");
  expect(switchedWeekly.resetTooltip).not.toContain("北京时间");

  const switched3p = resolveActiveCliEngineGauge(agyMultiPool, "Claude/GPT · 周额度");
  expect(switched3p.activeIndex).toBe(2);
  expect(switched3p.valueText).toBe("0.0%");
  expect(switched3p.tone).toBe("danger");

  expect(formatNumericBillingFigures([], [{ currency: "USD", amount: "19.40" }])).toEqual([
    { currency: "USD", amount: "0.00" },
  ]);
  expect(formatNumericBillingFigures([], [])).toEqual([{ currency: "", amount: "0.00" }]);
});

it("computes codex-usage-compass time-budget coverage, 6-band tones, and reset countdowns", async () => {
  const { computeCompassQuotaMetrics, formatCompassCountdown } = await import("./costPresentation");
  const now = Date.parse("2026-12-24T00:00:00Z");
  const halfWeekReset = new Date(now + 5_040 * 60_000).toISOString();

  expect(formatCompassCountdown(5_040 * 60_000, false)).toBe("3 天 12 小时 0 分 0 秒");
  expect(formatCompassCountdown(5_040 * 60_000, true)).toBe("3天 12小时");

  // 50% time left -> targetReserve = 50%
  expect(
    computeCompassQuotaMetrics(
      { label: "周额度", remainingPercent: 80, resetsAt: halfWeekReset },
      now,
    ),
  ).toMatchObject({
    compassTone: "cyan",
    paceLabel: "可以多探索",
    ringFillPercent: 100,
    targetReserveText: "50.0%",
    coverageText: "160.0%",
  });

  expect(
    computeCompassQuotaMetrics(
      { label: "周额度", remainingPercent: 60, resetsAt: halfWeekReset },
      now,
    ),
  ).toMatchObject({
    compassTone: "green",
    paceLabel: "节奏合适",
    ringFillPercent: 100,
    coverageText: "120.0%",
  });

  expect(
    computeCompassQuotaMetrics(
      { label: "周额度", remainingPercent: 45, resetsAt: halfWeekReset },
      now,
    ),
  ).toMatchObject({
    compassTone: "blue",
    paceLabel: "接近预算",
    ringFillPercent: 90,
    coverageText: "90.0%",
  });

  expect(
    computeCompassQuotaMetrics(
      {
        label: "5h 额度",
        remainingPercent: 30,
        resetsAt: new Date(now + 150 * 60_000).toISOString(),
      },
      now,
    ),
  ).toMatchObject({
    compassTone: "yellow",
    paceLabel: "精打细算",
    ringFillPercent: 60,
    coverageText: "60.0%",
  });

  expect(
    computeCompassQuotaMetrics(
      {
        label: "5h 额度",
        remainingPercent: 18,
        resetsAt: new Date(now + 150 * 60_000).toISOString(),
      },
      now,
    ),
  ).toMatchObject({
    compassTone: "orange",
    paceLabel: "放慢节奏",
    ringFillPercent: 36,
    coverageText: "36.0%",
  });

  expect(
    computeCompassQuotaMetrics(
      {
        label: "5h 额度",
        remainingPercent: 10,
        resetsAt: new Date(now + 150 * 60_000).toISOString(),
      },
      now,
    ),
  ).toMatchObject({
    compassTone: "red",
    paceLabel: "留给重要任务",
    ringFillPercent: 20,
    coverageText: "20.0%",
  });
});

it("surfaces backend warning text when CLI quota windows are empty due to fetch failure", () => {
  const withWarning = resolveActiveCliEngineGauge({
    engine: "agy",
    displayName: "Antigravity CLI",
    enabled: true,
    available: true,
    version: "1.6.5",
    accountType: "antigravity",
    loginRequired: false,
    quotas: [],
    capturedAt: "2026-12-29T22:41:00Z",
    fromCache: false,
    warnings: ["Error: Eligibility check failed: not available in your location"],
  });
  expect(withWarning.resetSummaryLine).toBe("获取失败");
  expect(withWarning.caption).toBe(
    "Error: Eligibility check failed: not available in your location",
  );
  expect(withWarning.compassTone).toBe("orange");
  expect(withWarning.tone).toBe("warning");

  const withoutWarning = resolveActiveCliEngineGauge({
    engine: "codex",
    displayName: "Codex App Server",
    enabled: true,
    available: true,
    version: "0.180.0",
    accountType: "pro",
    loginRequired: false,
    quotas: [],
    capturedAt: "2026-12-29T22:41:00Z",
    fromCache: false,
    warnings: [],
  });
  expect(withoutWarning.resetSummaryLine).toBe("未就绪");
  expect(withoutWarning.caption).toBe("未上报限额窗口");
  expect(withoutWarning.compassTone).toBe("neutral");
});
