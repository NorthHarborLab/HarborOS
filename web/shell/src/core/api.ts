import type { HarborFileHandlerDefinition, HarborWidgetDefinition } from "@harbor/app-sdk";
import { harborEnv } from "@harbor/app-sdk/svelte";

export interface DesktopConfigDto {
  readonly osName: string;
  readonly version: string;
  readonly shellOrigin: string;
  readonly packageOrigin: string;
  readonly devPreviewOrigin: string;
  readonly isHttps: boolean;
}

export interface BootstrapStatusDto {
  readonly initialized: boolean;
}

export interface AuthMeDto {
  readonly id: string;
  readonly username: string;
  readonly displayName: string;
  readonly linuxUid: number | null;
  readonly isAdmin: boolean;
  readonly allowSudo: boolean;
  readonly sudoActive: boolean;
  readonly sudoExpiresAtMs: number | null;
  readonly totpEnabled: boolean;
  readonly preferredLocale: string;
  readonly timeZoneId: string;
  readonly allowedAppIds: readonly string[];
}

export interface DesktopCatalogItemDto {
  readonly id: string;
  readonly kind: "builtin" | "system" | "package";
  readonly category: "utilities" | "security" | "ai" | "storage" | "host" | "apps";
  readonly name: string;
  readonly description: string;
  readonly icon: string;
  readonly defaultSize: { readonly width: number; readonly height: number };
  readonly minSize: { readonly width: number; readonly height: number };
  readonly entryUrl: string | null;
  readonly alwaysAllowed: boolean;
  readonly widgets?: readonly HarborWidgetDefinition[];
  readonly fileHandlers?: readonly HarborFileHandlerDefinition[];
  readonly showOnDesktopByDefault?: boolean;
}

export interface DesktopStorageEntryDto {
  readonly appId: string;
  readonly key: string;
  readonly valueJson: string;
  readonly revision: number;
  readonly updatedAtMs: number;
}

export interface AdminUserItemDto {
  readonly id: string;
  readonly username: string;
  readonly displayName: string;
  readonly linuxUid: number | null;
  readonly isAdmin: boolean;
  readonly allowSudo: boolean;
  readonly status: "active" | "disabled";
  readonly totpEnabled: boolean;
  readonly preferredLocale: string;
  readonly timeZoneId?: string;
  readonly activeSessions?: number;
  readonly grantedAppIds: readonly string[];
  readonly createdAtMs?: number;
}

export interface AssignableAppOptionDto {
  readonly id: string;
  readonly name: string;
  readonly category: string;
  readonly icon: string;
}

export interface ProfileResponseDto {
  readonly account: AdminUserItemDto;
  readonly displayName: string;
  readonly email: string | null;
  readonly phone: string | null;
  readonly birthday: string | null;
  readonly notificationPolicyJson: string | null;
  readonly hasAvatar: boolean;
  readonly avatarMime: string | null;
  readonly updatedAtMs: number | null;
}

export interface SessionItemDto {
  readonly id: string;
  readonly userAgent: string;
  readonly clientIp: string;
  readonly createdAtMs: number;
  readonly expiresAtMs: number;
  readonly sudoUntilMs: number | null;
  readonly isCurrent: boolean;
}

export interface SystemStatusResponseDto {
  readonly coreDb: boolean;
  readonly secretsDb: boolean;
  readonly opsDb: boolean;
  readonly aiDb: boolean;
  readonly auditStore: boolean;
  readonly hostAgent: boolean;
  readonly packageSupervisor: boolean;
  readonly cronScheduler: boolean;
  readonly osDescription: string;
  readonly kernelVersion: string;
  readonly uptimeSeconds: number;
  readonly architecture: string;
}

export interface SystemSettingsDto {
  readonly sessionDurationHours: number;
  readonly sudoElevationTtlMinutes: number;
  readonly requireMfaForSudo: boolean;
  readonly loginFailureLimit: number;
  readonly loginLockMinutes: number;
  readonly passwordMinLength: number;
  readonly auditRetentionDays: number;
  readonly defaultLocale: string;
  readonly defaultTimeZoneId: string;
  readonly packageIdleTimeoutSeconds: number;
}

export class HarborApiError extends Error {
  readonly status: number;
  readonly code: string;

  constructor(status: number, code: string, message: string) {
    super(message);
    this.status = status;
    this.code = code;
  }
}

async function requestJson<T>(
  method: string,
  url: string,
  body?: unknown,
): Promise<T> {
  const headers: Record<string, string> = {
    "Accept-Language": harborEnv.locale,
  };
  if (body !== undefined) {
    headers["Content-Type"] = "application/json";
  }

  const response = await fetch(url, {
    method,
    headers,
    credentials: "same-origin",
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });

  if (response.status === 204) {
    return undefined as T;
  }

  const text = await response.text();
  let parsed: unknown = null;
  if (text) {
    try {
      parsed = JSON.parse(text);
    } catch {
      parsed = null;
    }
  }

  if (!response.ok) {
    const errObj = parsed as { code?: string; message?: string } | null;
    throw new HarborApiError(
      response.status,
      errObj?.code ?? `http_${response.status}`,
      errObj?.message ?? `HTTP ${response.status}`,
    );
  }

  return parsed as T;
}

export const kernelApi = {
  getDesktopConfig: () => requestJson<DesktopConfigDto>("GET", "/desktop-config.json"),
  getBootstrapStatus: () => requestJson<BootstrapStatusDto>("GET", "/api/auth/bootstrap-status"),
  bootstrapAdmin: (input: {
    username: string;
    displayName: string;
    password: string;
    preferredLocale: string;
    timeZoneId: string;
  }) => requestJson<AuthMeDto>("POST", "/api/auth/bootstrap", input),
  login: (input: { username: string; password: string; totpCode?: string }) =>
    requestJson<AuthMeDto>("POST", "/api/auth/login", input),
  logout: () => requestJson<void>("POST", "/api/auth/logout"),
  getMe: () => requestJson<AuthMeDto>("GET", "/api/auth/me"),
  updatePreferences: (input: {
    displayName: string;
    preferredLocale: string;
    timeZoneId: string;
  }) => requestJson<AuthMeDto>("PUT", "/api/auth/preferences", input),
  changePassword: (input: { currentPassword: string; newPassword: string }) =>
    requestJson<void>("POST", "/api/auth/password", input),
  elevateSudo: (input: { password: string; totpCode?: string }) =>
    requestJson<AuthMeDto>("POST", "/api/auth/sudo", input),
  revokeSudo: () => requestJson<void>("DELETE", "/api/auth/sudo"),
  setupTotp: () =>
    requestJson<{ secretBase32: string; otpauthUri: string }>("POST", "/api/auth/totp/setup"),
  enableTotp: (code: string) =>
    requestJson<AuthMeDto>("POST", "/api/auth/totp/enable", { code }),
  disableTotp: (password: string) =>
    requestJson<AuthMeDto>("POST", "/api/auth/totp/disable", { password }),

  getProfile: () => requestJson<ProfileResponseDto>("GET", "/api/auth/profile"),
  updateProfile: (input: {
    displayName: string;
    email: string | null;
    phone: string | null;
    birthday: string | null;
    notificationPolicyJson: string | null;
  }) => requestJson<void>("PUT", "/api/auth/profile", input),
  uploadAvatar: (mime: "image/png" | "image/jpeg", contentBase64: string) =>
    requestJson<void>("PUT", "/api/auth/avatar", { mime, contentBase64 }),
  deleteAvatar: () => requestJson<void>("DELETE", "/api/auth/avatar"),
  listSessions: () => requestJson<SessionItemDto[]>("GET", "/api/auth/sessions"),
  revokeSession: (sessionId: string) =>
    requestJson<void>("DELETE", `/api/auth/sessions/${encodeURIComponent(sessionId)}`),

  getSystemStatus: () => requestJson<SystemStatusResponseDto>("GET", "/api/system/status"),
  getSystemSettings: () => requestJson<SystemSettingsDto>("GET", "/api/system/settings"),
  updateSystemSettings: (input: SystemSettingsDto) =>
    requestJson<SystemSettingsDto>("PUT", "/api/system/settings", input),

  getCatalog: () =>
    requestJson<{ items: DesktopCatalogItemDto[] }>(
      "GET",
      `/api/desktop/catalog?locale=${encodeURIComponent(harborEnv.locale)}`,
    ),
  getStorage: () =>
    requestJson<{ entries: DesktopStorageEntryDto[] }>("GET", "/api/desktop/storage"),
  mutateStorage: (
    mutations: ReadonlyArray<{ appId: string; key: string; valueJson: string | null }>,
  ) =>
    requestJson<{ applied: number; updatedAtMs: number }>("POST", "/api/desktop/storage/mutate", {
      mutations,
    }),

  listUsers: () =>
    requestJson<{ users: AdminUserItemDto[]; assignableApps: AssignableAppOptionDto[] }>(
      "GET",
      `/api/system/users?locale=${encodeURIComponent(harborEnv.locale)}`,
    ),
  createUser: (input: {
    username: string;
    displayName: string;
    password: string;
    linuxUid: number | null;
    isAdmin: boolean;
    allowSudo: boolean;
    grantedAppIds: string[];
  }) => requestJson<AdminUserItemDto>("POST", "/api/system/users", input),
  updateUser: (
    id: string,
    input: {
      displayName: string;
      linuxUid: number | null;
      isAdmin: boolean;
      allowSudo: boolean;
      status: "active" | "disabled";
      grantedAppIds: string[];
    },
  ) => requestJson<AdminUserItemDto>("PUT", `/api/system/users/${encodeURIComponent(id)}`, input),
  resetUserPassword: (id: string, newPassword: string) =>
    requestJson<void>("POST", `/api/system/users/${encodeURIComponent(id)}/reset-password`, {
      newPassword,
    }),
};
