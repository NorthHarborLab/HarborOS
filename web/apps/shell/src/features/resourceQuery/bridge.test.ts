import { beforeEach, expect, it, vi } from "vitest";
import type {
  DesktopModulePermissionSnapshot,
  DesktopResourceQuerySchema,
} from "@desktop/contracts";
import { request } from "../auth/api";
import { createResourceQueryBridge } from "./bridge";
import { createOptionCache } from "./optionCache";

vi.mock("../auth/api", () => ({ request: vi.fn() }));
beforeEach(() => vi.resetAllMocks());
const schema: DesktopResourceQuerySchema = {
  resource: "config.parameter",
  action: "read",
  fields: [],
  view: { filters: [], sortableFields: [], defaultSort: [] },
};

it("returns null without a snapshot and never calls the retired access endpoint", async () => {
  const bridge = createResourceQueryBridge({
    signal: new AbortController().signal,
    active: () => true,
    can: (permission) => permission === "config.parameter/read",
  });
  await expect(bridge.schema("config.parameter", "read")).resolves.toBeNull();
  await expect(bridge.schema("identity.person", "read")).rejects.toMatchObject({ status: 403 });
  await expect(bridge.schema("../identity", "read")).rejects.toMatchObject({ status: 400 });
  expect(request).not.toHaveBeenCalled();
});

it("discards a cached schema on lock and rejects mismatched schemas", async () => {
  let active = true;
  const entry = {
    resource: schema.resource,
    action: schema.action,
    querySchema: schema,
    resourceFields: [],
    visibleFields: [],
    plaintextFields: [],
    editableFields: [],
  };
  const bridge = createResourceQueryBridge({
    signal: new AbortController().signal,
    active: () => active,
    can: () => true,
    snapshot: () => ({ version: "1", entries: [entry] }),
  });
  const result = bridge.schema(schema.resource, "read");
  active = false;
  await expect(result).rejects.toMatchObject({ status: 403 });
  active = true;
  entry.querySchema = { ...schema, resource: "identity.person" };
  await expect(bridge.schema(schema.resource, "read")).rejects.toThrow("响应无效");
  await expect(bridge.schema("identity.person", "read")).resolves.toBeNull();
  expect(request).not.toHaveBeenCalled();
});

it("caches complete options across windows, fences permissions and invalidates without querying tables", async () => {
  const cache = createOptionCache();
  const withOptions: DesktopResourceQuerySchema = {
    ...schema,
    view: {
      ...schema.view,
      filters: [
        {
          field: "owner",
          label: "人员",
          control: "select",
          operator: "eq",
          optionSource: {
            kind: "database",
            key: "identity.people",
            valueField: "id",
            labelField: "displayName",
          },
        },
      ],
    },
  };
  const snapshot: DesktopModulePermissionSnapshot = {
    version: "v1",
    entries: [
      {
        resource: schema.resource,
        action: schema.action,
        querySchema: withOptions,
        resourceFields: [],
        visibleFields: [],
        plaintextFields: [],
        editableFields: [],
      },
    ],
  };
  let permitted = true;
  const bridge = (account: string) =>
    createResourceQueryBridge({
      signal: new AbortController().signal,
      active: () => true,
      can: () => permitted,
      snapshot: () => snapshot,
      optionCache: cache,
      cacheScope: () => account,
    });
  const one = bridge("account1");
  const anotherWindow = bridge("account1");
  vi.mocked(request).mockResolvedValue({ items: [{ id: "one", displayName: "人员一" }], total: 1 });
  await Promise.all([
    one.schema(schema.resource, "read"),
    anotherWindow.schema(schema.resource, "read"),
  ]);
  await anotherWindow.schema(schema.resource, "read");
  expect(request).toHaveBeenCalledTimes(1);
  await bridge("account2").schema(schema.resource, "read");
  snapshot.version = "v2";
  await one.schema(schema.resource, "read");
  expect(request).toHaveBeenCalledTimes(3);
  cache.clear();
  expect(request).toHaveBeenCalledTimes(3);
  await one.schema(schema.resource, "read");
  expect(request).toHaveBeenCalledTimes(4);
  permitted = false;
  await expect(one.schema(schema.resource, "read")).rejects.toMatchObject({ status: 403 });
  expect(request).toHaveBeenCalledTimes(4);
});
