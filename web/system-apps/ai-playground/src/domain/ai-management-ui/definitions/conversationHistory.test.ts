import type { DesktopAiMediaTest } from "@mistyberry/desktop-sdk";
import { expect, it } from "vitest";
import {
  createStoredConversation,
  HISTORY_CHUNK_BYTES,
  parseStoredConversation,
  restoreConversationTurns,
  splitHistoryPayload,
} from "./conversationHistory";
import { runningResult } from "./streamResult";
import { defaultConfiguration, type AiTestTurn } from "./testTypes";

it("round-trips a full uploaded image through bounded UTF-8 chunks", () => {
  const configuration = {
    ...defaultConfiguration("vision"),
    imageSource: "upload" as const,
    system: "保留系统提示",
    uploadedImage: {
      dataUrl: `data:image/png;base64,${"A".repeat(1_900_000)}`,
      height: 1024,
      name: "上下文图片.png",
      size: 1_425_000,
      type: "image/png",
      width: 1024,
    },
  };
  const turn: AiTestTurn = {
    id: "turn-one",
    kind: "vision",
    prompt: "图中有什么",
    requestParts: [
      { text: "图中有什么", type: "text" },
      { detail: "high", type: "image", url: configuration.uploadedImage.dataUrl },
    ],
    result: { ...runningResult(false), output: "一艘船", status: "succeeded" },
  };
  const stored = createStoredConversation({
    composer: "继续描述",
    configuration,
    conversationId: "conversation-one",
    createdAt: "2026-10-18T01:00:00Z",
    kind: "vision",
    turns: [turn],
    updatedAt: "2026-10-18T01:01:00Z",
  });

  const chunks = splitHistoryPayload(stored);
  expect(chunks.length).toBeGreaterThan(10);
  expect(
    chunks.every((chunk) => new TextEncoder().encode(chunk).byteLength <= HISTORY_CHUNK_BYTES),
  ).toBe(true);
  const restored = parseStoredConversation(chunks);
  expect(restored.configuration.uploadedImage?.dataUrl).toBe(configuration.uploadedImage.dataUrl);
  expect(restoreConversationTurns(restored)[0]?.requestParts).toEqual(turn.requestParts);
  expect(restored.configuration.system).toBe("保留系统提示");
  expect(restored.composer).toBe("继续描述");
});

it("stores media history by task id without persisting signed output URLs or running state", () => {
  const media = {
    createdAt: "2026-10-18T01:00:00Z",
    id: "17f3e6e6-6c15-4702-9997-757fbf9def75",
    kind: "video",
    outputs: [{ type: "video", url: "https://signed.example.com/private.mp4?token=secret" }],
    requestId: "72ac121a-3500-45c6-9642-0c74298f5aa1",
    status: "processing",
  } satisfies DesktopAiMediaTest;
  const turn: AiTestTurn = {
    id: "turn-media",
    kind: "video-generation",
    media,
    mediaReadableFields: ["outputs"],
    prompt: "海浪",
    requestParts: [],
    result: runningResult(false),
  };
  const stored = createStoredConversation({
    composer: "",
    configuration: defaultConfiguration("video-generation"),
    conversationId: "conversation-media",
    createdAt: "2026-10-18T01:00:00Z",
    kind: "video-generation",
    turns: [turn],
    updatedAt: "2026-10-18T01:01:00Z",
  });
  const serialized = splitHistoryPayload(stored).join("");

  expect(serialized).not.toContain("signed.example.com");
  expect(serialized).not.toContain("token=secret");
  expect(stored.turns[0]?.mediaTaskId).toBe(media.id);
  expect(stored.turns[0]?.result.status).toBe("detached");
});
