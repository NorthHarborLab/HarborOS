import type { DesktopConfiguration } from "@desktop/contracts";
import { expect, it, vi } from "vitest";
import { dispatchConfiguration } from "./configuration";
import { createConfigurationClient } from "./configurationClient";

const id = "257324193587204101";
const dotnetGuid = "257324193587204011";

function service(): DesktopConfiguration {
  return {
    list: vi.fn(),
    maintenanceSettings: vi.fn(),
    updateMaintenanceSettings: vi.fn(),
    get: vi.fn(),
    editAccess: vi.fn(),
    history: vi.fn(),
    create: vi.fn(),
    update: vi.fn(),
    remove: vi.fn(),
    groups: vi.fn(),
    createParameterGroup: vi.fn(),
    updateParameterGroup: vi.fn(),
    removeParameterGroup: vi.fn(),
  };
}

it("validates parent IDs and forwards parameter group deletion with the expected version", async () => {
  const configuration = service();
  await dispatchConfiguration(
    "configuration.createParameterGroup",
    {
      input: { key: "child", name: "子组", parentId: id },
    },
    configuration,
  );
  expect(configuration.createParameterGroup).toHaveBeenCalledWith({
    key: "child",
    name: "子组",
    parentId: id,
  });
  await dispatchConfiguration(
    "configuration.updateParameterGroup",
    {
      id: dotnetGuid,
      input: { name: "移动节点", parentId: null, version: "2" },
    },
    configuration,
  );
  expect(configuration.updateParameterGroup).toHaveBeenCalledWith(dotnetGuid, {
    name: "移动节点",
    parentId: null,
    version: "2",
  });
  await dispatchConfiguration(
    "configuration.removeParameterGroup",
    { id, version: "3" },
    configuration,
  );
  expect(configuration.removeParameterGroup).toHaveBeenCalledWith(id, "3");
  await expect(
    dispatchConfiguration(
      "configuration.createParameterGroup",
      {
        input: { key: "invalid", name: "错误父级", parentId: "../parent" },
      },
      configuration,
    ),
  ).rejects.toMatchObject({ status: 400 });
});

it("rejects arbitrary routes, kinds, unsafe identifiers, pagination, versions and payload fields", async () => {
  const configuration = service();
  const cases: Array<[string, unknown]> = [
    ["configuration.request", { path: "/api/packages/desktop-packages" }],
    ["configuration.get", { id: "../dictionaries" }],
    ["configuration.list", { page: 0, pageSize: 20 }],
    ["configuration.list", { page: 1, pageSize: 101 }],
    ["configuration.list", { page: 1, pageSize: 20, query: null }],
    ["configuration.list", { page: 1, pageSize: 20, groupId: null }],
    ["configuration.list", { page: 1, pageSize: 20, kind: "dictionaries" }],
    ["configuration.remove", { id, version: "0" }],
    ["configuration.remove", { id, version: "9223372036854775808" }],
    ["configuration.update", { id, input: { version: "1" } }],
    ["configuration.update", { id, input: { version: "1", group: "system", dataJson: "{}" } }],
    [
      "configuration.create",
      {
        input: {
          key: "setting",
          group: "system",
          name: "设置",
          valueType: "integer",
          isSensitive: false,
          valueJson: "9007199254740993",
          validationJson: "[]",
          effectMode: "immediate",
        },
      },
    ],
  ];
  for (const [method, params] of cases)
    await expect(dispatchConfiguration(method, params, configuration)).rejects.toMatchObject({
      status: 400,
    });
  for (const method of Object.values(configuration)) expect(method).not.toHaveBeenCalled();
  await expect(
    dispatchConfiguration("configuration.list", { page: 1, pageSize: 20 }),
  ).rejects.toMatchObject({ status: 403 });
});

it("preserves JSON text, partial fields and decimal versions across the fixed client protocol", async () => {
  const configuration = service();
  const client = createConfigurationClient(
    async (method, params) => (await dispatchConfiguration(method, params, configuration)) as never,
  );
  const valueJson = '{"amount":12345678901234567890.123456789,"nested":[9007199254740993]}';
  await client.update(id, {
    version: "9007199254740993",
    valueJson,
    description: null,
  });
  expect(configuration.update).toHaveBeenCalledExactlyOnceWith(id, {
    version: "9007199254740993",
    valueJson,
    description: null,
  });
  await client.list({ page: 2, pageSize: 50, query: "A & B", group: "system" });
  expect(configuration.list).toHaveBeenCalledExactlyOnceWith({
    page: 2,
    pageSize: 50,
    query: "A & B",
    group: "system",
  });
  await client.list({
    page: 1,
    pageSize: 20,
    query: undefined,
    group: undefined,
  });
  expect(configuration.list).toHaveBeenNthCalledWith(2, { page: 1, pageSize: 20 });
  await client.list({
    page: 1,
    pageSize: 20,
    query: undefined,
    groupId: undefined,
  });
  expect(configuration.list).toHaveBeenNthCalledWith(3, { page: 1, pageSize: 20 });
  await client.update(id, {
    version: "9007199254740993",
    name: "名称",
    description: undefined,
    valueJson: undefined,
    validationJson: undefined,
    effectMode: undefined,
  });
  expect(configuration.update).toHaveBeenNthCalledWith(2, id, {
    version: "9007199254740993",
    name: "名称",
  });
  await client.get(dotnetGuid);
  expect(configuration.get).toHaveBeenCalledExactlyOnceWith(dotnetGuid);
  await client.editAccess(dotnetGuid);
  expect(configuration.editAccess).toHaveBeenCalledExactlyOnceWith(dotnetGuid);
});
