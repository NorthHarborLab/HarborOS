import {
  highlightCode,
  normalizeHighlightLanguage,
  type HighlightedLine,
  type HighlightLanguage,
} from "./syntaxHighlight";

export type MarkdownTableAlign = "left" | "center" | "right" | null;

export type MarkdownAlertKind = "note" | "tip" | "important" | "warning" | "caution";

export type MarkdownInline =
  | { kind: "text"; text: string }
  | { kind: "bold"; children: MarkdownInline[] }
  | { kind: "italic"; children: MarkdownInline[] }
  | { kind: "strikethrough"; children: MarkdownInline[] }
  | { kind: "code"; text: string }
  | { kind: "link"; href: string; title?: string; children: MarkdownInline[] }
  | { kind: "image"; src: string; alt: string; title?: string }
  | { kind: "linebreak" };

export interface MarkdownListItem {
  checked: boolean | null;
  children: MarkdownInline[];
  blocks: MarkdownBlock[];
}

export type MarkdownBlock =
  | {
      kind: "heading";
      level: 1 | 2 | 3 | 4 | 5 | 6;
      id: string;
      children: MarkdownInline[];
    }
  | {
      kind: "paragraph";
      children: MarkdownInline[];
    }
  | {
      kind: "code";
      language: HighlightLanguage;
      rawLanguage: string;
      code: string;
      lines: HighlightedLine[];
    }
  | {
      kind: "table";
      alignments: MarkdownTableAlign[];
      headers: MarkdownInline[][];
      rows: MarkdownInline[][][];
    }
  | {
      kind: "alert";
      alertType: MarkdownAlertKind;
      title: string;
      blocks: MarkdownBlock[];
    }
  | {
      kind: "blockquote";
      blocks: MarkdownBlock[];
    }
  | {
      kind: "list";
      ordered: boolean;
      start: number;
      items: MarkdownListItem[];
    }
  | {
      kind: "hr";
    };

const ALERT_TITLES: Readonly<Record<MarkdownAlertKind, string>> = {
  note: "说明",
  tip: "提示",
  important: "重要",
  warning: "警告",
  caution: "高危注意",
};

/**
 * Validates and normalizes a Markdown link/image URL.
 * Permits `http://`, `https://`, `mailto:`, `#anchor`, and safe relative paths.
 * Strictly blocks `javascript:`, `data:`, `vbscript:`, `blob:`, `file:`, control-char obfuscation,
 * and protocol-relative `//` URLs.
 */
export function sanitizeMarkdownUrl(rawUrl: string): string | null {
  const trimmed = rawUrl.trim();
  if (!trimmed) return null;

  // Strip ASCII control chars & whitespace to defeat `java\tscript:` / `\x01javascript:` bypasses
  let compact = "";
  for (let i = 0; i < trimmed.length; i++) {
    const code = trimmed.charCodeAt(i);
    if (code > 0x20 && code !== 0x7f) {
      compact += trimmed[i]!;
    }
  }
  if (!compact) return null;

  // Also check percent-decoded prefix for `%6a%61%76%61script:` tricks
  let decodedProbe = compact;
  try {
    decodedProbe = decodeURIComponent(compact);
  } catch {
    // Keep raw compact string when malformed percent sequence is present
  }
  const normalizedProbe = decodedProbe.replace(/[\s\p{Cc}]+/gu, "").toLowerCase();

  if (
    normalizedProbe.startsWith("javascript:") ||
    normalizedProbe.startsWith("data:") ||
    normalizedProbe.startsWith("vbscript:") ||
    normalizedProbe.startsWith("file:") ||
    normalizedProbe.startsWith("blob:")
  ) {
    return null;
  }

  if (trimmed.startsWith("#")) {
    return trimmed;
  }

  if (trimmed.startsWith("//")) {
    return null;
  }

  const schemeMatch = /^([a-zA-Z][a-zA-Z0-9+.-]*):(.*)$/.exec(compact);
  if (schemeMatch) {
    const scheme = schemeMatch[1]!.toLowerCase();
    const rest = schemeMatch[2]!;
    if ((scheme === "http" || scheme === "https") && rest.startsWith("//") && rest.length > 2) {
      return trimmed;
    }
    if (scheme === "mailto" && rest.length > 0 && !rest.startsWith("//")) {
      return trimmed;
    }
    return null;
  }

  // Relative path with no scheme colon before first `/`, `?`, or `#`
  const firstDelimiter = trimmed.search(/[/?#]/);
  const colonIdx = trimmed.indexOf(":");
  if (colonIdx !== -1 && (firstDelimiter === -1 || colonIdx < firstDelimiter)) {
    return null;
  }

  return trimmed;
}

export function isSafeMarkdownUrl(rawUrl: string): boolean {
  return sanitizeMarkdownUrl(rawUrl) !== null;
}

function appendTextInline(list: MarkdownInline[], text: string): void {
  if (!text) return;
  const last = list[list.length - 1];
  if (last && last.kind === "text") {
    last.text += text;
  } else {
    list.push({ kind: "text", text });
  }
}

function parseLinkTarget(
  src: string,
  openParenIndex: number,
): { url: string; title?: string; nextIndex: number } | null {
  if (src[openParenIndex] !== "(") return null;
  const len = src.length;
  let i = openParenIndex + 1;
  while (i < len && (src[i] === " " || src[i] === "\t")) i++;
  if (i >= len) return null;

  let rawUrl = "";
  if (src[i] === "<") {
    const closeAngle = src.indexOf(">", i + 1);
    if (closeAngle === -1) return null;
    rawUrl = src.slice(i + 1, closeAngle);
    i = closeAngle + 1;
  } else {
    let parenDepth = 0;
    const urlStart = i;
    while (i < len) {
      const ch = src[i]!;
      if (ch === "\\") {
        i += 2;
        continue;
      }
      if (ch === " " || ch === "\t") break;
      if (ch === "(") {
        parenDepth++;
      } else if (ch === ")") {
        if (parenDepth === 0) break;
        parenDepth--;
      }
      i++;
    }
    rawUrl = src.slice(urlStart, i);
  }

  while (i < len && (src[i] === " " || src[i] === "\t")) i++;
  let title: string | undefined;
  if (i < len && (src[i] === '"' || src[i] === "'")) {
    const quote = src[i]!;
    const closeQuote = src.indexOf(quote, i + 1);
    if (closeQuote === -1) return null;
    title = src.slice(i + 1, closeQuote);
    i = closeQuote + 1;
    while (i < len && (src[i] === " " || src[i] === "\t")) i++;
  }

  if (i >= len || src[i] !== ")") return null;
  return {
    url: rawUrl,
    ...(title !== undefined ? { title } : {}),
    nextIndex: i + 1,
  };
}

function findMatchingBracket(src: string, openBracketIndex: number): number {
  let depth = 0;
  let i = openBracketIndex;
  while (i < src.length) {
    const ch = src[i]!;
    if (ch === "\\") {
      i += 2;
      continue;
    }
    if (ch === "`") {
      let ticks = 1;
      while (src[i + ticks] === "`") ticks++;
      const closeTicks = src.indexOf("`".repeat(ticks), i + ticks);
      if (closeTicks !== -1) {
        i = closeTicks + ticks;
        continue;
      }
    }
    if (ch === "[") {
      depth++;
    } else if (ch === "]") {
      depth--;
      if (depth === 0) return i;
    }
    i++;
  }
  return -1;
}

export function parseMarkdownInlines(text: string): MarkdownInline[] {
  const out: MarkdownInline[] = [];
  const len = text.length;
  let i = 0;

  while (i < len) {
    const ch = text[i]!;

    // Hard line break (`  \n` or `\\\n` already joined in paragraph lines)
    if (ch === "\n") {
      out.push({ kind: "linebreak" });
      i++;
      continue;
    }

    // Backslash escape for punctuation
    if (ch === "\\" && i + 1 < len) {
      const next = text[i + 1]!;
      if (next === "\n") {
        out.push({ kind: "linebreak" });
        i += 2;
        continue;
      }
      if ("\\`*_{}[]()#+-.!|~>".includes(next)) {
        appendTextInline(out, next);
        i += 2;
        continue;
      }
    }

    // Inline code span (`...` or ``...``)
    if (ch === "`") {
      let tickCount = 1;
      while (i + tickCount < len && text[i + tickCount] === "`") tickCount++;
      const delimiter = "`".repeat(tickCount);
      let searchFrom = i + tickCount;
      let foundClose = -1;
      while (searchFrom < len) {
        const candidate = text.indexOf(delimiter, searchFrom);
        if (candidate === -1) break;
        if (text[candidate + tickCount] !== "`") {
          foundClose = candidate;
          break;
        }
        let skip = candidate + tickCount;
        while (skip < len && text[skip] === "`") skip++;
        searchFrom = skip;
      }
      if (foundClose !== -1) {
        let codeContent = text.slice(i + tickCount, foundClose);
        if (
          codeContent.length >= 2 &&
          codeContent.startsWith(" ") &&
          codeContent.endsWith(" ") &&
          codeContent.trim().length > 0
        ) {
          codeContent = codeContent.slice(1, -1);
        }
        out.push({ kind: "code", text: codeContent });
        i = foundClose + tickCount;
        continue;
      }
      appendTextInline(out, delimiter);
      i += tickCount;
      continue;
    }

    // Image `![alt](url "title")`
    if (ch === "!" && text[i + 1] === "[") {
      const closeBracket = findMatchingBracket(text, i + 1);
      if (closeBracket !== -1 && text[closeBracket + 1] === "(") {
        const target = parseLinkTarget(text, closeBracket + 1);
        if (target) {
          const alt = text.slice(i + 2, closeBracket);
          const safeSrc = sanitizeMarkdownUrl(target.url);
          if (safeSrc) {
            out.push({
              kind: "image",
              src: safeSrc,
              alt,
              ...(target.title !== undefined ? { title: target.title } : {}),
            });
          } else {
            appendTextInline(out, alt || "[图片]");
          }
          i = target.nextIndex;
          continue;
        }
      }
    }

    // Link `[label](url "title")`
    if (ch === "[") {
      const closeBracket = findMatchingBracket(text, i);
      if (closeBracket !== -1 && text[closeBracket + 1] === "(") {
        const target = parseLinkTarget(text, closeBracket + 1);
        if (target) {
          const labelText = text.slice(i + 1, closeBracket);
          const labelChildren = parseMarkdownInlines(labelText);
          const safeHref = sanitizeMarkdownUrl(target.url);
          if (safeHref) {
            out.push({
              kind: "link",
              href: safeHref,
              ...(target.title !== undefined ? { title: target.title } : {}),
              children:
                labelChildren.length > 0 ? labelChildren : [{ kind: "text", text: safeHref }],
            });
          } else {
            for (const child of labelChildren) {
              if (child.kind === "text") {
                appendTextInline(out, child.text);
              } else {
                out.push(child);
              }
            }
          }
          i = target.nextIndex;
          continue;
        }
      }
    }

    // Autolink `<https://...>` or `<mailto:...>`
    if (ch === "<") {
      const closeAngle = text.indexOf(">", i + 1);
      if (closeAngle !== -1 && closeAngle - i <= 256) {
        const inner = text.slice(i + 1, closeAngle);
        if (/^(?:https?:\/\/|mailto:)[^\s<>]+$/i.test(inner)) {
          const safeHref = sanitizeMarkdownUrl(inner);
          if (safeHref) {
            const label = inner.replace(/^mailto:/i, "");
            out.push({
              kind: "link",
              href: safeHref,
              children: [{ kind: "text", text: label }],
            });
            i = closeAngle + 1;
            continue;
          }
        }
      }
    }

    // Strikethrough `~~...~~`
    if (text.startsWith("~~", i) && text[i + 2] !== "~" && text[i + 2] !== " ") {
      const closeIdx = findClosingDelimiter(text, i + 2, "~~");
      if (closeIdx !== -1) {
        out.push({
          kind: "strikethrough",
          children: parseMarkdownInlines(text.slice(i + 2, closeIdx)),
        });
        i = closeIdx + 2;
        continue;
      }
    }

    // Bold `**...**` or `__...__`
    if (
      (text.startsWith("**", i) || text.startsWith("__", i)) &&
      text[i + 2] !== undefined &&
      text[i + 2] !== " " &&
      text[i + 2] !== "\t"
    ) {
      const marker = text.slice(i, i + 2);
      if (marker === "__" && i > 0 && /\w/.test(text[i - 1]!)) {
        appendTextInline(out, "__");
        i += 2;
        continue;
      }
      const closeIdx = findClosingDelimiter(text, i + 2, marker);
      if (closeIdx !== -1) {
        out.push({
          kind: "bold",
          children: parseMarkdownInlines(text.slice(i + 2, closeIdx)),
        });
        i = closeIdx + 2;
        continue;
      }
    }

    // Italic `*...*` or `_..._`
    if (
      (ch === "*" || ch === "_") &&
      text[i + 1] !== undefined &&
      text[i + 1] !== ch &&
      text[i + 1] !== " " &&
      text[i + 1] !== "\t"
    ) {
      if (ch === "_" && i > 0 && /\w/.test(text[i - 1]!)) {
        appendTextInline(out, "_");
        i++;
        continue;
      }
      const closeIdx = findSingleEmphasisClose(text, i + 1, ch);
      if (closeIdx !== -1) {
        out.push({
          kind: "italic",
          children: parseMarkdownInlines(text.slice(i + 1, closeIdx)),
        });
        i = closeIdx + 1;
        continue;
      }
    }

    appendTextInline(out, ch);
    i++;
  }

  return out;
}

function findClosingDelimiter(src: string, start: number, delimiter: string): number {
  let i = start;
  while (i < src.length) {
    if (src[i] === "\\") {
      i += 2;
      continue;
    }
    if (src[i] === "`") {
      const closeTick = src.indexOf("`", i + 1);
      if (closeTick !== -1) {
        i = closeTick + 1;
        continue;
      }
    }
    if (src.startsWith(delimiter, i) && src[i - 1] !== " " && src[i - 1] !== "\t") {
      return i;
    }
    i++;
  }
  return -1;
}

function findSingleEmphasisClose(src: string, start: number, marker: string): number {
  let i = start;
  while (i < src.length) {
    if (src[i] === "\\") {
      i += 2;
      continue;
    }
    if (src[i] === "`") {
      const closeTick = src.indexOf("`", i + 1);
      if (closeTick !== -1) {
        i = closeTick + 1;
        continue;
      }
    }
    if (src[i] === marker && src[i + 1] === marker) {
      const skipBold = findClosingDelimiter(src, i + 2, marker + marker);
      if (skipBold !== -1) {
        i = skipBold + 2;
        continue;
      }
      i += 2;
      continue;
    }
    if (src[i] === marker && src[i - 1] !== " " && src[i - 1] !== "\t") {
      if (marker === "_" && i + 1 < src.length && /\w/.test(src[i + 1]!)) {
        i++;
        continue;
      }
      return i;
    }
    i++;
  }
  return -1;
}

function flattenInlineText(inlines: MarkdownInline[]): string {
  let out = "";
  for (const node of inlines) {
    if (node.kind === "text" || node.kind === "code") {
      out += node.text;
    } else if (node.kind === "image") {
      out += node.alt;
    } else if (node.kind === "linebreak") {
      out += " ";
    } else {
      out += flattenInlineText(node.children);
    }
  }
  return out;
}

function slugifyHeading(text: string, usedSlugs: Map<string, number>): string {
  const base =
    text
      .trim()
      .toLowerCase()
      .replace(/[^\p{L}\p{N}\s_-]/gu, "")
      .replace(/\s+/g, "-")
      .replace(/-+/g, "-")
      .replace(/^-|-$/g, "") || "section";
  const count = usedSlugs.get(base) ?? 0;
  usedSlugs.set(base, count + 1);
  return count === 0 ? base : `${base}-${count}`;
}

function isHorizontalRule(line: string): boolean {
  const trimmed = line.trim();
  if (trimmed.length < 3) return false;
  return (
    /^(?:-\s*){3,}$/.test(trimmed) ||
    /^(?:\*\s*){3,}$/.test(trimmed) ||
    /^(?:_\s*){3,}$/.test(trimmed)
  );
}

/**
 * Splits a GFM table row into unparsed cell strings while respecting
 * backslash-escaped pipes `\|` and inline backtick code spans `` `a | b` ``.
 */
function splitTableCells(line: string): string[] {
  let trimmed = line.trim();
  if (trimmed.startsWith("|")) trimmed = trimmed.slice(1);
  if (trimmed.endsWith("|") && !trimmed.endsWith("\\|")) trimmed = trimmed.slice(0, -1);

  const cells: string[] = [];
  let current = "";
  let i = 0;

  while (i < trimmed.length) {
    const ch = trimmed[i]!;
    if (ch === "\\" && trimmed[i + 1] === "|") {
      current += "|";
      i += 2;
      continue;
    }
    if (ch === "\\" && i + 1 < trimmed.length) {
      current += trimmed.slice(i, i + 2);
      i += 2;
      continue;
    }
    if (ch === "`") {
      let ticks = 1;
      while (trimmed[i + ticks] === "`") ticks++;
      const delim = "`".repeat(ticks);
      const close = trimmed.indexOf(delim, i + ticks);
      if (close !== -1) {
        current += trimmed.slice(i, close + ticks);
        i = close + ticks;
        continue;
      }
    }
    if (ch === "|") {
      cells.push(current.trim());
      current = "";
      i++;
      continue;
    }
    current += ch;
    i++;
  }
  cells.push(current.trim());
  return cells;
}

function parseTableAlignments(
  delimiterLine: string,
  expectedCols: number,
): MarkdownTableAlign[] | null {
  if (!delimiterLine.includes("|") && expectedCols < 2) return null;
  if (!delimiterLine.includes("-")) return null;

  const rawCells = splitTableCells(delimiterLine);
  if (rawCells.length !== expectedCols || rawCells.length === 0) return null;

  const alignments: MarkdownTableAlign[] = [];
  for (const cell of rawCells) {
    if (!/^:?-{3,}:?$/.test(cell) && !/^:?-{1,}:?$/.test(cell)) {
      return null;
    }
    const left = cell.startsWith(":");
    const right = cell.endsWith(":");
    if (left && right) alignments.push("center");
    else if (right) alignments.push("right");
    else if (left) alignments.push("left");
    else alignments.push(null);
  }
  return alignments;
}

function isTableCandidate(
  headerLine: string,
  nextLine: string | undefined,
): MarkdownTableAlign[] | null {
  if (!nextLine || !headerLine.includes("|")) return null;
  const headerCells = splitTableCells(headerLine);
  if (headerCells.length === 0) return null;
  return parseTableAlignments(nextLine, headerCells.length);
}

interface ListMarkerMatch {
  indent: number;
  ordered: boolean;
  start: number;
  checked: boolean | null;
  rest: string;
}

function matchListMarker(line: string): ListMarkerMatch | null {
  if (isHorizontalRule(line)) return null;
  const match = /^(\s*)(?:([-*+])|(\d{1,9})[.)])\s+(.*)$/.exec(line);
  if (!match) return null;

  const indent = match[1]!.replace(/\t/g, "  ").length;
  const ordered = match[3] !== undefined;
  const start = ordered ? Number.parseInt(match[3]!, 10) : 1;
  let rest = match[4]!;
  let checked: boolean | null = null;

  const taskMatch = /^\[([ xX])\]\s+(.*)$/.exec(rest);
  if (taskMatch) {
    checked = taskMatch[1]!.toLowerCase() === "x";
    rest = taskMatch[2]!;
  } else if (rest === "[ ]" || rest === "[x]" || rest === "[X]") {
    checked = rest.toLowerCase() === "[x]";
    rest = "";
  }

  return { indent, ordered, start, checked, rest };
}

function isSpecialBlockStart(lines: string[], index: number): boolean {
  const line = lines[index]!;
  const trimmed = line.trim();
  if (!trimmed) return true;
  if (/^(`{3,}|~{3,})/.test(trimmed)) return true;
  if (/^#{1,6}(?:\s|$)/.test(trimmed)) return true;
  if (trimmed.startsWith(">")) return true;
  if (isHorizontalRule(line)) return true;
  if (matchListMarker(line) !== null) return true;
  if (isTableCandidate(line, lines[index + 1]) !== null) return true;
  return false;
}

function parseBlocksInternal(lines: string[], usedSlugs: Map<string, number>): MarkdownBlock[] {
  const blocks: MarkdownBlock[] = [];
  const total = lines.length;
  let i = 0;

  while (i < total) {
    const line = lines[i]!;
    const trimmed = line.trim();

    if (!trimmed) {
      i++;
      continue;
    }

    // 1. Fenced code block (``` or ~~~)
    const fenceMatch = /^(\s*)(`{3,}|~{3,})(.*)$/.exec(line);
    if (fenceMatch) {
      const fenceIndent = fenceMatch[1]!.length;
      const fenceMarker = fenceMatch[2]!;
      const fenceChar = fenceMarker[0]!;
      const rawLang = fenceMatch[3]!.trim().split(/\s+/)[0] ?? "";
      const language = normalizeHighlightLanguage(rawLang);
      i++;
      const codeLines: string[] = [];
      while (i < total) {
        const current = lines[i]!;
        const closeMatch = /^\s*(`{3,}|~{3,})\s*$/.exec(current);
        if (
          closeMatch &&
          closeMatch[1]![0] === fenceChar &&
          closeMatch[1]!.length >= fenceMarker.length
        ) {
          i++;
          break;
        }
        if (fenceIndent > 0 && current.startsWith(" ".repeat(fenceIndent))) {
          codeLines.push(current.slice(fenceIndent));
        } else {
          codeLines.push(current);
        }
        i++;
      }
      const code = codeLines.join("\n");
      blocks.push({
        kind: "code",
        language,
        rawLanguage: rawLang,
        code,
        lines: highlightCode(code, language),
      });
      continue;
    }

    // 2. ATX Heading (`#` .. `######`)
    const headingMatch = /^\s*(#{1,6})(?:\s+(.*?))?\s*#*\s*$/.exec(line);
    if (headingMatch && (line.trim() === headingMatch[1] || /^\s*#{1,6}\s+/.test(line))) {
      const level = headingMatch[1]!.length as 1 | 2 | 3 | 4 | 5 | 6;
      const rawHeading = headingMatch[2] ?? "";
      const children = parseMarkdownInlines(rawHeading);
      const id = slugifyHeading(flattenInlineText(children), usedSlugs);
      blocks.push({
        kind: "heading",
        level,
        id,
        children,
      });
      i++;
      continue;
    }

    // 3. Horizontal rule
    if (isHorizontalRule(line)) {
      blocks.push({ kind: "hr" });
      i++;
      continue;
    }

    // 4. GitHub Alert (`> [!NOTE]` .. `> [!CAUTION]`) or standard Blockquote (`> ...`)
    if (trimmed.startsWith(">")) {
      const quoteLines: string[] = [];
      while (i < total && lines[i]!.trim().startsWith(">")) {
        const stripped = lines[i]!.trimStart().replace(/^>\s?/, "");
        quoteLines.push(stripped);
        i++;
      }

      const firstQuoteLine = quoteLines[0] ?? "";
      const alertMatch = /^\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\](?:\s+(.*))?$/i.exec(
        firstQuoteLine.trim(),
      );
      if (alertMatch) {
        const alertType = alertMatch[1]!.toLowerCase() as MarkdownAlertKind;
        const inlineRemainder = alertMatch[2]?.trim() ?? "";
        const bodyLines = inlineRemainder
          ? [inlineRemainder, ...quoteLines.slice(1)]
          : quoteLines.slice(1);
        blocks.push({
          kind: "alert",
          alertType,
          title: ALERT_TITLES[alertType],
          blocks: parseBlocksInternal(bodyLines, usedSlugs),
        });
      } else {
        blocks.push({
          kind: "blockquote",
          blocks: parseBlocksInternal(quoteLines, usedSlugs),
        });
      }
      continue;
    }

    // 5. GFM Table
    const alignments = isTableCandidate(line, lines[i + 1]);
    if (alignments) {
      const headerCells = splitTableCells(line).map((cell) => parseMarkdownInlines(cell));
      const colCount = alignments.length;
      i += 2; // skip header & delimiter rows
      const rows: MarkdownInline[][][] = [];
      while (i < total) {
        const rowLine = lines[i]!;
        if (!rowLine.trim() || !rowLine.includes("|")) break;
        if (/^\s*(`{3,}|~{3,}|#{1,6}\s|>)/.test(rowLine)) break;
        const rawCells = splitTableCells(rowLine);
        const normalizedCells: MarkdownInline[][] = [];
        for (let c = 0; c < colCount; c++) {
          normalizedCells.push(parseMarkdownInlines(rawCells[c] ?? ""));
        }
        rows.push(normalizedCells);
        i++;
      }
      blocks.push({
        kind: "table",
        alignments,
        headers: headerCells,
        rows,
      });
      continue;
    }

    // 6. Ordered / Unordered / Task List
    const firstListMatch = matchListMarker(line);
    if (firstListMatch) {
      const parsed = parseListBlock(lines, i, firstListMatch.indent, usedSlugs);
      blocks.push(parsed.block);
      i = parsed.nextIndex;
      continue;
    }

    // 7. Paragraph
    const paraLines: string[] = [];
    while (i < total && !isSpecialBlockStart(lines, i)) {
      const rawParaLine = lines[i]!;
      const hasHardBreak = / {2,}$/.test(rawParaLine) || rawParaLine.endsWith("\\");
      const cleaned = rawParaLine
        .replace(/ {2,}$/, "")
        .replace(/\\$/, "")
        .trim();
      paraLines.push(hasHardBreak ? `${cleaned}\n` : cleaned);
      i++;
    }
    if (paraLines.length > 0) {
      let joined = "";
      for (let p = 0; p < paraLines.length; p++) {
        const seg = paraLines[p]!;
        joined += seg;
        if (p + 1 < paraLines.length && !seg.endsWith("\n")) {
          joined += " ";
        }
      }
      blocks.push({
        kind: "paragraph",
        children: parseMarkdownInlines(joined),
      });
    }
  }

  return blocks;
}

function parseListBlock(
  lines: string[],
  startIndex: number,
  baseIndent: number,
  usedSlugs: Map<string, number>,
): { block: MarkdownBlock; nextIndex: number } {
  const first = matchListMarker(lines[startIndex]!)!;
  const ordered = first.ordered;
  const start = first.start;
  const items: MarkdownListItem[] = [];
  let i = startIndex;

  while (i < lines.length) {
    if (!lines[i]!.trim()) {
      const nextNonEmpty = findNextNonEmptyLine(lines, i + 1);
      if (nextNonEmpty === -1) {
        i = lines.length;
        break;
      }
      const nextMatch = matchListMarker(lines[nextNonEmpty]!);
      if (!nextMatch || nextMatch.indent < baseIndent) {
        i = nextNonEmpty;
        break;
      }
      i = nextNonEmpty;
      continue;
    }

    const marker = matchListMarker(lines[i]!);
    if (!marker || marker.indent < baseIndent) {
      break;
    }
    if (marker.indent === baseIndent && marker.ordered !== ordered) {
      break;
    }

    if (marker.indent > baseIndent) {
      const nested = parseListBlock(lines, i, marker.indent, usedSlugs);
      const lastItem = items[items.length - 1];
      if (lastItem) {
        lastItem.blocks.push(nested.block);
      }
      i = nested.nextIndex;
      continue;
    }

    // Same level item
    const textParts: string[] = [marker.rest];
    const childBlocks: MarkdownBlock[] = [];
    i++;

    while (i < lines.length) {
      const subLine = lines[i]!;
      if (!subLine.trim()) break;
      const subMarker = matchListMarker(subLine);
      if (subMarker) {
        if (subMarker.indent <= baseIndent) break;
        const nested = parseListBlock(lines, i, subMarker.indent, usedSlugs);
        childBlocks.push(nested.block);
        i = nested.nextIndex;
        continue;
      }
      const subIndent = subLine.match(/^\s*/)?.[0].replace(/\t/g, "  ").length ?? 0;
      if (subIndent > baseIndent && !isSpecialBlockStart(lines, i)) {
        textParts.push(subLine.trim());
        i++;
        continue;
      }
      break;
    }

    items.push({
      checked: marker.checked,
      children: parseMarkdownInlines(textParts.join(" ").trim()),
      blocks: childBlocks,
    });
  }

  return {
    block: {
      kind: "list",
      ordered,
      start,
      items,
    },
    nextIndex: i,
  };
}

function findNextNonEmptyLine(lines: string[], from: number): number {
  for (let i = from; i < lines.length; i++) {
    if (lines[i]!.trim().length > 0) return i;
  }
  return -1;
}

export function parseMarkdown(markdown: string): MarkdownBlock[] {
  const withoutBom = markdown.startsWith("\uFEFF") ? markdown.slice(1) : markdown;
  const normalized = withoutBom.replace(/\r\n?/g, "\n");
  const lines = normalized.split("\n");
  const usedSlugs = new Map<string, number>();
  return parseBlocksInternal(lines, usedSlugs);
}
