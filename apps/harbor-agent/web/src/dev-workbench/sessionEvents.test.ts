import { describe, expect, it } from "vitest";
import type { DesktopDevSessionEvent } from "./definitions/types";
import {
  replyEngines,
  coalesceSessionBlocks,
  mergeSessionEvents,
  tokenizeInlineSegments,
  tokenizeMarkdownBlocks,
} from "./helpers/sessionEvents";

function makeEvent(
  sequence: number,
  kind: DesktopDevSessionEvent["kind"],
  content: string,
  extra: Partial<DesktopDevSessionEvent> = {},
): DesktopDevSessionEvent {
  return {
    id: `188000000000000${sequence}`,
    sessionId: "188000000000000303",
    sequence,
    kind,
    role: kind === "user" ? "user" : "assistant",
    content,
    toolName: null,
    approvalId: null,
    payload: null,
    metadata: null,
    createdAt: "2026-12-20T00:10:00Z",
    ...extra,
  };
}

describe("sessionEvents incremental merger and block coalescer", () => {
  it("keeps the original authors across handoff and return, including streamed segments", () => {
    const start = coalesceSessionBlocks([makeEvent(1, "assistant", "one")]);
    expect(replyEngines(start).size).toBe(0);
    const events = [
      makeEvent(2, "segment", "handoff", {
        payload: { sourceEngine: "codex", targetEngine: "agy" },
      }),
      makeEvent(3, "assistant", "two", { payload: { targetEngine: "custom" } }),
      makeEvent(4, "segment", "return", {
        payload: { sourceEngine: "agy", targetEngine: "codex" },
      }),
      makeEvent(5, "assistant", "three"),
    ];
    const streamed = coalesceSessionBlocks(events, start);
    expect([...replyEngines(streamed)]).toEqual([
      [1, "codex"],
      [3, "agy"],
      [5, "codex"],
    ]);
    expect(
      replyEngines(coalesceSessionBlocks([makeEvent(1, "assistant", "one"), ...events])),
    ).toEqual(replyEngines(streamed));
  });
  it("keeps one isolated task card with the final exit status across incremental batches", () => {
    const payload = {
      type: "workspaceTask",
      id: "review-1",
      title: "隔离运行 Bash 脚本",
      status: "running",
    };
    const before = coalesceSessionBlocks([makeEvent(1, "tool", "正在运行隔离任务", { payload })]);
    const after = coalesceSessionBlocks(
      [
        makeEvent(2, "tool", "隔离任务退出码 7", {
          payload: {
            ...payload,
            title: "隔离运行 Bash 脚本 · 退出码 7",
            status: "failed",
            exitCode: 7,
          },
        }),
      ],
      before,
    );
    expect(after).toHaveLength(1);
    expect(after[0]?.toolName).toBe("隔离运行 Bash 脚本 · 退出码 7");
    expect(after[0]?.payload?.status).toBe("failed");
    expect(before[0]?.payload?.status).toBe("running");
  });
  it("merges historical and incremental events monotonically, deduplicates overlapping sequences, and ignores invalid cursors", () => {
    const existing = [
      makeEvent(3, "thinking", "step B"),
      makeEvent(1, "user", "Analyze build pipeline"),
    ];
    const incoming = [
      makeEvent(0, "status", "invalid zero seq"),
      makeEvent(-2, "status", "invalid negative seq"),
      makeEvent(2, "thinking", "step A -> "),
      makeEvent(3, "thinking", "step B (enriched)", {
        payload: { tokens: 16 },
      }),
      makeEvent(4, "assistant", "Build pipeline is clean."),
    ];

    const result = mergeSessionEvents(existing, incoming);
    expect(result.latestSequence).toBe(4);
    expect(result.events.map((e) => e.sequence)).toEqual([1, 2, 3, 4]);
    expect(result.events[2]?.content).toBe("step B (enriched)");
    expect(result.events[2]?.payload).toEqual({ tokens: 16 });
  });

  it("coalesces consecutive thinking and assistant delta chunks while preserving user, approval, error, and distinct tool boundaries", () => {
    const raw = [
      makeEvent(1, "user", "Run unit tests and summarize"),
      makeEvent(2, "thinking", "Checking workspace "),
      makeEvent(3, "thinking", "test configuration..."),
      makeEvent(4, "tool", "开始执行命令: pnpm test", {
        toolName: "commandExecution",
        payload: { id: "cmd-1", command: "pnpm test" },
      }),
      makeEvent(5, "tool", "PASS 12/12 tests", {
        payload: { method: "item/commandExecution/outputDelta", params: { itemId: "cmd-1" } },
      }),
      makeEvent(6, "tool", "读取配置文件: package.json", {
        toolName: "read_file",
        payload: { id: "tool-2" },
      }),
      makeEvent(7, "approval", "请求执行高危写入命令", { approvalId: "ap-9" }),
      makeEvent(8, "assistant", "## 测试报告\n"),
      makeEvent(9, "assistant", "全部 **12** 个用例均已通过。"),
      makeEvent(10, "status", "轮次执行完成"),
    ];

    const blocks = coalesceSessionBlocks(raw);
    expect(blocks.map((b) => b.kind)).toEqual([
      "user",
      "thinking",
      "tool",
      "tool",
      "approval",
      "assistant",
      "status",
    ]);

    expect(blocks[1]).toMatchObject({
      kind: "thinking",
      startSequence: 2,
      endSequence: 3,
      eventCount: 2,
      content: "Checking workspace test configuration...",
    });

    expect(blocks[2]).toMatchObject({
      kind: "tool",
      startSequence: 4,
      endSequence: 5,
      eventCount: 2,
      content: "开始执行命令: pnpm test\nPASS 12/12 tests",
    });

    expect(blocks[3]).toMatchObject({
      kind: "tool",
      startSequence: 6,
      endSequence: 6,
      toolName: "read_file",
    });

    expect(blocks[5]).toMatchObject({
      kind: "assistant",
      startSequence: 8,
      endSequence: 9,
      eventCount: 2,
      content: "## 测试报告\n全部 **12** 个用例均已通过。",
    });
  });

  it("tokenizes assistant markdown headings, lists, inline code, bold text, and fenced code blocks safely", () => {
    const markdown = [
      "## 修复方案",
      "已更新 `src/service.ts` 中的 **并发版本号** 校验：",
      "- 校验 `version` 非负整数",
      "- 冲突时返回 `409`",
      "```ts",
      "export function verifyVersion(v: number): boolean {",
      "  return Number.isSafeInteger(v) && v >= 0;",
      "}",
      "```",
    ].join("\n");

    const tokens = tokenizeMarkdownBlocks(markdown);
    expect(tokens.map((t) => t.kind)).toEqual(["heading", "paragraph", "list", "code"]);

    const codeBlock = tokens[3];
    expect(codeBlock?.kind).toBe("code");
    if (codeBlock?.kind === "code") {
      expect(codeBlock.language).toBe("ts");
      expect(codeBlock.code).toContain("verifyVersion");
    }

    const inline = tokenizeInlineSegments("运行 `vitest` 验证 **全部通过**");
    expect(inline).toEqual([
      { kind: "text", text: "运行 " },
      { kind: "code", text: "vitest" },
      { kind: "text", text: " 验证 " },
      { kind: "bold", text: "全部通过" },
    ]);
  });
});
