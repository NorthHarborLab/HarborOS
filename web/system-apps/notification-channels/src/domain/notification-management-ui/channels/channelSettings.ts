import type {
  DesktopNotificationChannel as Channel,
  DesktopNotificationChannelUpdate,
  DesktopNotificationAdminAccess,
  DesktopNotificationChannelEditableField,
} from "@mistyberry/desktop-sdk";
import { senderSecretReferenceView } from "./senderSecretReference";

export type ChannelKind = "email" | "telegram" | "webhook";
export function channelKind(row: Pick<Channel, "id" | "adapterCode"> | string): ChannelKind | "" {
  const value = typeof row === "string" ? row : (row.adapterCode ?? row.id);
  if (value === "email" || value === "smtp") return "email";
  if (value === "telegram") return "telegram";
  if (value === "webhook") return "webhook";
  return "";
}
type ConfigurableChannel = Channel &
  Required<Pick<Channel, "name" | "isEnabled" | "version" | "settingsJson" | "secretReference">>;
export function canConfigure(row: Channel): row is ConfigurableChannel {
  return (
    channelKind(row) !== "" &&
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
    endpointOrTarget: text("endpointOrTarget"),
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
  const kind = channelKind(code);
  const host = draft.host.trim(),
    fromAddress = draft.fromAddress.trim(),
    username = draft.username.trim(),
    fromName = draft.fromName.trim(),
    endpointOrTarget = draft.endpointOrTarget.trim();
  if (kind === "email") {
    if (isEnabled && (!host || !fromAddress))
      throw new Error("启用邮件前请填写 SMTP 主机和发件地址");
    if (fromAddress && !rules.email.test(fromAddress)) throw new Error("发件地址格式无效");
    if (!Number.isInteger(port) || port < rules.port.min || port > rules.port.max)
      throw new Error("SMTP 端口应为 1 至 65535 的整数");
    if ([host, fromAddress, username, fromName].some((value) => value.length > 500))
      throw new Error("邮件设置每项最多 500 字");
  } else if (kind === "telegram") {
    if (
      !Number.isInteger(timeoutSeconds) ||
      timeoutSeconds < rules.timeout.min ||
      timeoutSeconds > rules.timeout.max
    )
      throw new Error("超时应为 2 至 60 秒的整数");
  } else if (kind === "webhook") {
    if (isEnabled && !endpointOrTarget) throw new Error("启用 Webhook 前请填写回调地址");
    if (endpointOrTarget && !/^https?:\/\/\S+$/i.test(endpointOrTarget))
      throw new Error("Webhook 地址必须以 http:// 或 https:// 开头");
  } else throw new Error("不支持的渠道");
  if (isEnabled && (kind === "telegram" || (kind === "email" && username)) && !secretReference)
    throw new Error("请为此渠道选择密钥库引用");
  const settings =
    kind === "email"
      ? {
          host: host || undefined,
          port,
          enableSsl,
          username: username || undefined,
          fromAddress: fromAddress || undefined,
          fromName: fromName || undefined,
        }
      : kind === "webhook"
        ? { kind: "webhook", endpointOrTarget, minSeverity: "info" }
        : { timeoutSeconds };
  return { name, isEnabled, secretReference, version, settingsJson: JSON.stringify(settings) };
}
export function testTarget(code: string, target: string) {
  const kind = channelKind(code);
  const value = target.trim();
  if (kind === "email" && (!rules.email.test(value) || value.length > 320))
    return "请填写有效的收件邮箱";
  if (kind === "telegram" && (!value || value.length > 64))
    return "请填写不超过 64 字的 Telegram 会话标识";
  if (kind === "webhook" && (!value || !/^https?:\/\/\S+$/i.test(value)))
    return "请填写有效的 http:// 或 https:// 目标地址";
  return "";
}
