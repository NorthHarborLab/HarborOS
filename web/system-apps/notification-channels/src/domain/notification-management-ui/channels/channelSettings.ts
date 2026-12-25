import type {
  DesktopNotificationChannel as Channel,
  DesktopNotificationChannelUpdate,
  DesktopNotificationAdminAccess,
  DesktopNotificationChannelEditableField,
} from "@harbor/desktop-sdk";
import { senderSecretReferenceView } from "./senderSecretReference";

type ConfigurableChannel = Channel &
  Required<Pick<Channel, "name" | "isEnabled" | "version" | "settingsJson" | "secretReference">>;
export function canConfigure(row: Channel): row is ConfigurableChannel {
  return (
    (row.id === "email" || row.id === "telegram") &&
    row.name !== undefined &&
    row.isEnabled !== undefined &&
    row.version !== undefined &&
    row.settingsJson !== undefined &&
    row.secretReference !== undefined
  );
}
export function channelDraft(
  row: Channel,
  access: DesktopNotificationAdminAccess<DesktopNotificationChannelEditableField>,
) {
  const fields = ["name", "isEnabled", "settings", "secretReference"] as const;
  if (
    !canConfigure(row) ||
    access.id !== row.id ||
    !fields.every((field) => access.editableFields.includes(field))
  )
    throw new Error("没有查看或编辑完整渠道配置的权限");
  const settings: unknown = JSON.parse(row.settingsJson);
  if (!settings || typeof settings !== "object" || Array.isArray(settings))
    throw new Error("渠道设置格式无效");
  const values = settings as Record<string, unknown>;
  const text = (key: string) => (typeof values[key] === "string" ? values[key] : "");
  return {
    name: row.name,
    isEnabled: row.isEnabled,
    secretReference: row.secretReference ?? "",
    version: row.version,
    host: text("host"),
    port: Number(values.port ?? 587),
    enableSsl: values.enableSsl !== false,
    username: text("username"),
    fromAddress: text("fromAddress"),
    fromName: text("fromName"),
    timeoutSeconds: Number(values.timeoutSeconds ?? 10),
  };
}
export type ChannelDraft = ReturnType<typeof channelDraft>;
export const rules = {
  email: /^[^\s@]+@[^\s@]+\.[^\s@]+$/,
  port: { min: 1, max: 65535 },
  timeout: { min: 2, max: 60 },
};
export function channelUpdate(code: string, draft: ChannelDraft): DesktopNotificationChannelUpdate {
  const name = draft.name.trim();
  const { isEnabled, version, port, enableSsl, timeoutSeconds } = draft;
  if (!name || name.length > 100) throw new Error("请填写不超过 100 字的渠道名称");
  const secretReference = draft.secretReference || null;
  if (secretReference && senderSecretReferenceView(secretReference).kind === "invalid")
    throw new Error("请选择有效的密钥库引用");
  const host = draft.host.trim(),
    fromAddress = draft.fromAddress.trim(),
    username = draft.username.trim(),
    fromName = draft.fromName.trim();
  if (code === "email") {
    if (isEnabled && (!host || !fromAddress))
      throw new Error("启用邮件前请填写 SMTP 主机和发件地址");
    if (fromAddress && !rules.email.test(fromAddress)) throw new Error("发件地址格式无效");
    if (!Number.isInteger(port) || port < rules.port.min || port > rules.port.max)
      throw new Error("SMTP 端口应为 1 至 65535 的整数");
    if ([host, fromAddress, username, fromName].some((value) => value.length > 500))
      throw new Error("邮件设置每项最多 500 字");
  } else if (code === "telegram") {
    if (
      !Number.isInteger(timeoutSeconds) ||
      timeoutSeconds < rules.timeout.min ||
      timeoutSeconds > rules.timeout.max
    )
      throw new Error("超时应为 2 至 60 秒的整数");
  } else throw new Error("不支持的渠道");
  if (isEnabled && (code === "telegram" || username) && !secretReference)
    throw new Error("请为此渠道选择密钥库引用");
  const settings =
    code === "email"
      ? {
          host: host || undefined,
          port,
          enableSsl,
          username: username || undefined,
          fromAddress: fromAddress || undefined,
          fromName: fromName || undefined,
        }
      : { timeoutSeconds };
  return { name, isEnabled, secretReference, version, settingsJson: JSON.stringify(settings) };
}
export function testTarget(code: string, target: string) {
  const value = target.trim();
  if (code === "email" && (!rules.email.test(value) || value.length > 320))
    return "请填写有效的收件邮箱";
  if (code === "telegram" && (!value || value.length > 64))
    return "请填写不超过 64 字的 Telegram 会话标识";
  return "";
}
