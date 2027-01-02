import type { CoalescedSessionBlock } from "../definitions/types";
import { activity } from "./activity";
import { tokenizeMarkdownBlocks } from "./sessionEvents";
export interface SessionArtifact {
  id: string;
  sequence: number;
  endSequence: number;
  ordinal: number;
  kind: "计划" | "代码" | "差异";
  name: string;
  content: string;
  language: string;
  change: string;
  truncated: boolean;
}
const cache = new WeakMap<CoalescedSessionBlock, SessionArtifact[]>();
function extract(block: CoalescedSessionBlock): SessionArtifact[] {
  const previous = cache.get(block);
  if (previous) return previous;
  const results: SessionArtifact[] = [];
  const sequence = block.startSequence;
  function add(
    kind: SessionArtifact["kind"],
    name: string,
    content: string,
    language = "",
    change = "",
    truncated = false,
  ) {
    results.push({
      id: block.id + "-" + results.length,
      sequence,
      endSequence: block.endSequence,
      ordinal: results.length + 1,
      kind,
      name,
      content,
      language,
      change,
      truncated,
    });
  }
  if (block.kind === "assistant" && block.content.includes("```")) {
    for (const token of tokenizeMarkdownBlocks(block.content)) {
      if (token.kind !== "code" || !token.code.trim()) continue;
      const diff = /^(diff|patch)\b/iu.test(token.language);
      add(diff ? "差异" : "代码", token.language, token.code, token.language);
    }
  } else if (
    block.kind === "tool" &&
    block.payload &&
    (block.payload.type === "plan" ||
      block.payload.type === "turnDiff" ||
      Array.isArray(block.payload.changes))
  ) {
    const card = activity(block);
    if (card.plan && card.steps.length) {
      const body = card.steps.map((step) => "[" + step.status + "] " + step.text).join("\n");
      add(
        "计划",
        "执行计划 · " + card.status,
        [card.output, body].filter(Boolean).join("\n"),
        "",
        "",
        card.truncated,
      );
    }
    for (const change of card.changes) {
      add(
        "差异",
        change.path || "文件变更",
        change.diff,
        "diff",
        change.kind,
        change.truncated || card.truncated,
      );
    }
  }
  cache.set(block, results);
  return results;
}
export function sessionArtifacts(blocks: readonly CoalescedSessionBlock[]) {
  const results: SessionArtifact[] = [];
  for (let i = blocks.length - 1; i >= 0; i--) results.push(...extract(blocks[i]!));
  return results;
}
