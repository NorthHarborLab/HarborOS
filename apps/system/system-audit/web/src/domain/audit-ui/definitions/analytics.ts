import {
  formatUtcToDatetimeLocal,
  type DesktopAuditCategory,
  type DesktopAuditDimensionCount,
  type DesktopAuditKind,
  type DesktopAuditStats,
  type DesktopAuditTrendPoint,
} from "@mistyberry/desktop-sdk";
import { desktopLocale, t } from "../i18n";
import { auditFieldLabels, categoryLabels, outcomeLabels } from "./constants";
import type { AuditFilterDraft } from "./types";

export type AuditDimension =
  | "category"
  | "outcome"
  | "sourceService"
  | "operation"
  | "targetResource"
  | "actorId";
export type AuditChart =
  | { type: "trend"; points: DesktopAuditTrendPoint[]; outcomes: boolean }
  | { type: "pie"; dimension: AuditDimension; items: DesktopAuditDimensionCount[] }
  | { type: "bar"; dimension: AuditDimension; items: DesktopAuditDimensionCount[] };

export function getDistributions(): ReadonlyArray<{ field: AuditDimension; label: string }> {
  return [
    { field: "category", label: t("analytics.distCategory") },
    { field: "outcome", label: t("analytics.distOutcome") },
  ];
}

export function getRankings(): ReadonlyArray<{ field: AuditDimension; label: string }> {
  return [
    { field: "operation", label: t("analytics.rankOperation") },
    { field: "targetResource", label: t("analytics.rankResource") },
    { field: "actorId", label: t("analytics.rankActor") },
  ];
}

export function auditChart(
  stats: DesktopAuditStats,
  field: AuditDimension | "occurredAtUtc",
): AuditChart | string {
  if (!stats.readableFields.includes(field))
    return t("analytics.noFieldPerm", { field: auditFieldLabels[field] });
  const empty = t("analytics.emptyRange");
  if (!stats.total) return empty;
  if (field === "occurredAtUtc") {
    const points = stats.dailyTrend ?? [];
    return points.some((point) => point.total)
      ? {
          type: "trend",
          points,
          outcomes: stats.readableFields.includes("outcome") && !!stats.outcomes,
        }
      : empty;
  }
  let items: DesktopAuditDimensionCount[] | undefined;
  switch (field) {
    case "category":
      items = stats.categories?.map((item) => ({
        ...item,
        label: categoryLabels[item.key as DesktopAuditCategory],
      }));
      break;
    case "outcome": {
      const counts = stats.outcomes;
      if (counts)
        items = [
          { key: "Succeeded", label: outcomeLabels.Succeeded, count: counts.succeeded },
          { key: "Failed", label: outcomeLabels.Failed, count: counts.failed },
          { key: "Denied", label: outcomeLabels.Denied, count: counts.denied },
        ];
      break;
    }
    case "sourceService":
      items = stats.topServices;
      break;
    case "operation":
      items = stats.topOperations;
      break;
    case "targetResource":
      items = stats.topResources;
      break;
    case "actorId":
      items = stats.topActors;
      break;
  }
  if (!items?.some((item) => item.count)) return empty;
  return {
    type: field === "category" || field === "outcome" ? "pie" : "bar",
    dimension: field,
    items,
  };
}

export function auditDrillFilters(
  stats: DesktopAuditStats,
  draft: AuditFilterDraft,
  chart: AuditChart,
  index: number,
): AuditFilterDraft | undefined {
  const filters = { ...draft };
  let start = Date.parse(stats.from);
  let end = Date.parse(stats.to);
  if (chart.type === "trend") {
    const point = chart.points[index];
    if (!point) return;
    const midnight = Date.parse(point.date + "T00:00:00+08:00");
    start = Math.max(start, midnight);
    end = Math.min(end, midnight + 86400000);
  } else {
    const item = chart.items[index];
    if (!item) return;
    Object.assign(filters, { [chart.dimension]: item.key });
  }
  if (stats.readableFields.includes("occurredAtUtc")) {
    filters.from = formatUtcToDatetimeLocal(start, "Asia/Shanghai", { includeSeconds: true });
    filters.to = formatUtcToDatetimeLocal(end, "Asia/Shanghai", { includeSeconds: true });
  }
  return filters;
}

export function auditKpis(stats: DesktopAuditStats, kind: DesktopAuditKind) {
  const outcomes = stats.readableFields.includes("outcome") ? stats.outcomes : undefined;
  const visible = outcomes ? outcomes.succeeded + outcomes.failed + outcomes.denied : 0;
  const actors = kind === "person" && stats.readableFields.includes("actorId");
  const scope = actors
    ? stats.topActors
    : stats.readableFields.includes("sourceService")
      ? stats.topServices
      : undefined;
  const number = (value?: number) =>
    value === undefined ? t("common.unauthorized") : value.toLocaleString(desktopLocale.value);
  return [
    {
      id: "total",
      label: t("analytics.kpiTotal"),
      value: number(stats.total),
      caption: t("analytics.kpiVisibleRecords"),
    },
    {
      id: "succeeded",
      label: t("analytics.kpiSucceeded"),
      value: number(outcomes?.succeeded),
      caption: outcomes
        ? visible
          ? t("analytics.kpiSuccessRate", {
              rate: ((100 * outcomes.succeeded) / visible).toFixed(1),
            })
          : t("analytics.kpiSuccessRateEmpty")
        : "",
    },
    {
      id: "failed",
      label: t("analytics.kpiFailed"),
      value: number(outcomes?.failed),
      caption: outcomes ? t("analytics.kpiFailedCaption") : "",
    },
    {
      id: "denied",
      label: t("analytics.kpiDenied"),
      value: number(outcomes?.denied),
      caption: outcomes ? t("analytics.kpiDeniedCaption") : "",
    },
    {
      id: "scope",
      label: actors ? t("analytics.kpiActiveActors") : t("analytics.kpiActiveServices"),
      value: scope?.length === 8 ? "≥ 8" : number(scope?.length),
      caption: scope ? t("analytics.kpiDeduplicated") : "",
    },
  ];
}

export function auditFilterChips(filters: AuditFilterDraft) {
  return (Object.keys(filters) as (keyof AuditFilterDraft)[])
    .filter((key) => filters[key])
    .map((key) => {
      const label =
        key === "from"
          ? t("filter.startTime")
          : key === "to"
            ? t("filter.endTime")
            : auditFieldLabels[key];
      const value =
        key === "category" && filters.category
          ? categoryLabels[filters.category]
          : key === "outcome" && filters.outcome
            ? outcomeLabels[filters.outcome]
            : filters[key];
      return { key, label, value };
    });
}
