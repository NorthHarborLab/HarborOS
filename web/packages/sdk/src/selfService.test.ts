import type { DesktopSelfService } from "@desktop/contracts";
import { expect, it, vi } from "vitest";
import { dispatchSelfService } from "./selfService";
import { createSelfServiceClient } from "./selfServiceClient";
function service(): DesktopSelfService {
  return {
    startTelegramBinding: vi.fn(),
    verifyTelegramBinding: vi.fn(),
    unbindTelegram: vi.fn(),
    notificationPolicy: vi.fn(),
    updateNotificationPolicy: vi.fn(),
    state: vi.fn(),
    updateProfile: vi.fn(),
    avatar: vi.fn(),
    updateAvatar: vi.fn(),
    removeAvatar: vi.fn(),
    changePassword: vi.fn(),
    beginMfa: vi.fn(),
    confirmMfa: vi.fn(),
    disableMfa: vi.fn(),
    restoreMfa: vi.fn(),
    sessions: vi.fn(),
    revokeSession: vi.fn(),
    devices: vi.fn(),
    revokeDevice: vi.fn(),
  };
}
it("keeps self-service fixed to the current identity protocol", async () => {
  const handler = service();
  const client = createSelfServiceClient(
    async (method, params) => (await dispatchSelfService(method, params, handler)) as never,
  );
  await client.sessions({ page: 2, pageSize: 20 });
  expect(handler.sessions).toHaveBeenCalledWith({ page: 2, pageSize: 20 });
  await client.beginMfa("password", "123456", "replace");
  expect(handler.beginMfa).toHaveBeenCalledWith("password", "123456", "replace");
  await expect(
    dispatchSelfService("selfService.account", { accountId: crypto.randomUUID() }, handler),
  ).rejects.toMatchObject({ status: 403 });
});
it("rejects oversized avatars, invalid paging and non-guid revocations", async () => {
  const handler = service();
  await expect(
    dispatchSelfService(
      "selfService.updateAvatar",
      { bytes: new Uint8Array(2 * 1024 * 1024 + 1), contentType: "image/png" },
      handler,
    ),
  ).rejects.toMatchObject({ status: 400 });
  await expect(
    dispatchSelfService("selfService.sessions", { page: 0, pageSize: 20 }, handler),
  ).rejects.toMatchObject({ status: 400 });
  await expect(
    dispatchSelfService("selfService.revokeSession", { id: "other-account" }, handler),
  ).rejects.toMatchObject({ status: 400 });
  expect(handler.updateAvatar).not.toHaveBeenCalled();
});
it("preserves omitted details and forwards explicit clearing without identity selectors", async () => {
  const handler = service();
  const client = createSelfServiceClient(
    async (method, params) => (await dispatchSelfService(method, params, handler)) as never,
  );
  await client.updateProfile("本人");
  expect(handler.updateProfile).toHaveBeenLastCalledWith("本人");
  await client.updateProfile("本人", { phoneNumber: "+8613800138000", birthday: "2000-02-29" });
  expect(handler.updateProfile).toHaveBeenLastCalledWith("本人", {
    phoneNumber: "+8613800138000",
    birthday: "2000-02-29",
  });
  await client.updateProfile("本人", { phoneNumber: null, birthday: null });
  expect(handler.updateProfile).toHaveBeenLastCalledWith("本人", {
    phoneNumber: null,
    birthday: null,
  });
  for (const extra of [
    { accountId: crypto.randomUUID() },
    { phoneNumber: "invalid" },
    { telegramChatId: "-12345" },
    { telegramBound: true },
    { birthday: "2001-02-29" },
  ]) {
    await expect(
      dispatchSelfService("selfService.updateProfile", { displayName: "本人", ...extra }, handler),
    ).rejects.toMatchObject({ status: 400 });
  }
});
it("validates contact updates and all three personal notification levels", async () => {
  const handler = service();
  const client = createSelfServiceClient(
    async (method, params) => (await dispatchSelfService(method, params, handler)) as never,
  );
  await client.updateProfile("本人", { email: " me@example.com " });
  expect(handler.updateProfile).toHaveBeenCalledWith("本人", {
    email: "me@example.com",
  });
  await client.updateProfile("本人", { email: null });
  expect(handler.updateProfile).toHaveBeenLastCalledWith("本人", {
    email: null,
  });
  for (const details of [{ email: "a@b@c.de" }, { email: "a".repeat(252) + "@b.c" }])
    await expect(client.updateProfile("本人", details)).rejects.toMatchObject({ status: 400 });
  const items = (["info", "critical", "warning"] as const).map((level) => ({
    level,
    inboxEnabled: true,
    emailEnabled: false,
    telegramEnabled: true,
  }));
  await client.notificationPolicy();
  await client.updateNotificationPolicy(items);
  expect(handler.notificationPolicy).toHaveBeenCalledOnce();
  expect(handler.updateNotificationPolicy).toHaveBeenCalledWith(items);
  for (const invalid of [
    [],
    [items[1], items[1], items[0]],
    ...[{ level: "bad" }, { emailEnabled: 1 }, { sms: true }].map((change) => [
      { ...items[0], ...change },
      ...items.slice(1),
    ]),
  ])
    await expect(
      dispatchSelfService("selfService.updateNotificationPolicy", { items: invalid }, handler),
    ).rejects.toMatchObject({ status: 400 });
  expect(handler.updateNotificationPolicy).toHaveBeenCalledOnce();
});

it("restricts Telegram binding to parameterless self-service calls", async () => {
  const handler = service();
  const client = createSelfServiceClient(
    async (method, params) => (await dispatchSelfService(method, params, handler)) as never,
  );
  for (const method of [
    "startTelegramBinding",
    "verifyTelegramBinding",
    "unbindTelegram",
  ] as const) {
    await client[method]();
    await expect(
      dispatchSelfService(`selfService.${method}`, { accountId: "123" }, handler),
    ).rejects.toMatchObject({ status: 400 });
    expect(handler[method]).toHaveBeenCalledExactlyOnceWith();
  }
});
