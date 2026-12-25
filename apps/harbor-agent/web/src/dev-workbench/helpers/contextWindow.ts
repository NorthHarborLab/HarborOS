import type { CoalescedSessionBlock as Block } from "../definitions/types";

function count(raw: unknown) {
  return typeof raw === "number" && Number.isSafeInteger(raw) && raw >= 0 ? raw : undefined;
}
export function contextWindow(blocks: readonly Block[]) {
  for (let i = blocks.length - 1; i >= 0; i--) {
    const block = blocks[i]!;
    const data = block.payload;
    if (block.kind === "segment" || data?.type === "dev.history.compacted") break;
    if (data?.type !== "usage_update") continue;
    const last = data.last;
    const recent =
      last && typeof last === "object" && "totalTokens" in last
        ? count(last.totalTokens)
        : undefined;
    const size = count(data.size) || undefined;
    const actual = count(data.used);
    const used = actual ?? (size ? recent : undefined);
    const percent =
      size && used != null ? Math.min(100, Math.round((100 * used) / size)) : undefined;
    return { size, used, recent, percent, estimated: actual == null && used != null };
  }
  return undefined;
}
export function compactionNotices(blocks: readonly Block[], running: boolean) {
  const notices = new Map<string, string>();
  let pending: string | undefined;
  function finish() {
    if (pending) notices.set(pending, "压缩请求已结束，未收到完成通知");
    pending = undefined;
  }
  for (const block of blocks) {
    const type = block.payload?.type;
    if (block.kind === "user" || block.kind === "segment") finish();
    if (
      (block.kind === "user" && block.payload?.operation === "compact") ||
      type === "dev.history.compacting"
    ) {
      pending = block.id;
      notices.set(pending, "正在压缩上下文…");
    } else if (type === "dev.history.compacted") {
      notices.set(block.id, "上下文已压缩");
      if (pending) notices.set(pending, "");
      pending = undefined;
    } else if (pending && block.kind === "error") {
      notices.set(pending, "上下文压缩失败");
      pending = undefined;
    }
  }
  if (!running) finish();
  return notices;
}
