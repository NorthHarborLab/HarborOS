import { request } from "../auth/api";
import type {
  AuditChainVerificationResult,
  BackgroundDelegationDto,
  DissentingOpinionDto,
  ForgeBuildDto,
  GovernanceOverviewResponse,
  TimeLockConsumeResultDto,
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

export async function settleAiInvocation(invocationId: string, cost: string): Promise<void> {
  await request<void>(`/api/system/ai/budgets/${encodeURIComponent(invocationId)}/settlement`, {
    method: "PUT",
    body: JSON.stringify({ cost }),
  });
}

export async function listDissents(limit = 50): Promise<DissentingOpinionDto[]> {
  const res = await request<{ items: DissentingOpinionDto[] }>(
    `/api/governance/audit/dissent?limit=${encodeURIComponent(String(limit))}`,
  );
  return res.items ?? [];
}

export async function recordDissent(payload: {
  target: string;
  summary: string;
  detail: string;
}): Promise<void> {
  await request<unknown>("/api/governance/audit/dissent", {
    method: "POST",
    body: JSON.stringify(payload),
  });
}

export async function consumeTimeLock(payload: {
  challengeToken: string;
  operationDigest: string;
  breakGlass: boolean;
  breakGlassReason?: string;
  breakGlassCode?: string;
}): Promise<TimeLockConsumeResultDto> {
  return request<TimeLockConsumeResultDto>("/api/governance/timelocks/consume", {
    method: "POST",
    body: JSON.stringify(payload),
  });
}

export async function listForgeBuilds(limit = 50): Promise<ForgeBuildDto[]> {
  const res = await request<{ items: ForgeBuildDto[] }>(
    `/api/governance/forge/builds?limit=${encodeURIComponent(String(limit))}`,
  );
  return res.items ?? [];
}

export async function verifyForgeBuild(sourcePath: string, reason?: string): Promise<ForgeBuildDto> {
  return request<ForgeBuildDto>("/api/governance/forge/verify", {
    method: "POST",
    body: JSON.stringify({ sourcePath, reason }),
  });
}

export async function signAndInstallForgeBuild(
  buildId: string,
  grantedCapabilities?: string[],
  reason?: string,
): Promise<ForgeBuildDto> {
  return request<ForgeBuildDto>(
    `/api/governance/forge/builds/${encodeURIComponent(buildId)}/sign-and-install`,
    {
      method: "POST",
      body: JSON.stringify({ grantedCapabilities, reason }),
    },
  );
}

export async function rollbackForgeBuild(buildId: string, reason?: string): Promise<ForgeBuildDto> {
  return request<ForgeBuildDto>(
    `/api/governance/forge/builds/${encodeURIComponent(buildId)}/rollback`,
    {
      method: "POST",
      body: JSON.stringify({ reason }),
    },
  );
}
