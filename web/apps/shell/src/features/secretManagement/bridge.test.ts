import { expect, it } from "vitest";
import { check, http, manifest, options, reply } from "../identityAdministration/kernelTest";
import { canUseSecretManagement, createSecretManagementBridge } from "./bridge";

const data = {
  secretKey: "service/mail",
  name: "SMTP",
  category: "token",
  description: "outgoing",
  allowedAppIds: ["mail"],
};
const row = { ...data, id: "9007199254740993", createdAtMs: 10, updatedAtMs: 1798056000000 };
const target = "/api/system/secrets/" + row.id;
it("checks the app gate without requiring a separate reveal grant", () => {
  const app = manifest({ secretManagement: true });
  expect(canUseSecretManagement(app, app, ["read"], "secret.vault/reveal")).toBe(true);
  expect(canUseSecretManagement(app, undefined, ["read"], "secret.vault/reveal")).toBe(false);
});
it("projects metadata only and resolves keys to IDs for a bodyless reveal", async () => {
  const opts = options(),
    bridge = createSecretManagementBridge(opts);
  reply(
    { available: false },
    { items: [{ ...row, plaintext: "hidden" }] },
    { id: row.id, secretKey: data.secretKey, plaintext: "token" },
  );
  const list = await bridge.list({ offset: 0, limit: 10, prefix: "service/" });
  expect(list.items[0]).toMatchObject({
    path: data.secretKey,
    version: 1,
    allowedAppIds: ["mail"],
  });
  expect(JSON.stringify(list)).not.toContain("hidden");
  expect(await bridge.reveal(data.secretKey, "unused", "unused")).toEqual({
    path: data.secretKey,
    version: 1,
    data: { value: "token" },
  });
  check(0, "GET", "/api/system/tpm/status");
  check(1, "GET", "/api/system/secrets");
  check(2, "POST", target + "/reveal");
  expect(opts.onChanged).not.toHaveBeenCalled();
});
it("creates, edits and deletes without dropping app grants or sending a master password", async () => {
  const opts = options(),
    bridge = createSecretManagementBridge(opts);
  reply(
    { available: false },
    row,
    { items: [row] },
    row,
    { items: [row] },
    row,
    { items: [row] },
    undefined,
  );
  expect(await bridge.access()).toMatchObject({
    activeProtectionMode: "host-key",
    hasMasterPassword: false,
    canSetPassword: false,
    tpmReady: false,
  });
  expect(await bridge.access("personal")).toMatchObject({
    activeProtectionMode: "software",
    hasMasterPassword: true,
    canSetPassword: true,
    tpmReady: false,
  });
  await bridge.create(data.secretKey, { value: "token" }, { ...data, kind: "token" });
  check(1, "POST", "/api/system/secrets", { ...data, plaintext: "token" });
  await bridge.update(data.secretKey, 1, { apiKey: "test" }, undefined, "unused");
  check(3, "PUT", target, { ...data, plaintext: '{"apiKey":"test"}' });
  await bridge.updateMetadata(data.secretKey, { allowedAppIds: [] });
  check(5, "PUT", target, { ...data, allowedAppIds: [], plaintext: null });
  expect(await bridge.remove(data.secretKey, 1)).toMatchObject({ deleted: true });
  check(7, "DELETE", target);
  expect(opts.onChanged).toHaveBeenCalledTimes(4);
});
it("decodes structured secrets without retaining plaintext in metadata", async () => {
  reply(
    { items: [row] },
    { id: row.id, secretKey: data.secretKey, plaintext: '{"token":"abc","n":3}' },
  );
  expect((await createSecretManagementBridge(options()).reveal(data.secretKey)).data).toEqual({
    token: "abc",
    n: 3,
  });
});
it("discards an in-flight reveal if the window closes", async () => {
  const opts = options(),
    bridge = createSecretManagementBridge(opts);
  reply({ available: false }, { items: [row] });
  await bridge.list({ offset: 0, limit: 1 });
  http.mockImplementationOnce(async () => {
    opts.controller.abort();
    return Response.json({ ...row, plaintext: "hidden" });
  });
  await expect(bridge.reveal(data.secretKey)).rejects.toMatchObject({ status: 403 });
});
it("rechecks access after publishing a change", async () => {
  let allowed = true;
  const bridge = createSecretManagementBridge({
    ...options(),
    can: () => allowed,
    onChanged: async () => {
      allowed = false;
    },
  });
  reply(row);
  await expect(bridge.create(data.secretKey, { value: "token" })).rejects.toMatchObject({
    status: 403,
  });
});
it("round-trips desktop versions and rejects a stale write when the native timestamp changes", async () => {
  const bridge = createSecretManagementBridge(options());
  const changed = { ...row, updatedAtMs: row.updatedAtMs + 1, allowedAppIds: [] };
  reply(
    { available: true },
    { items: [row] },
    { items: [changed] },
    { items: [changed] },
    { items: [changed] },
    changed,
  );
  const { items } = await bridge.list({ offset: 0, limit: 10 });
  expect(items[0]?.protectionMode).toBe("tpm2");
  const version = items[0]!.version!;
  expect(version).toBeGreaterThan(0);
  expect(version).toBeLessThanOrEqual(2147483647);
  await expect(bridge.update(data.secretKey, version, { value: "text" })).rejects.toMatchObject({
    status: 409,
  });
  const next = await bridge.list({ offset: 0, limit: 10 });
  await bridge.update(data.secretKey, next.items[0]!.version!, { value: "text" });
  check(5, "PUT", target, { ...data, allowedAppIds: [], plaintext: "text" });
});

it("isolates personal vs service scopes, synthesizes folders and supports folder mutations", async () => {
  const opts = options(),
    bridge = createSecretManagementBridge(opts);
  const serviceRows = [
    {
      ...row,
      id: "1",
      secretKey: "ai/openai",
      name: "openai",
      category: "apiKey",
      scope: "service",
    },
    {
      ...row,
      id: "2",
      secretKey: "telegram/mistyberry_workbench_bot",
      name: "mistyberry_workbench_bot",
      category: "apiKey",
      scope: "service",
    },
  ];
  reply(
    { available: true },
    { items: serviceRows, folders: ["ssh/prod"] },
    { items: [], folders: [] },
    { items: serviceRows, folders: ["ssh/prod"] },
    { items: serviceRows, folders: [] },
    { affectedCount: 1 },
    { affectedCount: 2 },
    { affectedCount: 1 },
    { ...row, id: "3", secretKey: "ssh/main", name: "main", category: "ssh", scope: "personal" },
  );

  const folders = await bridge.list({ view: "folders", scope: "service", offset: 0, limit: 50 });
  expect(folders.items.map((item) => item.path)).toEqual([
    "ai",
    "ssh",
    "ssh/prod",
    "telegram",
  ]);
  check(1, "GET", "/api/system/secrets");

  const personal = await bridge.list({ view: "keys", scope: "personal", offset: 0, limit: 50 });
  expect(personal.total).toBe(0);
  check(2, "GET", "/api/system/secrets?scope=personal");

  const rootKeys = await bridge.list({ view: "keys", scope: "service", offset: 0, limit: 50 });
  expect(rootKeys.items.map((item) => item.name)).toEqual([
    "ai/openai",
    "telegram/mistyberry_workbench_bot",
  ]);

  const aiKeys = await bridge.list({
    view: "keys",
    scope: "service",
    prefix: "ai",
    offset: 0,
    limit: 50,
  });
  expect(aiKeys.items.map((item) => item.name)).toEqual(["openai"]);

  await bridge.create("ssh", {}, { kind: "folder" }, undefined, "personal");
  check(5, "POST", "/api/system/secrets/folders", { path: "ssh", scope: "personal" });

  expect(await bridge.renameFolder({ path: "ai", name: "llm", scope: "service" })).toBe(2);
  check(6, "PUT", "/api/system/secrets/folders", { path: "ai", name: "llm" });

  expect(await bridge.deleteFolder({ path: "ssh", scope: "personal" })).toBe(1);
  check(7, "DELETE", "/api/system/secrets/folders?path=ssh&scope=personal");

  await bridge.create(
    "ssh/main",
    {},
    { kind: "ssh", generate: true },
    undefined,
    "personal",
  );
  check(8, "POST", "/api/system/secrets", {
    secretKey: "ssh/main",
    name: "main",
    category: "ssh",
    description: "",
    plaintext: null,
    allowedAppIds: [],
    scope: "personal",
    generate: true,
  });
});
