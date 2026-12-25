import { expect, it } from "vitest";
import { check, http, manifest, options, reply } from "../identityAdministration/kernelTest";
import { canUseNotificationsAdmin, createNotificationsAdminBridge } from "./bridge";
const path = "/api/system/notifications/channels";
const data = {
  name: "Alerts",
  kind: "webhook" as const,
  endpointOrTarget: "https://example.com",
  minSeverity: "warning" as const,
  enabled: true,
  secretKeyRef: "webhook-key",
};
const row = { ...data, id: "12", updatedAtMs: 123 };
const bridge = () => createNotificationsAdminBridge({ ...options(), kind: "channels" });
it("checks both channel manifests without a second vault grant", () => {
  const app = manifest({ notificationManagement: "channels" });
  expect(canUseNotificationsAdmin(app, app, ["read"], "channels", "secret.vault/read")).toBe(true);
  expect(
    canUseNotificationsAdmin(app, manifest({}), ["read"], "channels", "notification.channel/edit"),
  ).toBe(false);
});
it("projects channels, performs CRUD and strips desktop version fields", async () => {
  reply({ items: [row] }, row, row, undefined);
  const admin = bridge();
  const [item] = await admin.channels();
  expect(item).toMatchObject({
    id: "12",
    adapterCode: "webhook",
    secretReference: "webhook-key",
    version: "123",
  });
  check(0, "GET", path);
  await admin.createChannel(data);
  check(1, "POST", path, data);
  await admin.updateChannel("12", {
    name: data.name,
    isEnabled: false,
    settingsJson: item!.settingsJson!,
    secretReference: null,
    version: "123",
  });
  check(2, "PUT", path + "/12", { ...data, enabled: false, secretKeyRef: null });
  await admin.deleteChannel("12");
  check(3, "DELETE", path + "/12");
});
it("returns raw vault secret keys without revealing values", async () => {
  reply({ items: [{ secretKey: "key", id: "23", plaintext: "hidden" }] });
  expect(await bridge().channelSecretReferences()).toEqual(["key"]);
  check(0, "GET", "/api/system/secrets");
  expect(http).toHaveBeenCalledOnce();
});
it("posts only the kernel notification input to the global test endpoint", async () => {
  const input = { title: "Test", body: "Message", severity: "critical" as const };
  reply({ ...input, id: "4" });
  expect(await bridge().testChannel("12", input)).toMatchObject({ succeeded: true, dryRun: false });
  check(0, "POST", "/api/system/notifications/test", input);
});
it("does not deliver a real message for a requested dry run", async () => {
  await expect(
    bridge().testChannel("12", { target: "unused", dryRun: true }),
  ).rejects.toMatchObject({ code: "UNSUPPORTED" });
  expect(http).not.toHaveBeenCalled();
});
it("does not broadcast a private target address as the notification body", async () => {
  reply({ id: "4" });
  await bridge().testChannel("12", { target: "test@example.com", dryRun: false });
  check(0, "POST", "/api/system/notifications/test", {
    title: "HarborOS",
    body: "",
    severity: "info",
  });
});
