import { describe, expect, it } from "vitest";
import { createTurnSubmissions } from "./helpers/turnSubmission";

describe("研发会话发送意图", () => {
  it("响应丢失后重用同一请求标识和原事件位置，已确认后相同正文可再次提交", () => {
    const pending = createTurnSubmissions();
    const input = { prompt: "修复提交", model: "a" };
    const first = pending.prepare("session:1", input, 12);
    expect(first.clientRequestId).toMatch(/^[a-f0-9]{32}$/u);
    const retry = pending.prepare("session:1", { ...input }, 16);
    expect(retry.clientRequestId).toBe(first.clientRequestId);
    expect(retry.expectedSequence).toBe(12);
    pending.clear("session:1", retry.clientRequestId);
    const next = pending.prepare("session:1", input, 16);
    expect(next.clientRequestId).not.toBe(first.clientRequestId);
    expect(next.expectedSequence).toBe(16);
  });

  it("按目标和参数隔离请求，迟到的响应不能清除新意图", () => {
    const pending = createTurnSubmissions();
    const input = { initialPrompt: "检查代码", model: "a" };
    const first = pending.prepare("workspace:1", input);
    expect(pending.prepare("workspace:2", input).clientRequestId).not.toBe(first.clientRequestId);
    expect(pending.prepare("workspace:1", input)).toBe(first);
    const changed = { ...input, model: "b" };
    const next = pending.prepare("workspace:1", changed);
    expect(next.clientRequestId).not.toBe(first.clientRequestId);
    pending.clear("workspace:1", first.clientRequestId);
    expect(pending.prepare("workspace:1", changed)).toBe(next);
    expect(
      pending.prepare("workspace:1", { ...changed, initialPrompt: "重新检查" }).clientRequestId,
    ).not.toBe(next.clientRequestId);
  });
});
