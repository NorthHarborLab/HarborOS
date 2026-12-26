import type {
  DesktopSelfService,
  DesktopPersonalNotificationPolicyItem as Policy,
} from "@desktop/contracts";
import { requestBlob } from "../auth/api";
import { kernelClient, pageOf, unsupported } from "../identityAdministration/kernel";
import { currentSessionLimit, sessionsPath, sessionRow, type Session } from "./sessions";

interface Profile {
  account: { id: string; username: string };
  displayName: string;
  email: string | null;
  phone: string | null;
  birthday: string | null;
  notificationPolicyJson: string | null;
  hasAvatar: boolean;
  telegramBound?: boolean;
  telegramUsername?: string | null;
  telegramDisplayName?: string | null;
  telegramBoundAtMs?: number | null;
}
interface Me {
  id: string;
  username: string;
  linuxUid: number | null;
  linuxGid?: number | null;
  homeDirectory?: string | null;
  loginShell?: string | null;
  linuxGroups?: string[];
  hostAgentConnected?: boolean;
  maxSessions?: number;
  isAdmin: boolean;
  allowSudo: boolean;
  sudoActive: boolean;
  sudoExpiresAtMs: number | null;
  totpEnabled: boolean;
}
const levels = ["info", "warning", "critical"] as const;
function policyObject(text: string | null): Record<string, unknown> {
  if (!text) return {};
  try {
    const value: unknown = JSON.parse(text);
    if (value && typeof value === "object" && !Array.isArray(value))
      return value as Record<string, unknown>;
  } catch {
    // A malformed saved policy must not prevent opening the profile.
  }
  return {};
}
function policies(text: string | null): Policy[] {
  const policy = policyObject(text);
  if (Array.isArray(policy.items)) {
    return policy.items.filter(
      (item): item is Policy =>
        item &&
        levels.includes(item.level) &&
        typeof item.inboxEnabled === "boolean" &&
        typeof item.emailEnabled === "boolean" &&
        typeof item.telegramEnabled === "boolean",
    );
  }
  return levels.flatMap((level) =>
    typeof policy[level] === "boolean"
      ? [{ level, inboxEnabled: policy[level], emailEnabled: false, telegramEnabled: false }]
      : [],
  );
}

function base64(bytes: Uint8Array) {
  let binary = "";
  for (let i = 0; i < bytes.length; i += 8192)
    binary += String.fromCharCode(...bytes.subarray(i, i + 8192));
  return btoa(binary);
}

export function createSelfServiceBridge(options: {
  signal: AbortSignal;
  active: () => boolean;
  onChanged: () => Promise<void>;
  onSignedOut: () => Promise<void>;
}): DesktopSelfService {
  const { ensure, send, write } = kernelClient(options);
  const profile = () => send<Profile>("/api/auth/profile");
  const save = ({ displayName, email, phone, birthday, notificationPolicyJson }: Profile) =>
    send<void>("/api/auth/profile", "PUT", {
      displayName,
      email,
      phone,
      birthday,
      notificationPolicyJson,
    });
  let currentSession: string | undefined;
  return {
    startTelegramBinding: () =>
      write(() =>
        send<{
          botUsername: string;
          botDisplayName: string;
          bindingCode: string;
          startCommand: string;
          deepLinkUrl: string;
          expiresAt: string;
        }>("/api/auth/telegram-binding/start", "POST"),
      ),
    verifyTelegramBinding: () =>
      write(() =>
        send<{
          bound: boolean;
          telegramUsername: string | null;
          telegramDisplayName: string | null;
          telegramBoundAt: string | null;
        }>("/api/auth/telegram-binding/verify", "POST"),
      ),
    unbindTelegram: () => write(() => send<void>("/api/auth/telegram-binding", "DELETE")),
    async notificationPolicy() {
      return policies((await profile()).notificationPolicyJson);
    },
    updateNotificationPolicy: (items) =>
      write(async () => {
        const row = await profile();
        const policy = policyObject(row.notificationPolicyJson);
        for (const item of items) {
          if (typeof policy[item.level] === "boolean") policy[item.level] = item.inboxEnabled;
        }
        await save({ ...row, notificationPolicyJson: JSON.stringify({ ...policy, items }) });
        return items;
      }),
    async state() {
      const [row, me] = await Promise.all([profile(), send<Me>("/api/auth/me")]);
      return {
        id: me.id,
        username: me.username,
        displayName: row.displayName,
        email: row.email,
        phoneNumber: row.phone,
        birthday: row.birthday,
        hasAvatar: row.hasAvatar,
        telegramBound: Boolean(row.telegramBound),
        telegramUsername: row.telegramUsername ?? null,
        telegramDisplayName: row.telegramDisplayName ?? null,
        telegramBoundAt:
          row.telegramBoundAtMs == null ? null : new Date(row.telegramBoundAtMs).toISOString(),
        mfaEnabled: me.totpEnabled,
        mfaRequired: false,
        mfaEmergencyDisabled: false,
        currentSessionLimit: me.maxSessions ?? currentSessionLimit,
        passwordPolicy: { minLength: 8, maxLength: 128 },
        linuxUid: me.linuxUid ?? undefined,
        linuxGid: me.linuxGid ?? undefined,
        homeDirectory: me.homeDirectory || undefined,
        loginShell: me.loginShell || undefined,
        linuxGroups: me.linuxGroups ?? [],
        isSuperAdmin: me.isAdmin,
        allowSudo: me.allowSudo,
        sudoElevated: me.sudoActive,
        sudoElevatedUntil:
          me.sudoExpiresAtMs == null ? null : new Date(me.sudoExpiresAtMs).toISOString(),
      };
    },
    updateProfile: (displayName, details = {}) =>
      write(async () => {
        const row = await profile();
        const { email = row.email, phoneNumber = row.phone, birthday = row.birthday } = details;
        await save({ ...row, displayName, email, phone: phoneNumber, birthday });
      }),
    async avatar() {
      ensure();
      try {
        const blob = await requestBlob(
          "/api/auth/avatar",
          { method: "GET", signal: options.signal },
          "image/png,image/jpeg",
        );
        const bytes = new Uint8Array(await blob.arrayBuffer());
        ensure();
        if (blob.type !== "image/jpeg" && blob.type !== "image/png")
          throw new Error("invalid_avatar");
        return { bytes, contentType: blob.type };
      } catch (error) {
        ensure();
        if (error instanceof Error && Reflect.get(error, "status") === 404) return null;
        throw error;
      }
    },
    updateAvatar: (bytes, mime) =>
      write(() => send<void>("/api/auth/avatar", "PUT", { mime, contentBase64: base64(bytes) })),
    removeAvatar: () => write(() => send<void>("/api/auth/avatar", "DELETE")),
    changePassword: (currentPassword, newPassword) =>
      write(() => send<void>("/api/auth/password", "POST", { currentPassword, newPassword })),
    beginMfa: () =>
      write(async () => {
        const { secretBase32, otpauthUri } = await send<{
          secretBase32: string;
          otpauthUri: string;
        }>("/api/auth/totp/setup", "POST");
        return {
          secret: secretBase32,
          otpAuthUri: otpauthUri,
          expiresAt: new Date(Date.now() + 600000).toISOString(),
        };
      }),
    confirmMfa: (code) =>
      write(async () => {
        await send<Me>("/api/auth/totp/enable", "POST", { code });
      }),
    disableMfa: (password) =>
      write(async () => {
        await send<Me>("/api/auth/totp/disable", "POST", { password });
      }),
    restoreMfa: unsupported,
    async sessions(query) {
      const rows = await send<Session[]>(sessionsPath);
      currentSession = rows.find((row) => row.isCurrent)?.id;
      return pageOf(rows.map(sessionRow), query);
    },
    async revokeSession(id) {
      const remove = () => send<void>(sessionsPath + "/" + encodeURIComponent(id), "DELETE");
      if (id === currentSession) {
        await remove();
        await options.onSignedOut();
      } else await write(remove);
    },
    async devices() {
      ensure();
      return { items: [], total: 0 };
    },
    revokeDevice: unsupported,
  };
}
