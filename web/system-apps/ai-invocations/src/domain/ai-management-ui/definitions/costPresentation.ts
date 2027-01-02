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
import type { InvocationTokenCostRow } from "./types";
import { formatChinaTime, formatChinaTimeCompact } from "./time";
import { formatGroupedDecimal } from "./usageAnalytics";

export interface UsageMetricItem {
  caption?: string;
  key: string;
  label: string;
  value: string;
}

const usageMetricDefinitions = [
  ["requestCount", "请求数"],
  ["succeededCount", "成功请求"],
  ["failedCount", "失败请求"],
  ["totalTokens", "总 Token"],
] as const;

export interface CurrencyCostSummary {
  aiAmount: string;
  aiCalculatedCount: string;
  currency: string;
  videoConfirmedAmount: string;
  videoConfirmedCount: string;
  videoEstimatedAmount: string;
  videoEstimatedCount: string;
}

const reasonLabels: Record<string, string> = {
  "attempt-incomplete": "调用尚未完成",
  "cache-breakdown-missing": "未提供缓存拆分，且命中价与未命中价不同",
  "cost-overflow": "成本数值超出计算范围",
  "speech-cost-unknown": "配音服务未返回可计算的费用",
  "embedding-cost-unknown": "未提供可计算的向量费用",
  "pricing-calendar-unavailable": "计价日历不可用，无法判定高峰或空闲时段",
  "pricing-missing": "未配置适用的价格",
  "pricing-tier-unmatched": "实际输入 Token 超出已配置的价格档位",
  "usage-breakdown-missing": "上游未拆分文字与图片 Token，无法分别计价",
  "usage-breakdown-invalid": "上游文字与图片 Token 拆分不一致",
  "usage-invalid": "上游返回的用量无效",
  "usage-missing": "上游未返回用量",
};

export function usageMetrics(summary?: DesktopAiUsageSummary): UsageMetricItem[] {
  if (!summary) return [];
  return usageMetricDefinitions.flatMap(([key, label]) => {
    if (!usageFieldReadable(summary, key)) return [];
    const value = stringValue(summary[key]) ?? "—";
    const unknownCount = stringValue(summary.unknownCount);
    const caption =
      key === "requestCount" &&
      usageFieldReadable(summary, "unknownCount") &&
      unknownCount !== undefined &&
      unknownCount !== "0"
        ? `${unknownCount} 笔结果未知`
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
    lines.push(`视频预估 ${item.videoEstimatedAmount} ${item.currency}`);
  if (item.videoConfirmedCount !== "0")
    lines.push(`视频确认 ${item.videoConfirmedAmount} ${item.currency}`);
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
      label: "输入（缓存未命中）",
      rateField: "pricingInputCacheMissPerMillion",
      tokenField: "cacheMissInputTokens",
    },
    {
      costField: "cacheHitInputCost",
      key: "cache-hit",
      label: "输入（缓存命中）",
      rateField: "pricingInputCacheHitPerMillion",
      tokenField: "cacheHitInputTokens",
    },
    {
      costField: "outputCost",
      key: "output",
      label: "输出",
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
      label: "总计",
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
    ["images", "张图片"],
    ["characters", "个计费字符"],
    ["videoSeconds", "秒"],
    ["totalTokens", "Tokens"],
  ] as const;
  for (const [field, unit] of measures) {
    if (readableFields && !readableFields.has(field)) continue;
    const value = row[field];
    if (typeof value === "string") return `${value} ${unit}`;
  }
  return "用量未知";
}

export function invocationUsageDetails(
  row: DesktopAiInvocation,
  readableFields: ReadonlySet<string>,
): Array<{ label: string; value: string }> {
  const definitions: Array<[string, string]> = [
    ["输入 Token", "inputTokens"],
    ["输出 Token", "outputTokens"],
    ["总 Token", "totalTokens"],
    ["视频时长（秒）", "videoSeconds"],
    ["生成图片（张）", "images"],
    ["配音计费字符", "characters"],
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
  return readableFields.has("costStatus") && row.costStatus === "unknown" ? "成本未知" : "—";
}

export function invocationCostDetails(
  row: DesktopAiInvocation,
  readableFields: ReadonlySet<string>,
): string[][] {
  const lines: string[][] = [];
  const inputCost = readableValue(row.inputCost, "inputCost", readableFields);
  const outputCost = readableValue(row.outputCost, "outputCost", readableFields);
  if (inputCost !== undefined || outputCost !== undefined)
    lines.push([`输入 ${inputCost ?? "未知"}`, `输出 ${outputCost ?? "未知"}`]);

  const hitTokens = readableValue(row.cacheHitInputTokens, "cacheHitInputTokens", readableFields);
  const missTokens = readableValue(
    row.cacheMissInputTokens,
    "cacheMissInputTokens",
    readableFields,
  );
  if (hitTokens !== undefined || missTokens !== undefined)
    lines.push([`缓存命中 ${hitTokens ?? "未知"} Tokens`, `未命中 ${missTokens ?? "未知"} Tokens`]);
  else if (
    readableFields.has("source") &&
    row.source === "ai" &&
    readableFields.has("cacheHitInputTokens") &&
    readableFields.has("cacheMissInputTokens") &&
    row.cacheHitInputTokens === null &&
    row.cacheMissInputTokens === null
  )
    lines.push(["未提供缓存拆分"]);

  const hitCost = readableValue(row.cacheHitInputCost, "cacheHitInputCost", readableFields);
  const missCost = readableValue(row.cacheMissInputCost, "cacheMissInputCost", readableFields);
  if (hitCost !== undefined || missCost !== undefined)
    lines.push([`缓存命中成本 ${hitCost ?? "未知"}`, `未命中成本 ${missCost ?? "未知"}`]);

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
  if (period) details.push(`计价时段 ${pricingPeriodLabel(period, periodName)}`);
  if (evaluatedAt) details.push(`计价时刻 ${formatChinaTime(evaluatedAt)}`);
  if (calendarVersion) details.push(`日历版本 ${calendarVersion}`);
  return details;
}

export function pricingPeriodLabel(value: string, name?: string): string {
  if (value === "scheduled") return name?.trim() || "已匹配时段";
  if (value === "default") return "默认价格";
  if (value === "standard") return "固定价格";
  if (value === "peak") return "高峰";
  if (value === "off-peak") return "空闲";
  if (value === "unknown") return "无法判定";
  return value;
}

export function costReasonLabel(reason: string): string {
  return reasonLabels[reason] ?? `成本未知：${reason}`;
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
  if (!readableFields.has(field)) return "无查看权限";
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
    if (days > 0) return `${days}天 ${hours}小时`;
    if (hours > 0) return `${hours}小时 ${minutes}分`;
    return `${minutes}分 ${seconds}秒`;
  }
  const parts: Array<[number, string]> = [
    [days, "天"],
    [hours, "小时"],
    [minutes, "分"],
    [seconds, "秒"],
  ];
  return parts
    .filter(([val, unit]) => unit !== "天" || val > 0)
    .map(([val, unit]) => `${val} ${unit}`)
    .join(" ");
}

function compassToneLabel(tone: CompassQuotaTone): string {
  switch (tone) {
    case "cyan":
      return "可以多探索";
    case "green":
      return "节奏合适";
    case "blue":
      return "接近预算";
    case "yellow":
      return "精打细算";
    case "orange":
      return "放慢节奏";
    case "red":
      return "留给重要任务";
    default:
      return "等待额度重置";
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
      countdownCompact: live ? `距重置 ${formatCompassCountdown(timeLeftMs, true)}` : "等待重置",
      countdownFull: live ? formatCompassCountdown(timeLeftMs, false) : "等待额度重置",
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
    return { badgeLabel: "已停用", compassTone: "neutral", paceLabel: "已停用", tone: "muted" };
  }
  if (!engine.available) {
    return { badgeLabel: "未就绪", compassTone: "orange", paceLabel: "未就绪", tone: "warning" };
  }
  if (engine.loginRequired) {
    return { badgeLabel: "需登录", compassTone: "orange", paceLabel: "需登录", tone: "warning" };
  }
  if (engine.quotas.length === 0) {
    return { badgeLabel: "已就绪", compassTone: "green", paceLabel: "已就绪", tone: "positive" };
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
  if (!trimmed) return "默认窗口";
  if (/^(?:codex\s+)?7d$/iu.test(trimmed)) return "周额度";
  if (/^(?:codex\s+)?1d$/iu.test(trimmed)) return "日额度";
  if (/^(?:codex\s+)?5h$/iu.test(trimmed)) return "5h 额度";
  return trimmed;
}

export function compactQuotaSwitchLabel(rawLabel: string): string {
  const normalized = normalizeQuotaDisplayLabel(rawLabel);
  if (!normalized) return "默认";
  const compact = normalized
    .replace(/\s*·\s*/gu, " ")
    .replace(/额度$/u, "")
    .replace(/限额$/u, "")
    .replace(/窗口$/u, "")
    .replace(/Five Hour Limit Remaining/giu, "5h")
    .replace(/Weekly Limit Remaining/giu, "周")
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
    return {
      activeIndex: 0,
      canSwitch: false,
      caption: "已在配置中停用",
      compassTone: "neutral",
      countdownCompact: null,
      countdownFull: null,
      coverageText: null,
      inactive: true,
      normalizedAccountType,
      options: [],
      paceLabel: "已停用",
      percent: 0,
      resetSummaryLine: "已停用",
      resetTooltip: "已在配置中停用",
      ringFillPercent: 0,
      shortEngineName,
      targetReserveText: null,
      tone: "muted",
      valueText: "停用",
    };
  }
  if (!engine.available) {
    const caption = engine.warnings[0] ?? "本机未安装";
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
      paceLabel: "未就绪",
      percent: 0,
      resetSummaryLine: "未检测到 CLI",
      resetTooltip: caption,
      ringFillPercent: 0,
      shortEngineName,
      targetReserveText: null,
      tone: "warning",
      valueText: "未就绪",
    };
  }
  if (engine.loginRequired) {
    return {
      activeIndex: 0,
      canSwitch: false,
      caption: "请登录 CLI 账号",
      compassTone: "orange",
      countdownCompact: null,
      countdownFull: null,
      coverageText: null,
      inactive: true,
      normalizedAccountType,
      options: [],
      paceLabel: "需登录",
      percent: 0,
      resetSummaryLine: "请先登录账号",
      resetTooltip: "请登录 CLI 账号",
      ringFillPercent: 0,
      shortEngineName,
      targetReserveText: null,
      tone: "warning",
      valueText: "需登录",
    };
  }
  if (engine.quotas.length === 0) {
    const caption = normalizedAccountType ? `${normalizedAccountType} 已连接` : "未上报限额窗口";
    return {
      activeIndex: 0,
      canSwitch: false,
      caption,
      compassTone: "green",
      countdownCompact: null,
      countdownFull: null,
      coverageText: null,
      inactive: true,
      normalizedAccountType,
      options: [],
      paceLabel: "已就绪",
      percent: 100,
      resetSummaryLine: caption,
      resetTooltip: caption,
      ringFillPercent: 100,
      shortEngineName,
      targetReserveText: null,
      tone: "positive",
      valueText: "就绪",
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
    activeOption.countdownFull ? `距重置 ${activeOption.countdownFull}` : null,
    activeOption.targetReserveText ? `按时间应留 ${activeOption.targetReserveText}` : null,
    activeOption.coverageText ? `预算覆盖率 ${activeOption.coverageText}` : null,
    activeOption.resetsAt ? `重置时刻 ${formatChinaTimeCompact(activeOption.resetsAt)}` : null,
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
