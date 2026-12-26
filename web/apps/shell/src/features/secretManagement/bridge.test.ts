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
