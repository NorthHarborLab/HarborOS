import type { DesktopResourceQuerySchema } from "@desktop/contracts";
import type { ActiveFilterItem } from "../grid/activeFilters";
import { normalizeResourceFilters, type ResourceFilterDraft } from "./resourceQuery";

const operatorLabels: Record<string, string> = {
  eq: "等于",
  ne: "不等于",
  contains: "包含",
  startsWith: "开头为",
  endsWith: "结尾为",
  gt: "大于",
  gte: "不小于",
  lt: "小于",
  lte: "不大于",
  in: "属于",
  isNull: "为空",
  isNotNull: "不为空",
};

/** 与实际查询使用相同的能力校验和规范化，只回显已应用且允许查询的字段。 */
export function resourceFilterItems(
  schema: DesktopResourceQuerySchema | undefined,
  draft: ResourceFilterDraft,
): ActiveFilterItem[] {
  if (!schema) return [];
  const normalized = normalizeResourceFilters(schema, draft);
  return schema.view.filters.flatMap((view) => {
    const filter = normalized.find(
      (item) => item.field === view.field && item.operator === view.operator,
    );
    if (!filter) return [];
    const options =
      view.options ?? schema.fields.find((field) => field.name === view.field)?.options ?? [];
    const raw = draft[view.field];
    const values = Array.isArray(filter.value) ? filter.value : [filter.value];
    const value =
      filter.value === null
        ? ""
        : view.control === "date-range" && Array.isArray(raw)
          ? raw.join(" 至 ")
          : view.control === "date"
            ? String(raw)
            : filter.value === null
              ? ""
              : values
                  .map(
                    (item) =>
                      options.find((option) => option.value === String(item))?.label ??
                      (typeof item === "boolean" ? (item ? "是" : "否") : String(item)),
                  )
                  .join("、");
    return [
      {
        key: `resource:${view.field}:${view.operator}`,
        label: view.label,
        value:
          view.control === "date-range"
            ? value
            : `${operatorLabels[view.operator] ?? view.operator}${value ? ` ${value}` : ""}`,
        clear: () => {
          delete draft[view.field];
        },
      },
    ];
  });
}
