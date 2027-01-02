import { describe, it, expect } from "vitest";
import { findKnowledge, knowledgeSize, selectionIssue } from "./knowledge";

const rule = { id: "1", kind: "rule" as const, title: "Build 构建", text: "命令", pinned: false };
const memory = { id: "2", kind: "memory" as const, title: "规范", text: "build", pinned: true };
describe("项目知识", () => {
  it("按关键词权重和固定排序，筛选时保留原始顺序", () => {
    const items = [memory, rule];
    expect(findKnowledge(items, "BUILD  命令", "")).toEqual([rule, memory]);
    expect(findKnowledge(items, "", "")).toEqual([memory, rule]);
    expect(findKnowledge(items, "build", "rule")).toEqual([rule]);
    expect(findKnowledge(items, "构建", "memory")).toEqual([]);
    expect(items[0]).toBe(memory);
  });
  it("按标题正文和其他引用的 UTF-16 总长度计算", () => {
    const items = [{ ...rule, title: "标题", text: "🍎" }];
    expect(knowledgeSize(items)).toBe(4);
    expect(selectionIssue(items, 31996)).toBe("");
    expect(selectionIssue(items, 31997)).toContain("32000");
    expect(selectionIssue(Array(17).fill(rule), 0)).toContain("16");
  });
});
