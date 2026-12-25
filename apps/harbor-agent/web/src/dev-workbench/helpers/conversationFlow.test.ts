import { contextWindow, compactionNotices } from "./contextWindow";
import { describe, it, expect } from "vitest";
import { h } from "vue";
import { renderToString } from "vue/server-renderer";
import type { DesktopDevSessionEvent } from "../definitions/types";
import { coalesceSessionBlocks } from "./sessionEvents";
import { conversationFlow } from "./conversationFlow";
import AgentMarkdown from "../components/AgentMarkdown.vue";
import ToolGroup from "../components/ToolGroup.vue";
import TurnUsage from "../components/TurnUsage.vue";

function event(
  sequence: number,
  kind: DesktopDevSessionEvent["kind"],
  payload: Record<string, unknown> = {},
): DesktopDevSessionEvent {
  return {
    sequence,
    kind,
    payload,
    role: null,
    toolName: null,
    content: String(sequence),
    metadata: null,
    approvalId: null,
    createdAt: "",
  };
}
const usage = (i: number) =>
  event(i, "tool", {
    type: "usage_update",
    last: { totalTokens: i },
    receipt: { invocationId: String(i) },
  });
describe("对话呈现", () => {
  it("用量只跟随本轮末条回复，隐藏运行中这轮，保留原事件序号", async () => {
    const blocks = coalesceSessionBlocks([
      event(1, "user"),
      usage(2),
      event(3, "assistant"),
      usage(4),
      event(5, "assistant"),
      event(6, "status"),
      event(7, "user"),
      usage(8),
      event(9, "assistant"),
    ]);
    const live = conversationFlow(blocks, true);
    expect(live.rows.map((b) => b.startSequence)).toEqual([1, 3, 5, 4, 6, 7, 9]);
    expect(conversationFlow(blocks, false).rows.at(-1)?.startSequence).toBe(8);
    expect(blocks.map((b) => b.startSequence)).toEqual([1, 2, 3, 4, 5, 6, 7, 8, 9]);
    const reports = live.usage.get("tool-4")!;
    expect(reports.map((b) => b.startSequence)).toEqual([2, 4]);
    const html = await renderToString(h(TurnUsage, { reports, expanded: false }));
    expect(html).toContain("最近 4 tokens");
    expect(html).not.toContain("调用编号");
    expect(await renderToString(h(TurnUsage, { reports, expanded: true }))).toContain("调用编号");
  });
  it("单个工具独立，跨分段和计划不合并，组内失败始终可见", async () => {
    const blocks = coalesceSessionBlocks([
      event(1, "tool"),
      event(2, "segment"),
      event(3, "tool", { status: "failed" }),
      usage(4),
      event(5, "tool"),
      event(6, "tool", { type: "plan" }),
      event(7, "tool"),
      event(8, "tool", { type: "turnDiff" }),
    ]);
    const flow = conversationFlow(blocks, false);
    expect([...flow.groups.keys()]).toEqual(["tool-3"]);
    expect(flow.rows[2]?.endSequence).toBe(5);
    expect(blocks[2]?.endSequence).toBe(3);
    const items = flow.groups.get("tool-3")!;
    const html = await renderToString(h(ToolGroup, { items, expanded: false, toggles: {} }));
    expect(html).toContain("1 次失败");
    expect(html).not.toContain("dw-tool-head");
  });
  it("表格、任务、嵌套列表、引用及围栏代码按语义渲染", async () => {
    const content =
      "> **进展**\n\n3. ~~旧项~~\n   - [x] *完成*\n\n|列|值|\n|---|---:|\n|A|1|\n\n~~~text\n<script>\n~~~";
    const html = await renderToString(h(AgentMarkdown, { content }));
    for (const fragment of [
      "<blockquote>",
      "<strong>进展",
      '<ol start="3">',
      "<s>旧项",
      "<ul>",
      "checked",
      "<em>完成",
      "<table>",
      "text-align:right",
      "复制代码",
      "&lt;script&gt;",
    ])
      expect(html).toContain(fragment);
  });
  it("不嵌入远程图片和原始 HTML，只为 HTTP(S) 链接创建新窗口", async () => {
    const content =
      "<img src=x onerror=alert(1)> ![图片](https://x.test/b) [安全](https://x.test/) [本地](file:///root) [非法](javascript:alert(1))";
    const html = await renderToString(h(AgentMarkdown, { content }));
    expect(html).not.toContain("<img");
    expect(html).not.toContain('href="javascript:');
    expect(html).not.toContain('href="file:');
    expect(html).toContain('rel="noopener noreferrer"');
  });
});

describe("上下文窗口及压缩", () => {
  it("只按当前上下文或最近调用估算，不使用会话累计值", () => {
    const blocks = coalesceSessionBlocks([
      event(1, "tool", {
        type: "usage_update",
        size: 1000,
        last: { totalTokens: 250 },
        total: { totalTokens: 93612 },
      }),
    ]);
    expect(contextWindow(blocks)).toMatchObject({ estimated: true, percent: 25, used: 250 });
    expect(
      contextWindow(
        coalesceSessionBlocks([event(1, "tool", { type: "usage_update", used: 123, size: 1000 })]),
      ),
    ).toMatchObject({ estimated: false, percent: 12, used: 123 });
    expect(contextWindow(coalesceSessionBlocks([usage(8)]))?.percent).toBeUndefined();
  });
  it("收到完成通知才显示压缩成功，之后等待下一次上报", () => {
    const begin = [usage(1), event(2, "user", { operation: "compact" })];
    const start = coalesceSessionBlocks(begin);
    expect(compactionNotices(start, true).get("user-2")).toContain("正在压缩");
    expect(compactionNotices(start, false).get("user-2")).toContain("未收到");
    const end = coalesceSessionBlocks([
      ...begin,
      event(3, "status", { type: "dev.history.compacted" }),
    ]);
    expect(contextWindow(end)).toBeUndefined();
    expect([...compactionNotices(end, false).values()].filter(Boolean)).toEqual(["上下文已压缩"]);
  });
  it("区分自动压缩中途失败与分段切换", () => {
    const auto = coalesceSessionBlocks([
      usage(1),
      event(2, "status", { type: "dev.history.compacting" }),
      event(3, "error"),
      event(4, "segment"),
    ]);
    expect(compactionNotices(auto, false).get("status-2")).toContain("失败");
    expect(contextWindow(auto)).toBeUndefined();
  });
});
