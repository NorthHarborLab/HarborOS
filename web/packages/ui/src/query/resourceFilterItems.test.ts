import { describe, expect, it } from "vitest";
import type { DesktopResourceQuerySchema } from "@desktop/contracts";
import { resourceFilterItems } from "./resourceFilterItems";
import { normalizeResourceFilters, type ResourceFilterDraft } from "./resourceQuery";
import { activeFilterItems } from "../grid/activeFilters";

const schema: DesktopResourceQuerySchema = {
  resource: "test.record",
  action: "read",
  fields: [
    { name: "enabled", label: "启用", valueType: "boolean", operators: ["eq"], sortable: false },
    { name: "amount", label: "金额", valueType: "decimal", operators: ["gte"], sortable: false },
    {
      name: "status",
      label: "状态",
      valueType: "text",
      operators: ["in"],
      sortable: false,
      options: [
        { value: "ready", label: "就绪" },
        { value: "pending", label: "等待" },
      ],
    },
    {
      name: "createdAt",
      label: "创建日期",
      valueType: "datetime",
      operators: ["gte", "lte"],
      sortable: false,
    },
    {
      name: "deletedAt",
      label: "删除日期",
      valueType: "datetime",
      operators: ["isNull"],
      sortable: false,
    },
  ],
  view: {
    sortableFields: [],
    defaultSort: [],
    filters: [
      { field: "enabled", label: "启用", control: "boolean", operator: "eq" },
      { field: "amount", label: "金额", control: "number", operator: "gte" },
      { field: "status", label: "状态", control: "select", operator: "in" },
      { field: "createdAt", label: "创建日期", control: "date-range", operator: "gte" },
      { field: "deletedAt", label: "删除日期", control: "date", operator: "isNull" },
      { field: "secret", label: "不可用字段", control: "text", operator: "eq" },
    ],
  },
};

describe("active filter summaries", () => {
  it("preserves zero and false, omits only empty values", () => {
    expect(
      activeFilterItems(
        [0, false, "", undefined, null, []].map((value, i) => ({
          key: String(i),
          label: "值",
          value,
          clear: () => {},
        })),
      ).map((x) => x.value),
    ).toEqual(["0", "否"]);
  });
  it("uses effective capabilities, operators, option labels and precise decimal strings", () => {
    const items = resourceFilterItems(schema, {
      enabled: false,
      amount: "9007199254740993.01",
      status: ["ready", "pending"],
      secret: "hidden",
      deletedAt: true,
    });
    expect(items.map((x) => [x.label, x.value])).toEqual([
      ["启用", "等于 否"],
      ["金额", "不小于 9007199254740993.01"],
      ["状态", "属于 就绪、等待"],
      ["删除日期", "为空"],
    ]);
  });
  it("removes a whole date range without affecting another condition", () => {
    const draft: ResourceFilterDraft = { createdAt: ["2026-10-01", "2026-10-12"], enabled: false };
    const items = resourceFilterItems(schema, draft);
    expect(items).toHaveLength(2);
    expect(items[1]?.value).toBe("2026-10-01 至 2026-10-12");
    items[1]?.clear();
    expect(normalizeResourceFilters(schema, draft)).toEqual([
      { field: "enabled", operator: "eq", value: false },
    ]);
  });
  it("reset clears all effective criteria and leaves no request filters", () => {
    const draft: ResourceFilterDraft = {
      status: ["ready"],
      enabled: "false",
      amount: "0",
      deletedAt: true,
    };
    resourceFilterItems(schema, draft).forEach((x) => x.clear());
    expect(normalizeResourceFilters(schema, draft)).toEqual([]);
    expect(resourceFilterItems(schema, draft)).toEqual([]);
  });
  it("does not invent conditions when schema is unavailable or capability is removed", () => {
    expect(resourceFilterItems(undefined, { secret: "x" })).toEqual([]);
    expect(resourceFilterItems({ ...schema, fields: [] }, { status: ["ready"] })).toEqual([]);
  });
});
