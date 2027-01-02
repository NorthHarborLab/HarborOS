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
const row = { ...data, code: "webhook", id: "12", updatedAtMs: 123 };
const bridge = () => createNotificationsAdminBridge({ ...options(), kind: "channels" });
it("checks both channel manifests without a second vault grant", () => {
  const app = manifest({ notificationManagement: "channels" });
  expect(canUseNotificationsAdmin(app, app, ["read"], "channels", "secret.vault/read")).toBe(true);
  expect(
    canUseNotificationsAdmin(app, manifest({}), ["read"], "channels", "notification.channel/edit"),
  ).toBe(false);
});
it("projects channels by code, performs CRUD and forwards settingsJson", async () => {
  reply({ items: [row] }, row, row, undefined);
  const admin = bridge();
  const [item] = await admin.channels();
  expect(item).toMatchObject({
    id: "webhook",
    adapterCode: "webhook",
    secretReference: "webhook-key",
    version: "123",
  });
  check(0, "GET", path);
  await admin.createChannel(data);
  check(1, "POST", path, data);
  await admin.updateChannel("webhook", {
    name: data.name,
    isEnabled: false,
    settingsJson: item!.settingsJson!,
    secretReference: null,
    version: "123",
  });
  check(2, "PUT", path + "/webhook", {
    ...data,
    code: "webhook",
    enabled: false,
    secretKeyRef: null,
    settingsJson: item!.settingsJson!,
  });
  await admin.deleteChannel("webhook");
  check(3, "DELETE", path + "/webhook");
});
it("encodes valid vault secret paths as vault:record references", async () => {
  reply({ items: [{ secretKey: "telegram/mistyberry_bot", id: "23", plaintext: "hidden" }] });
  expect(await bridge().channelSecretReferences()).toEqual([
    "vault:record:dGVsZWdyYW0vbWlzdHliZXJyeV9ib3Q",
  ]);
  check(0, "GET", "/api/system/secrets");
  expect(http).toHaveBeenCalledOnce();
});
it("posts single-channel dryRun and live tests to the channel test endpoint", async () => {
  const result = { code: "telegram", adapterCode: "telegram", dryRun: true, succeeded: true };
  reply(result);
  expect(await bridge().testChannel("telegram", { target: "12345", dryRun: true })).toEqual(result);
  check(0, "POST", path + "/telegram/test", { target: "12345", dryRun: true });
});
it("supports legacy broadcast test notifications", async () => {
  const input = { title: "Test", body: "Message", severity: "critical" as const };
  reply({ ...input, id: "4" });
  expect(await bridge().testChannel("12", input)).toMatchObject({ succeeded: true, dryRun: false });
  check(0, "POST", "/api/system/notifications/test", input);
});
it("loads and updates notification level policies and recipient options", async () => {
  const policyRow = {
    level: "warning" as const,
    name: "重要警告",
    isEnabled: true,
    targetAccountIds: ["123"],
    updatedAtMs: 1000,
  };
  const recipient = {
    accountId: "123",
    username: "hope",
    displayName: "Hope",
    hasEmail: true,
    hasTelegram: true,
    telegramLabel: "Someone (@EQUALLY_X)",
    hasPhoneNumber: true,
  };
  reply([policyRow], [recipient], { ...policyRow, isEnabled: false });
  const admin = bridge();
  expect(await admin.levelPolicies()).toEqual([
    {
      level: "warning",
      name: "重要警告",
      isEnabled: true,
      targetAccountIds: ["123"],
      version: "1000",
      updatedAt: "1970-01-01T00:00:01.000Z",
    },
  ]);
  expect(await admin.recipientOptions()).toEqual([recipient]);
  expect(
    await admin.updateLevelPolicy("warning", {
      isEnabled: false,
      targetAccountIds: ["123"],
      version: "1000",
    }),
  ).toEqual({
    level: "warning",
    version: "1000",
    updatedAt: "1970-01-01T00:00:01.000Z",
  });
  check(0, "GET", "/api/system/notifications/level-policies");
  check(1, "GET", "/api/system/notifications/recipients");
  check(2, "PUT", "/api/system/notifications/level-policies/warning", {
    isEnabled: false,
    targetAccountIds: ["123"],
  });
});
