import type {
  DesktopAiCostBreakdown,
  DesktopAiDailyUsage,
  DesktopAiInvocation,
  DesktopAiUsageSummary,
} from "@mistyberry/desktop-sdk";
import { usageFieldReadable } from "./costPresentation";

export interface ChartPoint {
  raw: string;
  value: number | null;
}

export interface UsageOverviewCard {
  accent?: "accent" | "danger" | "neutral" | "success" | "warning";
  badge?: string;
  caption?: string;
  detail?: string;
  icon: "activity" | "coins" | "cpu" | "layers" | "shield" | "sparkles";
  key: string;
  label: string;
  value: string;
}

export interface DailyTrafficTrendData {
  activeDays: number;
  dates: string[];
  failed: ChartPoint[];
  peakDate?: string;
  peakRequests: string;
  succeeded: ChartPoint[];
  successRate: Array<number | null>;
  successRateText: string[];
  total: ChartPoint[];
  unknown: ChartPoint[];
}

export interface DailyTokenTrendData {
  cacheHit: ChartPoint[];
  cacheMiss: ChartPoint[];
  dates: string[];
  hasCacheData: boolean;
  input: ChartPoint[];
  output: ChartPoint[];
  peakDate?: string;
  peakTokens: string;
  total: ChartPoint[];
}

export type DistributionMode = "source-requests" | "source-tokens" | "status" | "token-structure";

export interface DistributionSlice {
  colorKey: "accent" | "cyan" | "danger" | "purple" | "success" | "teal" | "warning";
  key: string;
  label: string;
  percentText: string;
  raw: string;
  unit: string;
  value: number;
}

export interface DistributionView {
  emptyMessage: string;
  items: DistributionSlice[];
  label: string;
  mode: DistributionMode;
  totalText: string;
  unit: string;
}

export type RankingDimension = "model" | "provider" | "scene";
export type RankingMetric = "cost" | "requests" | "tokens";

export interface RankingEntry {
  filterKey?: string;
  key: string;
  label: string;
  primary: ChartPoint;
  quaternary?: ChartPoint;
  secondary?: ChartPoint;
  subtitle?: string;
  tertiary?: ChartPoint;
}

export interface RankingData {
  currencies: string[];
  dimension: RankingDimension;
  emptyMessage: string;
  entries: RankingEntry[];
  metric: RankingMetric;
  readable: boolean;
  unit: string;
}

const DAY_MS = 86_400_000;
const DECIMAL_SCALE = 18;
const SOURCE_LABELS: Record<string, string> = {
  "3d": "3D 生成",
  ai: "对话推理",
  embedding: "向量检索",
  image: "图片生成",
  speech: "配音合成",
  video: "视频生成",
};
const SOURCE_COLORS: Record<string, DistributionSlice["colorKey"]> = {
  "3d": "purple",
  ai: "accent",
  embedding: "cyan",
  image: "teal",
  speech: "warning",
  video: "success",
};

export function calendarDays(startDate: string, endDate: string): string[] {
  const start = Date.parse(`${startDate}T00:00:00Z`);
  const end = Date.parse(`${endDate}T00:00:00Z`);
  if (!Number.isFinite(start) || !Number.isFinite(end) || start > end) return [];
  const values: string[] = [];
  for (let current = start; current <= end; current += DAY_MS)
    values.push(new Date(current).toISOString().slice(0, 10));
  return values;
}

export function formatGroupedDecimal(raw?: string | null): string {
  if (typeof raw !== "string" || !raw.trim()) return "—";
  const normalized = raw.trim();
  if (!/^-?\d+(?:\.\d+)?$/u.test(normalized)) return normalized;
  const negative = normalized.startsWith("-");
  const unsigned = negative ? normalized.slice(1) : normalized;
  const [integerPart = "0", fractionPart] = unsigned.split(".");
  const grouped = integerPart.replace(/\B(?=(\d{3})+(?!\d))/gu, ",");
  const formatted = fractionPart !== undefined ? `${grouped}.${fractionPart}` : grouped;
  return negative ? `-${formatted}` : formatted;
}

export function parseNonNegativeBigInt(raw?: string | null): bigint | undefined {
  if (typeof raw !== "string" || !/^\d+$/u.test(raw)) return undefined;
  return BigInt(raw);
}

export function exactPercent(
  numeratorRaw?: string | null,
  denominatorRaw?: string | null,
): string | undefined {
  const numerator = parseScaledDecimal(numeratorRaw);
  const denominator = parseScaledDecimal(denominatorRaw);
  if (numerator === undefined || denominator === undefined || denominator <= 0n) return undefined;
  const basisPoints = (numerator * 10_000n + denominator / 2n) / denominator;
  const whole = basisPoints / 100n;
  const fraction = basisPoints % 100n;
  if (fraction === 0n) return `${whole.toString()}%`;
  const fractionDigits = fraction.toString().padStart(2, "0").replace(/0+$/u, "");
  return `${whole.toString()}.${fractionDigits}%`;
}

export function exactAverage(
  totalRaw?: string | null,
  countRaw?: string | null,
  fractionDigits = 1,
): string | undefined {
  const total = parseScaledDecimal(totalRaw);
  const count = parseNonNegativeBigInt(countRaw);
  if (total === undefined || count === undefined || count <= 0n) return undefined;
  const factor = 10n ** BigInt(fractionDigits);
  const divisor = count * 10n ** BigInt(DECIMAL_SCALE);
  const scaled = (total * factor + divisor / 2n) / divisor;
  if (fractionDigits <= 0) return formatGroupedDecimal(scaled.toString());
  const whole = scaled / factor;
  const remainder = (scaled % factor).toString().padStart(fractionDigits, "0").replace(/0+$/u, "");
  return formatGroupedDecimal(remainder ? `${whole.toString()}.${remainder}` : whole.toString());
}

export function addExactDecimals(values: Array<string | null | undefined>): string {
  let total = 0n;
  for (const item of values) {
    const parsed = parseScaledDecimal(item);
    if (parsed !== undefined) total += parsed;
  }
  return formatScaledDecimal(total);
}

export function compareExactDecimals(left?: string | null, right?: string | null): number {
  const a = parseScaledDecimal(left) ?? 0n;
  const b = parseScaledDecimal(right) ?? 0n;
  if (a === b) return 0;
  return a > b ? 1 : -1;
}

export function sourceDisplayLabel(source?: string): string {
  if (!source) return "未分类";
  return SOURCE_LABELS[source] ?? source;
}

export function usageOverviewCards(
  summary: DesktopAiUsageSummary | undefined,
  startDate: string,
  endDate: string,
): UsageOverviewCard[] {
  if (!summary) return [];
  const cards: UsageOverviewCard[] = [];
  const days = Math.max(1, calendarDays(startDate, endDate).length);
  const canRead = (field: string) => usageFieldReadable(summary, field);

  const requestCount = canRead("requestCount") ? str(summary.requestCount) : undefined;
  const succeededCount = canRead("succeededCount") ? str(summary.succeededCount) : undefined;
  const failedCount = canRead("failedCount") ? str(summary.failedCount) : undefined;
  const unknownCount = canRead("unknownCount") ? str(summary.unknownCount) : undefined;

  if (canRead("requestCount")) {
    const dailyAvg = exactAverage(requestCount, String(days), 1);
    const activeDays = canRead("dailyUsage")
      ? (summary.dailyUsage ?? []).filter(
          (item) => str(item.requestCount) && item.requestCount !== "0",
        ).length
      : undefined;
    const details: string[] = [];
    if (dailyAvg !== undefined) details.push(`日均 ${dailyAvg} 笔`);
    if (activeDays !== undefined) details.push(`${activeDays}/${days} 天活跃`);
    cards.push({
      accent: "accent",
      badge:
        unknownCount && unknownCount !== "0"
          ? `${formatGroupedDecimal(unknownCount)} 笔未知`
          : `${days} 天区间`,
      caption: details.join(" · ") || undefined,
      icon: "activity",
      key: "requests",
      label: "总调用请求",
      value: formatGroupedDecimal(requestCount),
    });
  }

  if (canRead("succeededCount") || canRead("failedCount")) {
    const rate =
      canRead("succeededCount") && canRead("requestCount")
        ? exactPercent(succeededCount, requestCount)
        : undefined;
    const parts: string[] = [];
    if (succeededCount !== undefined) parts.push(`成功 ${formatGroupedDecimal(succeededCount)}`);
    if (failedCount !== undefined) parts.push(`失败 ${formatGroupedDecimal(failedCount)}`);
    if (unknownCount !== undefined && unknownCount !== "0")
      parts.push(`未知 ${formatGroupedDecimal(unknownCount)}`);
    const hasFailures = failedCount !== undefined && failedCount !== "0";
    cards.push({
      accent: hasFailures ? "warning" : "success",
      badge:
        failedCount !== undefined && requestCount !== undefined && requestCount !== "0"
          ? `失败率 ${exactPercent(failedCount, requestCount) ?? "0%"}`
          : undefined,
      caption: parts.join(" · ") || undefined,
      icon: "shield",
      key: "reliability",
      label: rate !== undefined ? "调用成功率" : "执行结果统计",
      value:
        rate ??
        (requestCount === "0"
          ? "—"
          : succeededCount !== undefined
            ? formatGroupedDecimal(succeededCount)
            : formatGroupedDecimal(failedCount)),
    });
  }

  if (canRead("totalTokens") || canRead("inputTokens") || canRead("outputTokens")) {
    const totalTokens = canRead("totalTokens") ? str(summary.totalTokens) : undefined;
    const inputTokens = canRead("inputTokens") ? str(summary.inputTokens) : undefined;
    const outputTokens = canRead("outputTokens") ? str(summary.outputTokens) : undefined;
    const measuredCount =
      requestCount !== undefined && canRead("usageUnknownCount") && str(summary.usageUnknownCount)
        ? subtractCounts(requestCount, str(summary.usageUnknownCount)!)
        : requestCount;
    const avgTokens =
      totalTokens && measuredCount ? exactAverage(totalTokens, measuredCount, 0) : undefined;
    const parts: string[] = [];
    if (inputTokens !== undefined) parts.push(`输入 ${formatGroupedDecimal(inputTokens)}`);
    if (outputTokens !== undefined) parts.push(`输出 ${formatGroupedDecimal(outputTokens)}`);
    cards.push({
      accent: "accent",
      badge: avgTokens ? `均 ${avgTokens} / 笔` : undefined,
      caption: parts.join(" · ") || "当前筛选范围暂无 Token 计量",
      icon: "cpu",
      key: "tokens",
      label: "总 Token 消耗",
      value: formatGroupedDecimal(totalTokens),
    });
  }

  if (canRead("cacheHitInputTokens") || canRead("cacheMissInputTokens")) {
    const hit = canRead("cacheHitInputTokens") ? str(summary.cacheHitInputTokens) : undefined;
    const miss = canRead("cacheMissInputTokens") ? str(summary.cacheMissInputTokens) : undefined;
    const cacheTotal =
      hit !== undefined || miss !== undefined ? addExactDecimals([hit, miss]) : undefined;
    const hitRate =
      hit !== undefined && cacheTotal && cacheTotal !== "0"
        ? exactPercent(hit, cacheTotal)
        : undefined;
    const parts: string[] = [];
    if (hit !== undefined) parts.push(`命中 ${formatGroupedDecimal(hit)}`);
    if (miss !== undefined) parts.push(`未命中 ${formatGroupedDecimal(miss)}`);
    cards.push({
      accent: hitRate ? "success" : "neutral",
      badge: cacheTotal && cacheTotal !== "0" ? "Prompt Cache" : "无缓存拆分",
      caption: parts.join(" · ") || "上游未返回输入缓存拆分",
      icon: "layers",
      key: "cache",
      label: "输入缓存命中率",
      value: hitRate ?? "—",
    });
  }

  if (canRead("costs") || canRead("costUnknownCount") || canRead("usageUnknownCount")) {
    const costLines = canRead("costs")
      ? (summary.costs ?? []).map((item) => `${item.currency} ${formatGroupedDecimal(item.amount)}`)
      : [];
    const costUnknown = canRead("costUnknownCount") ? str(summary.costUnknownCount) : undefined;
    const usageUnknown = canRead("usageUnknownCount") ? str(summary.usageUnknownCount) : undefined;
    const pricedCount =
      requestCount !== undefined && costUnknown !== undefined
        ? subtractCounts(requestCount, costUnknown)
        : undefined;
    const coverageRate =
      pricedCount !== undefined && requestCount !== undefined
        ? exactPercent(pricedCount, requestCount)
        : undefined;
    const unknownParts: string[] = [];
    if (costUnknown !== undefined)
      unknownParts.push(`成本未知 ${formatGroupedDecimal(costUnknown)} 笔`);
    if (usageUnknown !== undefined)
      unknownParts.push(`用量未知 ${formatGroupedDecimal(usageUnknown)} 笔`);
    cards.push({
      accent: costUnknown && costUnknown !== "0" ? "warning" : "success",
      badge: coverageRate ? `计费覆盖 ${coverageRate}` : undefined,
      caption: unknownParts.join(" · ") || undefined,
      icon: "coins",
      key: "billing",
      label: canRead("costs") ? "已知总成本（分币种）" : "计费与计量完整度",
      value:
        costLines.length > 0
          ? costLines.join(" / ")
          : canRead("costs")
            ? "0"
            : (coverageRate ?? "—"),
    });
  }

  const mediaParts: string[] = [];
  if (canRead("images") && str(summary.images))
    mediaParts.push(`图片 ${formatGroupedDecimal(summary.images)} 张`);
  if (canRead("videoSeconds") && str(summary.videoSeconds))
    mediaParts.push(`视频 ${formatGroupedDecimal(str(summary.videoSeconds))} 秒`);
  if (canRead("characters") && str(summary.characters))
    mediaParts.push(`配音 ${formatGroupedDecimal(summary.characters)} 字符`);

  const coverageParts: string[] = [];
  if (canRead("providerSummaries") && summary.providerSummaries) {
    const count = summary.providerSummaries.filter((item) => item.provider).length;
    coverageParts.push(`供应商 ${count}`);
  }
  if (canRead("modelSummaries") && summary.modelSummaries) {
    const count = new Set(
      summary.modelSummaries.map((item) => item.model).filter((item) => Boolean(item)),
    ).size;
    coverageParts.push(`模型 ${count}`);
  }
  if (canRead("sceneSummaries") && summary.sceneSummaries) {
    const count = summary.sceneSummaries.filter((item) => item.scene).length;
    coverageParts.push(`业务 ${count}`);
  }
  if (canRead("sources") && summary.sources) {
    coverageParts.push(`来源 ${summary.sources.length}`);
  }

  if (mediaParts.length > 0 || coverageParts.length > 0) {
    cards.push({
      accent: "neutral",
      badge: mediaParts.length > 0 ? "多模态计量" : "活跃维度",
      caption:
        mediaParts.length > 0
          ? coverageParts.join(" · ") || "按实际返回计量汇总"
          : "当前筛选范围内实际命中的维度数",
      icon: "sparkles",
      key: "dimensions",
      label: mediaParts.length > 0 ? "多模态与媒体产出" : "调用覆盖范围",
      value: mediaParts.length > 0 ? mediaParts.join(" / ") : coverageParts.slice(0, 2).join(" · "),
    });
  }

  return cards;
}

export function dailyTrafficTrendData(
  items: DesktopAiDailyUsage[] | undefined,
  startDate: string,
  endDate: string,
): DailyTrafficTrendData {
  const byDate = new Map((items ?? []).map((item) => [item.date, item]));
  const dates = calendarDays(startDate, endDate);
  let activeDays = 0;
  let peakDate: string | undefined;
  let peakRequests = "0";

  const succeeded: ChartPoint[] = [];
  const failed: ChartPoint[] = [];
  const unknown: ChartPoint[] = [];
  const total: ChartPoint[] = [];
  const successRate: Array<number | null> = [];
  const successRateText: string[] = [];

  for (const date of dates) {
    const row = byDate.get(date);
    const totalRaw = str(row?.requestCount) ?? "0";
    const succeededRaw = str(row?.succeededCount) ?? "0";
    const failedRaw = str(row?.failedCount) ?? "0";
    const unknownRaw = str(row?.unknownCount) ?? "0";

    if (totalRaw !== "0") activeDays += 1;
    if (compareExactDecimals(totalRaw, peakRequests) > 0) {
      peakRequests = totalRaw;
      peakDate = date;
    }

    total.push(toPoint(totalRaw));
    succeeded.push(toPoint(succeededRaw));
    failed.push(toPoint(failedRaw));
    unknown.push(toPoint(unknownRaw));

    const pct = exactPercent(succeededRaw, totalRaw);
    if (pct !== undefined) {
      successRateText.push(pct);
      const numeric = Number(pct.slice(0, -1));
      successRate.push(Number.isFinite(numeric) ? numeric : null);
    } else {
      successRateText.push("—");
      successRate.push(null);
    }
  }

  return {
    activeDays,
    dates,
    failed,
    peakDate,
    peakRequests,
    succeeded,
    successRate,
    successRateText,
    total,
    unknown,
  };
}

export function dailyTokenTrendData(
  items: DesktopAiDailyUsage[] | undefined,
  startDate: string,
  endDate: string,
): DailyTokenTrendData {
  const byDate = new Map((items ?? []).map((item) => [item.date, item]));
  const dates = calendarDays(startDate, endDate);
  let hasCacheData = false;
  let peakDate: string | undefined;
  let peakTokens = "0";

  const input: ChartPoint[] = [];
  const output: ChartPoint[] = [];
  const total: ChartPoint[] = [];
  const cacheHit: ChartPoint[] = [];
  const cacheMiss: ChartPoint[] = [];

  for (const date of dates) {
    const row = byDate.get(date);
    const inputRaw = str(row?.inputTokens) ?? "0";
    const outputRaw = str(row?.outputTokens) ?? "0";
    const totalRaw = str(row?.totalTokens) ?? "0";
    const hitRaw = str(row?.cacheHitInputTokens) ?? "0";
    const missRaw = str(row?.cacheMissInputTokens) ?? "0";

    if (str(row?.cacheHitInputTokens) !== undefined || str(row?.cacheMissInputTokens) !== undefined)
      hasCacheData = true;
    if (compareExactDecimals(totalRaw, peakTokens) > 0) {
      peakTokens = totalRaw;
      peakDate = date;
    }

    input.push(toPoint(inputRaw));
    output.push(toPoint(outputRaw));
    total.push(toPoint(totalRaw));
    cacheHit.push(toPoint(hitRaw));
    cacheMiss.push(toPoint(missRaw));
  }

  return {
    cacheHit,
    cacheMiss,
    dates,
    hasCacheData,
    input,
    output,
    peakDate,
    peakTokens,
    total,
  };
}

export function usageDistributionViews(summary?: DesktopAiUsageSummary): DistributionView[] {
  if (!summary) return [];
  const views: DistributionView[] = [];
  const canRead = (field: string) => usageFieldReadable(summary, field);

  if (canRead("sources") && canRead("requestCount")) {
    const entries = (summary.sources ?? [])
      .map((item) => ({
        colorKey: SOURCE_COLORS[String(item.source ?? "")] ?? "accent",
        key: String(item.source ?? "unknown"),
        label: sourceDisplayLabel(typeof item.source === "string" ? item.source : undefined),
        raw: str(item.requestCount) ?? "0",
      }))
      .filter((item) => item.raw !== "0");
    views.push(
      buildDistributionView(
        "source-requests",
        "来源请求占比",
        "笔",
        "当前筛选范围暂无按来源请求数据",
        entries,
      ),
    );
  }

  if (canRead("sources") && canRead("totalTokens")) {
    const entries = (summary.sources ?? [])
      .map((item) => ({
        colorKey: SOURCE_COLORS[String(item.source ?? "")] ?? "accent",
        key: String(item.source ?? "unknown"),
        label: sourceDisplayLabel(typeof item.source === "string" ? item.source : undefined),
        raw: str(item.totalTokens) ?? "0",
      }))
      .filter((item) => item.raw !== "0");
    views.push(
      buildDistributionView(
        "source-tokens",
        "来源 Token 占比",
        "Tokens",
        "当前筛选范围暂无按来源 Token 数据",
        entries,
      ),
    );
  }

  if (canRead("succeededCount") || canRead("failedCount") || canRead("unknownCount")) {
    const entries: Array<{
      colorKey: DistributionSlice["colorKey"];
      key: string;
      label: string;
      raw: string;
    }> = [];
    if (canRead("succeededCount") && str(summary.succeededCount) && summary.succeededCount !== "0")
      entries.push({
        colorKey: "success",
        key: "succeeded",
        label: "成功请求",
        raw: str(summary.succeededCount)!,
      });
    if (canRead("failedCount") && str(summary.failedCount) && summary.failedCount !== "0")
      entries.push({
        colorKey: "danger",
        key: "failed",
        label: "失败请求",
        raw: str(summary.failedCount)!,
      });
    if (canRead("unknownCount") && str(summary.unknownCount) && summary.unknownCount !== "0")
      entries.push({
        colorKey: "warning",
        key: "unknown",
        label: "结果未知",
        raw: str(summary.unknownCount)!,
      });
    views.push(
      buildDistributionView(
        "status",
        "执行状态分布",
        "笔",
        "当前筛选范围暂无执行状态记录",
        entries,
      ),
    );
  }

  if (canRead("inputTokens") || canRead("outputTokens")) {
    const input = canRead("inputTokens") ? (str(summary.inputTokens) ?? "0") : "0";
    const output = canRead("outputTokens") ? (str(summary.outputTokens) ?? "0") : "0";
    const hit = canRead("cacheHitInputTokens") ? str(summary.cacheHitInputTokens) : undefined;
    const miss = canRead("cacheMissInputTokens") ? str(summary.cacheMissInputTokens) : undefined;
    const entries: Array<{
      colorKey: DistributionSlice["colorKey"];
      key: string;
      label: string;
      raw: string;
    }> = [];

    if (hit !== undefined || miss !== undefined) {
      if (hit && hit !== "0")
        entries.push({
          colorKey: "success",
          key: "cache-hit",
          label: "输入（缓存命中）",
          raw: hit,
        });
      if (miss && miss !== "0")
        entries.push({
          colorKey: "accent",
          key: "cache-miss",
          label: "输入（缓存未命中）",
          raw: miss,
        });
      const uncategorized = subtractDecimalsNonNegative(input, addExactDecimals([hit, miss]));
      if (uncategorized !== "0")
        entries.push({
          colorKey: "cyan",
          key: "input-other",
          label: "输入（未拆分缓存）",
          raw: uncategorized,
        });
    } else if (input !== "0") {
      entries.push({ colorKey: "accent", key: "input", label: "输入 Token", raw: input });
    }

    if (output !== "0")
      entries.push({ colorKey: "purple", key: "output", label: "输出 Token", raw: output });

    views.push(
      buildDistributionView(
        "token-structure",
        "Token 结构构成",
        "Tokens",
        "当前筛选范围暂无 Token 消耗",
        entries,
      ),
    );
  }

  return views;
}

export function rankingAvailableMetrics(summary?: DesktopAiUsageSummary): RankingMetric[] {
  if (!summary) return [];
  const metrics: RankingMetric[] = [];
  if (usageFieldReadable(summary, "requestCount")) metrics.push("requests");
  if (usageFieldReadable(summary, "totalTokens")) metrics.push("tokens");
  if (usageFieldReadable(summary, "costs") && usageFieldReadable(summary, "costBreakdowns"))
    metrics.push("cost");
  return metrics;
}

export function dimensionRankingData(
  summary: DesktopAiUsageSummary | undefined,
  dimension: RankingDimension,
  metric: RankingMetric,
  selectedCurrency?: string,
  limit = 8,
): RankingData {
  if (!summary) {
    return {
      currencies: [],
      dimension,
      emptyMessage: "统计数据暂不可用",
      entries: [],
      metric,
      readable: false,
      unit: "",
    };
  }

  const dimensionField =
    dimension === "model"
      ? "modelSummaries"
      : dimension === "provider"
        ? "providerSummaries"
        : "sceneSummaries";
  const metricField =
    metric === "requests" ? "requestCount" : metric === "tokens" ? "totalTokens" : "costs";
  const readable =
    usageFieldReadable(summary, dimensionField) &&
    usageFieldReadable(summary, metricField) &&
    (metric !== "cost" || usageFieldReadable(summary, "costBreakdowns"));

  if (!readable) {
    const dimLabel =
      dimension === "model" ? "模型" : dimension === "provider" ? "供应商" : "业务场景";
    return {
      currencies: [],
      dimension,
      emptyMessage: `无查看按${dimLabel}排行的权限`,
      entries: [],
      metric,
      readable: false,
      unit: "",
    };
  }

  interface NormalizedRow {
    costs: DesktopAiCostBreakdown[];
    failedCount?: string;
    filterKey?: string;
    inputTokens?: string | null;
    key: string;
    label: string;
    outputTokens?: string | null;
    requestCount?: string;
    succeededCount?: string;
    subtitle?: string;
    totalTokens?: string | null;
    unknownCount?: string;
  }

  const rows: NormalizedRow[] =
    dimension === "model"
      ? (summary.modelSummaries ?? []).map((item) => ({
          costs: item.costs ?? [],
          failedCount: item.failedCount,
          filterKey: item.model || undefined,
          inputTokens: item.inputTokens,
          key: `${item.source}:${item.model}`,
          label: item.model || "未选择模型",
          outputTokens: item.outputTokens,
          requestCount: item.requestCount,
          subtitle: sourceDisplayLabel(item.source),
          succeededCount: item.succeededCount,
          totalTokens: item.totalTokens,
          unknownCount: item.unknownCount,
        }))
      : dimension === "provider"
        ? (summary.providerSummaries ?? []).map((item) => ({
            costs: item.costs ?? [],
            failedCount: item.failedCount,
            inputTokens: item.inputTokens,
            key: `provider:${item.provider}`,
            label: item.provider || "未标记供应商",
            outputTokens: item.outputTokens,
            requestCount: item.requestCount,
            succeededCount: item.succeededCount,
            totalTokens: item.totalTokens,
            unknownCount: item.unknownCount,
          }))
        : (summary.sceneSummaries ?? []).map((item) => ({
            costs: item.costs ?? [],
            failedCount: item.failedCount,
            filterKey: item.scene || undefined,
            inputTokens: item.inputTokens,
            key: `scene:${item.scene}`,
            label: item.scene || "未标记业务",
            outputTokens: item.outputTokens,
            requestCount: item.requestCount,
            succeededCount: item.succeededCount,
            totalTokens: item.totalTokens,
            unknownCount: item.unknownCount,
          }));

  const currencies = [
    ...new Set(rows.flatMap((row) => row.costs.map((cost) => cost.currency))),
  ].sort((a, b) => a.localeCompare(b));
  const activeCurrency =
    selectedCurrency && currencies.includes(selectedCurrency)
      ? selectedCurrency
      : (currencies[0] ?? "");

  if (metric === "cost" && !activeCurrency) {
    return {
      currencies,
      dimension,
      emptyMessage: "当前筛选范围暂无已知成本排行",
      entries: [],
      metric,
      readable: true,
      unit: "",
    };
  }

  const canSplitRequests =
    usageFieldReadable(summary, "succeededCount") && usageFieldReadable(summary, "failedCount");
  const canSplitTokens =
    usageFieldReadable(summary, "inputTokens") && usageFieldReadable(summary, "outputTokens");

  const entries = rows
    .map((row): RankingEntry => {
      if (metric === "requests") {
        const total = str(row.requestCount) ?? "0";
        return {
          filterKey: row.filterKey,
          key: row.key,
          label: row.label,
          primary: toPoint(total),
          quaternary:
            canSplitRequests && usageFieldReadable(summary, "unknownCount")
              ? toPoint(str(row.unknownCount) ?? "0")
              : undefined,
          secondary: canSplitRequests ? toPoint(str(row.succeededCount) ?? "0") : undefined,
          subtitle: row.subtitle,
          tertiary: canSplitRequests ? toPoint(str(row.failedCount) ?? "0") : undefined,
        };
      }
      if (metric === "tokens") {
        const total = str(row.totalTokens) ?? "0";
        return {
          filterKey: row.filterKey,
          key: row.key,
          label: row.label,
          primary: toPoint(total),
          secondary: canSplitTokens ? toPoint(str(row.inputTokens) ?? "0") : undefined,
          subtitle: row.subtitle,
          tertiary: canSplitTokens ? toPoint(str(row.outputTokens) ?? "0") : undefined,
        };
      }
      const matched = row.costs.find((item) => item.currency === activeCurrency);
      const ai = matched?.aiAmount ?? "0";
      const estimated = matched?.videoEstimatedAmount ?? "0";
      const confirmed = matched?.videoConfirmedAmount ?? "0";
      const totalCost = addExactDecimals([ai, estimated, confirmed]);
      return {
        filterKey: row.filterKey,
        key: row.key,
        label: row.label,
        primary: toPoint(totalCost),
        quaternary: toPoint(confirmed),
        secondary: toPoint(ai),
        subtitle: row.subtitle,
        tertiary: toPoint(estimated),
      };
    })
    .filter((entry) => entry.primary.raw !== "0")
    .sort((left, right) => compareExactDecimals(right.primary.raw, left.primary.raw))
    .slice(0, limit);

  return {
    currencies,
    dimension,
    emptyMessage:
      metric === "tokens"
        ? "当前筛选范围暂无已知 Token 排行"
        : metric === "cost"
          ? "当前筛选范围暂无已知成本排行"
          : "当前筛选范围暂无调用记录",
    entries,
    metric,
    readable: true,
    unit: metric === "requests" ? "笔" : metric === "tokens" ? "Tokens" : activeCurrency,
  };
}

export function invocationDurationText(
  row: DesktopAiInvocation | undefined,
  readableFields: ReadonlySet<string>,
): string | undefined {
  if (!row || !readableFields.has("createdAt") || !readableFields.has("completedAt"))
    return undefined;
  const completedAt = typeof row.completedAt === "string" ? row.completedAt : undefined;
  if (!completedAt) return undefined;
  const start = Date.parse(row.createdAt);
  const end = Date.parse(completedAt);
  if (!Number.isFinite(start) || !Number.isFinite(end) || end < start) return undefined;
  const elapsedMs = Math.round(end - start);
  if (elapsedMs < 1_000) return `${elapsedMs} ms`;
  if (elapsedMs < 60_000) return `${(elapsedMs / 1_000).toFixed(2)} s`;
  const minutes = Math.floor(elapsedMs / 60_000);
  const seconds = ((elapsedMs % 60_000) / 1_000).toFixed(1);
  return `${minutes}m ${seconds}s`;
}

export function invocationTokenSlices(
  row: DesktopAiInvocation | undefined,
  readableFields: ReadonlySet<string>,
): DistributionSlice[] {
  if (!row || row.source !== "ai") return [];
  const hit = readableFields.has("cacheHitInputTokens") ? str(row.cacheHitInputTokens) : undefined;
  const miss = readableFields.has("cacheMissInputTokens")
    ? str(row.cacheMissInputTokens)
    : undefined;
  const input = readableFields.has("inputTokens") ? str(row.inputTokens) : undefined;
  const output = readableFields.has("outputTokens") ? str(row.outputTokens) : undefined;

  const rawItems: Array<{
    colorKey: DistributionSlice["colorKey"];
    key: string;
    label: string;
    raw: string;
  }> = [];
  if (hit !== undefined || miss !== undefined) {
    if (hit && hit !== "0")
      rawItems.push({ colorKey: "success", key: "hit", label: "缓存命中输入", raw: hit });
    if (miss && miss !== "0")
      rawItems.push({ colorKey: "accent", key: "miss", label: "缓存未命中输入", raw: miss });
  } else if (input && input !== "0") {
    rawItems.push({ colorKey: "accent", key: "input", label: "输入 Token", raw: input });
  }
  if (output && output !== "0")
    rawItems.push({ colorKey: "purple", key: "output", label: "输出 Token", raw: output });

  return buildDistributionView("token-structure", "Token 构成", "Tokens", "", rawItems).items;
}

function buildDistributionView(
  mode: DistributionMode,
  label: string,
  unit: string,
  emptyMessage: string,
  entries: Array<{
    colorKey: DistributionSlice["colorKey"];
    key: string;
    label: string;
    raw: string;
  }>,
): DistributionView {
  const totalRaw = addExactDecimals(entries.map((item) => item.raw));
  const sorted = [...entries].sort((a, b) => compareExactDecimals(b.raw, a.raw));
  const items: DistributionSlice[] = sorted.flatMap((entry) => {
    const numeric = Number(entry.raw);
    if (!Number.isFinite(numeric) || numeric <= 0) return [];
    return [
      {
        colorKey: entry.colorKey,
        key: entry.key,
        label: entry.label,
        percentText: exactPercent(entry.raw, totalRaw) ?? "0%",
        raw: entry.raw,
        unit,
        value: numeric,
      },
    ];
  });
  return {
    emptyMessage,
    items,
    label,
    mode,
    totalText: formatGroupedDecimal(totalRaw),
    unit,
  };
}

function toPoint(raw: string): ChartPoint {
  const value = Number(raw);
  return { raw, value: Number.isFinite(value) ? value : null };
}

function str(value: unknown): string | undefined {
  return typeof value === "string" && value.length > 0 ? value : undefined;
}

function subtractCounts(totalRaw: string, subRaw: string): string | undefined {
  const total = parseNonNegativeBigInt(totalRaw);
  const sub = parseNonNegativeBigInt(subRaw);
  if (total === undefined || sub === undefined) return undefined;
  return (total > sub ? total - sub : 0n).toString();
}

function subtractDecimalsNonNegative(totalRaw: string, subRaw: string): string {
  const total = parseScaledDecimal(totalRaw) ?? 0n;
  const sub = parseScaledDecimal(subRaw) ?? 0n;
  return formatScaledDecimal(total > sub ? total - sub : 0n);
}

function parseScaledDecimal(value?: string | null): bigint | undefined {
  if (typeof value !== "string" || !/^\d+(?:\.\d+)?$/u.test(value)) return undefined;
  const [whole = "0", fraction = ""] = value.split(".");
  const padded = fraction.slice(0, DECIMAL_SCALE).padEnd(DECIMAL_SCALE, "0");
  return BigInt(`${whole}${padded}`);
}

function formatScaledDecimal(scaled: bigint): string {
  if (scaled <= 0n) return "0";
  const digits = scaled.toString().padStart(DECIMAL_SCALE + 1, "0");
  const whole = digits.slice(0, -DECIMAL_SCALE);
  const fraction = digits.slice(-DECIMAL_SCALE).replace(/0+$/u, "");
  return fraction ? `${whole}.${fraction}` : whole;
}
