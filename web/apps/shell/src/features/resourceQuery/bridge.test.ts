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

it("uses the fixed access endpoint and never permits undeclared module resources", async () => {
  const bridge = createResourceQueryBridge({
    signal: new AbortController().signal,
    active: () => true,
    can: (permission) => permission === "config.parameter/read",
  });
  vi.mocked(request).mockResolvedValue({ querySchema: schema });
  await expect(bridge.schema("config.parameter", "read")).resolves.toEqual(schema);
  expect(request).toHaveBeenCalledWith(
    "/api/identity/admin/access?queryResource=config.parameter&queryAction=read",
    expect.objectContaining({ signal: expect.any(AbortSignal) }),
  );
  await expect(bridge.schema("identity.person", "read")).rejects.toMatchObject({ status: 403 });
  await expect(bridge.schema("../identity", "read")).rejects.toMatchObject({ status: 400 });
  expect(request).toHaveBeenCalledTimes(1);
});

it("discards a schema after lock, close or permission revocation while the request is pending", async () => {
  let active = true;
  const bridge = createResourceQueryBridge({
    signal: new AbortController().signal,
    active: () => active,
    can: () => true,
  });
  vi.mocked(request).mockImplementation(async () => {
    active = false;
    return { querySchema: schema };
  });
  await expect(bridge.schema("config.parameter", "read")).rejects.toMatchObject({ status: 403 });
});

it("accepts explicit absent capabilities but rejects broken, mismatched and failed schema responses", async () => {
  const bridge = createResourceQueryBridge({
    signal: new AbortController().signal,
    active: () => true,
    can: () => true,
  });
  vi.mocked(request).mockResolvedValue({ querySchema: null });
  await expect(bridge.schema("config.parameter", "read")).resolves.toBeNull();
  for (const response of [{}, { querySchema: { ...schema, resource: "identity.person" } }]) {
    vi.mocked(request).mockResolvedValue(response);
    await expect(bridge.schema("config.parameter", "read")).rejects.toThrow("响应无效");
  }
  vi.mocked(request).mockRejectedValue(Object.assign(new Error("无权限"), { status: 403 }));
  await expect(bridge.schema("config.parameter", "read")).rejects.toMatchObject({ status: 403 });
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
