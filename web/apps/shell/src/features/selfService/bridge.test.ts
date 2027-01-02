import { expect, it } from "vitest";
import { check, http, options, reply } from "../identityAdministration/kernelTest";
import { createSelfServiceBridge } from "./bridge";

const data = {
  displayName: "Ada",
  email: "ada@example.com",
  phone: "123",
  birthday: "2000-01-01",
  notificationPolicyJson: '{"info":true}',
};
const profile = {
  ...data,
  account: { id: "123", username: "ada" },
  hasAvatar: true,
  avatarMime: "image/png",
  updatedAtMs: 123,
};
const me = {
  ...profile.account,
  linuxUid: 0,
  isAdmin: true,
  allowSudo: true,
  sudoActive: true,
  sudoExpiresAtMs: 1000,
  totpEnabled: true,
};
it("combines profile contacts with the current identity and sudo expiry", async () => {
  reply(profile, me);
  expect(await createSelfServiceBridge(options()).state()).toMatchObject({
    currentSessionLimit: 10,
    username: "ada",
    displayName: "Ada",
    phoneNumber: "123",
    linuxUid: 0,
    isSuperAdmin: true,
    mfaEnabled: true,
    sudoElevated: true,
    sudoElevatedUntil: "1970-01-01T00:00:01.000Z",
  });
  check(0, "GET", "/api/auth/profile");
  check(1, "GET", "/api/auth/me");
});
it("preserves policy and omitted contacts when clearing a phone number via 204 PUT", async () => {
  const opts = options();
  reply(profile, undefined);
  await expect(
    createSelfServiceBridge(opts).updateProfile("A", { phoneNumber: null }),
  ).resolves.toBeUndefined();
  check(1, "PUT", "/api/auth/profile", { ...data, displayName: "A", phone: null });
  expect(opts.onChanged).toHaveBeenCalledOnce();
});
it("reads both policy representations and keeps unrelated preferences on update", async () => {
  const items = [
    { level: "info" as const, emailEnabled: false, inboxEnabled: true, telegramEnabled: false },
  ];
  const bridge = createSelfServiceBridge(options());
  reply(
    profile,
    { ...profile, notificationPolicyJson: '{"extra":1}' },
    undefined,
    { ...profile, notificationPolicyJson: JSON.stringify({ items }) },
    { ...profile, notificationPolicyJson: "bad" },
  );
  expect(await bridge.notificationPolicy()).toEqual(items);
  expect(await bridge.updateNotificationPolicy(items)).toEqual(items);
  check(2, "PUT", "/api/auth/profile", {
    ...data,
    notificationPolicyJson: JSON.stringify({ extra: 1, items }),
  });
  expect(await bridge.notificationPolicy()).toEqual(items);
  expect(await bridge.notificationPolicy()).toEqual([]);
});
it("uses a binary avatar GET, base64 JSON PUT and bodyless DELETE", async () => {
  const bridge = createSelfServiceBridge(options());
  const bytes = new Uint8Array([0, 255, 13]);
  reply(
    new Response(bytes, { headers: { "Content-Type": "image/jpeg" } }),
    undefined,
    undefined,
    new Response(null, { status: 404 }),
  );
  expect(await bridge.avatar()).toEqual({ bytes, contentType: "image/jpeg" });
  await bridge.updateAvatar(bytes, "image/jpeg");
  await bridge.removeAvatar();
  expect(await bridge.avatar()).toBeNull();
  check(0, "GET", "/api/auth/avatar");
  check(1, "PUT", "/api/auth/avatar", { mime: "image/jpeg", contentBase64: "AP8N" });
  check(2, "DELETE", "/api/auth/avatar");
});
it("sends only the kernel password and TOTP fields and keeps the current session", async () => {
  const opts = options(),
    bridge = createSelfServiceBridge(opts);
  reply(undefined, { secretBase32: "secret", otpauthUri: "otpauth://test" }, me, me);
  await bridge.changePassword("old", "new");
  expect(await bridge.beginMfa("unused", undefined, "enable")).toMatchObject({
    secret: "secret",
    otpAuthUri: "otpauth://test",
  });
  await bridge.confirmMfa("123456");
  await bridge.disableMfa("new", "unused");
  check(0, "POST", "/api/auth/password", { currentPassword: "old", newPassword: "new" });
  check(1, "POST", "/api/auth/totp/setup");
  check(2, "POST", "/api/auth/totp/enable", { code: "123456" });
  check(3, "POST", "/api/auth/totp/disable", { password: "new" });
  expect(opts.onSignedOut).not.toHaveBeenCalled();
});
it("pages the session array and signs out when the current session is revoked", async () => {
  const opts = options(),
    bridge = createSelfServiceBridge(opts);
  const session = {
    id: "1",
    userAgent: "browser",
    clientIp: "::1",
    createdAtMs: 0,
    expiresAtMs: 1000,
    sudoUntilMs: null,
    isCurrent: false,
  };
  reply([session, { ...session, id: "2", isCurrent: true }], undefined, undefined);
  expect(await bridge.sessions({ page: 2, pageSize: 1 })).toMatchObject({
    total: 2,
    items: [{ id: "2", current: true, sourceIp: "::1" }],
  });
  await bridge.revokeSession("1");
  await bridge.revokeSession("2");
  check(0, "GET", "/api/auth/sessions");
  check(1, "DELETE", "/api/auth/sessions/1");
  check(2, "DELETE", "/api/auth/sessions/2");
  expect(opts.onSignedOut).toHaveBeenCalledOnce();
});
it("blocks calls after disposal", async () => {
  const opts = options();
  opts.controller.abort();
  await expect(createSelfServiceBridge(opts).state()).rejects.toMatchObject({ status: 403 });
  expect(http).not.toHaveBeenCalled();
});

it("wires Telegram binding start, verify, and unbind endpoints", async () => {
  const challenge = {
    botUsername: "mistyberry_bot",
    botDisplayName: "MistyBerry Bot",
    bindingCode: "HB-ABCDEFGH23",
    startCommand: "/start HB-ABCDEFGH23",
    deepLinkUrl: "https://t.me/mistyberry_bot?start=HB-ABCDEFGH23",
    expiresAt: "2026-12-26T10:00:00.000Z",
  };
  const verified = {
    bound: true,
    telegramUsername: "demo_user",
    telegramDisplayName: "Demo",
    telegramBoundAt: "2026-12-26T09:55:00.000Z",
  };
  reply(challenge, verified, undefined);
  const bridge = createSelfServiceBridge(options());
  expect(await bridge.startTelegramBinding()).toEqual(challenge);
  expect(await bridge.verifyTelegramBinding()).toEqual(verified);
  await bridge.unbindTelegram();
  check(0, "POST", "/api/auth/telegram-binding/start");
  check(1, "POST", "/api/auth/telegram-binding/verify");
  check(2, "DELETE", "/api/auth/telegram-binding");
});
