import { describe, expect, it } from "vitest";
import type { CoalescedSessionBlock } from "./definitions/types";
import { buildAnswers, currentInteractions, type InputGroup } from "./helpers/turnInteractions";

const group: InputGroup = {
  id: "a".repeat(32),
  blocking: true,
  questions: [
    {
      header: "范围",
      question: "选择范围",
      allowOther: true,
      isSecret: false,
      options: [
        { label: "A", description: "第一项" },
        { label: "B", description: "第二项" },
      ],
    },
    { header: "输入", question: "输入文本", allowOther: true, isSecret: true, options: [] },
  ],
};

function block(
  kind: CoalescedSessionBlock["kind"],
  payload: Record<string, unknown>,
): CoalescedSessionBlock {
  return {
    kind,
    payload,
    id: "b",
    startSequence: 1,
    endSequence: 1,
    eventCount: 1,
    toolName: null,
    approvalId: null,
    createdAt: "",
    content: "",
  };
}

const requested = {
  type: "dev.input.requested",
  inputId: group.id,
  questions: group.questions,
  blocking: true,
};

describe("活动轮次提问", () => {
  it("按顺序重建未决问题并区分撤回、保护状态和下一轮", () => {
    const initial = [block("user", { turnId: "123" }), block("status", requested)];
    expect(currentInteractions(initial)).toEqual({
      turnId: "123",
      groups: [group],
      protectedOutput: false,
    });
    const closed = [
      ...initial,
      block("status", { type: "dev.input.closed", inputId: group.id, sensitive: true }),
    ];
    expect(currentInteractions(closed)).toEqual({
      turnId: "123",
      groups: [],
      protectedOutput: true,
    });
    expect(currentInteractions([...closed, block("user", { turnId: "456" })])).toEqual({
      turnId: "456",
      groups: [],
      protectedOutput: false,
    });
    expect(currentInteractions([...initial, block("user", {})]).groups).toEqual([]);
  });
  it("自定义提问要求明确的接收方、选择规则和有效的工具序号", () => {
    const q = { ...group.questions[0]!, allowOther: false, single: true };
    const input = {
      ...requested,
      type: "dev.custom.input",
      recipient: "scene / model · vendor",
      step: 2,
      questions: [q],
    };
    const current = currentInteractions([block("status", input)]).groups[0]!;
    expect(current.custom).toEqual({ recipient: input.recipient, step: 2 });
    expect(buildAnswers(current, [["A"]], [])).toEqual([["A"]]);
    expect(() => buildAnswers(current, [["A", "B"]], [])).toThrow();
    expect(() => buildAnswers(current, [["other"]], [])).toThrow();
    for (const invalid of [
      { recipient: " " },
      { step: 4 },
      { blocking: false },
      { questions: [{ ...q, isSecret: true }] },
      { questions: [{ ...q, options: [] }] },
    ])
      expect(currentInteractions([block("status", { ...input, ...invalid })]).groups).toEqual([]);
    const text = currentInteractions([
      block("status", { ...input, questions: [{ ...q, allowOther: true, options: [] }] }),
    ]).groups[0]!;
    expect(buildAnswers(text, [], ["说明"])).toEqual([["说明"]]);
    expect(() => buildAnswers(text, [], ["x".repeat(1001)])).toThrow();
  });

  it("过滤损坏的问题与工具元数据，阻塞式提问优先", () => {
    const items = currentInteractions([
      block("tool", requested),
      block("status", { ...requested, inputId: "bad" }),
      block("status", { ...requested, inputId: "b".repeat(32), questions: [{}] }),
    ]);
    expect(items.groups).toEqual([]);
    const groups = currentInteractions([
      block("status", { ...requested, inputId: "b".repeat(32), blocking: false }),
      block("status", requested),
    ]).groups;
    expect(groups.map((item) => item.blocking)).toEqual([true, false]);
  });
  it("允许选择一项、多项和其他答案，保留保密输入的首尾空格", () => {
    expect(buildAnswers(group, [["A"], []], ["", "  abc "])).toEqual([["A"], ["  abc "]]);
    expect(buildAnswers(group, [["A", "B"], []], ["C", "abc"])).toEqual([["A", "B", "C"], ["abc"]]);
    expect(() => buildAnswers(group, [["B"], []], ["B", "abc"])).toThrow();
    expect(() => buildAnswers(group, [[], []], ["", "abc"])).toThrow();
    expect(() => buildAnswers(group, [["A"], []], ["", "x".repeat(4097)])).toThrow();
  });
});
