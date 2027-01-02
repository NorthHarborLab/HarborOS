import type { DesktopAiMessage, DesktopAiMessagePart } from "@mistyberry/desktop-sdk";
import type { AiTestConfiguration, AiTestDefinition, AiTestTurn } from "./testTypes";

export const MAX_MESSAGE_TEXT_LENGTH = 1_000_000;
export const MAX_REQUEST_MESSAGES = 200;

export function contextTurns(turns: readonly AiTestTurn[]): AiTestTurn[] {
  return turns.filter(
    (turn) =>
      turn.contextAvailable !== false &&
      turn.result.status === "succeeded" &&
      Boolean(turn.result.output.trim()),
  );
}

export function requestMessages(
  configuration: AiTestConfiguration,
  definition: AiTestDefinition,
  turns: readonly AiTestTurn[],
  prompt: string,
): DesktopAiMessage[] {
  const messages: DesktopAiMessage[] = [];
  if (configuration.system.trim()) {
    messages.push({
      parts: [{ text: configuration.system.trim(), type: "text" }],
      role: "System",
    });
  }
  if (configuration.contextEnabled) {
    for (const turn of contextTurns(turns)) {
      messages.push({ parts: cloneParts(turn.requestParts), role: "User" });
      messages.push({
        parts: [{ text: turn.result.output.trim(), type: "text" }],
        role: "Assistant",
      });
    }
  }
  messages.push({ role: "User", parts: currentMessageParts(configuration, definition, prompt) });
  return messages;
}

export function messageCount(
  configuration: AiTestConfiguration,
  turns: readonly AiTestTurn[],
): number {
  return (
    (configuration.system.trim() ? 1 : 0) +
    (configuration.contextEnabled ? contextTurns(turns).length * 2 : 0) +
    1
  );
}

export function currentMessageParts(
  configuration: AiTestConfiguration,
  definition: AiTestDefinition,
  prompt: string,
): DesktopAiMessagePart[] {
  const parts: DesktopAiMessagePart[] = [{ text: prompt.trim(), type: "text" }];
  if (definition.id === "vision") {
    const url =
      configuration.imageSource === "upload"
        ? configuration.uploadedImage?.dataUrl
        : configuration.imageUrl.trim();
    if (url) parts.push({ detail: configuration.detail, type: "image", url });
  }
  return parts;
}

function cloneParts(parts: readonly DesktopAiMessagePart[]): DesktopAiMessagePart[] {
  return parts.map((part) => ({ ...part }));
}
