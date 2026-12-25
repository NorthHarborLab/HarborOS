import { describe, it, expect } from "vitest";
import { h } from "vue";
import { renderToString } from "vue/server-renderer";
import { coalesceSessionBlocks } from "./sessionEvents";
import { activity, parsePatch } from "./activity";
import { sessionArtifacts } from "./sessionArtifacts";
import { highlight } from "./highlight";
import AgentActivityCard from "../components/AgentActivityCard.vue";
import type { DesktopDevSessionEvent } from "../definitions/types";
function tool(
  sequence: number,
  content: string,
  payload: Record<string, unknown>,
): DesktopDevSessionEvent {
  return {
    sequence,
    content,
    payload,
    kind: "tool",
    role: null,
    toolName: null,
    approvalId: null,
    metadata: null,
    createdAt: "",
  };
}
describe("协议活动和增量消息", () => {
  it("自定义账本完整显示调用编号，区分未计价与零费用", () => {
    const id = "188000000000000011";
    const receipt = {
      invocationId: id,
      currency: "CNY",
      costReason: "无报价",
      status: "succeeded",
    };
    const [pending, free] = coalesceSessionBlocks([
      tool(1, "usage", { type: "usage_update", receipt }),
      tool(2, "usage", {
        type: "usage_update",
        receipt: { ...receipt, invocationId: "188000000000000012", cost: "0" },
      }),
    ]);
    expect(activity(pending!).stats.summary).toBe("费用待确认");
    expect(activity(pending!).stats.items).toContainEqual({ label: "调用编号", value: id });
    expect(activity(pending!).stats.items).toContainEqual({ label: "原因", value: "无报价" });
    expect(activity(free!).stats.summary).toBe("0 CNY");
  });
  it("只合并相同调用，保留片段边界和最终状态", () => {
    const start = tool(1, "check", {
      type: "commandExecution",
      id: "a",
      title: "check",
      status: "inProgress",
    });
    const events = [
      start,
      tool(2, "pa", { type: "toolOutput", itemId: "a" }),
      tool(3, "ss", { type: "toolOutput", itemId: "a" }),
      tool(4, "check", {
        type: "commandExecution",
        id: "a",
        title: "check",
        status: "failed",
        exitCode: 1,
        durationMs: 103,
      }),
      tool(5, "other", { type: "toolOutput", itemId: "b" }),
      tool(6, "third", { method: "item/commandExecution/outputDelta", params: { itemId: "c" } }),
    ];
    const before = coalesceSessionBlocks([start]);
    const blocks = coalesceSessionBlocks(events.slice(1), before);
    expect(before[0]).toMatchObject({ content: "check", eventCount: 1, endSequence: 1 });
    expect(blocks).toEqual(coalesceSessionBlocks(events));
    expect(blocks).toHaveLength(3);
    expect(activity(blocks[0]!)).toMatchObject({
      output: "pass",
      failed: true,
      status: "失败",
      exit: "退出码 1",
      duration: "103 ms",
    });
    expect(activity(blocks[1]!).output).toBe("other");
  });
  it("ACP 进度不覆盖标题或已报告的变更", async () => {
    const events = [
      tool(1, "edit", { type: "tool_call", toolCallId: "a", title: "edit" }),
      tool(2, "edit", {
        type: "tool_call_update",
        toolCallId: "a",
        changes: [{ path: "app.ts", diff: "-old\n+<img onerror=bad>", kind: "update" }],
      }),
      tool(3, "edit", {
        type: "tool_call_update",
        toolCallId: "a",
        title: null,
        status: "completed",
        changes: [],
      }),
    ];
    const blocks = coalesceSessionBlocks(events);
    expect(blocks).toHaveLength(1);
    expect(activity(blocks[0]!)).toMatchObject({ title: "edit", status: "已完成" });
    const html = await renderToString(h(AgentActivityCard, { block: blocks[0]!, expanded: true }));
    expect(html).toContain("app.ts");
    expect(html).toContain("&lt;img onerror=bad&gt;");
    expect(html).not.toContain("<img ");
  });
  it("相邻计划快照使用新步骤，并区分状态与用量", () => {
    const blocks = coalesceSessionBlocks([
      tool(1, "plan", { type: "plan", entries: [{ content: "old" }] }),
      tool(2, "plan", {
        type: "plan",
        entries: [
          { content: "done", status: "completed" },
          { content: "new", status: "in_progress" },
        ],
      }),
      tool(3, "usage", { type: "usage_update", size: "4096", used: "123" }),
      tool(4, "plan", { type: "plan", entries: [] }),
      tool(5, "usage", {
        type: "usage_update",
        size: 4096,
        last: { totalTokens: 89 },
        total: { totalTokens: 9901 },
      }),
    ]);
    expect(blocks).toHaveLength(4);
    expect(activity(blocks[0]!)).toMatchObject({
      completed: 1,
      status: "1 / 2",
      steps: [
        { text: "done", status: "已完成" },
        { text: "new", status: "执行中" },
      ],
    });
    expect(activity(blocks[1]!).stats.summary).toBe("上下文 123 / 4,096");
    expect(activity(blocks[3]!).stats.summary).toBe("最近 89 tokens");
    expect(activity(blocks[3]!).stats.items).toContainEqual({ label: "会话累计", value: "9,901" });
  });
  it("增量追加不会重建前面的对话对象", () => {
    const events = Array.from({ length: 5000 }, (_, i): DesktopDevSessionEvent => ({
      ...tool(i + 1, String(i), {}),
      kind: i % 2 ? "assistant" : "user",
    }));
    const history = coalesceSessionBlocks(events);
    const next = coalesceSessionBlocks(
      [{ ...events[4999]!, content: "追加", sequence: 5001 }],
      history,
    );
    expect(next[2000]).toBe(history[2000]);
    expect(next.at(-1)?.content).toBe("4999追加");
    expect(history.at(-1)?.content).toBe("4999");
  });
});
describe("会话产物", () => {
  it("倒序列出代码、差异和计划，定位原始序号并排除指令与工具参数", () => {
    const code = "~~~ts\nconst ready = true;\n~~~".replaceAll("~", String.fromCharCode(96));
    const events = [
      { ...tool(1, code, {}), kind: "user" as const },
      tool(2, "plan", { type: "plan", entries: [{ content: "check", status: "completed" }] }),
      tool(3, "tool", { type: "mcpToolCall", arguments: "private-value" }),
      tool(4, "file", {
        type: "fileChange",
        changes: [{ path: "a", diff: "+new", truncated: true }],
      }),
      { ...tool(5, code, {}), kind: "assistant" as const },
    ];
    const blocks = coalesceSessionBlocks(events);
    const artifacts = sessionArtifacts(blocks);
    expect(artifacts.map((a) => [a.sequence, a.kind])).toEqual([
      [5, "代码"],
      [4, "差异"],
      [2, "计划"],
    ]);
    expect(artifacts[1]!.truncated).toBe(true);
    expect(artifacts[2]!.content).toContain("已完成");
    expect(JSON.stringify(artifacts)).not.toContain("private-value");
    expect(sessionArtifacts([])).toEqual([]);
  });
});
describe("安全显示代码和行内差异", () => {
  it("保留源文本及未知语言，限制超长高亮", () => {
    const src = "const value = '<script>bad()</script>';";
    const parts = highlight("ts", src);
    expect(parts.some((item) => item.className === "hljs-keyword")).toBe(true);
    expect(parts.map((item) => item.text).join("")).toBe(src);
    expect(highlight("unknown-language", src)).toEqual([{ text: src, className: "" }]);
    expect(highlight("ts", src.repeat(1000))).toHaveLength(1);
  });
  it("按多个区块解析行号，文件头不计入增删", () => {
    const patch = parsePatch(
      "diff --git a/a b/a\n--- a/a\n+++ b/a\n@@ -4,2 +7,2 @@\n same\n-old\n+new\n@@ -9 +12 @@\n--- removed\n+++ inserted\n",
      "update",
    );
    expect(patch).toMatchObject({ added: 2, removed: 2 });
    expect(patch.rows[4]).toMatchObject({ old: 4, next: 7 });
    expect(patch.rows[5]).toMatchObject({ old: 5, next: null });
    expect(patch.rows[6]).toMatchObject({ old: null, next: 8 });
    expect(patch.rows.at(-1)).toMatchObject({ old: null, next: 12 });
    expect(parsePatch("abc\ndef\n", "add")).toMatchObject({ added: 2, removed: 0 });
    expect(parsePatch("abc\ndef\n", "delete")).toMatchObject({ added: 0, removed: 2 });
  });
  it("大补丁初次仅挂载一页，显示截断提示", async () => {
    const block = coalesceSessionBlocks([
      tool(1, "patch", { type: "turnDiff", diff: "+new\n".repeat(302) + "+end", truncated: true }),
    ])[0]!;
    const html = await renderToString(h(AgentActivityCard, { block, expanded: true }));
    expect(html).toContain("仅展示部分内容");
    expect(html).toContain("下一页");
    expect(html).not.toContain("+end");
  });
});
