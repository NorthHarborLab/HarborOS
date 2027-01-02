import type { DesktopSudoStatus } from "@desktop/contracts";
import { request } from "../auth/api";

interface MistyBerryMeShape {
  allowSudo?: boolean;
  isAdmin?: boolean;
  sudoActive?: boolean;
  sudoExpiresAtMs?: number | null;
  totpEnabled?: boolean;
}

export function parseSudoStatus(
  value: unknown,
  requireMfa = false,
  hostAgentConnected = true,
): DesktopSudoStatus {
  const data = (value && typeof value === "object" ? value : {}) as MistyBerryMeShape;
  const elevated = Boolean(data.sudoActive);
  const untilMs = typeof data.sudoExpiresAtMs === "number" ? data.sudoExpiresAtMs : null;
  const remainingSeconds =
    elevated && untilMs ? Math.max(0, Math.floor((untilMs - Date.now()) / 1000)) : 0;
  return {
    allowSudo: Boolean(data.allowSudo),
    isSuperAdmin: Boolean(data.isAdmin),
    elevated,
    elevatedUntil: untilMs ? new Date(untilMs).toISOString() : null,
    remainingSeconds,
    requireMfa: Boolean(data.totpEnabled) || requireMfa,
    hostAgentConnected,
  };
}

export async function getSudoStatus(signal?: AbortSignal): Promise<DesktopSudoStatus> {
  const [me, status, settings] = await Promise.all([
    request<MistyBerryMeShape>("/api/auth/me", { method: "GET", signal }),
    request<{ hostAgent?: boolean }>("/api/system/status", { method: "GET", signal }).catch(() => ({
      hostAgent: true,
    })),
    request<{ requireMfaForSudo?: boolean }>("/api/system/settings", {
      method: "GET",
      signal,
    }).catch(() => ({ requireMfaForSudo: false })),
  ]);
  return parseSudoStatus(me, Boolean(settings.requireMfaForSudo), status.hostAgent !== false);
}

export async function elevateSudo(
  input: { password: string; mfaCode?: string },
  signal?: AbortSignal,
): Promise<DesktopSudoStatus> {
  const me = await request<MistyBerryMeShape>("/api/auth/sudo", {
    method: "POST",
    body: JSON.stringify({
      password: input.password,
      ...(input.mfaCode ? { totpCode: input.mfaCode } : {}),
    }),
    signal,
  });
  return parseSudoStatus(me, false, true);
}

export async function revokeSudo(signal?: AbortSignal): Promise<DesktopSudoStatus> {
  await request("/api/auth/sudo", {
    method: "DELETE",
    signal,
  });
  return getSudoStatus(signal);
}
