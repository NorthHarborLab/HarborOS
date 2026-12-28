import { request } from "../auth/api";
import type {
  AuditChainVerificationResult,
  BackgroundDelegationDto,
  GovernanceOverviewResponse,
} from "./types";

export async function getGovernanceOverview(): Promise<GovernanceOverviewResponse> {
  return request<GovernanceOverviewResponse>("/api/governance/overview");
}

export async function decideConsent(
  consentId: string,
  approve: boolean,
  reason: string,
): Promise<void> {
  const action = approve ? "approve" : "reject";
  await request<unknown>(`/api/governance/consents/${encodeURIComponent(consentId)}/${action}`, {
    method: "POST",
    body: JSON.stringify({ reason }),
  });
}

export async function cancelConsent(consentId: string): Promise<void> {
  await request<void>(`/api/governance/consents/${encodeURIComponent(consentId)}/cancel`, {
    method: "POST",
  });
}

export async function resolveProxyConsent(
  consentId: string,
  proofDigest: string,
  executed: boolean,
): Promise<void> {
  await request<void>(
    `/api/governance/consents/${encodeURIComponent(consentId)}/proxy-resolution`,
    {
      method: "POST",
      body: JSON.stringify({ proofDigest, executed }),
    },
  );
}

export async function manualTakeoverConsent(
  consentId: string,
  resolutionState: "manual" | "executed" | "failed",
  reason: string,
): Promise<void> {
  await request<void>(
    `/api/governance/consents/${encodeURIComponent(consentId)}/manual-takeover`,
    {
      method: "POST",
      body: JSON.stringify({ resolutionState, reason }),
    },
  );
}

export async function cancelTimeLock(timeLockId: string): Promise<void> {
  await request<void>(`/api/governance/timelocks/${encodeURIComponent(timeLockId)}/cancel`, {
    method: "POST",
  });
}

export async function upsertBackgroundDelegation(
  appId: string,
  payload: { scopes: string[]; ttlDays: number; paused: boolean },
): Promise<BackgroundDelegationDto> {
  return request<BackgroundDelegationDto>(
    `/api/governance/delegations/${encodeURIComponent(appId)}`,
    {
      method: "PUT",
      body: JSON.stringify(payload),
    },
  );
}

export async function revokeBackgroundDelegation(appId: string): Promise<void> {
  await request<void>(`/api/governance/delegations/${encodeURIComponent(appId)}`, {
    method: "DELETE",
  });
}

export async function verifyAuditChain(month?: string): Promise<AuditChainVerificationResult> {
  const query = month ? `?month=${encodeURIComponent(month)}` : "";
  return request<AuditChainVerificationResult>(`/api/governance/audit/verify${query}`);
}
