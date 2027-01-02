import { canOpenApp, type AppManifest } from "@desktop/core";
import { request } from "../auth/api";
import type {
  CompanionProposalDecision,
  CompanionProposalDto,
  DesktopCompanionSnapshotResponse,
  MindCompanionOverviewDto,
  MindCompanionReferenceDto,
  MindCompanionTurnResultDto,
} from "./types";

/**
 * Scopes iframe microphone, autoplay, and on-device speech recognition exclusively to the
 * installed, authorized MistyBerry Mind package origin without following cross-origin navigation.
 */
export function harborMindMediaPolicy(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
): string | undefined {
  if (running.id !== "harbor-mind") return undefined;
  const granted =
    installed?.id === "harbor-mind" &&
    installed.entryUrl === running.entryUrl &&
    installed.hpkgBackend === true &&
    running.hpkgBackend === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions);
  return granted
    ? "microphone 'src'; autoplay 'src'; on-device-speech-recognition 'src'"
    : "microphone 'none'; autoplay 'none'; on-device-speech-recognition 'none'";
}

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

export async function getMindCompanionOverview(
  localHour = new Date().getHours(),
): Promise<MindCompanionOverviewDto> {
  return request<MindCompanionOverviewDto>(
    `/api/apps/harbor-mind/overview?localHour=${encodeURIComponent(String(localHour))}`,
  );
}

export async function sendMindCompanionTurn(payload: {
  text: string;
  conversationId?: string;
  inputModality: "text" | "voice";
  speakReply: boolean;
  clientLocalHour: number;
  references?: MindCompanionReferenceDto[];
}): Promise<MindCompanionTurnResultDto> {
  return request<MindCompanionTurnResultDto>("/api/apps/harbor-mind/turns", {
    method: "POST",
    body: JSON.stringify(payload),
  });
}

export async function transcribeMindCompanionAudio(payload: {
  audioBase64: string;
  mimeType: string;
  language: string;
}): Promise<{ text: string }> {
  return request<{ text: string }>("/api/apps/harbor-mind/speech/transcribe", {
    method: "POST",
    body: JSON.stringify(payload),
  });
}

export async function setMindCompanionVoiceEnabled(
  voiceEnabled: boolean,
): Promise<{ voiceEnabled: boolean; brainCoreMode: string; moodPhrase: string }> {
  return request<{ voiceEnabled: boolean; brainCoreMode: string; moodPhrase: string }>(
    "/api/apps/harbor-mind/persona",
    {
      method: "PUT",
      body: JSON.stringify({ voiceEnabled }),
    },
  );
}
