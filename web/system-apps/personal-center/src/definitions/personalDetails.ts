import { formatDesktopDate } from "@harbor/desktop-sdk/ui/dateTime";
import type { DesktopSelfState, DesktopSudoStatus } from "@harbor/desktop-sdk";

export interface PersonalDetailsDraft {
  displayName: string;
  email: string;
  phoneNumber: string;
  birthday: string;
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

export function formatSudoRemainingSeconds(totalSeconds: number): string {
  const clamped = Math.max(0, Math.floor(totalSeconds));
  const minutes = Math.floor(clamped / 60);
  const seconds = clamped % 60;
  return `${String(minutes).padStart(2, "0")}:${String(seconds).padStart(2, "0")}`;
}

export const contactRules = {
  email: {
    max: 254,
    pattern: /^[^\s@]+@[^\s@]+\.[^\s@]+$/,
    message: "请输入有效的电子邮箱，最多 254 个字符",
  },
  phoneNumber: {
    max: 16,
    pattern: /^\+?[0-9]{7,15}$/,
    message: "手机号需为 7 至 15 位数字，可使用 + 国际区号",
  },
};
export function personalDetailsError(draft: PersonalDetailsDraft, today = businessToday()): string {
  if (!draft.displayName.trim() || draft.displayName.trim().length > 100)
    return "显示名称需要填写且最多 100 个字符";
  for (const key of ["email", "phoneNumber"] as const) {
    const value = draft[key].trim();
    const rule = contactRules[key];
    if (value && (value.length > rule.max || !rule.pattern.test(value))) return rule.message;
  }
  if (draft.birthday) {
    const instant = Date.parse(`${draft.birthday}T00:00:00Z`);
    if (
      !/^\d{4}-\d{2}-\d{2}$/.test(draft.birthday) ||
      !Number.isFinite(instant) ||
      new Date(instant).toISOString().slice(0, 10) !== draft.birthday
    )
      return "请选择有效的生日日期";
    if (draft.birthday > today) return "生日不能晚于今天";
  }
  return "";
}

export function formatTelegramAccount(
  state: Pick<DesktopSelfState, "telegramBound" | "telegramDisplayName" | "telegramUsername">,
) {
  const name = state.telegramDisplayName?.trim();
  const username = state.telegramUsername?.trim();
  if (username && name && name !== username) return `${name} (@${username})`;
  if (username) return `@${username}`;
  return name || (state.telegramBound ? "已绑定" : "未绑定");
}
