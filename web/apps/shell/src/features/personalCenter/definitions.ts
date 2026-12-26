import { formatDesktopDate, formatDesktopDateTime } from "@desktop/ui/dateTime";
import type {
  DesktopEnumDictionaries,
  DesktopEnumDictionary,
  DesktopPersonalNotificationPolicyItem,
  DesktopSelfState,
  DesktopSudoStatus,
} from "@desktop/contracts";
import type { SupportedLocale } from "../settings/types";

export type ProfileSection = "profile" | "policy" | "security" | "sessions" | "devices";

export interface PersonalDetailsDraft {
  displayName: string;
  email: string;
  phoneNumber: string;
  birthday: string;
}

export interface AvatarCrop {
  rotation: number;
  zoom: number;
  x: number;
  y: number;
}

export interface TpmStatusSummary {
  available: boolean;
  devicePath: string;
  manufacturer?: string | null;
  firmwareVersion?: string | null;
  error?: string | null;
}

export const cropViewport = 288;

export const policyLevels = ["info", "warning", "critical"] as const;

export const policyChannels = [
  { key: "inboxEnabled", zhLabel: "桌面站内信", enLabel: "Desktop Inbox" },
  { key: "telegramEnabled", zhLabel: "Telegram", enLabel: "Telegram" },
  { key: "emailEnabled", zhLabel: "邮件", enLabel: "Email" },
] as const;

export function policyLevelLabel(
  level: (typeof policyLevels)[number],
  locale: SupportedLocale,
): string {
  const en = locale === "en-US";
  switch (level) {
    case "info":
      return en ? "Info" : "普通通知";
    case "warning":
      return en ? "Warning" : "重要警告";
    case "critical":
      return en ? "Critical" : "紧急告警";
  }
}

export function cropGeometry(width: number, height: number, crop: AvatarCrop) {
  if (width <= 0 || height <= 0) {
    throw new Error("图片尺寸无效");
  }
  const rotated = Math.abs(crop.rotation % 180) === 90;
  const horizontal = rotated ? height : width;
  const vertical = rotated ? width : height;
  const zoom = Math.min(4, Math.max(1, crop.zoom));
  const scale = Math.max(cropViewport / horizontal, cropViewport / vertical) * zoom;
  const maxX = Math.max(0, (horizontal * scale - cropViewport) / 2);
  const maxY = Math.max(0, (vertical * scale - cropViewport) / 2);
  return {
    scale,
    x: Math.min(maxX, Math.max(-maxX, crop.x)) || 0,
    y: Math.min(maxY, Math.max(-maxY, crop.y)) || 0,
  };
}

export function businessToday(): string {
  return formatDesktopDate(new Date());
}

export function hasLinuxHostIdentity(
  state: Pick<DesktopSelfState, "linuxUid"> | undefined,
): boolean {
  return Boolean(state && typeof state.linuxUid === "number" && state.linuxUid >= 0);
}

export function isLinuxRootUid(uid: number | undefined): boolean {
  return uid === 0;
}

export function formatLinuxUidGid(
  state: Pick<DesktopSelfState, "linuxUid" | "linuxGid"> | undefined,
): string {
  if (!state || typeof state.linuxUid !== "number" || state.linuxUid < 0) return "—";
  const gid =
    typeof state.linuxGid === "number" && state.linuxGid >= 0 ? state.linuxGid : state.linuxUid;
  return `${state.linuxUid} / ${gid}`;
}

export function formatSudoRemainingSeconds(totalSeconds: number): string {
  const clamped = Math.max(0, Math.floor(totalSeconds));
  const minutes = Math.floor(clamped / 60);
  const seconds = clamped % 60;
  return `${String(minutes).padStart(2, "0")}:${String(seconds).padStart(2, "0")}`;
}

export function resolveSudoViewState(
  state: Pick<
    DesktopSelfState,
    "allowSudo" | "isSuperAdmin" | "sudoElevated" | "sudoElevatedUntil"
  >,
  sudoStatus?: DesktopSudoStatus | null,
  nowMs = Date.now(),
): {
  allowSudo: boolean;
  isSuperAdmin: boolean;
  elevated: boolean;
  remainingLabel: string;
} {
  const isSuperAdmin = Boolean(sudoStatus?.isSuperAdmin ?? state.isSuperAdmin);
  const allowSudo = Boolean(sudoStatus?.allowSudo ?? state.allowSudo);
  const untilRaw = sudoStatus ? sudoStatus.elevatedUntil : state.sudoElevatedUntil;
  const rawElevated = Boolean(sudoStatus ? sudoStatus.elevated : state.sudoElevated);
  if (!rawElevated) {
    return { allowSudo, isSuperAdmin, elevated: false, remainingLabel: "" };
  }
  if (untilRaw) {
    const untilMs = Date.parse(untilRaw);
    if (Number.isFinite(untilMs)) {
      const remainingSeconds = Math.floor((untilMs - nowMs) / 1000);
      if (remainingSeconds <= 0) {
        return { allowSudo, isSuperAdmin, elevated: false, remainingLabel: "" };
      }
      return {
        allowSudo,
        isSuperAdmin,
        elevated: true,
        remainingLabel: formatSudoRemainingSeconds(remainingSeconds),
      };
    }
  }
  const fallbackSeconds = sudoStatus?.remainingSeconds ?? 0;
  return {
    allowSudo,
    isSuperAdmin,
    elevated: true,
    remainingLabel: fallbackSeconds > 0 ? formatSudoRemainingSeconds(fallbackSeconds) : "",
  };
}

export const contactRules = {
  email: {
    max: 254,
    pattern: /^[^\s@]+@[^\s@]+\.[^\s@]+$/,
  },
  phoneNumber: {
    max: 16,
    pattern: /^\+?[0-9]{7,15}$/,
  },
};

export function personalDetailsError(
  draft: PersonalDetailsDraft,
  locale: SupportedLocale = "zh-CN",
  today = businessToday(),
): string {
  const en = locale === "en-US";
  if (!draft.displayName.trim() || draft.displayName.trim().length > 100) {
    return en
      ? "Display name is required (max 100 characters)."
      : "显示名称需要填写且最多 100 个字符";
  }
  const email = draft.email.trim();
  if (email && (email.length > contactRules.email.max || !contactRules.email.pattern.test(email))) {
    return en
      ? "Enter a valid email address (max 254 characters)."
      : "请输入有效的电子邮箱，最多 254 个字符";
  }
  const phone = draft.phoneNumber.trim();
  if (
    phone &&
    (phone.length > contactRules.phoneNumber.max || !contactRules.phoneNumber.pattern.test(phone))
  ) {
    return en
      ? "Phone number must be 7-15 digits, optionally prefixed with +."
      : "手机号需为 7 至 15 位数字，可使用 + 国际区号";
  }
  if (draft.birthday) {
    const instant = Date.parse(`${draft.birthday}T00:00:00Z`);
    if (
      !/^\d{4}-\d{2}-\d{2}$/.test(draft.birthday) ||
      !Number.isFinite(instant) ||
      new Date(instant).toISOString().slice(0, 10) !== draft.birthday
    ) {
      return en ? "Please choose a valid birthday date." : "请选择有效的生日日期";
    }
    if (draft.birthday > today) {
      return en ? "Birthday cannot be in the future." : "生日不能晚于今天";
    }
  }
  return "";
}

export function formatTelegramAccount(
  state: Pick<DesktopSelfState, "telegramBound" | "telegramDisplayName" | "telegramUsername">,
  locale: SupportedLocale = "zh-CN",
): string {
  const name = state.telegramDisplayName?.trim();
  const username = state.telegramUsername?.trim();
  if (username && name && name !== username) return `${name} (@${username})`;
  if (username) return `@${username}`;
  if (name) return name;
  if (state.telegramBound) return locale === "en-US" ? "Bound" : "已绑定";
  return locale === "en-US" ? "Not bound" : "未绑定";
}

export function profileError(reason: unknown, locale: SupportedLocale = "zh-CN"): string {
  if (reason instanceof Error && reason.message) return reason.message;
  return locale === "en-US" ? "Operation failed. Please try again." : "操作失败，请重试";
}

export function policySnapshot(
  items: DesktopPersonalNotificationPolicyItem[] | undefined | null,
): DesktopPersonalNotificationPolicyItem[] {
  const source = Array.isArray(items) ? items : [];
  return policyLevels.map((level) => {
    const existing = source.find((row) => row && row.level === level);
    if (!existing) {
      return {
        level,
        inboxEnabled: true,
        telegramEnabled: false,
        emailEnabled: false,
      };
    }
    return {
      level,
      inboxEnabled: typeof existing.inboxEnabled === "boolean" ? existing.inboxEnabled : true,
      telegramEnabled:
        typeof existing.telegramEnabled === "boolean" ? existing.telegramEnabled : false,
      emailEnabled: typeof existing.emailEnabled === "boolean" ? existing.emailEnabled : false,
    };
  });
}

export function formatDateTimeCell({ cellValue }: { cellValue: unknown }): string {
  if (typeof cellValue !== "string" || !cellValue) return "—";
  const instant = new Date(cellValue);
  if (Number.isNaN(instant.getTime())) return cellValue;
  return formatDesktopDateTime(instant, { includeZoneLabel: false });
}

export function createSessionStateDictionaries(locale: SupportedLocale): DesktopEnumDictionaries {
  const en = locale === "en-US";
  const dict: DesktopEnumDictionary = {
    key: "enum.identity-session-state",
    name: en ? "Session State" : "会话状态",
    version: "1",
    items: [
      {
        value: "current",
        label: en ? "Current" : "当前会话",
        color: "success",
      },
      {
        value: "active",
        label: en ? "Active" : "有效",
        color: "primary",
      },
      {
        value: "revoked",
        label: en ? "Revoked" : "已撤销",
        color: "neutral",
      },
    ],
  };
  return {
    get: async (key) => {
      if (key === dict.key) return dict;
      throw new Error(`Unknown enum dictionary: ${key}`);
    },
  };
}
