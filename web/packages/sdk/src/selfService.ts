import { isEntityId } from "@desktop/contracts";
import type {
  DesktopSelfService,
  DesktopProfileDetails,
  DesktopPersonalNotificationPolicyItem,
} from "@desktop/contracts";
function invalid(): Error {
  return Object.assign(new Error("个人安全请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}
function object(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}
function only(value: Record<string, unknown>, allowed: string[]) {
  if (Object.keys(value).some((key) => !allowed.includes(key))) throw invalid();
}
function text(value: unknown, max: number, empty = false): string {
  if (typeof value !== "string" || value.length > max || (!empty && !value.trim())) throw invalid();
  return value;
}
function guid(value: unknown): string {
  const result = text(value, 36);
  if (!isEntityId(result)) throw invalid();
  return result;
}
function page(p: Record<string, unknown>) {
  if (
    !Number.isSafeInteger(p.page) ||
    !Number.isSafeInteger(p.pageSize) ||
    Number(p.page) < 1 ||
    Number(p.pageSize) < 1 ||
    Number(p.pageSize) > 100
  )
    throw invalid();
  return { page: Number(p.page), pageSize: Number(p.pageSize) };
}
export async function dispatchSelfService(
  method: string,
  params: unknown,
  handler: DesktopSelfService,
): Promise<unknown> {
  const p = object(params);
  switch (method) {
    case "selfService.startTelegramBinding":
      only(p, []);
      return handler.startTelegramBinding();
    case "selfService.verifyTelegramBinding":
      only(p, []);
      return handler.verifyTelegramBinding();
    case "selfService.unbindTelegram":
      only(p, []);
      return handler.unbindTelegram();
    case "selfService.notificationPolicy":
      only(p, []);
      return handler.notificationPolicy();
    case "selfService.updateNotificationPolicy": {
      only(p, ["items"]);
      if (!Array.isArray(p.items) || p.items.length !== 3) throw invalid();
      const items = Array.from(p.items, (raw): DesktopPersonalNotificationPolicyItem => {
        const item = object(raw);
        only(item, ["level", "inboxEnabled", "telegramEnabled", "emailEnabled"]);
        const { level, inboxEnabled, telegramEnabled, emailEnabled } = item;
        if (
          (level !== "info" && level !== "warning" && level !== "critical") ||
          typeof inboxEnabled !== "boolean" ||
          typeof telegramEnabled !== "boolean" ||
          typeof emailEnabled !== "boolean"
        )
          throw invalid();
        return { level, inboxEnabled, telegramEnabled, emailEnabled };
      });
      if (new Set(items.map((item) => item.level)).size !== 3) throw invalid();
      return handler.updateNotificationPolicy(items);
    }
    case "selfService.state":
      only(p, []);
      return handler.state();
    case "selfService.updateProfile": {
      only(p, ["displayName", "email", "phoneNumber", "birthday"]);
      const details: DesktopProfileDetails = {};
      if (p.email !== undefined) {
        const email = p.email === null ? null : text(p.email, 254, true).trim();
        if (email && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) throw invalid();
        details.email = email || null;
      }
      if (p.phoneNumber !== undefined) {
        const phone = p.phoneNumber === null ? null : text(p.phoneNumber, 16, true).trim();
        if (phone && !/^\+?[0-9]{7,15}$/.test(phone)) throw invalid();
        details.phoneNumber = phone || null;
      }
      if (p.birthday !== undefined) {
        const birthday = p.birthday === null ? null : text(p.birthday, 10);
        if (
          birthday &&
          (!/^\d{4}-\d{2}-\d{2}$/.test(birthday) ||
            !Number.isFinite(Date.parse(`${birthday}T00:00:00Z`)) ||
            new Date(`${birthday}T00:00:00Z`).toISOString().slice(0, 10) !== birthday)
        )
          throw invalid();
        details.birthday = birthday;
      }
      const name = text(p.displayName, 100);
      return Object.keys(details).length
        ? handler.updateProfile(name, details)
        : handler.updateProfile(name);
    }
    case "selfService.avatar":
      only(p, []);
      return handler.avatar();
    case "selfService.updateAvatar": {
      only(p, ["bytes", "contentType"]);
      if (
        !(p.bytes instanceof Uint8Array) ||
        p.bytes.byteLength < 4 ||
        p.bytes.byteLength > 2 * 1024 * 1024 ||
        !["image/png", "image/jpeg"].includes(String(p.contentType))
      )
        throw invalid();
      return handler.updateAvatar(p.bytes, p.contentType as "image/jpeg" | "image/png");
    }
    case "selfService.removeAvatar":
      only(p, []);
      return handler.removeAvatar();
    case "selfService.changePassword":
      only(p, ["currentPassword", "newPassword"]);
      return handler.changePassword(
        text(p.currentPassword, 512, true),
        text(p.newPassword, 512, true),
      );
    case "selfService.beginMfa": {
      only(p, ["currentPassword", "code", "purpose"]);
      const purpose = text(p.purpose, 10);
      if (!["enable", "replace"].includes(purpose)) throw invalid();
      return handler.beginMfa(
        text(p.currentPassword, 512, true),
        p.code === undefined ? undefined : text(p.code, 6),
        purpose as "enable" | "replace",
      );
    }
    case "selfService.confirmMfa":
      only(p, ["code"]);
      return handler.confirmMfa(text(p.code, 6));
    case "selfService.disableMfa":
      only(p, ["currentPassword", "code"]);
      return handler.disableMfa(text(p.currentPassword, 512, true), text(p.code, 6));
    case "selfService.restoreMfa":
      only(p, ["currentPassword", "code"]);
      return handler.restoreMfa(text(p.currentPassword, 512, true), text(p.code, 6));
    case "selfService.sessions":
      only(p, ["page", "pageSize"]);
      return handler.sessions(page(p));
    case "selfService.revokeSession":
      only(p, ["id"]);
      return handler.revokeSession(guid(p.id));
    case "selfService.devices":
      only(p, ["page", "pageSize"]);
      return handler.devices(page(p));
    case "selfService.revokeDevice":
      only(p, ["id"]);
      return handler.revokeDevice(guid(p.id));
    default:
      throw Object.assign(new Error("个人安全能力不可用"), { code: "FORBIDDEN", status: 403 });
  }
}
