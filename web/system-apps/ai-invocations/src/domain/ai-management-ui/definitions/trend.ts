import type { DesktopAiDailyCost } from "@mistyberry/desktop-sdk";
import { addExactDecimals, calendarDays } from "./usageAnalytics";

export interface CostTrendPoint {
  raw: string;
  value: number | null;
}

export interface CostTrendData {
  ai: CostTrendPoint[];
  dates: string[];
  total: CostTrendPoint[];
  unknownCounts: string[];
  videoConfirmed: CostTrendPoint[];
  videoEstimated: CostTrendPoint[];
}

export function trendCurrencies(items?: DesktopAiDailyCost[]): string[] {
  return [
    ...new Set((items ?? []).flatMap((item) => (item.costs ?? []).map((cost) => cost.currency))),
  ].sort((left, right) => left.localeCompare(right));
}

export function costTrendData(
  items: DesktopAiDailyCost[] | undefined,
  startDate: string,
  endDate: string,
  currency: string,
): CostTrendData {
  const byDate = new Map((items ?? []).map((item) => [item.date, item]));
  const dates = calendarDays(startDate, endDate);
  const points = dates.map((date) => {
    const day = byDate.get(date);
    const item = day?.costs?.find((cost) => cost.currency === currency);
    const aiRaw = item?.aiAmount ?? "0";
    const confirmedRaw = item?.videoConfirmedAmount ?? "0";
    const estimatedRaw = item?.videoEstimatedAmount ?? "0";
    return {
      ai: point(aiRaw),
      total: point(addExactDecimals([aiRaw, confirmedRaw, estimatedRaw])),
      unknownCount: day?.costUnknownCount ?? "0",
      videoConfirmed: point(confirmedRaw),
      videoEstimated: point(estimatedRaw),
    };
  });
  return {
    ai: points.map((item) => item.ai),
    dates,
    total: points.map((item) => item.total),
    unknownCounts: points.map((item) => item.unknownCount),
    videoConfirmed: points.map((item) => item.videoConfirmed),
    videoEstimated: points.map((item) => item.videoEstimated),
  };
}

function point(raw: string): CostTrendPoint {
  const value = Number(raw);
  return { raw, value: Number.isFinite(value) ? value : null };
}
