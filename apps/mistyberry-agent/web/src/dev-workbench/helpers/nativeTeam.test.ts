import { describe, it, expect } from "vitest";
import { nativeTeam, memberIdentity, isMemberRequest } from "./nativeTeam";
import type { CoalescedSessionBlock } from "../definitions/types";

function block(
  sequence: number,
  payload: Record<string, unknown>,
  prompt = "",
): CoalescedSessionBlock {
  return {
    id: String(sequence),
    kind: prompt ? "user" : "tool",
    content: prompt,
    startSequence: sequence,
    endSequence: sequence,
    eventCount: 1,
    payload,
    approvalId: null,
    toolName: null,
    createdAt: "",
  };
}
const alias = "0123456789ABCDEF";
const summary = { type: "dev.codex.members", status: "completed", title: "等待成员" };
describe("原生协作", () => {
  it("操作已完成不覆盖成员执行中，未报告保留上次状态", () => {
    const first = block(1, {
      ...summary,
      members: [
        { alias, state: "running" },
        { alias: "invalid", state: "running" },
      ],
    });
    const second = block(2, { ...summary, members: [{ alias, state: null }] });
    const result = nativeTeam([first, second], "codex");
    expect(result.members).toEqual([{ alias, status: "执行中", sequence: 1 }]);
    expect(result.activities[0]?.status).toBe("已完成");
    expect(
      nativeTeam(
        [first, second, block(3, { ...summary, members: [{ alias, state: "shutdown" }] })],
        "codex",
      ).members[0]?.status,
    ).toBe("已关闭");
    expect(nativeTeam([first], "agy").members).toEqual([]);
  });
  it("只显示明确请求对应轮次的工具，不推断成员", () => {
    const result = nativeTeam(
      [
        block(1, {}, "/swarming"),
        block(2, { type: "tool_call" }),
        block(3, {}, "/swarm demo"),
        block(4, { type: "tool_call_update", status: "in_progress" }),
        block(5, {}, "finish"),
        block(6, { type: "tool_call" }),
      ],
      "agy",
    );
    expect(result.activities.map((row) => row.sequence)).toEqual([4, 3]);
    expect(result.members).toEqual([]);
  });
  it("限制历史数量并标记部分记录", () => {
    const rows = Array.from({ length: 140 }, (_, i) =>
      block(i, {
        ...summary,
        members: [{ alias: String(i).padStart(16, "0"), state: "unexpected" }],
      }),
    );
    const result = nativeTeam(rows, "codex");
    expect(result.members).toHaveLength(128);
    expect(result.activities).toHaveLength(64);
    expect(result.partial).toBe(true);
    expect(result.members[0]?.status).toBe("状态未报告");
  });
});

it("成员申请需要独立类别、可识别的代号和命令内容", () => {
  const request = { kind: "member-command", payload: { memberAlias: alias }, command: "echo test" };
  expect(memberIdentity(request)).toBe(alias);
  expect(memberIdentity({ ...request, command: " " })).toBe("");
  expect(memberIdentity({ ...request, kind: "member-fileChange", command: null })).toBe(alias);
  expect(memberIdentity({ ...request, payload: { memberAlias: "bad-id" } })).toBe("");
  expect(memberIdentity({ ...request, kind: "command" })).toBe("");
  expect(isMemberRequest({ kind: "member-fileChange" })).toBe(true);
  expect(isMemberRequest(null)).toBe(false);
});
