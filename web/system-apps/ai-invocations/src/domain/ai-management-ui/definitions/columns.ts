import { formatChinaTimeCompact } from "./time";
import type { DesktopAiInvocation } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import type { InvocationTokenCostRow, ModelSummaryRow } from "./types";

type InvocationColumns = NonNullable<VxeTableGridOptions<DesktopAiInvocation>["columns"]>;
const timeColumn = (field: string, title: string) => ({
  field,
  title,
  minWidth: 152,
  formatter: ({ cellValue }: { cellValue: unknown }) => formatChinaTimeCompact(cellValue),
});

export const settingsColumns = [
  { field: "identity", title: "标识", minWidth: 150, slots: { default: "identity" } },
  { field: "summary", title: "配置", minWidth: 280, slots: { default: "summary" } },
  { field: "enabled", title: "状态", width: 90, slots: { default: "enabled" } },
  { title: "操作", width: 90, fixed: "right", slots: { default: "actions" } },
] as const;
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
  if (readableFields.has("createdAt")) columns.push(timeColumn("createdAt", "时间"));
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
      title: "业务",
    });
  if (readableFields.has("model") || readableFields.has("provider"))
    columns.push({
      field: readableFields.has("model") ? "model" : "provider",
      minWidth: 132,
      slots: { default: "model" },
      title: "模型",
    });
  if (readableFields.has("status"))
    columns.push({ field: "status", slots: { default: "status" }, title: "状态", width: 88 });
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
      title: "用量",
      minWidth: 120,
    });
  const costField = costFields.find((field) => readableFields.has(field));
  if (costField)
    columns.push({
      field: costField,
      minWidth: 132,
      slots: { default: "cost" },
      title: "调用成本",
    });
  columns.push({ fixed: "right", slots: { default: "actions" }, title: "操作", width: 100 });
  return columns;
}

type ModelSummaryColumns = NonNullable<VxeTableGridOptions<ModelSummaryRow>["columns"]>;

export function modelSummaryColumns(readableFields: ReadonlySet<string>): ModelSummaryColumns {
  const columns: ModelSummaryColumns = [
    { field: "model", minWidth: 220, slots: { default: "identity" }, title: "模型" },
  ];
  if (readableFields.has("requestCount"))
    columns.push({
      field: "requestCount",
      slots: { default: "requests" },
      title: "调用次数",
      width: 112,
    });
  const resultField = ["succeededCount", "failedCount"].find((field) => readableFields.has(field));
  if (resultField)
    columns.push({
      field: resultField,
      slots: { default: "result" },
      title: "成功 / 失败",
      width: 148,
    });
  const usageField = ["totalTokens", "videoSeconds", "images", "characters"].find((field) =>
    readableFields.has(field),
  );
  if (usageField)
    columns.push({ field: usageField, minWidth: 196, slots: { default: "usage" }, title: "用量" });
  if (readableFields.has("costs"))
    columns.push({ field: "costs", minWidth: 196, slots: { default: "costs" }, title: "已知成本" });
  if (readableFields.has("costUnknownCount"))
    columns.push({
      field: "costUnknownCount",
      slots: { default: "unknown" },
      title: "成本未知",
      width: 108,
    });
  columns.push({ fixed: "right", slots: { default: "actions" }, title: "操作", width: 120 });
  return columns;
}

type TokenCostColumns = NonNullable<VxeTableGridOptions<InvocationTokenCostRow>["columns"]>;

export const tokenCostColumns: TokenCostColumns = [
  { field: "label", minWidth: 128, title: "类型" },
  { field: "tokens", minWidth: 64, title: "Tokens" },
  { field: "rate", minWidth: 84, title: "单价 / 1M" },
  { field: "cost", minWidth: 100, title: "成本" },
];
