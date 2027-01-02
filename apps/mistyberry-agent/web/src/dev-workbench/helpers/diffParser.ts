import type { ParsedDiffFile, ParsedDiffLine, ParsedUnifiedDiff } from "../definitions/types";

const HUNK_HEADER_PATTERN = /^@@\s+-(\d+)(?:,(\d+))?\s+\+(\d+)(?:,(\d+))?\s+@@(.*)$/;

function stripGitPrefix(rawPath: string): string | null {
  const trimmed = rawPath.trim().split("\t")[0]?.trim() ?? "";
  if (!trimmed || trimmed === "/dev/null") return null;
  if (trimmed.startsWith("a/") || trimmed.startsWith("b/")) {
    return trimmed.slice(2);
  }
  return trimmed;
}

/**
 * 解析标准 Git Unified Diff 文本为带双栏精确行号、区块头与增删统计的结构化行序列。
 */
export function parseUnifiedDiff(rawDiff: string): ParsedUnifiedDiff {
  if (!rawDiff || !rawDiff.trim()) {
    return {
      files: [],
      lines: [],
      additions: 0,
      deletions: 0,
      isEmpty: true,
    };
  }

  const normalized = rawDiff.replace(/\r\n/g, "\n");
  const rawLines = normalized.split("\n");
  if (rawLines.length > 0 && rawLines[rawLines.length - 1] === "") {
    rawLines.pop();
  }

  const files: ParsedDiffFile[] = [];
  const allLines: ParsedDiffLine[] = [];
  let currentFile: ParsedDiffFile | null = null;
  let oldCursor = 0;
  let newCursor = 0;
  let inHunk = false;
  let totalAdditions = 0;
  let totalDeletions = 0;

  const ensureCurrentFile = (header: string): ParsedDiffFile => {
    if (!currentFile) {
      currentFile = {
        header,
        oldPath: null,
        newPath: null,
        additions: 0,
        deletions: 0,
        lines: [],
      };
      files.push(currentFile);
    }
    return currentFile;
  };

  for (let i = 0; i < rawLines.length; i += 1) {
    const raw = rawLines[i] ?? "";

    if (raw.startsWith("diff --git ")) {
      currentFile = {
        header: raw,
        oldPath: null,
        newPath: null,
        additions: 0,
        deletions: 0,
        lines: [],
      };
      files.push(currentFile);
      inHunk = false;
      const entry: ParsedDiffLine = {
        index: allLines.length,
        kind: "meta",
        oldLine: null,
        newLine: null,
        prefix: "",
        content: raw,
        raw,
      };
      currentFile.lines.push(entry);
      allLines.push(entry);
      continue;
    }

    if (!inHunk && raw.startsWith("--- ")) {
      const file = ensureCurrentFile(raw);
      file.oldPath = stripGitPrefix(raw.slice(4));
      const entry: ParsedDiffLine = {
        index: allLines.length,
        kind: "meta",
        oldLine: null,
        newLine: null,
        prefix: "---",
        content: raw.slice(4),
        raw,
      };
      file.lines.push(entry);
      allLines.push(entry);
      continue;
    }

    if (!inHunk && raw.startsWith("+++ ")) {
      const file = ensureCurrentFile(raw);
      file.newPath = stripGitPrefix(raw.slice(4));
      const entry: ParsedDiffLine = {
        index: allLines.length,
        kind: "meta",
        oldLine: null,
        newLine: null,
        prefix: "+++",
        content: raw.slice(4),
        raw,
      };
      file.lines.push(entry);
      allLines.push(entry);
      continue;
    }

    const hunkMatch = HUNK_HEADER_PATTERN.exec(raw);
    if (hunkMatch) {
      const file = ensureCurrentFile(raw);
      oldCursor = Number(hunkMatch[1] ?? 0);
      newCursor = Number(hunkMatch[3] ?? 0);
      inHunk = true;
      const entry: ParsedDiffLine = {
        index: allLines.length,
        kind: "hunk",
        oldLine: null,
        newLine: null,
        prefix: "@@",
        content: raw,
        raw,
      };
      file.lines.push(entry);
      allLines.push(entry);
      continue;
    }

    const file = ensureCurrentFile("diff");
    if (!inHunk) {
      const entry: ParsedDiffLine = {
        index: allLines.length,
        kind: "meta",
        oldLine: null,
        newLine: null,
        prefix: "",
        content: raw,
        raw,
      };
      file.lines.push(entry);
      allLines.push(entry);
      continue;
    }

    if (raw.startsWith("+") && !raw.startsWith("+++ ")) {
      const entry: ParsedDiffLine = {
        index: allLines.length,
        kind: "add",
        oldLine: null,
        newLine: newCursor,
        prefix: "+",
        content: raw.slice(1),
        raw,
      };
      newCursor += 1;
      file.additions += 1;
      totalAdditions += 1;
      file.lines.push(entry);
      allLines.push(entry);
      continue;
    }

    if (raw.startsWith("-") && !raw.startsWith("--- ")) {
      const entry: ParsedDiffLine = {
        index: allLines.length,
        kind: "del",
        oldLine: oldCursor,
        newLine: null,
        prefix: "-",
        content: raw.slice(1),
        raw,
      };
      oldCursor += 1;
      file.deletions += 1;
      totalDeletions += 1;
      file.lines.push(entry);
      allLines.push(entry);
      continue;
    }

    if (raw.startsWith("\\")) {
      const entry: ParsedDiffLine = {
        index: allLines.length,
        kind: "meta",
        oldLine: null,
        newLine: null,
        prefix: "\\",
        content: raw.slice(1).trim(),
        raw,
      };
      file.lines.push(entry);
      allLines.push(entry);
      continue;
    }

    const entry: ParsedDiffLine = {
      index: allLines.length,
      kind: "context",
      oldLine: oldCursor,
      newLine: newCursor,
      prefix: " ",
      content: raw.startsWith(" ") ? raw.slice(1) : raw,
      raw,
    };
    oldCursor += 1;
    newCursor += 1;
    file.lines.push(entry);
    allLines.push(entry);
  }

  return {
    files,
    lines: allLines,
    additions: totalAdditions,
    deletions: totalDeletions,
    isEmpty: allLines.length === 0,
  };
}

export { categorizeGitFiles } from "@mistyberry/dev-editor/helpers/gitReview";
