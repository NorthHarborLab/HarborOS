import { expect, it, vi } from "vitest";
import type { DesktopResourceQuerySchema } from "@desktop/contracts";
import { optionProviders, resolveQueryOptions } from "./optionSources";
import type { OptionRequest } from "./optionSources";

function schema(
  kind: "database" | "dictionary",
  key: string,
  valueField: string,
  labelField: string,
): DesktopResourceQuerySchema {
  return {
    resource: "identity.person",
    action: "read",
    fields: [
      { name: "username", label: "用户名", valueType: "text", operators: ["eq"], sortable: true },
    ],
    view: {
      filters: [
        {
          field: "username",
          label: "人员",
          control: "select",
          operator: "eq",
          optionSource: { kind, key, valueField, labelField },
        },
      ],
      sortableFields: [],
      defaultSort: [],
    },
  };
}

it("uses custom options without querying another resource", async () => {
  const configured = schema("database", "identity.people", "username", "displayName");
  configured.view.filters[0]!.optionSource = { kind: "custom", key: "username" };
  configured.view.filters[0]!.options = [{ label: "管理员", value: "admin" }];
  const request = vi.fn<OptionRequest>();
  expect((await resolveQueryOptions(configured, request)).view.filters[0]?.options).toEqual([
    { label: "管理员", value: "admin" },
  ]);
  expect(request).not.toHaveBeenCalled();
});

it("loads all database pages and projects only registered option fields", async () => {
  const request = vi
    .fn<OptionRequest>()
    .mockResolvedValueOnce({ items: [{ username: "one", displayName: "第一人" }], total: 2 })
    .mockResolvedValueOnce({ items: [{ username: "two", displayName: "第二人" }], total: 2 });
  const result = await resolveQueryOptions(
    schema("database", "identity.people", "username", "displayName"),
    request,
  );
  expect(result.view.filters[0]?.options).toEqual([
    { value: "one", label: "第一人" },
    { value: "two", label: "第二人" },
  ]);
  expect(request.mock.calls).toEqual([
    ["/api/identity/admin/people?page=1&pageSize=100"],
    ["/api/identity/admin/people?page=2&pageSize=100"],
  ]);
});

it("rejects retired dictionary option sources and missing or conflicting database fields", async () => {
  const retired = schema(
    "dictionary",
    "00000000-0000-0000-0000-000000000001",
    "data.value",
    "data.label",
  );
  const request = vi.fn<OptionRequest>();
  await expect(resolveQueryOptions(retired, request)).rejects.toThrow("已下线");
  expect(request).not.toHaveBeenCalled();

  const source = schema("database", "identity.people", "username", "displayName");
  request.mockResolvedValue({ items: [{ username: "enabled" }], total: 1 });
  await expect(resolveQueryOptions(source, request)).rejects.toThrow("明文读取权限");
  request.mockResolvedValue({
    items: [
      { username: "same", displayName: "甲" },
      { username: "same", displayName: "乙" },
    ],
    total: 2,
  });
  await expect(resolveQueryOptions(source, request)).rejects.toThrow("相同值");
});

it("rejects arbitrary query URLs and incomplete pages without returning partial options", async () => {
  const request = vi.fn<OptionRequest>();
  await expect(
    resolveQueryOptions(
      schema("database", "https://example.invalid", "username", "displayName"),
      request,
    ),
  ).rejects.toThrow("未登记");
  expect(request).not.toHaveBeenCalled();
  request
    .mockResolvedValueOnce({ items: [{ username: "one", displayName: "一" }], total: 2 })
    .mockResolvedValueOnce({ items: [], total: 2 });
  await expect(
    resolveQueryOptions(schema("database", "identity.people", "username", "displayName"), request),
  ).rejects.toThrow("提前结束");
});

it("lists only registered database option providers", async () => {
  const result = await optionProviders();
  expect(result.map((provider) => provider.key)).toEqual(["identity.people", "identity.roles"]);
});
