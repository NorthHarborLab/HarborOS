import type { DesktopNotificationsAdmin } from "@desktop/contracts";
import { expect, it, vi } from "vitest";
import { dispatchNotificationsAdmin } from "./notificationsAdmin";
import { createNotificationsAdminClient } from "./notificationsAdminClient";
function service(): DesktopNotificationsAdmin {
  return {
    channels: vi.fn(),
    channelEditAccess: vi.fn(),
    channelSecretReferences: vi.fn(),
    updateChannel: vi.fn(),
    testChannel: vi.fn(),
    levelPolicies: vi.fn(),
    recipientOptions: vi.fn(),
    updateLevelPolicy: vi.fn(),
  };
}
const version = "9223372036854775807";
const mail = {
  name: "SMTP",
  isEnabled: true,
  secretReference: null,
  version,
  settingsJson:
    '{"host":"smtp.example.org","fromAddress":"ops@example.org","port":587,"enableSsl":true}',
};
const policy = { isEnabled: true, version, targetAccountIds: ["257324193587204101"] };

it("dispatches all eight operations without losing precision or duplicate targets", async () => {
  const handler = service();
  const client = createNotificationsAdminClient(
    async (method, params) => (await dispatchNotificationsAdmin(method, params, handler)) as never,
  );
  await client.channels();
  await client.channelEditAccess("email");
  await client.channelSecretReferences();
  await client.updateChannel("email", mail);
  await client.testChannel("telegram", { target: " -12345 ", dryRun: true });
  await client.levelPolicies();
  await client.recipientOptions();
  await client.updateLevelPolicy("warning", {
    ...policy,
    targetAccountIds: [...policy.targetAccountIds, ...policy.targetAccountIds],
  });
  for (const fn of Object.values(handler)) expect(fn).toHaveBeenCalledOnce();
  expect(handler.updateChannel).toHaveBeenCalledWith("email", mail);
  expect(handler.testChannel).toHaveBeenCalledWith("telegram", { target: "-12345", dryRun: true });
  expect(handler.updateLevelPolicy).toHaveBeenCalledWith("warning", policy);
});
it("rejects invalid routes, addresses, credentials, settings and unsafe integer transport", async () => {
  const handler = service();
  for (const [method, params] of [
    ["businesses", {}],
    ["channelEditAccess", { code: "../email" }],
    ["channels", { accountId: "1" }],
    ["testChannel", { code: "email", input: { target: "invalid", dryRun: true } }],
    ["testChannel", { code: "telegram", input: { target: "x".repeat(65), dryRun: false } }],
    ["testChannel", { code: "telegram", input: { target: "12345", dryRun: "false" } }],
    ["updateLevelPolicy", { level: "error", input: policy }],
    ...[
      { version: 1 },
      { version: "9223372036854775808" },
      { secretReference: "plain" },
      { settingsJson: "{}" },
      { settingsJson: '{"password":"x"}', isEnabled: false },
      { settingsJson: '{"port":0}', isEnabled: false },
    ].map((change) => ["updateChannel", { code: "email", input: { ...mail, ...change } }]),
    ...[[1], ["0"], ["-1"], ["9223372036854775808"]].map((targetAccountIds) => [
      "updateLevelPolicy",
      { level: "critical", input: { ...policy, targetAccountIds } },
    ]),
  ] as const)
    await expect(
      dispatchNotificationsAdmin(`notificationsAdmin.${method}` as never, params, handler),
    ).rejects.toMatchObject({ status: 400 });
  for (const fn of Object.values(handler)) expect(fn).not.toHaveBeenCalled();
  await expect(dispatchNotificationsAdmin("notificationsAdmin.channels", {})).rejects.toMatchObject(
    { status: 403 },
  );
});
