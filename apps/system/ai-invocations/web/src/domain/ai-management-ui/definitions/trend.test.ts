import type { DesktopAiDailyCost } from "@mistyberry/desktop-sdk";
import { expect, it } from "vitest";
import { costTrendData, trendCurrencies } from "./trend";

const dailyCosts: DesktopAiDailyCost[] = [
  {
    costUnknownCount: "0",
    date: "2026-10-12",
    costs: [
      {
        aiAmount: "0.000000000001",
        aiCalculatedCount: "1",
        currency: "CNY",
        videoConfirmedAmount: "0",
        videoConfirmedCount: "0",
        videoEstimatedAmount: "0",
        videoEstimatedCount: "0",
      },
    ],
  },
  {
    costUnknownCount: "1",
    date: "2026-10-14",
    costs: [
      {
        aiAmount: "2.50",
        aiCalculatedCount: "2",
        currency: "USD",
        videoConfirmedAmount: "3.00",
        videoConfirmedCount: "1",
        videoEstimatedAmount: "4.00",
        videoEstimatedCount: "1",
      },
    ],
  },
];

it("keeps original decimal text while filling missing chart dates with zero coordinates", () => {
  const data = costTrendData(dailyCosts, "2026-10-12", "2026-10-14", "CNY");
  expect(data.dates).toEqual(["2026-10-12", "2026-10-13", "2026-10-14"]);
  expect(data.ai.map((item) => item.raw)).toEqual(["0.000000000001", "0", "0"]);
  expect(data.ai[0]?.value).toBe(0.000000000001);
  expect(data.unknownCounts).toEqual(["0", "0", "1"]);
  const usdData = costTrendData(dailyCosts, "2026-10-12", "2026-10-14", "USD");
  expect(usdData.total.map((item) => item.raw)).toEqual(["0", "0", "9.5"]);
});

it("lists only currencies returned by the server", () => {
  expect(trendCurrencies(dailyCosts)).toEqual(["CNY", "USD"]);
});
