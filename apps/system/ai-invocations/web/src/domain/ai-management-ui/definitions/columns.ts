import type { DesktopAiInvocation } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { t } from "../i18n";
import { formatChinaTimeCompact } from "./time";
import type { InvocationTokenCostRow, ModelSummaryRow } from "./types";

type InvocationColumns = NonNullable<VxeTableGridOptions<DesktopAiInvocation>["columns"]>;

const timeColumn = (field: string, title: string) => ({
  field,
  title,
  minWidth: 152,
  formatter: ({ cellValue }: { cellValue: unknown }) => formatChinaTimeCompact(cellValue),
});

export function getSettingsColumns() {
  return [
    {
      field: "identity",
      title: t("columns.identity"),
      minWidth: 150,
      slots: { default: "identity" },
    },
    { field: "summary", title: t("columns.config"), minWidth: 280, slots: { default: "summary" } },
    { field: "enabled", title: t("columns.status"), width: 90, slots: { default: "enabled" } },
    { title: t("columns.actions"), width: 90, fixed: "right", slots: { default: "actions" } },
  ] as const;
}

const costFields = [
  "costAmount",
  "costStatus",
  "costCurrency",
  "inputCost",
  "outputCost",
  "cacheHitInputTokens",
  "cacheMissInputTokens",
  "cacheHitInputCost",
  "cacheMissInputCost",
  "costReason",
  "pricingPeriod",
  "pricingPeriodName",
  "pricingEvaluatedAt",
  "pricingCalendarVersion",
] as const;

export function invocationColumns(readableFields: ReadonlySet<string>): InvocationColumns {
  const columns: InvocationColumns = [
    { type: "expand", width: 44, slots: { content: "expanded" } },
  ];
  if (readableFields.has("createdAt")) columns.push(timeColumn("createdAt", t("columns.time")));
  const businessField = readableFields.has("scene")
    ? "scene"
    : readableFields.has("callerId")
      ? "callerId"
      : undefined;
  if (businessField)
    columns.push({
      field: businessField,
      minWidth: 118,
      slots: { default: "business" },
      title: t("columns.business"),
    });
  if (readableFields.has("model") || readableFields.has("provider"))
    columns.push({
      field: readableFields.has("model") ? "model" : "provider",
      minWidth: 132,
      slots: { default: "model" },
      title: t("columns.model"),
    });
  if (readableFields.has("status"))
    columns.push({
      field: "status",
      slots: { default: "status" },
      title: t("columns.status"),
      width: 88,
    });
  if (
    readableFields.has("totalTokens") ||
    readableFields.has("inputTokens") ||
    readableFields.has("outputTokens") ||
    readableFields.has("videoSeconds") ||
    readableFields.has("images") ||
    readableFields.has("characters")
  )
    columns.push({
      field: [
        "totalTokens",
        "inputTokens",
        "outputTokens",
        "videoSeconds",
        "images",
        "characters",
      ].find((field) => readableFields.has(field)),
      slots: { default: "usage" },
      title: t("columns.usage"),
      minWidth: 120,
    });
  const costField = costFields.find((field) => readableFields.has(field));
  if (costField)
    columns.push({
      field: costField,
      minWidth: 132,
      slots: { default: "cost" },
      title: t("columns.invocationCost"),
    });
  columns.push({
    fixed: "right",
    slots: { default: "actions" },
    title: t("columns.actions"),
    width: 100,
  });
  return columns;
}

type ModelSummaryColumns = NonNullable<VxeTableGridOptions<ModelSummaryRow>["columns"]>;

export function modelSummaryColumns(readableFields: ReadonlySet<string>): ModelSummaryColumns {
  const columns: ModelSummaryColumns = [
    { field: "model", minWidth: 220, slots: { default: "identity" }, title: t("columns.model") },
  ];
  if (readableFields.has("requestCount"))
    columns.push({
      field: "requestCount",
      slots: { default: "requests" },
      title: t("columns.requestCount"),
      width: 112,
    });
  const resultField = ["succeededCount", "failedCount"].find((field) => readableFields.has(field));
  if (resultField)
    columns.push({
      field: resultField,
      slots: { default: "result" },
      title: t("columns.resultSplit"),
      width: 148,
    });
  const usageField = ["totalTokens", "videoSeconds", "images", "characters"].find((field) =>
    readableFields.has(field),
  );
  if (usageField)
    columns.push({
      field: usageField,
      minWidth: 196,
      slots: { default: "usage" },
      title: t("columns.usage"),
    });
  if (readableFields.has("costs"))
    columns.push({
      field: "costs",
      minWidth: 196,
      slots: { default: "costs" },
      title: t("columns.knownCost"),
    });
  if (readableFields.has("costUnknownCount"))
    columns.push({
      field: "costUnknownCount",
      slots: { default: "unknown" },
      title: t("columns.unknownCost"),
      width: 108,
    });
  columns.push({
    fixed: "right",
    slots: { default: "actions" },
    title: t("columns.actions"),
    width: 120,
  });
  return columns;
}

type TokenCostColumns = NonNullable<VxeTableGridOptions<InvocationTokenCostRow>["columns"]>;

export function getTokenCostColumns(): TokenCostColumns {
  return [
    { field: "label", minWidth: 128, title: t("columns.tokenType") },
    { field: "tokens", minWidth: 64, title: t("columns.tokens") },
    { field: "rate", minWidth: 84, title: t("columns.unitRate") },
    { field: "cost", minWidth: 100, title: t("columns.cost") },
  ];
}
