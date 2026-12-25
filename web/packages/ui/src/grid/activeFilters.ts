export type ActiveFilterValue = string | number | boolean | null | undefined;

/** 筛选值来自业务查询状态；清除仅修改状态，由表格统一重新查询。 */
export interface ActiveFilterDefinition {
  key: string;
  label: string;
  value: ActiveFilterValue | readonly ActiveFilterValue[];
  displayValue?: string;
  clear: () => void;
}

export interface ActiveFilterItem {
  key: string;
  label: string;
  value: string;
  clear: () => void;
}

export function activeFilterItems(
  definitions: readonly ActiveFilterDefinition[],
): ActiveFilterItem[] {
  return definitions.flatMap(({ value, displayValue, ...definition }) => {
    const values = (Array.isArray(value) ? value : [value]).filter(
      (item) => item !== undefined && item !== null && item !== "",
    );
    if (!values.length) return [];
    return [
      {
        ...definition,
        value:
          displayValue ??
          values
            .map((item) => (typeof item === "boolean" ? (item ? "是" : "否") : String(item)))
            .join("、"),
      },
    ];
  });
}
