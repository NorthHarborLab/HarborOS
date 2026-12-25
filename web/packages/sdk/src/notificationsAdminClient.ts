import type {
  DesktopNotificationsAdmin,
  DesktopNotificationsAdminMethod,
} from "@desktop/contracts";

export function createNotificationsAdminClient(
  call: <T>(method: DesktopNotificationsAdminMethod, params: object) => Promise<T>,
): DesktopNotificationsAdmin {
  return {
    channels: () => call("notificationsAdmin.channels", {}),
    channelEditAccess: (code) => call("notificationsAdmin.channelEditAccess", { code }),
    channelSecretReferences: () => call("notificationsAdmin.channelSecretReferences", {}),
    updateChannel: (code, input) =>
      call("notificationsAdmin.updateChannel", { code, input: { ...input } }),
    testChannel: (code, input) =>
      call("notificationsAdmin.testChannel", { code, input: { ...input } }),
    levelPolicies: () => call("notificationsAdmin.levelPolicies", {}),
    recipientOptions: () => call("notificationsAdmin.recipientOptions", {}),
    updateLevelPolicy: (level, input) =>
      call("notificationsAdmin.updateLevelPolicy", {
        level,
        input: { ...input, targetAccountIds: [...input.targetAccountIds] },
      }),
  };
}
