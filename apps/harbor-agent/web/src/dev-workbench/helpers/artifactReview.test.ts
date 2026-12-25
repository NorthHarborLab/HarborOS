import { describe, it, expect } from "vitest";
import {
  artifactLines,
  artifactReport,
  artifactVersion,
  feedbackText,
  reportMarkdown,
  reviewNote,
} from "./artifactReview";
import { sessionArtifacts } from "./sessionArtifacts";

const [first, second] = sessionArtifacts([
  {
    kind: "assistant",
    id: "assistant-5",
    startSequence: 5,
    endSequence: 7,
    eventCount: 3,
    createdAt: "",
    toolName: null,
    approvalId: null,
    payload: null,
    content: "```ts\nconst i=1;\n```\n```ts\nconst b=2;\n```",
  },
]);
describe("产物审阅", () => {
  it("区分同一回复的代码块和事件范围", () => {
    expect(artifactVersion(first!)).toBe("#5-7 · 第 1 项");
    expect(artifactVersion(second!)).toBe("#5-7 · 第 2 项");
  });
  it("仅引用所选原文，保留注释并隔离 Markdown 标记", () => {
    const item = { ...first!, content: "sensitive\r\n~~~\n<script>\rsecret", truncated: true };
    const lines = artifactLines(item);
    expect(lines).toHaveLength(4);
    const note = reviewNote(lines, 2, 3, " 修改 ")!;
    const data = artifactReport(item, "123", 2, [note]);
    expect(data.notes).toEqual([{ first: 2, last: 3, comment: "修改" }]);
    expect(data.userSequence).toBe(2);
    expect(feedbackText(data)).toContain("~~~~\n~~~\n<script>\n~~~~");
    expect(feedbackText(data)).not.toMatch(/secret|sensitive/u);
    expect(reportMarkdown(data)).toContain("~~~~\n" + item.content + "\n~~~~");
    expect(JSON.parse(JSON.stringify(data)).content).toBe(item.content);
  });
  it("拒绝越界、小数、空白或过长意见", () => {
    const lines = ["a", "b"];
    for (const [a, b] of [
      [0, 2],
      [1, 3],
      [2, 1],
      [1.5, 2],
      [NaN, 2],
    ] as const)
      expect(reviewNote(lines, a, b, "修复")).toBeUndefined();
    expect(reviewNote(lines, 1, 2, "  ")).toBeUndefined();
    expect(reviewNote(lines, 1, 2, "a".repeat(2001))).toBeUndefined();
  });
});
