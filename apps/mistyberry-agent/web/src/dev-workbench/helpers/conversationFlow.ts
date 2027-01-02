import type { CoalescedSessionBlock as Block } from "../definitions/types";

// 仅调整对话的呈现顺序，引用、搜索、审批和交接仍使用原始事件序号。
export function conversationFlow(blocks: readonly Block[], running: boolean) {
  const rows: Block[] = [];
  const groups = new Map<string, Block[]>();
  const usage = new Map<string, Block[]>();
  let reports: Block[] = [];
  let lastReply = -1;
  let group: Block[] | undefined;
  function finish(live: boolean) {
    const last = reports.at(-1);
    if (!live && last) {
      const index = lastReply >= 0 ? lastReply + 1 : rows.length;
      rows.splice(index, 0, last);
      usage.set(last.id, reports);
    }
    reports = [];
    lastReply = -1;
    group = undefined;
  }
  for (const block of blocks) {
    if (block.kind === "user" || block.kind === "segment") finish(false);
    if (block.kind === "tool" && block.payload?.type === "usage_update") {
      reports.push(block);
      continue;
    }
    if (
      block.kind === "tool" &&
      block.payload?.type !== "plan" &&
      block.payload?.type !== "turnDiff"
    ) {
      if (group) {
        group.push(block);
        const first = group[0]!;
        rows[rows.length - 1] = { ...first, endSequence: block.endSequence };
        groups.set(first.id, group);
        continue;
      }
      group = [block];
    } else group = undefined;
    if (block.kind === "assistant") lastReply = rows.length;
    rows.push(block);
  }
  finish(running);
  return { rows, groups, usage };
}
