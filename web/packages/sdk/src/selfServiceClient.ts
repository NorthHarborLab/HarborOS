import type { DesktopSelfService, DesktopSelfServiceMethod } from "@desktop/contracts";
export function createSelfServiceClient(
  call: <T>(method: DesktopSelfServiceMethod, params: object) => Promise<T>,
): DesktopSelfService {
  return {
    startTelegramBinding: () => call("selfService.startTelegramBinding", {}),
    verifyTelegramBinding: () => call("selfService.verifyTelegramBinding", {}),
    unbindTelegram: () => call("selfService.unbindTelegram", {}),
    notificationPolicy: () => call("selfService.notificationPolicy", {}),
    updateNotificationPolicy: (items) =>
      call("selfService.updateNotificationPolicy", { items: items.map((item) => ({ ...item })) }),
    state: () => call("selfService.state", {}),
    updateProfile: (displayName, details) =>
      call("selfService.updateProfile", { displayName, ...details }),
    avatar: () => call("selfService.avatar", {}),
    updateAvatar: (bytes, contentType) => call("selfService.updateAvatar", { bytes, contentType }),
    removeAvatar: () => call("selfService.removeAvatar", {}),
    changePassword: (currentPassword, newPassword) =>
      call("selfService.changePassword", { currentPassword, newPassword }),
    beginMfa: (currentPassword, code, purpose) =>
      call("selfService.beginMfa", { currentPassword, code, purpose }),
    confirmMfa: (code) => call("selfService.confirmMfa", { code }),
    disableMfa: (currentPassword, code) =>
      call("selfService.disableMfa", { currentPassword, code }),
    restoreMfa: (currentPassword, code) =>
      call("selfService.restoreMfa", { currentPassword, code }),
    sessions: (query) => call("selfService.sessions", { ...query }),
    revokeSession: (id) => call("selfService.revokeSession", { id }),
    devices: (query) => call("selfService.devices", { ...query }),
    revokeDevice: (id) => call("selfService.revokeDevice", { id }),
  };
}
