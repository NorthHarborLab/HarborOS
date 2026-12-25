import type {
  DesktopNotificationsAdmin,
  DesktopNotificationsAdminMethod,
} from "@desktop/contracts";
import {
  invalidNotificationAdmin,
  notificationObject,
  notificationExactKeys,
  notificationChannelCode,
  notificationChannelUpdate,
  notificationTestInput,
  notificationPolicyUpdate,
} from "./notificationsAdminValidation";

export async function dispatchNotificationsAdmin(
  method: DesktopNotificationsAdminMethod,
  raw: unknown,
  capability?: DesktopNotificationsAdmin,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明通知管理能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = notificationObject(raw);
  switch (method) {
    case "notificationsAdmin.channels":
      notificationExactKeys(params, []);
      return capability.channels();
    case "notificationsAdmin.channelEditAccess":
      notificationExactKeys(params, ["code"]);
      return capability.channelEditAccess(notificationChannelCode(params.code));
    case "notificationsAdmin.channelSecretReferences":
      notificationExactKeys(params, []);
      return capability.channelSecretReferences();
    case "notificationsAdmin.updateChannel": {
      notificationExactKeys(params, ["code", "input"]);
      const code = notificationChannelCode(params.code);
      return capability.updateChannel(code, notificationChannelUpdate(code, params.input));
    }
    case "notificationsAdmin.testChannel": {
      notificationExactKeys(params, ["code", "input"]);
      const code = notificationChannelCode(params.code);
      return capability.testChannel(code, notificationTestInput(code, params.input));
    }
    case "notificationsAdmin.levelPolicies":
      notificationExactKeys(params, []);
      return capability.levelPolicies();
    case "notificationsAdmin.recipientOptions":
      notificationExactKeys(params, []);
      return capability.recipientOptions();
    case "notificationsAdmin.updateLevelPolicy": {
      notificationExactKeys(params, ["level", "input"]);
      const { level } = params;
      if (level !== "info" && level !== "warning" && level !== "critical")
        throw invalidNotificationAdmin();
      return capability.updateLevelPolicy(level, notificationPolicyUpdate(params.input));
    }
    default:
      throw invalidNotificationAdmin();
  }
}
