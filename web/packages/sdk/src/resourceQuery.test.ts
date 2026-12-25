import { expect, it, vi } from "vitest";
import { parseResourceQuery } from "./resourceQuery";
import { dispatchConfiguration } from "./configuration";
import type { DesktopConfiguration } from "@desktop/contracts";

it("preserves exact decimal strings and both ends of a date range across the query boundary", () => {
  const query = {
    filters: [
      { field: "amount", operator: "gte", value: "9007199254740993.123456789" },
      { field: "createdAt", operator: "gte", value: "2026-10-01T00:00:00Z" },
      { field: "createdAt", operator: "lte", value: "2026-10-02T00:00:00Z" },
    ],
    sort: [{ field: "amount", direction: "desc" }],
  };
  expect(parseResourceQuery(query)).toEqual(query);
});

it("rejects executable paths, unknown properties, duplicate sorts, oversized and malformed conditions", () => {
  const filter = { field: "name", operator: "contains", value: "a" };
  for (const query of [
    { filters: [], sort: [], sql: "select *" },
    { filters: [{ ...filter, field: "person.password" }], sort: [] },
    { filters: [{ ...filter, value: { sql: "a" } }], sort: [] },
    { filters: [{ ...filter, operator: "regex" }], sort: [] },
    { filters: [{ ...filter, value: "x".repeat(2001) }], sort: [] },
    { filters: [{ ...filter, value: Number.MAX_SAFE_INTEGER + 1 }], sort: [] },
    { filters: [filter, filter], sort: [] },
    {
      filters: [],
      sort: [
        { field: "name", direction: "asc" },
        { field: "name", direction: "desc" },
      ],
    },
    { filters: [{ ...filter, operator: "in", value: [] }], sort: [] },
    { filters: [{ ...filter, operator: "isNull", value: "a" }], sort: [] },
  ])
    expect(() => parseResourceQuery(query)).toThrow();
});

it("validates the structured query before invoking the module capability", async () => {
  const list = vi.fn(async () => ({ items: [], total: 0, version: "1" }));
  const capability = { list } as Pick<DesktopConfiguration, "list"> as DesktopConfiguration;
  const resourceQuery = { filters: [], sort: [{ field: "name", direction: "desc" }] };
  await dispatchConfiguration(
    "configuration.list",
    { page: 1, pageSize: 20, resourceQuery },
    capability,
  );
  expect(list).toHaveBeenCalledWith({ page: 1, pageSize: 20, resourceQuery });
  await expect(
    dispatchConfiguration(
      "configuration.list",
      { page: 1, pageSize: 20, resourceQuery: { ...resourceQuery, rawSql: "no" } },
      capability,
    ),
  ).rejects.toThrow();
  expect(list).toHaveBeenCalledTimes(1);
});
