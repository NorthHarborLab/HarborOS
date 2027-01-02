import { createSnowflakeId } from "@desktop/core";
import type {
  AccessResponse,
  AuthCapabilities,
  AuthResult,
  CibaChallenge,
  CibaPollResult,
  CurrentUser,
  MfaSetup,
  PasskeyLoginOptions,
} from "./types";

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    public readonly code: string,
    message: string,
  ) {
    super(message);
    this.name = "ApiError";
  }
}

const COOKIE_SENTINEL = "cookie-session";
const activeControllers = new Set<AbortController>();
let sessionGeneration = 0;
let activeToken: string | null = null;
const desktopRequestOrigins = new WeakMap<AbortSignal, string>();
const desktopOperations = new Map<string, { instanceId: string; expiresAt: number }>();

/** Associates module requests with their live window without sharing mutable request context. */
export function registerDesktopRequestOrigin(signal: AbortSignal, instanceId: string): () => void {
  desktopRequestOrigins.set(signal, instanceId);
  return () => desktopRequestOrigins.delete(signal);
}

export function desktopOperationSource(operationId: string | undefined): string | undefined {
  if (!operationId) return undefined;
  const entry = desktopOperations.get(operationId);
  if (entry && entry.expiresAt > Date.now()) return entry.instanceId;
  desktopOperations.delete(operationId);
  return undefined;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function parseMistyBerryMe(value: unknown, profile?: Record<string, unknown>): CurrentUser {
  if (!isRecord(value)) throw new Error("用户响应格式错误");
  const id = String(value.id ?? "");
  const username = String(value.username ?? "");
  if (!id || !username) throw new Error("用户响应缺少标识");
  const sudoActive = Boolean(value.sudoActive);
  const sudoExpiresAtMs = typeof value.sudoExpiresAtMs === "number" ? value.sudoExpiresAtMs : null;
  const expiresAt = new Date(Date.now() + 7 * 24 * 3600 * 1000).toISOString();
  const email =
    profile && (typeof profile.email === "string" || profile.email === null)
      ? (profile.email as string | null)
      : null;
  const hasAvatar = profile && typeof profile.hasAvatar === "boolean" ? profile.hasAvatar : false;
  return {
    id,
    username,
    displayName: String(value.displayName ?? username),
    email,
    hasAvatar,
    mfaEnabled: Boolean(value.totpEnabled),
    mfaRequired: false,
    mfaEmergencyDisabled: false,
    step: "authenticated",
    sessionId: `sess-${id}`,
    expiresAt,
    ...(typeof value.linuxUid === "number" && Number.isSafeInteger(value.linuxUid)
      ? { linuxUid: value.linuxUid }
      : {}),
    ...(typeof value.linuxGid === "number" && Number.isSafeInteger(value.linuxGid)
      ? { linuxGid: value.linuxGid }
      : {}),
    ...(typeof value.homeDirectory === "string" && value.homeDirectory
      ? { homeDirectory: value.homeDirectory }
      : {}),
    ...(typeof value.loginShell === "string" && value.loginShell
      ? { loginShell: value.loginShell }
      : {}),
    ...(Array.isArray(value.linuxGroups)
      ? { linuxGroups: value.linuxGroups.filter((g): g is string => typeof g === "string") }
      : {}),
    isSuperAdmin: Boolean(value.isAdmin),
    allowSudo: Boolean(value.allowSudo),
    sudoElevated: sudoActive,
    sudoElevatedUntil: sudoExpiresAtMs ? new Date(sudoExpiresAtMs).toISOString() : null,
    hostAgentConnected:
      typeof value.hostAgentConnected === "boolean" ? value.hostAgentConnected : true,
    ...(typeof value.preferredLocale === "string" && value.preferredLocale
      ? { preferredLocale: value.preferredLocale }
      : {}),
  };
}

function synthesizeAccess(
  me: CurrentUser,
  allowedAppIds: readonly string[],
  catalogPayload: unknown,
): AccessResponse {
  const isAdmin = Boolean(me.isSuperAdmin);
  const permSet = new Set<string>([
    "notification.inbox/read",
    "notification.inbox/mark-read",
    "identity.security/read",
  ]);
  if (isAdmin) permSet.add("identity.security/edit");
  const granted = (...ids: string[]) => isAdmin || ids.some((id) => allowedAppIds.includes(id));
  // Quick Settings is available to every signed-in desktop session.
  for (const resource of ["host.audio", "host.wifi"]) {
    permSet.add(resource + "/read");
    permSet.add(resource + "/manage");
  }
  if (granted("secret-management", "secret-vault")) permSet.add("secret.vault/manage-device");
  if (granted("ai-invocations", "ai-settings", "ai-playground", "task-management"))
    permSet.add("ai.job/read");
  if (granted("system-audit")) {
    permSet.add("audit.event/export");
    permSet.add("audit.system/export");
  }
  if (isAdmin) {
    permSet.add("desktop.package/read");
    permSet.add("desktop.package/manage");
  } else if (
    allowedAppIds.includes("app-store") ||
    allowedAppIds.includes("builtin-package-manager")
  ) {
    permSet.add("desktop.package/read");
    if (me.allowSudo) permSet.add("desktop.package/manage");
  }
  if (isRecord(catalogPayload)) {
    const list = Array.isArray(catalogPayload.apps)
      ? catalogPayload.apps
      : Array.isArray(catalogPayload.items)
        ? catalogPayload.items
        : [];
    for (const raw of list) {
      if (!isRecord(raw)) continue;
      for (const field of ["permissions", "optionalPermissions"] as const) {
        const arr = raw[field];
        if (!Array.isArray(arr)) continue;
        for (const entry of arr) {
          if (typeof entry === "string" && entry.includes("/")) {
            permSet.add(entry);
          }
        }
      }
    }
  }
  const byResource = new Map<string, Set<string>>();
  for (const code of permSet) {
    const idx = code.indexOf("/");
    if (idx <= 0) continue;
    const resource = code.slice(0, idx);
    const action = code.slice(idx + 1);
    let set = byResource.get(resource);
    if (!set) {
      set = new Set();
      byResource.set(resource, set);
    }
    set.add(action);
  }
  return {
    isHighestAdministrator: isAdmin,
    permissions: [...byResource.entries()].map(([resource, actions]) => ({
      resource,
      actions: [...actions],
    })),
  };
}

export const desktopSession = {
  get: (): string | null => activeToken,
  set(value: string | null): void {
    const next = value ? COOKIE_SENTINEL : null;
    if (activeToken === next) return;
    sessionGeneration += 1;
    desktopOperations.clear();
    for (const controller of activeControllers) controller.abort();
    activeControllers.clear();
    activeToken = next;
  },
  invalidate(emitExpired = false): void {
    sessionGeneration += 1;
    desktopOperations.clear();
    for (const controller of activeControllers) controller.abort();
    activeControllers.clear();
    activeToken = null;
    if (emitExpired) window.dispatchEvent(new Event("desktop:session-expired"));
  },
};

const authIgnore401Paths = new Set([
  "/api/auth/login",
  "/api/auth/bootstrap",
  "/api/auth/me",
  "/api/auth/sudo",
]);

async function sessionRequest<T>(
  path: string,
  options: RequestInit = {},
  accept: string,
  parseSuccess: (response: Response) => Promise<T>,
): Promise<T> {
  const generation = sessionGeneration;
  const controller = new AbortController();
  activeControllers.add(controller);
  const abort = (): void => controller.abort();
  options.signal?.addEventListener("abort", abort, { once: true });
  if (options.signal?.aborted) controller.abort();
  const headers = new Headers(options.headers);
  headers.set("Accept", accept);
  headers.set("X-MistyBerry-Shell", "1");
  if (typeof options.body === "string" && options.body && !headers.has("Content-Type"))
    headers.set("Content-Type", "application/json");
  const sourceInstanceId = options.signal ? desktopRequestOrigins.get(options.signal) : undefined;
  if (
    sourceInstanceId &&
    !["GET", "HEAD", "OPTIONS"].includes((options.method ?? "GET").toUpperCase())
  ) {
    const operationId = createSnowflakeId();
    headers.set("X-Desktop-Operation-Id", operationId);
    desktopOperations.set(operationId, {
      instanceId: sourceInstanceId,
      expiresAt: Date.now() + 600_000,
    });
    if (desktopOperations.size > 1_024)
      desktopOperations.delete(desktopOperations.keys().next().value!);
  }
  try {
    const response = await fetch(path, {
      ...options,
      cache: "no-store",
      credentials: "same-origin",
      headers,
      signal: controller.signal,
    });
    if (generation !== sessionGeneration) throw new DOMException("会话已更新", "AbortError");
    if (!response.ok) {
      const text = await response.text();
      let payload: unknown;
      try {
        payload = text ? (JSON.parse(text) as unknown) : undefined;
      } catch {
        payload = undefined;
      }
      if (generation !== sessionGeneration) throw new DOMException("会话已更新", "AbortError");
      const error = isRecord(payload) ? payload : {};
      const code = typeof error.code === "string" ? error.code : "request_failed";
      const message =
        typeof error.message === "string" ? error.message : `请求未成功 (HTTP ${response.status})`;
      if (
        response.status === 401 &&
        !authIgnore401Paths.has(path) &&
        code !== "auth_invalid_credentials" &&
        code !== "mfa_totp_required" &&
        code !== "mfa_totp_invalid"
      )
        desktopSession.invalidate(true);
      throw new ApiError(response.status, code, message);
    }
    const result = await parseSuccess(response);
    if (generation !== sessionGeneration) throw new DOMException("会话已更新", "AbortError");
    return result;
  } finally {
    options.signal?.removeEventListener("abort", abort);
    activeControllers.delete(controller);
  }
}

async function rawRequest(
  path: string,
  options: RequestInit = {},
  parseSuccess?: (text: string) => unknown,
): Promise<unknown> {
  return sessionRequest(path, options, "application/json", async (response) => {
    if (response.status === 204) return undefined;
    const text = await response.text();
    if (!text) return undefined;
    return parseSuccess ? parseSuccess(text) : (JSON.parse(text) as unknown);
  });
}

export const authApi = {
  async capabilities(): Promise<AuthCapabilities> {
    return {
      webPasswordlessEnabled: false,
      cibaLoginEnabled: false,
      passkeyLoginEnabled: false,
      passwordLoginEnabled: true,
      requirePasswordlessForAdmins: false,
      cibaChallengeTtlSeconds: 120,
      stepUpApprovalEnabled: false,
      sshCaEnabled: false,
      keyStoreProvider: "Software",
      keyStoreHardwareBacked: false,
    };
  },
  async bootstrapStatus(): Promise<{ initialized: boolean }> {
    const res = await rawRequest("/api/auth/bootstrap-status");
    return { initialized: isRecord(res) && res.initialized === true };
  },
  async bootstrap(input: {
    username: string;
    displayName: string;
    password: string;
    preferredLocale?: string;
    timeZoneId?: string;
  }): Promise<AuthResult> {
    await rawRequest("/api/auth/bootstrap", {
      method: "POST",
      body: JSON.stringify({
        username: input.username,
        displayName: input.displayName,
        password: input.password,
        preferredLocale: input.preferredLocale ?? "zh-CN",
        timeZoneId: input.timeZoneId ?? "Asia/Shanghai",
      }),
    });
    return { accessToken: COOKIE_SENTINEL, expiresAt: null, step: "authenticated" };
  },
  async startCibaLogin(_identifier: string): Promise<CibaChallenge> {
    void _identifier;
    throw new ApiError(501, "not_supported", "MistyBerry 当前版本暂不支持 CIBA 设备确认登录");
  },
  async pollCibaLogin(_challengeId: string): Promise<CibaPollResult> {
    void _challengeId;
    throw new ApiError(501, "not_supported", "MistyBerry 当前版本暂不支持 CIBA 设备确认登录");
  },
  async beginPasskeyLogin(_identifier?: string): Promise<PasskeyLoginOptions> {
    void _identifier;
    throw new ApiError(501, "not_supported", "MistyBerry 当前版本暂不支持 Passkey 登录");
  },
  async completePasskeyLogin(_input: {
    authenticatorDataBase64Url: string;
    challengeId: string;
    clientDataJsonBase64Url: string;
    credentialIdBase64Url: string;
    signatureBase64Url: string;
  }): Promise<AuthResult> {
    void _input;
    throw new ApiError(501, "not_supported", "MistyBerry 当前版本暂不支持 Passkey 登录");
  },
  async login(identifier: string, password: string, totpCode?: string): Promise<AuthResult> {
    await rawRequest("/api/auth/login", {
      method: "POST",
      body: JSON.stringify({
        username: identifier,
        password,
        ...(totpCode ? { totpCode } : {}),
      }),
    });
    return { accessToken: COOKIE_SENTINEL, expiresAt: null, step: "authenticated" };
  },
  async changePassword(currentPassword: string, newPassword: string): Promise<AuthResult> {
    await rawRequest("/api/auth/password", {
      method: "POST",
      body: JSON.stringify({ currentPassword, newPassword }),
    });
    return { accessToken: COOKIE_SENTINEL, expiresAt: null, step: "authenticated" };
  },
  async startMfa(): Promise<MfaSetup> {
    const res = (await rawRequest("/api/auth/totp/setup", { method: "POST" })) as Record<
      string,
      unknown
    >;
    return {
      secret: String(res.secretBase32 ?? ""),
      otpAuthUri: String(res.otpauthUri ?? ""),
      expiresAt: new Date(Date.now() + 600_000).toISOString(),
    };
  },
  async confirmMfa(code: string): Promise<AuthResult> {
    await rawRequest("/api/auth/totp/enable", {
      method: "POST",
      body: JSON.stringify({ code }),
    });
    return { accessToken: COOKIE_SENTINEL, expiresAt: null, step: "authenticated" };
  },
  async verifyMfa(code: string, _trustDevice: boolean): Promise<AuthResult> {
    void _trustDevice;
    throw new ApiError(400, "mfa_context_required", `请在登录页输入动态码 ${code}`);
  },
  async me(): Promise<CurrentUser> {
    const rawMe = await rawRequest("/api/auth/me");
    const rawProfile = await rawRequest("/api/auth/profile").catch(() => undefined);
    return parseMistyBerryMe(rawMe, isRecord(rawProfile) ? rawProfile : undefined);
  },
  async access(): Promise<AccessResponse> {
    const rawMe = await rawRequest("/api/auth/me");
    const locale =
      isRecord(rawMe) && typeof rawMe.preferredLocale === "string" ? rawMe.preferredLocale : "";
    const catalog = await rawRequest(
      locale === "zh-CN" || locale === "en-US"
        ? `/api/desktop/catalog?locale=${encodeURIComponent(locale)}`
        : "/api/desktop/catalog",
    );
    const allowedAppIds =
      isRecord(rawMe) && Array.isArray(rawMe.allowedAppIds)
        ? rawMe.allowedAppIds.filter((id): id is string => typeof id === "string")
        : [];
    return synthesizeAccess(parseMistyBerryMe(rawMe), allowedAppIds, catalog);
  },
  async logout(): Promise<void> {
    await rawRequest("/api/auth/logout", { method: "POST", body: "{}" });
  },
};

export async function request<T = unknown>(
  path: string,
  options: RequestInit = {},
  parseSuccess?: (text: string) => T,
): Promise<T> {
  return (await rawRequest(path, options, parseSuccess)) as T;
}

export async function requestBlob(
  path: string,
  options: RequestInit = {},
  accept = "text/csv",
): Promise<Blob> {
  return sessionRequest(path, { ...options, redirect: "error" }, accept, (response) =>
    response.blob(),
  );
}

export async function requestBinary(
  path: string,
  options: RequestInit = {},
  accept = "application/octet-stream",
  maxBytes = 64 * 1024 * 1024,
): Promise<{ bytes: ArrayBuffer; contentDisposition: string; contentType: string }> {
  return sessionRequest(path, { ...options, redirect: "error" }, accept, async (response) => {
    const length = response.headers.get("Content-Length");
    if (length !== null && (!/^[1-9]\d*$/u.test(length) || Number(length) > maxBytes))
      throw new ApiError(502, "invalid-binary-response", "下载响应大小无效");
    const reader = response.body?.getReader();
    if (!reader) throw new ApiError(502, "invalid-binary-response", "下载响应正文无效");
    const chunks: Uint8Array[] = [];
    let total = 0;
    while (true) {
      const { done, value } = await reader.read();
      if (done) break;
      total += value.byteLength;
      if (total > maxBytes) {
        await reader.cancel();
        throw new ApiError(413, "binary-response-too-large", "下载响应超过大小限制");
      }
      chunks.push(value);
    }
    if (total === 0 || (length !== null && total !== Number(length)))
      throw new ApiError(502, "invalid-binary-response", "下载响应长度不匹配");
    const bytes = new Uint8Array(total);
    let offset = 0;
    for (const chunk of chunks) {
      bytes.set(chunk, offset);
      offset += chunk.byteLength;
    }
    return {
      bytes: bytes.buffer,
      contentDisposition: response.headers.get("Content-Disposition") ?? "",
      contentType: response.headers.get("Content-Type") ?? "",
    };
  });
}

/** Stream a fixed business endpoint while retaining host session and cancellation checks. */
export async function requestStream<T>(
  path: string,
  options: RequestInit,
  consume: (stream: ReadableStream<Uint8Array>) => Promise<T>,
): Promise<T> {
  return sessionRequest(
    path,
    { ...options, redirect: "error" },
    "text/event-stream",
    async (response) => {
      if (
        !response.headers.get("Content-Type")?.toLowerCase().startsWith("text/event-stream") ||
        !response.body
      )
        throw new ApiError(502, "stream-response-invalid", "流式响应格式错误");
      return consume(response.body);
    },
  );
}
