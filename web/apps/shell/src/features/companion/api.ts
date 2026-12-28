import { request } from "../auth/api";
import type {
  CompanionProposalDecision,
  CompanionProposalDto,
  DesktopCompanionSnapshotResponse,
} from "./types";

export async function getCompanionSnapshot(): Promise<DesktopCompanionSnapshotResponse> {
  return request<DesktopCompanionSnapshotResponse>("/api/desktop/companion/snapshot");
}

export async function decideCompanionProposal(
  proposalId: string,
  decision: CompanionProposalDecision,
  note?: string,
): Promise<CompanionProposalDto> {
  return request<CompanionProposalDto>(
    `/api/desktop/companion/proposals/${encodeURIComponent(proposalId)}/decide`,
    {
      method: "POST",
      body: JSON.stringify({ decision, note }),
    },
  );
}

export async function reportDesktopPresence(payload: {
  state: "active" | "idle" | "locked";
  idleSeconds: number;
  windowFocused: boolean;
}): Promise<void> {
  await request<void>("/api/desktop/presence", {
    method: "POST",
    body: JSON.stringify(payload),
  });
}
