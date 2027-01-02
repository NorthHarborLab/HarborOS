import { isDesktopCliEngine } from "@mistyberry/desktop-sdk";
import type {
  CoalescedSessionBlock,
  DesktopDevEngineKind,
  DesktopDevSessionEvent,
  InlineMarkdownSegment,
  MarkdownBlockToken,
} from "../definitions/types";

// 按服务端分段还原每条回复的来源。最新分段可能先于会话列表到达。
export function replyEngines(blocks: readonly CoalescedSessionBlock[]) {
  const engines = new Map<number, DesktopDevEngineKind>();
  const first = blocks.find((block) => block.kind === "segment");
  if (!first) return engines;
  let engine = first.payload?.sourceEngine;
  for (const block of blocks) {
    if (block.kind === "segment") engine = block.payload?.targetEngine;
    if (block.kind === "assistant" && (isDesktopCliEngine(engine) || engine === "custom"))
      engines.set(block.startSequence, engine);
  }
  return engines;
}

/**
 * 按单调递增 sequence 合并历史与实时增量会话事件，严格去重并升序排列。
 */
export function mergeSessionEvents(
  existing: readonly DesktopDevSessionEvent[],
  incoming: readonly DesktopDevSessionEvent[],
): {
  events: DesktopDevSessionEvent[];
  latestSequence: number;
} {
  const bySequence = new Map<number, DesktopDevSessionEvent>();

  for (const item of existing) {
    if (!Number.isFinite(item.sequence) || item.sequence <= 0) continue;
    bySequence.set(item.sequence, item);
  }

  for (const item of incoming) {
    if (!Number.isFinite(item.sequence) || item.sequence <= 0) continue;
    const prev = bySequence.get(item.sequence);
    if (!prev) {
      bySequence.set(item.sequence, item);
      continue;
    }
    bySequence.set(item.sequence, {
      ...prev,
      ...item,
      id: item.id ?? prev.id,
      sessionId: item.sessionId ?? prev.sessionId,
      toolName: item.toolName ?? prev.toolName,
      approvalId: item.approvalId ?? prev.approvalId,
      payload: item.payload ?? prev.payload,
      metadata: item.metadata ?? prev.metadata,
      createdAt: item.createdAt || prev.createdAt,
    });
  }

  const events = Array.from(bySequence.values()).sort((a, b) => a.sequence - b.sequence);
  const latestSequence = events.length > 0 ? events[events.length - 1]!.sequence : 0;
  return { events, latestSequence };
}

function toolId(payload: DesktopDevSessionEvent["payload"]): string | null {
  if (!payload) return null;
  const values = [payload.toolCallId, payload.itemId, "jsonrpc" in payload ? null : payload.id];
  const params = payload.params;
  if (params && typeof params === "object" && !Array.isArray(params)) {
    if ("itemId" in params) values.push(params.itemId);
    if ("item" in params && params.item && typeof params.item === "object" && "id" in params.item)
      values.push(params.item.id);
  }
  return values.find((item): item is string => typeof item === "string" && !!item) ?? null;
}
function joinTool(last: CoalescedSessionBlock, event: DesktopDevSessionEvent) {
  const source = last.payload,
    next = event.payload;
  if (!next || !source || next.receipt || source.receipt) return false;
  if (
    ["usage_update", "plan", "turnDiff"].includes(String(next.type)) &&
    source.type === next.type
  ) {
    last.payload = next;
    last.content = event.content;
    return true;
  }
  const id = toolId(source);
  if (!id || id !== toolId(next)) return false;
  const delta =
    next.type === "toolOutput" ||
    (typeof next.method === "string" && /Delta|progress/u.test(next.method));
  if (delta) {
    const separator =
      last.output !== undefined || last.content.endsWith("\n") || event.content.startsWith("\n")
        ? ""
        : "\n";
    last.output = (last.output ?? "") + event.content;
    last.content += separator + event.content;
    if (next.truncated) last.payload = { ...source, truncated: true };
  } else {
    const merged = { ...source, ...next };
    for (const key of ["title", "status", "aggregatedOutput"])
      if (!next[key] && source[key]) merged[key] = source[key];
    if (Array.isArray(source.changes) && (!Array.isArray(next.changes) || !next.changes.length))
      merged.changes = source.changes;
    if (source.truncated) merged.truncated = true;
    last.payload = merged;
    if (typeof merged.title === "string") last.toolName = merged.title;
    if (last.content !== event.content && next.type !== "tool_call_update")
      last.content += "\n" + event.content;
  }
  return true;
}
export function resolveToolDisplayName(event: DesktopDevSessionEvent): string {
  if (event.toolName && event.toolName.trim()) return event.toolName.trim();
  const payload = event.payload;
  if (payload) {
    if (typeof payload.title === "string" && payload.title) return payload.title;
    if (typeof payload.tool === "string" && payload.tool) return payload.tool;
    if (typeof payload.tool_name === "string" && payload.tool_name.trim()) {
      return payload.tool_name.trim();
    }
    if (typeof payload.name === "string" && payload.name.trim()) {
      return payload.name.trim();
    }
    if (typeof payload.command === "string" && payload.command.trim()) {
      return payload.command.trim();
    }
  }
  return "CLI 工具调用";
}

/**
 * 将单调有序的细粒度流式 delta 事件聚合为可折叠思考块、Markdown 回复块与工具执行卡片。
 */
export function coalesceSessionBlocks(
  events: readonly DesktopDevSessionEvent[],
  previous: readonly CoalescedSessionBlock[] = [],
): CoalescedSessionBlock[] {
  const blocks = previous.slice();
  const tail = blocks.at(-1);
  if (tail) blocks[blocks.length - 1] = { ...tail };

  for (const event of events) {
    const last = blocks[blocks.length - 1];

    if (
      last &&
      (event.kind === "thinking" || event.kind === "assistant") &&
      last.kind === event.kind
    ) {
      last.content += event.content;
      last.endSequence = event.sequence;
      last.eventCount += 1;
      if (event.payload) last.payload = event.payload;
      continue;
    }

    if (last && event.kind === "tool" && last.kind === "tool" && joinTool(last, event)) {
      last.endSequence = event.sequence;
      last.eventCount++;
      continue;
    }
    blocks.push({
      id: `${event.kind}-${event.sequence}`,
      kind: event.kind,
      startSequence: event.sequence,
      endSequence: event.sequence,
      content: event.content,
      ...(event.payload?.type === "toolOutput" ? { output: event.content } : {}),
      toolName: event.kind === "tool" ? resolveToolDisplayName(event) : event.toolName,
      approvalId: event.approvalId,
      payload: event.payload,
      createdAt: event.createdAt,
      eventCount: 1,
    });
  }

  return blocks;
}

/**
 * 解析单行内联 Markdown（行内代码与加粗），零 v-html 注入风险。
 */
export function tokenizeInlineSegments(source: string): InlineMarkdownSegment[] {
  if (!source) return [];
  const segments: InlineMarkdownSegment[] = [];
  const pattern = /(`[^`\n]+`|\*\*[^*\n]+\*\*)/g;
  let lastIndex = 0;

  for (const match of source.matchAll(pattern)) {
    const idx = match.index ?? 0;
    if (idx > lastIndex) {
      segments.push({ kind: "text", text: source.slice(lastIndex, idx) });
    }
    const token = match[0];
    if (token.startsWith("`") && token.endsWith("`") && token.length >= 2) {
      segments.push({ kind: "code", text: token.slice(1, -1) });
    } else if (token.startsWith("**") && token.endsWith("**") && token.length >= 4) {
      segments.push({ kind: "bold", text: token.slice(2, -2) });
    } else {
      segments.push({ kind: "text", text: token });
    }
    lastIndex = idx + token.length;
  }

  if (lastIndex < source.length) {
    segments.push({ kind: "text", text: source.slice(lastIndex) });
  }

  return segments;
}

/**
 * 将助手 Markdown 回复安全拆分为标题、段落、列表与围栏代码块 AST。
 */
export function tokenizeMarkdownBlocks(source: string): MarkdownBlockToken[] {
  const normalized = source.replace(/\r\n/g, "\n");
  if (!normalized.trim()) return [];

  const lines = normalized.split("\n");
  const blocks: MarkdownBlockToken[] = [];
  let index = 0;

  while (index < lines.length) {
    const line = lines[index] ?? "";
    const trimmed = line.trim();

    if (!trimmed) {
      index += 1;
      continue;
    }

    if (trimmed.startsWith("```")) {
      const language = trimmed.slice(3).trim() || "text";
      const codeLines: string[] = [];
      index += 1;
      while (index < lines.length) {
        const current = lines[index] ?? "";
        if (current.trim().startsWith("```")) {
          index += 1;
          break;
        }
        codeLines.push(current);
        index += 1;
      }
      blocks.push({
        kind: "code",
        language,
        code: codeLines.join("\n"),
      });
      continue;
    }

    const headingMatch = /^(#{1,6})\s+(.+)$/.exec(trimmed);
    if (headingMatch) {
      const hashes = headingMatch[1]?.length ?? 1;
      const level: 1 | 2 | 3 = hashes === 1 ? 1 : hashes === 2 ? 2 : 3;
      blocks.push({
        kind: "heading",
        level,
        segments: tokenizeInlineSegments(headingMatch[2] ?? ""),
      });
      index += 1;
      continue;
    }

    const unorderedMatch = /^[-*+]\s+(.+)$/.exec(trimmed);
    const orderedMatch = /^\d+\.\s+(.+)$/.exec(trimmed);
    if (unorderedMatch || orderedMatch) {
      const ordered = Boolean(orderedMatch);
      const items: InlineMarkdownSegment[][] = [];
      while (index < lines.length) {
        const itemTrimmed = (lines[index] ?? "").trim();
        const itemMatch = ordered
          ? /^\d+\.\s+(.+)$/.exec(itemTrimmed)
          : /^[-*+]\s+(.+)$/.exec(itemTrimmed);
        if (!itemMatch) break;
        items.push(tokenizeInlineSegments(itemMatch[1] ?? ""));
        index += 1;
      }
      blocks.push({ kind: "list", ordered, items });
      continue;
    }

    const paragraphLines: string[] = [];
    while (index < lines.length) {
      const current = lines[index] ?? "";
      const curTrimmed = current.trim();
      if (
        !curTrimmed ||
        curTrimmed.startsWith("```") ||
        /^(#{1,6})\s+/.test(curTrimmed) ||
        /^[-*+]\s+/.test(curTrimmed) ||
        /^\d+\.\s+/.test(curTrimmed)
      ) {
        break;
      }
      paragraphLines.push(current);
      index += 1;
    }
    blocks.push({
      kind: "paragraph",
      segments: tokenizeInlineSegments(paragraphLines.join("\n")),
    });
  }

  return blocks;
}
