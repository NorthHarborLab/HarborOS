import type { DesktopResourceQuerySchema } from "@desktop/contracts";
import { describe, expect, it } from "vitest";
import {
  normalizeRemoteSort,
  normalizeResourceFilters,
  remoteSortableColumns,
} from "./resourceQuery";

const schema: DesktopResourceQuerySchema = {
  resource: "orders",
  action: "list",
  fields: [
    { name: "amount", label: "金额", valueType: "decimal", operators: ["eq"], sortable: true },
    {
      name: "createdAt",
      label: "创建时间",
      valueType: "datetime",
      operators: ["gte", "lte"],
      sortable: true,
    },
    { name: "secret", label: "秘密", valueType: "text", operators: ["eq"], sortable: true },
    {
      name: "status",
      label: "状态",
      valueType: "text",
      operators: ["in", "isNull"],
      sortable: false,
    },
    { name: "count", label: "数量", valueType: "integer", operators: ["eq"], sortable: false },
  ],
  view: {
    filters: [
      { field: "amount", label: "金额", control: "number", operator: "eq" },
      { field: "createdAt", label: "日期", control: "date-range", operator: "gte" },
      { field: "unknown", label: "越权", control: "text", operator: "eq" },
    ],
    sortableFields: ["amount", "createdAt", "unknown"],
    defaultSort: [{ field: "createdAt", direction: "desc" }],
  },
};

describe("resource query", () => {
  it("keeps an explicitly empty native proxy sort empty across query and refresh", () => {
    expect(normalizeRemoteSort({ code: "query", sorts: [] }, schema)).toEqual([]);
    expect(normalizeRemoteSort({ code: "reload", sorts: [] }, schema)).toEqual(
      schema.view.defaultSort,
    );
    expect(
      normalizeRemoteSort({ code: "query", sorts: [{ field: "amount", order: "asc" }] }, schema),
    ).toEqual([{ field: "amount", direction: "asc" }]);
  });
  it("hides denied business columns including nonquery fields while preserving protocol and action columns", () => {
    const restricted = {
      ...schema,
      resourceFields: ["amount", "value", "secret"],
      visibleFields: ["amount"],
    };
    expect(
      remoteSortableColumns(
        [
          { field: "amount" },
          { field: "valueJson" },
          { field: "secret" },
          { field: "version" },
          { field: "actions" },
          { title: "操作" },
        ],
        restricted,
        { valueJson: "value" },
      ).map((column) => column.field),
    ).toEqual(["amount", "version", "actions", undefined]);
    expect(
      normalizeResourceFilters(
        {
          ...restricted,
          fields: schema.fields.filter((field) => field.name === "amount"),
        },
        { amount: "10", secret: "stale", createdAt: ["2026-10-01", "2026-10-02"] },
      ),
    ).toEqual([{ field: "amount", operator: "eq", value: "10" }]);
  });
  it("preserves decimals and converts Beijing dates to ISO", () => {
    expect(
      normalizeResourceFilters(schema, {
        amount: "9007199254740993.0010",
        createdAt: ["2026-10-07", "2026-10-08"],
        unknown: "ignored",
      }),
    ).toEqual([
      { field: "amount", operator: "eq", value: "9007199254740993.0010" },
      { field: "createdAt", operator: "gte", value: "2026-10-06T16:00:00.000Z" },
      { field: "createdAt", operator: "lte", value: "2026-10-08T15:59:59.999999Z" },
    ]);
  });

  it("rejects undeclared sorts and falls back to validated defaults", () => {
    expect(
      normalizeRemoteSort(
        {
          sorts: [
            { field: "secret", order: "asc" },
            { field: "amount", order: "desc" },
          ],
        },
        schema,
      ),
    ).toEqual([{ field: "amount", direction: "desc" }]);
    expect(normalizeRemoteSort({}, schema)).toEqual([{ field: "createdAt", direction: "desc" }]);
    expect(normalizeRemoteSort({ sort: { field: "createdAt", order: null } }, schema)).toEqual([]);
  });

  it("enables sorting only for fields allowed by the view", () => {
    expect(
      remoteSortableColumns(
        [
          { field: "amount", sortable: false },
          { field: "secret", sortable: true },
          { title: "操作" },
        ],
        schema,
      ),
    ).toEqual([
      { field: "amount", sortable: true },
      { field: "secret", sortable: false },
      { title: "操作" },
    ]);
  });

  it("emits multi-select, opt-in null, and lossless integer values", () => {
    const filters = [
      { field: "status", label: "状态", control: "select" as const, operator: "in" },
      { field: "status", label: "空状态", control: "text" as const, operator: "isNull" },
      { field: "count", label: "数量", control: "number" as const, operator: "eq" },
    ];
    expect(
      normalizeResourceFilters(
        { ...schema, view: { ...schema.view, filters } },
        { status: ["ready", "failed"], count: "9007199254740993" },
      ),
    ).toEqual([
      { field: "status", operator: "in", value: ["ready", "failed"] },
      { field: "count", operator: "eq", value: "9007199254740993" },
    ]);
    expect(
      normalizeResourceFilters(
        { ...schema, view: { ...schema.view, filters: [filters[1]!] } },
        { status: true },
      ),
    ).toEqual([{ field: "status", operator: "isNull", value: null }]);
  });

  it("accepts Snowflake IDs and rejects UUIDs and reversed date ranges", () => {
    const guidSchema: DesktopResourceQuerySchema = {
      ...schema,
      fields: [
        { name: "id", label: "标识", valueType: "guid", operators: ["eq"], sortable: false },
      ],
      view: {
        filters: [{ field: "id", label: "标识", control: "text", operator: "eq" }],
        sortableFields: [],
        defaultSort: [],
      },
    };
    expect(normalizeResourceFilters(guidSchema, { id: "257324193587204097" })).toEqual([
      { field: "id", operator: "eq", value: "257324193587204097" },
    ]);
    expect(() =>
      normalizeResourceFilters(guidSchema, { id: "0199cdef-1234-7abc-9def-1234567890ab" }),
    ).toThrow("标识格式无效");
    expect(() => normalizeResourceFilters(guidSchema, { id: "not-an-id" })).toThrow("标识格式无效");
    expect(() =>
      normalizeResourceFilters(schema, { createdAt: ["2026-10-08", "2026-10-07"] }),
    ).toThrow("开始日期不能晚于结束日期");
  });
});
