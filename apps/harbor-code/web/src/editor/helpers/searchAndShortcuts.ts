import type { DesktopDevEditorSearchLineMatch, QuickOpenCandidate } from "../definitions/types";

export type CodeStudioShortcutAction =
  | "quick-open"
  | "save"
  | "save-all"
  | "global-search"
  | "toggle-diff"
  | "navigate-back"
  | "navigate-forward";

export interface ShortcutKeyLike {
  key: string;
  ctrlKey: boolean;
  metaKey: boolean;
  shiftKey: boolean;
  altKey: boolean;
}

export function matchCodeStudioShortcut(event: ShortcutKeyLike): CodeStudioShortcutAction | null {
  if (event.altKey && !event.ctrlKey && !event.metaKey && !event.shiftKey) {
    if (event.key === "ArrowLeft") return "navigate-back";
    if (event.key === "ArrowRight") return "navigate-forward";
    return null;
  }
  const mod = event.ctrlKey || event.metaKey;
  if (!mod || event.altKey) return null;
  const lower = event.key.toLowerCase();
  if (lower === "p" && !event.shiftKey) return "quick-open";
  if (lower === "s" && !event.shiftKey) return "save";
  if (lower === "s" && event.shiftKey) return "save-all";
  if (lower === "f" && event.shiftKey) return "global-search";
  if (lower === "d" && event.shiftKey) return "toggle-diff";
  return null;
}

export interface HighlightedLineSegments {
  before: string;
  match: string;
  after: string;
}

export function splitSearchMatchPreview(
  item: DesktopDevEditorSearchLineMatch,
): HighlightedLineSegments {
  const text = item.lineText ?? "";
  const startIndex = Math.max(0, Math.min(text.length, (item.column ?? 1) - 1));
  const length = Math.max(0, Math.min(text.length - startIndex, item.matchLength ?? 0));
  return {
    before: text.slice(0, startIndex),
    match: text.slice(startIndex, startIndex + length),
    after: text.slice(startIndex + length),
  };
}

export function toMonacoRevealTarget(item: {
  line?: number;
  column?: number;
  matchLength?: number;
}): {
  lineNumber: number;
  column: number;
  endColumn: number;
} {
  const lineNumber =
    typeof item.line === "number" && Number.isFinite(item.line) && item.line >= 1
      ? Math.floor(item.line)
      : 1;
  const column =
    typeof item.column === "number" && Number.isFinite(item.column) && item.column >= 1
      ? Math.floor(item.column)
      : 1;
  const span =
    typeof item.matchLength === "number" &&
    Number.isFinite(item.matchLength) &&
    item.matchLength > 0
      ? Math.floor(item.matchLength)
      : 0;
  return {
    lineNumber,
    column,
    endColumn: column + span,
  };
}

export function filterQuickOpenCandidates(
  candidates: readonly QuickOpenCandidate[],
  rawQuery: string,
  limit = 60,
): QuickOpenCandidate[] {
  const query = rawQuery.trim().toLowerCase().replace(/\\/g, "/");
  if (!query) {
    return [...candidates]
      .sort((a, b) => {
        if (a.isOpenTab !== b.isOpenTab) return a.isOpenTab ? -1 : 1;
        return a.relativePath.localeCompare(b.relativePath);
      })
      .slice(0, limit);
  }

  const scored: Array<{ item: QuickOpenCandidate; score: number }> = [];
  for (const item of candidates) {
    const lowerName = item.name.toLowerCase();
    const lowerPath = item.relativePath.toLowerCase();
    let score = -1;
    if (lowerPath === query || lowerName === query) {
      score = 1000;
    } else if (lowerName.startsWith(query)) {
      score = 800 - lowerName.length;
    } else if (lowerName.includes(query)) {
      score = 600 - lowerName.indexOf(query);
    } else if (lowerPath.includes(query)) {
      score = 400 - lowerPath.indexOf(query);
    } else if (isSubsequenceMatch(query, lowerPath)) {
      score = 200 - lowerPath.length;
    }
    if (score >= 0) {
      if (item.isOpenTab) score += 25;
      scored.push({ item, score });
    }
  }

  return scored
    .sort((a, b) => b.score - a.score || a.item.relativePath.localeCompare(b.item.relativePath))
    .slice(0, limit)
    .map((entry) => entry.item);
}

function isSubsequenceMatch(needle: string, haystack: string): boolean {
  let nIdx = 0;
  for (let hIdx = 0; hIdx < haystack.length && nIdx < needle.length; hIdx += 1) {
    if (haystack[hIdx] === needle[nIdx]) {
      nIdx += 1;
    }
  }
  return nIdx === needle.length;
}
