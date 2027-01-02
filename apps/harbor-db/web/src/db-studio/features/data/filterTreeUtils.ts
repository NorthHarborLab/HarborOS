import { createFallbackUuid } from "@mistyberry/desktop-sdk";
import { quoteSqlIdentifierIfNeeded } from "../../helpers/sqlGenerator";
import { dt } from "./dataLocale";
import type {
  DesktopDbCellValue,
  DesktopDbEngine,
  DesktopDbSortOrder,
  FilterConditionNode,
  FilterGroupNode,
  FilterLogicOperator,
  FilterOperatorCode,
  FilterOperatorMeta,
  FilterTreeNode,
  SerializedFilterConditionPayload,
  SerializedFilterGroupPayload,
  SerializedSortRulePayload,
  SortRuleItem,
} from "./dataTypes";

/**
 * Full 22 filter operators covering all 20 Navicat 18 categories,
 * aligned 1-to-1 with backend FilterTreeCompiler.cs.
 */
export const FILTER_OPERATORS: readonly FilterOperatorMeta[] = [
  { code: "eq", inputMode: "single", zhLabel: "等于", enLabel: "Equals (=)", symbol: "=" },
  {
    code: "neq",
    inputMode: "single",
    zhLabel: "不等于",
    enLabel: "Does not equal (!=)",
    symbol: "!=",
  },
  { code: "lt", inputMode: "single", zhLabel: "小于", enLabel: "Less than (<)", symbol: "<" },
  {
    code: "lte",
    inputMode: "single",
    zhLabel: "小于或等于",
    enLabel: "Less than or equal (<=)",
    symbol: "<=",
  },
  { code: "gt", inputMode: "single", zhLabel: "大于", enLabel: "Greater than (>)", symbol: ">" },
  {
    code: "gte",
    inputMode: "single",
    zhLabel: "大于或等于",
    enLabel: "Greater than or equal (>=)",
    symbol: ">=",
  },
  { code: "contains", inputMode: "single", zhLabel: "包含", enLabel: "Contains", symbol: "LIKE" },
  {
    code: "icontains",
    inputMode: "single",
    zhLabel: "包含不区分大小写",
    enLabel: "Contains (case-insensitive)",
    symbol: "ILIKE",
  },
  {
    code: "notContains",
    inputMode: "single",
    zhLabel: "不包含",
    enLabel: "Does not contain",
    symbol: "NOT LIKE",
  },
  {
    code: "notIcontains",
    inputMode: "single",
    zhLabel: "不包含不区分大小写",
    enLabel: "Does not contain (case-insensitive)",
    symbol: "NOT ILIKE",
  },
  {
    code: "startsWith",
    inputMode: "single",
    zhLabel: "开头是",
    enLabel: "Starts with",
    symbol: "^%",
  },
  {
    code: "notStartsWith",
    inputMode: "single",
    zhLabel: "开头不是",
    enLabel: "Does not start with",
    symbol: "!^%",
  },
  {
    code: "endsWith",
    inputMode: "single",
    zhLabel: "结尾是",
    enLabel: "Ends with",
    symbol: "%$",
  },
  {
    code: "notEndsWith",
    inputMode: "single",
    zhLabel: "结尾不是",
    enLabel: "Does not end with",
    symbol: "!%$",
  },
  {
    code: "isNull",
    inputMode: "none",
    zhLabel: "是 null",
    enLabel: "Is NULL",
    symbol: "IS NULL",
  },
  {
    code: "isNotNull",
    inputMode: "none",
    zhLabel: "不是 null",
    enLabel: "Is not NULL",
    symbol: "IS NOT NULL",
  },
  {
    code: "isEmpty",
    inputMode: "none",
    zhLabel: "是空的",
    enLabel: "Is empty ('')",
    symbol: "= ''",
  },
  {
    code: "isNotEmpty",
    inputMode: "none",
    zhLabel: "是非空的",
    enLabel: "Is not empty (<> '')",
    symbol: "<> ''",
  },
  {
    code: "between",
    inputMode: "range",
    zhLabel: "介于",
    enLabel: "Between",
    symbol: "BETWEEN",
  },
  {
    code: "notBetween",
    inputMode: "range",
    zhLabel: "不介于",
    enLabel: "Not between",
    symbol: "NOT BETWEEN",
  },
  { code: "inList", inputMode: "list", zhLabel: "在列表", enLabel: "In list", symbol: "IN" },
  {
    code: "notInList",
    inputMode: "list",
    zhLabel: "不在列表",
    enLabel: "Not in list",
    symbol: "NOT IN",
  },
] as const;

export interface FilterOperatorGroup {
  id: string;
  zhTitle: string;
  enTitle: string;
  operators: readonly FilterOperatorMeta[];
}

export const FILTER_OPERATOR_GROUPS: readonly FilterOperatorGroup[] = [
  {
    id: "comparison",
    zhTitle: "比较运算",
    enTitle: "Comparison",
    operators: FILTER_OPERATORS.filter((op) =>
      ["eq", "neq", "lt", "lte", "gt", "gte"].includes(op.code),
    ),
  },
  {
    id: "pattern",
    zhTitle: "文本匹配",
    enTitle: "Pattern Matching",
    operators: FILTER_OPERATORS.filter((op) =>
      [
        "contains",
        "icontains",
        "notContains",
        "notIcontains",
        "startsWith",
        "notStartsWith",
        "endsWith",
        "notEndsWith",
      ].includes(op.code),
    ),
  },
  {
    id: "rangeAndSet",
    zhTitle: "区间与列表",
    enTitle: "Range & List",
    operators: FILTER_OPERATORS.filter((op) =>
      ["between", "notBetween", "inList", "notInList"].includes(op.code),
    ),
  },
  {
    id: "nullAndEmpty",
    zhTitle: "空值与空串",
    enTitle: "NULL & Empty",
    operators: FILTER_OPERATORS.filter((op) =>
      ["isNull", "isNotNull", "isEmpty", "isNotEmpty"].includes(op.code),
    ),
  },
] as const;

export function getFilterOperatorMeta(code: FilterOperatorCode): FilterOperatorMeta {
  return FILTER_OPERATORS.find((op) => op.code === code) ?? FILTER_OPERATORS[0]!;
}

export function getLocalizedOperatorLabel(op: FilterOperatorMeta): string {
  const label = dt(op.zhLabel, op.enLabel);
  return op.symbol.length <= 2 && !label.includes(op.symbol) ? `${op.symbol} ${label}` : label;
}

export function createFilterCondition(
  defaultColumn = "",
  operator: FilterOperatorCode = "eq",
  initialValue = "",
): FilterConditionNode {
  return {
    id: `cond_${createFallbackUuid()}`,
    kind: "condition",
    enabled: true,
    column: defaultColumn,
    operator,
    value: initialValue,
    secondValue: "",
    values: [],
  };
}

export function createEmptyFilterGroup(logic: FilterLogicOperator = "AND"): FilterGroupNode {
  return {
    id: `grp_${createFallbackUuid()}`,
    kind: "group",
    enabled: true,
    logic,
    children: [],
  };
}

export function createSortRule(
  defaultColumn = "",
  direction: DesktopDbSortOrder = "asc",
): SortRuleItem {
  return {
    id: `sort_${createFallbackUuid()}`,
    enabled: true,
    column: defaultColumn,
    direction,
  };
}

export function cloneFilterGroup(group: FilterGroupNode): FilterGroupNode {
  return {
    id: group.id,
    kind: "group",
    enabled: group.enabled,
    logic: group.logic,
    children: group.children.map((child) =>
      child.kind === "group"
        ? cloneFilterGroup(child)
        : {
            ...child,
            values: [...child.values],
          },
    ),
  };
}

export function cloneSortRules(sorts: readonly SortRuleItem[]): SortRuleItem[] {
  return sorts.map((s) => ({ ...s }));
}

export interface ColumnSortIndicator {
  direction: DesktopDbSortOrder | null;
  priority: number | null;
  totalActive: number;
}

export function getColumnSortState(
  sorts: readonly SortRuleItem[],
  columnName: string,
): ColumnSortIndicator {
  const active = sorts.filter((s) => s.enabled && s.column.trim().length > 0);
  const idx = active.findIndex((s) => s.column.trim() === columnName);
  if (idx < 0) {
    return {
      direction: null,
      priority: null,
      totalActive: active.length,
    };
  }
  const rule = active[idx]!;
  return {
    direction: rule.direction.toLowerCase() === "desc" ? "desc" : "asc",
    priority: idx + 1,
    totalActive: active.length,
  };
}

/**
 * Cycles column sort order on header click: `asc` -> `desc` -> `none`.
 * When `multiSort` (`Shift`+click) is true, stacks or updates the column within existing active sorts.
 */
export function cycleColumnSortRule(
  sorts: readonly SortRuleItem[],
  columnName: string,
  multiSort = false,
): SortRuleItem[] {
  const cleanCol = columnName.trim();
  if (!cleanCol) return cloneSortRules(sorts);

  const active = sorts
    .filter((s) => s.enabled && s.column.trim().length > 0)
    .map((s) => ({
      ...s,
      column: s.column.trim(),
      direction: (s.direction.toLowerCase() === "desc" ? "desc" : "asc") as DesktopDbSortOrder,
    }));

  const existingIdx = active.findIndex((s) => s.column === cleanCol);
  const currentDir = existingIdx >= 0 ? active[existingIdx]!.direction : null;
  const nextDir: DesktopDbSortOrder | null =
    currentDir === null ? "asc" : currentDir === "asc" ? "desc" : null;

  if (!multiSort) {
    return nextDir ? [createSortRule(cleanCol, nextDir)] : [];
  }

  if (nextDir === null) {
    active.splice(existingIdx, 1);
    return active;
  }

  if (existingIdx >= 0) {
    active[existingIdx] = {
      ...active[existingIdx]!,
      direction: nextDir,
    };
    return active;
  }

  return [...active, createSortRule(cleanCol, nextDir)];
}

/**
 * Toggles an explicit sort direction (`asc` or `desc`) from the `Columns & Sort` drawer:
 * clicking an already-active direction removes it; clicking the opposite direction switches it;
 * clicking an unsorted column appends (when `preserveOthers` is true) or sets it.
 */
export function toggleColumnSortDirection(
  sorts: readonly SortRuleItem[],
  columnName: string,
  targetDirection: DesktopDbSortOrder,
  preserveOthers = true,
): SortRuleItem[] {
  const cleanCol = columnName.trim();
  if (!cleanCol) return cloneSortRules(sorts);

  const active = sorts
    .filter((s) => s.enabled && s.column.trim().length > 0)
    .map((s) => ({
      ...s,
      column: s.column.trim(),
      direction: (s.direction.toLowerCase() === "desc" ? "desc" : "asc") as DesktopDbSortOrder,
    }));

  const existingIdx = active.findIndex((s) => s.column === cleanCol);
  if (existingIdx >= 0) {
    if (active[existingIdx]!.direction === targetDirection) {
      active.splice(existingIdx, 1);
      return preserveOthers ? active : [];
    }
    if (!preserveOthers) {
      return [createSortRule(cleanCol, targetDirection)];
    }
    active[existingIdx] = {
      ...active[existingIdx]!,
      direction: targetDirection,
    };
    return active;
  }

  if (!preserveOthers) {
    return [createSortRule(cleanCol, targetDirection)];
  }
  return [...active, createSortRule(cleanCol, targetDirection)];
}

export function parseCommaSeparatedListValues(raw: string): string[] {
  return raw
    .split(",")
    .map((item) => item.trim())
    .filter((item) => item.length > 0);
}

export function addConditionToGroupById(
  root: FilterGroupNode,
  targetGroupId: string,
  defaultColumn = "",
): boolean {
  if (root.id === targetGroupId) {
    root.children.push(createFilterCondition(defaultColumn));
    return true;
  }
  for (const child of root.children) {
    if (child.kind === "group" && addConditionToGroupById(child, targetGroupId, defaultColumn)) {
      return true;
    }
  }
  return false;
}

export function addSubgroupToGroupById(
  root: FilterGroupNode,
  targetGroupId: string,
  defaultColumn = "",
): boolean {
  if (root.id === targetGroupId) {
    const nextLogic: FilterLogicOperator = root.logic === "AND" ? "OR" : "AND";
    const sub = createEmptyFilterGroup(nextLogic);
    sub.children.push(createFilterCondition(defaultColumn));
    root.children.push(sub);
    return true;
  }
  for (const child of root.children) {
    if (child.kind === "group" && addSubgroupToGroupById(child, targetGroupId, defaultColumn)) {
      return true;
    }
  }
  return false;
}

export function removeNodeFromGroupById(root: FilterGroupNode, nodeId: string): boolean {
  const index = root.children.findIndex((child) => child.id === nodeId);
  if (index >= 0) {
    root.children.splice(index, 1);
    return true;
  }
  for (const child of root.children) {
    if (child.kind === "group" && removeNodeFromGroupById(child, nodeId)) {
      return true;
    }
  }
  return false;
}

export function toggleGroupLogicById(root: FilterGroupNode, groupId: string): boolean {
  if (root.id === groupId) {
    root.logic = root.logic === "AND" ? "OR" : "AND";
    return true;
  }
  for (const child of root.children) {
    if (child.kind === "group" && toggleGroupLogicById(child, groupId)) {
      return true;
    }
  }
  return false;
}

export function isConditionActionable(cond: FilterConditionNode): boolean {
  if (!cond.enabled || !cond.column.trim()) {
    return false;
  }
  const meta = getFilterOperatorMeta(cond.operator);
  if (meta.inputMode === "list") {
    return cond.values.length > 0 || parseCommaSeparatedListValues(cond.value).length > 0;
  }
  if (meta.inputMode === "range") {
    return cond.value.trim().length > 0 && cond.secondValue.trim().length > 0;
  }
  return true;
}

export function countActiveFilterConditions(node: FilterTreeNode | null | undefined): number {
  if (!node || !node.enabled) return 0;
  if (node.kind === "condition") {
    return isConditionActionable(node) ? 1 : 0;
  }
  let count = 0;
  for (const child of node.children) {
    count += countActiveFilterConditions(child);
  }
  return count;
}

export function countActiveSortRules(sorts: readonly SortRuleItem[]): number {
  return sorts.filter((s) => s.enabled && s.column.trim().length > 0).length;
}

function serializeCondition(cond: FilterConditionNode): SerializedFilterConditionPayload {
  const meta = getFilterOperatorMeta(cond.operator);
  const resolvedValues =
    meta.inputMode === "list"
      ? cond.values.length > 0
        ? [...cond.values]
        : parseCommaSeparatedListValues(cond.value)
      : [];
  return {
    id: cond.id,
    kind: "condition",
    enabled: cond.enabled,
    column: cond.column.trim(),
    operator: cond.operator,
    value: meta.inputMode === "none" ? null : cond.value,
    secondValue: meta.inputMode === "range" ? cond.secondValue : null,
    values: resolvedValues,
  };
}

export function serializeFilterGroupForApi(
  group: FilterGroupNode | null | undefined,
): SerializedFilterGroupPayload | null {
  if (!group || !group.enabled) return null;
  const conditions: SerializedFilterConditionPayload[] = [];
  const groups: SerializedFilterGroupPayload[] = [];
  const children: (SerializedFilterConditionPayload | SerializedFilterGroupPayload)[] = [];

  for (const child of group.children) {
    if (!child.enabled) continue;
    if (child.kind === "condition") {
      if (!isConditionActionable(child)) continue;
      const serialized = serializeCondition(child);
      conditions.push(serialized);
      children.push(serialized);
    } else {
      const sub = serializeFilterGroupForApi(child);
      if (sub && sub.children.length > 0) {
        groups.push(sub);
        children.push(sub);
      }
    }
  }

  if (children.length === 0) {
    return null;
  }

  return {
    id: group.id,
    kind: "group",
    enabled: true,
    logic: group.logic,
    conditions,
    groups,
    children,
  };
}

export function serializeSortRulesForApi(
  sorts: readonly SortRuleItem[],
): SerializedSortRulePayload[] {
  return sorts
    .filter((s) => s.enabled && s.column.trim().length > 0)
    .map((s) => ({
      enabled: true,
      column: s.column.trim(),
      direction: s.direction.toUpperCase() === "DESC" ? "DESC" : "ASC",
    }));
}

export function formatFilterTreeSummary(
  group: FilterGroupNode | null | undefined,
  engine?: DesktopDbEngine,
): string {
  if (!group || !group.enabled) return "";
  const parts: string[] = [];

  for (const child of group.children) {
    if (!child.enabled) continue;
    if (child.kind === "condition") {
      if (!isConditionActionable(child)) continue;
      const meta = getFilterOperatorMeta(child.operator);
      const rawCol = child.column.trim();
      const col = engine ? quoteSqlIdentifierIfNeeded(rawCol, engine) : rawCol;
      if (meta.inputMode === "none") {
        parts.push(`${col} ${meta.symbol}`);
      } else if (meta.inputMode === "range") {
        parts.push(`${col} ${meta.symbol} '${child.value}' AND '${child.secondValue}'`);
      } else if (meta.inputMode === "list") {
        const items =
          child.values.length > 0 ? child.values : parseCommaSeparatedListValues(child.value);
        parts.push(`${col} ${meta.symbol} (${items.map((v) => `'${v}'`).join(", ")})`);
      } else {
        parts.push(`${col} ${meta.symbol} '${child.value}'`);
      }
    } else {
      const subText = formatFilterTreeSummary(child, engine);
      if (subText) {
        parts.push(`(${subText})`);
      }
    }
  }

  return parts.join(` ${group.logic} `);
}

function compareComparableValues(left: DesktopDbCellValue, rightRaw: string): number {
  if (typeof left === "number") {
    const rightNum = Number(rightRaw);
    if (Number.isFinite(rightNum)) {
      return left - rightNum;
    }
  }
  const leftStr = left === null ? "" : String(left);
  const leftNum = Number(leftStr);
  const rightNum = Number(rightRaw);
  if (
    leftStr.trim() !== "" &&
    rightRaw.trim() !== "" &&
    Number.isFinite(leftNum) &&
    Number.isFinite(rightNum)
  ) {
    return leftNum - rightNum;
  }
  return leftStr.localeCompare(rightRaw);
}

/**
 * Pure client-side evaluator for unit testing & instant condition verification
 * across all 22 operators and nested AND/OR groups.
 */
export function evaluateFilterNodeOnRecord(
  node: FilterTreeNode,
  record: Readonly<Record<string, DesktopDbCellValue>>,
): boolean {
  if (!node.enabled) return true;

  if (node.kind === "group") {
    const activeChildren = node.children.filter((c) =>
      c.kind === "condition"
        ? isConditionActionable(c)
        : c.enabled && countActiveFilterConditions(c) > 0,
    );
    if (activeChildren.length === 0) return true;
    if (node.logic === "OR") {
      return activeChildren.some((c) => evaluateFilterNodeOnRecord(c, record));
    }
    return activeChildren.every((c) => evaluateFilterNodeOnRecord(c, record));
  }

  if (!isConditionActionable(node)) return true;

  const cell = record[node.column] ?? null;

  switch (node.operator) {
    case "isNull":
      return cell === null;
    case "isNotNull":
      return cell !== null;
    case "isEmpty":
      return cell !== null && String(cell) === "";
    case "isNotEmpty":
      return cell !== null && String(cell) !== "";
    default:
      break;
  }

  if (cell === null) {
    return false;
  }

  const cellText = String(cell);
  const target = node.value;

  switch (node.operator) {
    case "eq":
      return compareComparableValues(cell, target) === 0 || cellText === target;
    case "neq":
      return compareComparableValues(cell, target) !== 0 && cellText !== target;
    case "lt":
      return compareComparableValues(cell, target) < 0;
    case "lte":
      return compareComparableValues(cell, target) <= 0;
    case "gt":
      return compareComparableValues(cell, target) > 0;
    case "gte":
      return compareComparableValues(cell, target) >= 0;
    case "contains":
      return cellText.includes(target);
    case "icontains":
      return cellText.toLowerCase().includes(target.toLowerCase());
    case "notContains":
      return !cellText.includes(target);
    case "notIcontains":
      return !cellText.toLowerCase().includes(target.toLowerCase());
    case "startsWith":
      return cellText.startsWith(target);
    case "notStartsWith":
      return !cellText.startsWith(target);
    case "endsWith":
      return cellText.endsWith(target);
    case "notEndsWith":
      return !cellText.endsWith(target);
    case "between":
      return (
        compareComparableValues(cell, node.value) >= 0 &&
        compareComparableValues(cell, node.secondValue) <= 0
      );
    case "notBetween":
      return (
        compareComparableValues(cell, node.value) < 0 ||
        compareComparableValues(cell, node.secondValue) > 0
      );
    case "inList": {
      const list = node.values.length > 0 ? node.values : parseCommaSeparatedListValues(node.value);
      return list.some((item) => compareComparableValues(cell, item) === 0 || cellText === item);
    }
    case "notInList": {
      const list = node.values.length > 0 ? node.values : parseCommaSeparatedListValues(node.value);
      return !list.some((item) => compareComparableValues(cell, item) === 0 || cellText === item);
    }
  }
}
