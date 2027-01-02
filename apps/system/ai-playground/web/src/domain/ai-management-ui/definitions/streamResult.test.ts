import type { DesktopAiStreamEvent } from "@mistyberry/desktop-sdk";
import { effect, reactive } from "vue";
import { expect, it } from "vitest";
import { applyStreamEvent, parseStreamPayload, runningResult } from "./streamResult";

const event = (name: string, data: object, done = false): DesktopAiStreamEvent => ({
  data: JSON.stringify(data),
  done,
  event: name,
  requestId: "request.one",
});

it("collects stream metadata, first token latency, text and cache usage", () => {
  const result = runningResult();
  applyStreamEvent(
    result,
    event("started", { model: "route.model", provider: "provider.one" }),
    20,
  );
  applyStreamEvent(result, event("reasoningdelta", { reasoningDelta: "先判断" }), 40);
  applyStreamEvent(result, event("textdelta", { textDelta: "你" }), 80);
  applyStreamEvent(result, event("textdelta", { textDelta: "好" }), 120);
  applyStreamEvent(
    result,
    event("usage", {
      kind: "Usage",
      model: "route.model",
      provider: "provider.one",
      providerRequestId: null,
      reasoningDelta: null,
      textDelta: null,
      usage: {
        cacheHitInputTokens: 2,
        cacheMissInputTokens: 3,
        inputTokens: 5,
        outputTokens: 2,
        totalTokens: 7,
      },
    }),
    140,
  );
  applyStreamEvent(result, event("completed", { finishReason: "stop" }), 150);
  applyStreamEvent(result, { ...event("done", {}, true), data: "" }, 160);

  expect(result).toMatchObject({
    durationMs: 160,
    eventCount: 6,
    finishReason: "stop",
    firstTokenMs: 40,
    model: "route.model",
    output: "你好",
    provider: "provider.one",
    reasoning: "先判断",
    status: "succeeded",
    usage: {
      cacheHitInputTokens: "2",
      cacheMissInputTokens: "3",
      inputTokens: "5",
      outputTokens: "2",
      totalTokens: "7",
    },
  });
});

it("preserves safe integer usage exactly and rejects oversized JSON numbers", () => {
  const boundary = parseStreamPayload(`{
    "usage": {
      "inputTokens": ${Number.MAX_SAFE_INTEGER},
      "outputTokens": 0,
      "totalTokens": ${Number.MAX_SAFE_INTEGER},
      "cacheHitInputTokens": null,
      "cacheMissInputTokens": 0
    }
  }`);

  expect(boundary.usage).toEqual({
    cacheHitInputTokens: null,
    cacheMissInputTokens: "0",
    inputTokens: "9007199254740991",
    outputTokens: "0",
    totalTokens: "9007199254740991",
  });

  expect(() =>
    parseStreamPayload(`{
      "usage": {
        "inputTokens": 9007199254740992,
        "outputTokens": 0,
        "totalTokens": 9007199254740992
      }
    }`),
  ).toThrow("流式响应中的 Token 用量超出浏览器安全整数范围");
});

it("keeps reasoning separate and never fabricates it for text-only streams", () => {
  const result = runningResult(true);
  applyStreamEvent(result, event("reasoningdelta", { reasoningDelta: "分析" }), 20);
  expect(result.phase).toBe("thinking");
  applyStreamEvent(result, event("textdelta", { textDelta: "回答" }), 40);
  expect(result.phase).toBe("responding");
  expect(result.reasoning).toBe("分析");
  expect(result.output).toBe("回答");

  const withoutReasoning = runningResult(true);
  applyStreamEvent(withoutReasoning, event("textdelta", { textDelta: "直接回答" }), 30);
  expect(withoutReasoning.reasoning).toBe("");
});

it("publishes each stream phase and delta through the same Vue reactive result", () => {
  const result = reactive(runningResult(true));
  const snapshots: string[] = [];
  effect(() => snapshots.push(`${result.phase}:${result.reasoning}:${result.output}`));

  applyStreamEvent(result, event("reasoningdelta", { reasoningDelta: "先分析" }), 15);
  applyStreamEvent(result, event("textdelta", { textDelta: "答案" }), 30);

  expect(snapshots).toContain("thinking:先分析:");
  expect(snapshots.at(-1)).toBe("responding:先分析:答案");
  expect(result.firstTokenMs).toBe(15);
});

it("keeps stream errors visible and does not turn a later done event into success", () => {
  const result = runningResult();
  applyStreamEvent(result, event("error", { code: "provider-timeout" }), 300);
  applyStreamEvent(result, { ...event("done", {}, true), data: "" }, 320);
  expect(result.status).toBe("failed");
  expect(result.error).toBe("provider-timeout");
});

it("rejects malformed SSE JSON instead of silently dropping the event", () => {
  expect(() => parseStreamPayload("{broken")).toThrow("流式响应包含无法解析的数据");
  expect(() => parseStreamPayload("[]")).toThrow("流式响应格式无效");
});
