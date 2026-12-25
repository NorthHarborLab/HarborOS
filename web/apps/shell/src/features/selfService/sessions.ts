import type { DesktopSelfSession } from "@desktop/contracts";

export const currentSessionLimit = 10;
export const sessionsPath = "/api/auth/sessions";
export interface Session {
  id: string;
  userAgent: string;
  clientIp: string;
  createdAtMs: number;
  expiresAtMs: number;
  sudoUntilMs: number | null;
  isCurrent: boolean;
}

export function sessionRow(row: Session) {
  return {
    id: row.id,
    userAgent: row.userAgent,
    sourceIp: row.clientIp,
    createdAt: new Date(row.createdAtMs).toISOString(),
    expiresAt: new Date(row.expiresAtMs).toISOString(),
    step: "authenticated" as const,
    current: row.isCurrent,
  } satisfies DesktopSelfSession;
}
