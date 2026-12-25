export interface DesktopSelfProfile {
  id: string;
  username: string;
  displayName: string;
  email?: string | null;
  hasAvatar: boolean;
  telegramBound?: boolean;
  telegramUsername?: string | null;
  telegramDisplayName?: string | null;
  telegramBoundAt?: string | null;
  phoneNumber?: string | null;
  birthday?: string | null;
}
export interface DesktopProfileDetails {
  email?: string | null;
  phoneNumber?: string | null;
  birthday?: string | null;
}
export interface DesktopSelfState extends DesktopSelfProfile {
  mfaEnabled: boolean;
  mfaRequired: boolean;
  mfaEmergencyDisabled: boolean;
  currentSessionLimit: number;
  passwordPolicy: { minLength: number; maxLength: number };
  linuxUid?: number;
  linuxGid?: number;
  homeDirectory?: string;
  loginShell?: string;
  linuxGroups?: string[];
  isSuperAdmin?: boolean;
  allowSudo?: boolean;
  sudoElevated?: boolean;
  sudoElevatedUntil?: string | null;
  hostAgentConnected?: boolean;
}
export interface DesktopSelfPageQuery {
  page: number;
  pageSize: number;
}
export interface DesktopSelfSession {
  id: string;
  createdAt: string;
  expiresAt: string;
  revokedAt?: string | null;
  step: string;
  sourceIp?: string | null;
  userAgent?: string | null;
  current: boolean;
}
export interface DesktopSelfDevice {
  id: string;
  name: string;
  createdAt: string;
  expiresAt: string;
  revokedAt?: string | null;
  userAgent?: string | null;
  current: boolean;
}
export interface DesktopSelfPage<T> {
  items: T[];
  total: number;
}
export interface DesktopMfaEnrollment {
  secret: string;
  otpAuthUri: string;
  expiresAt: string;
}
export type DesktopNotificationLevel = "info" | "warning" | "critical";
export interface DesktopPersonalNotificationPolicyItem {
  level: DesktopNotificationLevel;
  inboxEnabled: boolean;
  telegramEnabled: boolean;
  emailEnabled: boolean;
}
export interface DesktopTelegramBindingChallenge {
  botUsername: string;
  botDisplayName: string;
  bindingCode: string;
  startCommand: string;
  deepLinkUrl: string;
  expiresAt: string;
}
export interface DesktopTelegramBindingVerification {
  bound: boolean;
  telegramUsername: string | null;
  telegramDisplayName: string | null;
  telegramBoundAt: string | null;
}
export interface DesktopSelfService {
  startTelegramBinding(): Promise<DesktopTelegramBindingChallenge>;
  verifyTelegramBinding(): Promise<DesktopTelegramBindingVerification>;
  unbindTelegram(): Promise<void>;
  notificationPolicy(): Promise<DesktopPersonalNotificationPolicyItem[]>;
  updateNotificationPolicy(
    items: DesktopPersonalNotificationPolicyItem[],
  ): Promise<DesktopPersonalNotificationPolicyItem[]>;
  state(): Promise<DesktopSelfState>;
  updateProfile(displayName: string, details?: DesktopProfileDetails): Promise<void>;
  avatar(): Promise<{ bytes: Uint8Array; contentType: "image/jpeg" | "image/png" } | null>;
  updateAvatar(bytes: Uint8Array, contentType: "image/jpeg" | "image/png"): Promise<void>;
  removeAvatar(): Promise<void>;
  changePassword(currentPassword: string, newPassword: string): Promise<void>;
  beginMfa(
    currentPassword: string,
    code: string | undefined,
    purpose: "enable" | "replace",
  ): Promise<DesktopMfaEnrollment>;
  confirmMfa(code: string): Promise<void>;
  disableMfa(currentPassword: string, code: string): Promise<void>;
  restoreMfa(currentPassword: string, code: string): Promise<void>;
  sessions(query: DesktopSelfPageQuery): Promise<DesktopSelfPage<DesktopSelfSession>>;
  revokeSession(id: string): Promise<void>;
  devices(query: DesktopSelfPageQuery): Promise<DesktopSelfPage<DesktopSelfDevice>>;
  revokeDevice(id: string): Promise<void>;
}
export type DesktopSelfServiceMethod = `selfService.${keyof DesktopSelfService}`;
