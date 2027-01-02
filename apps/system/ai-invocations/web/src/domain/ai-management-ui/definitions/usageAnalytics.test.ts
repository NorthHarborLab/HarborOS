import type { DesktopAiInvocation, DesktopAiUsageSummary } from "@mistyberry/desktop-sdk";
import { expect, it } from "vitest";
import {
  addExactDecimals,
  dailyTokenTrendData,
  dailyTrafficTrendData,
  dimensionRankingData,
  exactAverage,
  exactPercent,
  formatGroupedDecimal,
  invocationDurationText,
  invocationTokenSlices,
  usageDistributionViews,
  usageOverviewCards,
} from "./usageAnalytics";

it("formats huge integers and tiny decimals without floating-point precision loss", () => {
  expect(formatGroupedDecimal("18446744073709551614")).toBe("18,446,744,073,709,551,614");
  expect(formatGroupedDecimal("0.000000000000000001")).toBe("0.000000000000000001");
  expect(addExactDecimals(["79228162514264337593543950335", "0.000000000000000001"])).toBe(
    "79228162514264337593543950335.000000000000000001",
  );
  expect(exactPercent("39", "41")).toBe("95.12%");
  expect(exactPercent("0", "0")).toBeUndefined();
  expect(exactAverage("492", "41", 0)).toBe("12");
});

it("builds rich KPI cards while strictly omitting denied RBAC fields", () => {
  const fullSummary: DesktopAiUsageSummary = {
    cacheHitInputTokens: "180",
    cacheMissInputTokens: "120",
    costUnknownCount: "1",
    costs: [
      { amount: "1.25", currency: "CNY" },
      { amount: "0.05", currency: "USD" },
    ],
    dailyUsage: [{ date: "2026-10-07", requestCount: "41" }],
    failedCount: "1",
    id: "summary",
    images: "4",
    inputTokens: "300",
    modelSummaries: [
      {
        costs: [],
        model: "gpt-6.3-astra",
        requestCount: "41",
        source: "ai",
      },
    ],
    outputTokens: "192",
    providerSummaries: [{ provider: "openai", requestCount: "41" }],
    readableFields: [
      "requestCount",
      "succeededCount",
      "failedCount",
      "unknownCount",
      "inputTokens",
      "outputTokens",
      "totalTokens",
      "cacheHitInputTokens",
      "cacheMissInputTokens",
      "costs",
      "costUnknownCount",
      "usageUnknownCount",
      "images",
      "dailyUsage",
      "modelSummaries",
      "providerSummaries",
      "sceneSummaries",
      "sources",
    ],
    requestCount: "41",
    sceneSummaries: [{ requestCount: "41", scene: "chat" }],
    sources: [{ requestCount: "41", source: "ai" }],
    succeededCount: "39",
    totalTokens: "492",
    unknownCount: "1",
    usageUnknownCount: "0",
  };

  const cards = usageOverviewCards(fullSummary, "2026-10-01", "2026-10-07");
  expect(cards.map((item) => item.key)).toEqual([
    "requests",
    "reliability",
    "tokens",
    "cache",
    "billing",
    "dimensions",
  ]);
  expect(cards.find((item) => item.key === "reliability")?.value).toBe("95.12%");
  expect(cards.find((item) => item.key === "cache")?.value).toBe("60%");
  expect(cards.find((item) => item.key === "billing")?.value).toBe("CNY 1.25 / USD 0.05");
  expect(cards.find((item) => item.key === "dimensions")?.value).toBe("图片 4 张");

  const restricted: DesktopAiUsageSummary = {
    costs: [{ amount: "1.25", currency: "CNY" }],
    id: "summary",
    readableFields: ["requestCount", "costs"],
    requestCount: "41",
  };
  const restrictedCards = usageOverviewCards(restricted, "2026-10-01", "2026-10-07");
  expect(restrictedCards.map((item) => item.key)).toEqual(["requests", "billing"]);
  expect(JSON.stringify(restrictedCards)).not.toContain("95.12%");
  expect(JSON.stringify(restrictedCards)).not.toContain("60%");
});

it("fills idle calendar days in traffic and token series without inventing 0% success rate", () => {
  const daily = [
    {
      cacheHitInputTokens: "60",
      cacheMissInputTokens: "40",
      date: "2026-10-01",
      failedCount: "1",
      inputTokens: "100",
      outputTokens: "50",
      requestCount: "4",
      succeededCount: "3",
      totalTokens: "150",
      unknownCount: "0",
    },
    {
      date: "2026-10-03",
      failedCount: "0",
      inputTokens: "20",
      outputTokens: "10",
      requestCount: "2",
      succeededCount: "2",
      totalTokens: "30",
      unknownCount: "0",
    },
  ];
  const traffic = dailyTrafficTrendData(daily, "2026-10-01", "2026-10-03");
  expect(traffic.dates).toEqual(["2026-10-01", "2026-10-02", "2026-10-03"]);
  expect(traffic.activeDays).toBe(2);
  expect(traffic.peakDate).toBe("2026-10-01");
  expect(traffic.peakRequests).toBe("4");
  expect(traffic.successRate).toEqual([75, null, 100]);

  const tokens = dailyTokenTrendData(daily, "2026-10-01", "2026-10-03");
  expect(tokens.hasCacheData).toBe(true);
  expect(tokens.total.map((item) => item.raw)).toEqual(["150", "0", "30"]);
  expect(tokens.cacheHit.map((item) => item.raw)).toEqual(["60", "0", "0"]);
});

it("ranks dimensions strictly per currency and hides unauthorized dimensions or cost breakdowns", () => {
  const summary: DesktopAiUsageSummary = {
    costBreakdowns: [
      {
        aiAmount: "2.5",
        aiCalculatedCount: "3",
        currency: "USD",
        videoConfirmedAmount: "0",
        videoConfirmedCount: "0",
        videoEstimatedAmount: "0",
        videoEstimatedCount: "0",
      },
    ],
    costs: [{ amount: "2.5", currency: "USD" }],
    id: "summary",
    modelSummaries: [
      {
        costs: [
          {
            aiAmount: "0.5",
            aiCalculatedCount: "1",
            currency: "USD",
            videoConfirmedAmount: "0",
            videoConfirmedCount: "0",
            videoEstimatedAmount: "0",
            videoEstimatedCount: "0",
          },
        ],
        model: "gpt-5.4-mini",
        requestCount: "10",
        source: "ai",
        totalTokens: "1000",
      },
      {
        costs: [
          {
            aiAmount: "2",
            aiCalculatedCount: "2",
            currency: "USD",
            videoConfirmedAmount: "0",
            videoConfirmedCount: "0",
            videoEstimatedAmount: "0",
            videoEstimatedCount: "0",
          },
        ],
        model: "gpt-6.3-astra",
        requestCount: "5",
        source: "ai",
        totalTokens: "4000",
      },
    ],
    providerSummaries: [
      {
        costs: [
          {
            aiAmount: "2.5",
            aiCalculatedCount: "3",
            currency: "USD",
            videoConfirmedAmount: "0",
            videoConfirmedCount: "0",
            videoEstimatedAmount: "0",
            videoEstimatedCount: "0",
          },
        ],
        provider: "openai",
        requestCount: "15",
        totalTokens: "5000",
      },
    ],
    readableFields: [
      "requestCount",
      "totalTokens",
      "costs",
      "costBreakdowns",
      "modelSummaries",
      "providerSummaries",
      "sources",
      "inputTokens",
      "outputTokens",
      "cacheHitInputTokens",
      "cacheMissInputTokens",
    ],
    sources: [{ requestCount: "15", source: "ai", totalTokens: "5000" }],
    inputTokens: "3000",
    outputTokens: "2000",
    cacheHitInputTokens: "1200",
    cacheMissInputTokens: "1800",
  };

  const byRequests = dimensionRankingData(summary, "model", "requests");
  expect(byRequests.entries.map((item) => item.label)).toEqual(["gpt-5.4-mini", "gpt-6.3-astra"]);

  const byCost = dimensionRankingData(summary, "model", "cost", "USD");
  expect(byCost.entries.map((item) => item.label)).toEqual(["gpt-6.3-astra", "gpt-5.4-mini"]);
  expect(byCost.entries[0]?.primary.raw).toBe("2");

  const deniedScene = dimensionRankingData(summary, "scene", "requests");
  expect(deniedScene.readable).toBe(false);
  expect(deniedScene.emptyMessage).toBe("无查看按业务场景排行的权限");

  const views = usageDistributionViews(summary);
  expect(views.map((item) => item.mode)).toEqual([
    "source-requests",
    "source-tokens",
    "token-structure",
  ]);
  const tokenView = views.find((item) => item.mode === "token-structure");
  expect(tokenView?.items.map((item) => `${item.label}:${item.percentText}`)).toEqual([
    "输出 Token:40%",
    "输入（缓存未命中）:36%",
    "输入（缓存命中）:24%",
  ]);
});

it("computes single-invocation elapsed duration and token donut slices only from readable fields", () => {
  const row: DesktopAiInvocation = {
    cacheHitInputTokens: "40",
    cacheMissInputTokens: "60",
    completedAt: "2026-10-07T15:00:01.350Z",
    createdAt: "2026-10-07T15:00:00.000Z",
    id: "1",
    outputTokens: "100",
    source: "ai",
  };
  const fullReadable = new Set([
    "createdAt",
    "completedAt",
    "cacheHitInputTokens",
    "cacheMissInputTokens",
    "outputTokens",
  ]);
  expect(invocationDurationText(row, fullReadable)).toBe("1.35 s");
  expect(
    invocationTokenSlices(row, fullReadable).map((item) => `${item.key}:${item.percentText}`),
  ).toEqual(["output:50%", "miss:30%", "hit:20%"]);

  expect(invocationDurationText(row, new Set(["createdAt"]))).toBeUndefined();
});
