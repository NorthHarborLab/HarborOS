import type {
  DesktopAiCliEngineQuotaSummary,
  DesktopAiCliQuota,
  DesktopAiCostBreakdown,
  DesktopAiCurrencyCost,
  DesktopAiInvocation,
  DesktopAiModelUsageSummary,
  DesktopAiUsageOverview,
  DesktopAiUsageSummary,
} from "@mistyberry/desktop-sdk";
import { desktopLocale, t } from "../i18n";
import { formatChinaTime, formatChinaTimeCompact } from "./time";
import type { InvocationTokenCostRow } from "./types";
import { formatGroupedDecimal } from "./usageAnalytics";

export interface UsageMetricItem {
  caption?: string;
  key: string;
  label: string;
  value: string;
}

export interface CurrencyCostSummary {
  aiAmount: string;
  aiCalculatedCount: string;
  currency: string;
  videoConfirmedAmount: string;
  videoConfirmedCount: string;
  videoEstimatedAmount: string;
  videoEstimatedCount: string;
}

export function usageMetrics(summary?: DesktopAiUsageSummary): UsageMetricItem[] {
  if (!summary) return [];
  const definitions = [
    ["requestCount", t("cost.metricRequests")],
    ["succeededCount", t("cost.metricSucceeded")],
    ["failedCount", t("cost.metricFailed")],
    ["totalTokens", t("cost.metricTotalTokens")],
  ] as const;
  return definitions.flatMap(([key, label]) => {
    if (!usageFieldReadable(summary, key)) return [];
    const value = stringValue(summary[key]) ?? "—";
    const unknownCount = stringValue(summary.unknownCount);
    const caption =
      key === "requestCount" &&
      usageFieldReadable(summary, "unknownCount") &&
      unknownCount !== undefined &&
      unknownCount !== "0"
        ? t("cost.unknownResultCount", { count: unknownCount })
        : undefined;
    return caption ? [{ caption, key, label, value }] : [{ key, label, value }];
  });
}

export function usageCostBreakdowns(summary?: DesktopAiUsageSummary): CurrencyCostSummary[] {
  return (summary?.costBreakdowns ?? []).map((item) => ({ ...item }));
}

export function usageFieldReadable(
  summary: DesktopAiUsageSummary | undefined,
  field: string,
): boolean {
  if (!summary) return false;
  return summary.readableFields?.includes(field) === true || Object.hasOwn(summary, field);
}

export function modelCostLines(row: DesktopAiModelUsageSummary): string[] {
  return (row.costs ?? []).flatMap((item) => costBreakdownLines(item));
}

export function costBreakdownLines(item: DesktopAiCostBreakdown): string[] {
  const lines: string[] = [];
  if (item.aiCalculatedCount !== "0") lines.push(`AI ${item.aiAmount} ${item.currency}`);
  if (item.videoEstimatedCount !== "0")
    lines.push(
      t("cost.videoEstimatedLine", {
        amount: item.videoEstimatedAmount,
        currency: item.currency,
      }),
    );
  if (item.videoConfirmedCount !== "0")
    lines.push(
      t("cost.videoConfirmedLine", {
        amount: item.videoConfirmedAmount,
        currency: item.currency,
      }),
    );
  return lines;
}

export function invocationTokenCostRows(
  row: DesktopAiInvocation,
  readableFields: ReadonlySet<string>,
): InvocationTokenCostRow[] {
  const definitions = [
    {
      costField: "cacheMissInputCost",
      key: "cache-miss",
      label: t("cost.inputCacheMiss"),
      rateField: "pricingInputCacheMissPerMillion",
      tokenField: "cacheMissInputTokens",
    },
    {
      costField: "cacheHitInputCost",
      key: "cache-hit",
      label: t("cost.inputCacheHit"),
      rateField: "pricingInputCacheHitPerMillion",
      tokenField: "cacheHitInputTokens",
    },
    {
      costField: "outputCost",
      key: "output",
      label: t("cost.output"),
      rateField: "pricingOutputPerMillion",
      tokenField: "outputTokens",
    },
  ];
  const rows = definitions.flatMap((item) => {
    if (
      ![item.costField, item.rateField, item.tokenField].some((field) => readableFields.has(field))
    )
      return [];
    return [
      {
        cost: tableValue(row[item.costField], item.costField, readableFields),
        key: item.key,
        label: item.label,
        rate: tableValue(row[item.rateField], item.rateField, readableFields),
        tokens: tableValue(row[item.tokenField], item.tokenField, readableFields),
        total: false,
      },
    ];
  });
  if (["totalTokens", "costAmount"].some((field) => readableFields.has(field)))
    rows.push({
      cost: tableValue(row.costAmount, "costAmount", readableFields),
      key: "total",
      label: t("cost.total"),
      rate: "—",
      tokens: tableValue(row.totalTokens, "totalTokens", readableFields),
      total: true,
    });
  return rows;
}

export function modelUsageHeadline(
  row: Pick<DesktopAiModelUsageSummary, "images" | "characters" | "videoSeconds" | "totalTokens">,
  readableFields?: ReadonlySet<string>,
): string {
  const measures = [
    ["images", t("cost.unitImages")],
    ["characters", t("cost.unitCharacters")],
    ["videoSeconds", t("cost.unitSeconds")],
    ["totalTokens", "Tokens"],
  ] as const;
  for (const [field, unit] of measures) {
    if (readableFields && !readableFields.has(field)) continue;
    const value = row[field];
    if (typeof value === "string") return `${value} ${unit}`;
  }
  return t("cost.usageUnknown");
}

export function invocationUsageDetails(
  row: DesktopAiInvocation,
  readableFields: ReadonlySet<string>,
): Array<{ label: string; value: string }> {
  const definitions: Array<[string, string]> = [
    [t("cost.inputTokens"), "inputTokens"],
    [t("cost.outputTokens"), "outputTokens"],
    [t("cost.totalTokens"), "totalTokens"],
    [t("cost.videoDurationSec"), "videoSeconds"],
    [t("cost.generatedImages"), "images"],
    [t("cost.speechCharacters"), "characters"],
  ];
  return definitions.flatMap(([label, field]) => {
    const value = readableValue(row[field], field, readableFields);
    return value === undefined ? [] : [{ label, value }];
  });
}

export function invocationCostHeadline(
  row: DesktopAiInvocation,
  readableFields: ReadonlySet<string>,
): string {
  const amount = readableValue(row.costAmount, "costAmount", readableFields);
  const currency = readableValue(row.costCurrency, "costCurrency", readableFields);
  if (amount !== undefined) return currency ? `${amount} ${currency}` : amount;
  return readableFields.has("costStatus") && row.costStatus === "unknown"
    ? t("cost.costUnknown")
    : "—";
}

export function invocationCostDetails(
  row: DesktopAiInvocation,
  readableFields: ReadonlySet<string>,
): string[][] {
  const lines: string[][] = [];
  const unknownText = t("common.unknown");
  const inputCost = readableValue(row.inputCost, "inputCost", readableFields);
  const outputCost = readableValue(row.outputCost, "outputCost", readableFields);
  if (inputCost !== undefined || outputCost !== undefined)
    lines.push([
      t("cost.detailInput", { value: inputCost ?? unknownText }),
      t("cost.detailOutput", { value: outputCost ?? unknownText }),
    ]);

  const hitTokens = readableValue(row.cacheHitInputTokens, "cacheHitInputTokens", readableFields);
  const missTokens = readableValue(
    row.cacheMissInputTokens,
    "cacheMissInputTokens",
    readableFields,
  );
  if (hitTokens !== undefined || missTokens !== undefined)
    lines.push([
      t("cost.detailCacheHitTokens", { value: hitTokens ?? unknownText }),
      t("cost.detailCacheMissTokens", { value: missTokens ?? unknownText }),
    ]);
  else if (
    readableFields.has("source") &&
    row.source === "ai" &&
    readableFields.has("cacheHitInputTokens") &&
    readableFields.has("cacheMissInputTokens") &&
    row.cacheHitInputTokens === null &&
    row.cacheMissInputTokens === null
  )
    lines.push([t("cost.detailNoCacheSplit")]);

  const hitCost = readableValue(row.cacheHitInputCost, "cacheHitInputCost", readableFields);
  const missCost = readableValue(row.cacheMissInputCost, "cacheMissInputCost", readableFields);
  if (hitCost !== undefined || missCost !== undefined)
    lines.push([
      t("cost.detailCacheHitCost", { value: hitCost ?? unknownText }),
      t("cost.detailCacheMissCost", { value: missCost ?? unknownText }),
    ]);

  const reason = readableValue(row.costReason, "costReason", readableFields);
  if (readableFields.has("costStatus") && row.costStatus === "unknown" && reason)
    lines.push([costReasonLabel(reason)]);
  return lines;
}

export function invocationPricingDetails(
  row: DesktopAiInvocation,
  readableFields: ReadonlySet<string>,
): string[] {
  if (!readableFields.has("source") || row.source !== "ai") return [];
  const details: string[] = [];
  const period = readableValue(row.pricingPeriod, "pricingPeriod", readableFields);
  const periodName = readableValue(row.pricingPeriodName, "pricingPeriodName", readableFields);
  const evaluatedAt = readableValue(row.pricingEvaluatedAt, "pricingEvaluatedAt", readableFields);
  const calendarVersion = readableValue(
    row.pricingCalendarVersion,
    "pricingCalendarVersion",
    readableFields,
  );
  if (period)
    details.push(t("cost.pricingPeriodItem", { value: pricingPeriodLabel(period, periodName) }));
  if (evaluatedAt)
    details.push(t("cost.pricingEvaluatedItem", { value: formatChinaTime(evaluatedAt) }));
  if (calendarVersion) details.push(t("cost.pricingCalendarItem", { value: calendarVersion }));
  return details;
}

export function pricingPeriodLabel(value: string, name?: string): string {
  if (value === "scheduled") return name?.trim() || t("cost.period.scheduled");
  if (value === "default") return t("cost.period.default");
  if (value === "standard") return t("cost.period.standard");
  if (value === "peak") return t("cost.period.peak");
  if (value === "off-peak") return t("cost.period.offPeak");
  if (value === "unknown") return t("cost.period.unknown");
  return value;
}

export function costReasonLabel(reason: string): string {
  switch (reason) {
    case "attempt-incomplete":
      return t("cost.reason.attemptIncomplete");
    case "cache-breakdown-missing":
      return t("cost.reason.cacheBreakdownMissing");
    case "cost-overflow":
      return t("cost.reason.costOverflow");
    case "speech-cost-unknown":
      return t("cost.reason.speechCostUnknown");
    case "embedding-cost-unknown":
      return t("cost.reason.embeddingCostUnknown");
    case "pricing-calendar-unavailable":
      return t("cost.reason.pricingCalendarUnavailable");
    case "pricing-missing":
      return t("cost.reason.pricingMissing");
    case "pricing-tier-unmatched":
      return t("cost.reason.pricingTierUnmatched");
    case "usage-breakdown-missing":
      return t("cost.reason.usageBreakdownMissing");
    case "usage-breakdown-invalid":
      return t("cost.reason.usageBreakdownInvalid");
    case "usage-invalid":
      return t("cost.reason.usageInvalid");
    case "usage-missing":
      return t("cost.reason.usageMissing");
    default:
      return t("cost.reason.fallback", { reason });
  }
}

export function usageUnknownCostCount(summary?: DesktopAiUsageSummary): string | undefined {
  return summary ? stringValue(summary.costUnknownCount) : undefined;
}

function readableValue(
  value: unknown,
  field: string,
  readableFields: ReadonlySet<string>,
): string | undefined {
  return readableFields.has(field) ? stringValue(value) : undefined;
}

function tableValue(value: unknown, field: string, readableFields: ReadonlySet<string>): string {
  if (!readableFields.has(field)) return t("common.noViewPermission");
  return stringValue(value) ?? "—";
}

function stringValue(value: unknown): string | undefined {
  return typeof value === "string" ? value : undefined;
}

export interface FormattedCurrencyCost {
  amount: string;
  currency: string;
}

export interface NumericBillingFigure {
  amount: string;
  currency: string;
}

export function formatCurrencyCosts(
  costs?: readonly DesktopAiCurrencyCost[],
): FormattedCurrencyCost[] {
  if (!costs || costs.length === 0) return [];
  return [...costs]
    .sort((left, right) => left.currency.localeCompare(right.currency))
    .map((item) => ({
      currency: item.currency,
      amount: formatGroupedDecimal(item.amount),
    }));
}

export function formatNumericBillingFigures(
  costs?: readonly DesktopAiCurrencyCost[],
  referenceCosts?: readonly DesktopAiCurrencyCost[],
): NumericBillingFigure[] {
  const formatted = formatCurrencyCosts(costs);
  if (formatted.length > 0) {
    return formatted;
  }
  const reference = formatCurrencyCosts(referenceCosts);
  if (reference.length > 0) {
    return reference.map((item) => ({
      currency: item.currency,
      amount: "0.00",
    }));
  }
  return [{ currency: "", amount: "0.00" }];
}

export function overviewFieldReadable(
  overview: DesktopAiUsageOverview | undefined,
  field: string,
): boolean {
  if (!overview) return false;
  return overview.readableFields?.includes(field) === true;
}

export type CliQuotaTone = "danger" | "muted" | "positive" | "warning";
export type CompassQuotaTone = "blue" | "cyan" | "green" | "neutral" | "orange" | "red" | "yellow";

export interface CompassQuotaMetrics {
  compassTone: CompassQuotaTone;
  countdownCompact: string | null;
  countdownFull: string | null;
  coveragePercent: number | null;
  coverageText: string | null;
  paceLabel: string;
  remainingPercent: number;
  ringFillPercent: number;
  targetReservePercent: number | null;
  targetReserveText: string | null;
  timeLeftMs: number | null;
  windowMinutes: number;
}

export interface CliEngineDisplayStatus {
  badgeLabel: string;
  compassTone: CompassQuotaTone;
  paceLabel: string;
  primaryQuota?: DesktopAiCliQuota;
  tone: CliQuotaTone;
}

export interface CliQuotaSwitchOption {
  compassTone: CompassQuotaTone;
  countdownCompact: string | null;
  countdownFull: string | null;
  coverageText: string | null;
  fullLabel: string;
  paceLabel: string;
  percent: number;
  percentText: string;
  resetsAt: string | null;
  ringFillPercent: number;
  shortLabel: string;
  targetReserveText: string | null;
  tone: CliQuotaTone;
}

export interface ActiveCliEngineGaugeState {
  activeIndex: number;
  activeQuota?: DesktopAiCliQuota;
  canSwitch: boolean;
  caption: string;
  compassTone: CompassQuotaTone;
  countdownCompact: string | null;
  countdownFull: string | null;
  coverageText: string | null;
  inactive: boolean;
  normalizedAccountType: string | null;
  options: CliQuotaSwitchOption[];
  paceLabel: string;
  percent: number;
  resetSummaryLine: string;
  resetTooltip: string;
  ringFillPercent: number;
  shortEngineName: string;
  targetReserveText: string | null;
  tone: CliQuotaTone;
  valueText: string;
}

const WEEK_MINUTES = 10_080;
const DAY_MINUTES = 1_440;
const FIVE_HOUR_MINUTES = 300;
const MINUTE_MS = 60_000;

export function inferQuotaWindowMinutes(rawLabel: string): number {
  const text = rawLabel.trim();
  if (/5\s*h|5\s*小时|five\s*hour/iu.test(text)) return FIVE_HOUR_MINUTES;
  if (/1\s*d|24\s*h|日额度|每日/iu.test(text)) return DAY_MINUTES;
  return WEEK_MINUTES;
}

export function formatCompassCountdown(timeLeftMs: number, compact = false): string {
  const totalSeconds = Math.max(0, Math.ceil(timeLeftMs / 1_000));
  const days = Math.floor(totalSeconds / 86_400);
  const hours = Math.floor(totalSeconds / 3_600) % 24;
  const minutes = Math.floor(totalSeconds / 60) % 60;
  const seconds = totalSeconds % 60;
  if (compact) {
    if (days > 0) return t("cli.countdownCompactDays", { days, hours });
    if (hours > 0) return t("cli.countdownCompactHours", { hours, minutes });
    return t("cli.countdownCompactMinutes", { minutes, seconds });
  }
  const dayUnit = t("cli.unitDay");
  const parts: Array<[number, string]> = [
    [days, dayUnit],
    [hours, t("cli.unitHour")],
    [minutes, t("cli.unitMinute")],
    [seconds, t("cli.unitSecond")],
  ];
  const isEn = desktopLocale.value === "en-US";
  return parts
    .filter(([val, unit]) => unit !== dayUnit || val > 0)
    .map(([val, unit]) => (isEn ? `${val}${unit}` : `${val} ${unit}`))
    .join(" ");
}

function compassToneLabel(tone: CompassQuotaTone): string {
  switch (tone) {
    case "cyan":
      return t("cli.pace.cyan");
    case "green":
      return t("cli.pace.green");
    case "blue":
      return t("cli.pace.blue");
    case "yellow":
      return t("cli.pace.yellow");
    case "orange":
      return t("cli.pace.orange");
    case "red":
      return t("cli.pace.red");
    default:
      return t("cli.pace.neutral");
  }
}

export function computeCompassQuotaMetrics(
  quota: Pick<DesktopAiCliQuota, "label" | "remainingPercent" | "resetsAt">,
  nowMs = Date.now(),
): CompassQuotaMetrics {
  const remainingPercent = clampQuotaPercent(quota.remainingPercent);
  const windowMinutes = inferQuotaWindowMinutes(quota.label);
  const parsedResetMs = quota.resetsAt ? Date.parse(quota.resetsAt) : Number.NaN;

  if (Number.isFinite(parsedResetMs)) {
    const timeLeftMs = Math.max(0, parsedResetMs - nowMs);
    const targetReservePercent =
      (Math.min(timeLeftMs / MINUTE_MS, windowMinutes) * 100) / windowMinutes;
    const coveragePercent =
      targetReservePercent > 0 ? (remainingPercent * 100) / targetReservePercent : null;

    let compassTone: CompassQuotaTone = "neutral";
    if (coveragePercent !== null) {
      if (coveragePercent >= 150) compassTone = "cyan";
      else if (coveragePercent >= 100) compassTone = "green";
      else if (coveragePercent >= 80) compassTone = "blue";
      else if (coveragePercent >= 50) compassTone = "yellow";
      else if (coveragePercent >= 25) compassTone = "orange";
      else compassTone = "red";
    }

    const live = timeLeftMs > 0;
    return {
      compassTone,
      countdownCompact: live
        ? t("cli.untilReset", { time: formatCompassCountdown(timeLeftMs, true) })
        : t("cli.waitingReset"),
      countdownFull: live ? formatCompassCountdown(timeLeftMs, false) : t("cli.pace.neutral"),
      coveragePercent,
      coverageText: coveragePercent !== null ? `${coveragePercent.toFixed(1)}%` : null,
      paceLabel: compassToneLabel(compassTone),
      remainingPercent,
      ringFillPercent: live ? Math.min(100, coveragePercent ?? 0) : 0,
      targetReservePercent,
      targetReserveText: live ? `${targetReservePercent.toFixed(1)}%` : null,
      timeLeftMs,
      windowMinutes,
    };
  }

  let fallbackTone: CompassQuotaTone = "red";
  if (remainingPercent >= 85) fallbackTone = "cyan";
  else if (remainingPercent >= 60) fallbackTone = "green";
  else if (remainingPercent >= 40) fallbackTone = "blue";
  else if (remainingPercent >= 25) fallbackTone = "yellow";
  else if (remainingPercent >= 10) fallbackTone = "orange";

  return {
    compassTone: fallbackTone,
    countdownCompact: null,
    countdownFull: null,
    coveragePercent: null,
    coverageText: null,
    paceLabel: compassToneLabel(fallbackTone),
    remainingPercent,
    ringFillPercent: remainingPercent,
    targetReservePercent: null,
    targetReserveText: null,
    timeLeftMs: null,
    windowMinutes,
  };
}

export function quotaPercentTone(percent: number): Exclude<CliQuotaTone, "muted"> {
  if (percent <= 10) return "danger";
  if (percent <= 25) return "warning";
  return "positive";
}

function clampQuotaPercent(value: number): number {
  if (!Number.isFinite(value)) return 0;
  return Math.max(0, Math.min(100, value));
}

function selectPreferredPrimaryQuota(
  engineCode: string,
  quotas: readonly DesktopAiCliQuota[],
): DesktopAiCliQuota {
  if (engineCode === "agy" && quotas.length > 1) {
    const geminiBuckets = quotas.filter((item) =>
      item.label.trim().toLowerCase().startsWith("gemini"),
    );
    if (geminiBuckets.length > 0) {
      return [...geminiBuckets].sort(
        (left, right) => left.remainingPercent - right.remainingPercent,
      )[0]!;
    }
  }
  return [...quotas].sort((left, right) => left.remainingPercent - right.remainingPercent)[0]!;
}

export function summarizeCliEngineQuota(
  engine: DesktopAiCliEngineQuotaSummary,
  nowMs = Date.now(),
): CliEngineDisplayStatus {
  if (!engine.enabled) {
    const label = t("cli.status.disabled");
    return { badgeLabel: label, compassTone: "neutral", paceLabel: label, tone: "muted" };
  }
  if (!engine.available) {
    const label = t("cli.status.notReady");
    return { badgeLabel: label, compassTone: "orange", paceLabel: label, tone: "warning" };
  }
  if (engine.loginRequired) {
    const label = t("cli.status.loginRequired");
    return { badgeLabel: label, compassTone: "orange", paceLabel: label, tone: "warning" };
  }
  if (engine.quotas.length === 0) {
    const label = t("cli.status.ready");
    return { badgeLabel: label, compassTone: "green", paceLabel: label, tone: "positive" };
  }
  const preferred = selectPreferredPrimaryQuota(engine.engine, engine.quotas);
  const clamped = clampQuotaPercent(preferred.remainingPercent);
  const compass = computeCompassQuotaMetrics(preferred, nowMs);
  return {
    badgeLabel: `${clamped.toFixed(1)}%`,
    compassTone: compass.compassTone,
    paceLabel: compass.paceLabel,
    primaryQuota: preferred,
    tone: quotaPercentTone(clamped),
  };
}

export function normalizeAccountPlanLabel(rawPlan?: string | null): string | null {
  if (!rawPlan) return null;
  const trimmed = rawPlan.trim();
  if (!trimmed) return null;
  const lower = trimmed.toLowerCase();
  if (lower === "pro") return "Pro";
  if (lower === "plus") return "Plus";
  if (lower === "team") return "Team";
  if (lower === "enterprise") return "Enterprise";
  if (lower === "chatgpt") return "ChatGPT";
  return trimmed;
}

export function normalizeQuotaDisplayLabel(rawLabel: string): string {
  const trimmed = rawLabel.trim();
  if (!trimmed) return t("cli.defaultWindow");
  if (/^(?:codex\s+)?7d$/iu.test(trimmed)) return t("cli.weeklyQuota");
  if (/^(?:codex\s+)?1d$/iu.test(trimmed)) return t("cli.dailyQuota");
  if (/^(?:codex\s+)?5h$/iu.test(trimmed)) return t("cli.fiveHourQuota");
  return trimmed;
}

export function compactQuotaSwitchLabel(rawLabel: string): string {
  const normalized = normalizeQuotaDisplayLabel(rawLabel);
  if (!normalized) return t("cli.defaultShort");
  const weeklyShort = desktopLocale.value === "en-US" ? "7d" : "周";
  const compact = normalized
    .replace(/\s*·\s*/gu, " ")
    .replace(/额度$/u, "")
    .replace(/限额$/u, "")
    .replace(/窗口$/u, "")
    .replace(/\s*quota$/iu, "")
    .replace(/\s*window$/iu, "")
    .replace(/Five Hour Limit Remaining/giu, "5h")
    .replace(/Weekly Limit Remaining/giu, weeklyShort)
    .replace(/\bWeekly\b/giu, weeklyShort)
    .replace(/\bDaily\b/giu, "1d")
    .replace(/Gemini Models/giu, "Gemini")
    .replace(/Claude and GPT models/giu, "Claude/GPT")
    .replace(/\s+/gu, " ")
    .trim();
  return compact || normalized;
}

export function resolveActiveCliEngineGauge(
  engine: DesktopAiCliEngineQuotaSummary,
  selectedLabel?: string,
  nowMs = Date.now(),
): ActiveCliEngineGaugeState {
  const shortEngineName =
    engine.engine === "agy"
      ? "Antigravity"
      : engine.engine === "codex"
        ? "Codex"
        : engine.displayName;
  const normalizedAccountType = normalizeAccountPlanLabel(engine.accountType);

  if (!engine.enabled) {
    const caption = t("cli.disabledInSettings");
    const disabledLabel = t("cli.status.disabled");
    return {
      activeIndex: 0,
      canSwitch: false,
      caption,
      compassTone: "neutral",
      countdownCompact: null,
      countdownFull: null,
      coverageText: null,
      inactive: true,
      normalizedAccountType,
      options: [],
      paceLabel: disabledLabel,
      percent: 0,
      resetSummaryLine: disabledLabel,
      resetTooltip: caption,
      ringFillPercent: 0,
      shortEngineName,
      targetReserveText: null,
      tone: "muted",
      valueText: t("cli.status.disabledShort"),
    };
  }
  if (!engine.available) {
    const caption = engine.warnings[0] ?? t("cli.notInstalled");
    const notReadyLabel = t("cli.status.notReady");
    return {
      activeIndex: 0,
      canSwitch: false,
      caption,
      compassTone: "orange",
      countdownCompact: null,
      countdownFull: null,
      coverageText: null,
      inactive: true,
      normalizedAccountType,
      options: [],
      paceLabel: notReadyLabel,
      percent: 0,
      resetSummaryLine: t("cli.notDetected"),
      resetTooltip: caption,
      ringFillPercent: 0,
      shortEngineName,
      targetReserveText: null,
      tone: "warning",
      valueText: notReadyLabel,
    };
  }
  if (engine.loginRequired) {
    const caption = t("cli.pleaseLogin");
    const loginLabel = t("cli.status.loginRequired");
    return {
      activeIndex: 0,
      canSwitch: false,
      caption,
      compassTone: "orange",
      countdownCompact: null,
      countdownFull: null,
      coverageText: null,
      inactive: true,
      normalizedAccountType,
      options: [],
      paceLabel: loginLabel,
      percent: 0,
      resetSummaryLine: t("cli.pleaseLoginFirst"),
      resetTooltip: caption,
      ringFillPercent: 0,
      shortEngineName,
      targetReserveText: null,
      tone: "warning",
      valueText: loginLabel,
    };
  }
  if (engine.quotas.length === 0) {
    const warning = engine.warnings.find((item) => item.trim().length > 0)?.trim();
    const caption = warning ?? t("cli.noWindowReported");
    return {
      activeIndex: 0,
      canSwitch: false,
      caption,
      compassTone: warning ? "orange" : "neutral",
      countdownCompact: null,
      countdownFull: null,
      coverageText: null,
      inactive: true,
      normalizedAccountType,
      options: [],
      paceLabel: warning ? t("cli.status.fetchFailed") : caption,
      percent: 0,
      resetSummaryLine: warning ? t("cli.status.fetchFailed") : t("cli.status.notReady"),
      resetTooltip: caption,
      ringFillPercent: 0,
      shortEngineName,
      targetReserveText: null,
      tone: warning ? "warning" : "muted",
      valueText: "—",
    };
  }

  const options: CliQuotaSwitchOption[] = engine.quotas.map((quota) => {
    const percent = clampQuotaPercent(quota.remainingPercent);
    const compass = computeCompassQuotaMetrics(quota, nowMs);
    return {
      compassTone: compass.compassTone,
      countdownCompact: compass.countdownCompact,
      countdownFull: compass.countdownFull,
      coverageText: compass.coverageText,
      fullLabel: normalizeQuotaDisplayLabel(quota.label),
      paceLabel: compass.paceLabel,
      percent,
      percentText: `${percent.toFixed(1)}%`,
      resetsAt: quota.resetsAt ?? null,
      ringFillPercent: compass.ringFillPercent,
      shortLabel: compactQuotaSwitchLabel(quota.label),
      targetReserveText: compass.targetReserveText,
      tone: quotaPercentTone(percent),
    };
  });

  let activeIndex = selectedLabel
    ? engine.quotas.findIndex(
        (item, idx) => item.label === selectedLabel || options[idx]?.fullLabel === selectedLabel,
      )
    : -1;
  if (activeIndex < 0) {
    const preferred = selectPreferredPrimaryQuota(engine.engine, engine.quotas);
    activeIndex = Math.max(
      0,
      engine.quotas.findIndex((item) => item.label === preferred.label),
    );
  }

  const activeQuota = engine.quotas[activeIndex]!;
  const activeOption = options[activeIndex]!;
  const resetSummaryLine = activeOption.countdownCompact
    ? `${activeOption.paceLabel} · ${activeOption.countdownCompact}`
    : activeOption.paceLabel;
  const tooltipParts = [
    `${activeOption.fullLabel} · ${activeOption.paceLabel}`,
    activeOption.countdownFull ? t("cli.untilReset", { time: activeOption.countdownFull }) : null,
    activeOption.targetReserveText
      ? t("cli.tooltipReserve", { value: activeOption.targetReserveText })
      : null,
    activeOption.coverageText
      ? t("cli.tooltipCoverage", { value: activeOption.coverageText })
      : null,
    activeOption.resetsAt
      ? t("cli.tooltipResetAt", { value: formatChinaTimeCompact(activeOption.resetsAt) })
      : null,
  ].filter(Boolean);

  return {
    activeIndex,
    activeQuota,
    canSwitch: options.length > 1,
    caption: activeOption.fullLabel,
    compassTone: activeOption.compassTone,
    countdownCompact: activeOption.countdownCompact,
    countdownFull: activeOption.countdownFull,
    coverageText: activeOption.coverageText,
    inactive: false,
    normalizedAccountType,
    options,
    paceLabel: activeOption.paceLabel,
    percent: activeOption.percent,
    resetSummaryLine,
    resetTooltip: tooltipParts.join(" · "),
    ringFillPercent: activeOption.ringFillPercent,
    shortEngineName,
    targetReserveText: activeOption.targetReserveText,
    tone: activeOption.tone,
    valueText: activeOption.percentText,
  };
}
