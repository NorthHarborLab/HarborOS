export interface SqlStatementSegment {
  index: number;
  sql: string;
  startOffset: number;
  endOffset: number;
  startLine: number;
  endLine: number;
}

function computeLineBreaks(text: string): number[] {
  const starts = [0];
  for (let i = 0; i < text.length; i += 1) {
    if (text.charCodeAt(i) === 10) {
      starts.push(i + 1);
    }
  }
  return starts;
}

function offsetToLineNumber(lineStarts: readonly number[], offset: number): number {
  let low = 0;
  let high = lineStarts.length - 1;
  while (low <= high) {
    const mid = (low + high) >>> 1;
    const midVal = lineStarts[mid]!;
    if (midVal <= offset) {
      low = mid + 1;
    } else {
      high = mid - 1;
    }
  }
  return Math.max(1, high + 1);
}

export function lineColumnToOffset(sql: string, lineNumber: number, column: number): number {
  const lineStarts = computeLineBreaks(sql);
  const clampedLine = Math.max(1, Math.min(lineNumber, lineStarts.length));
  const lineStart = lineStarts[clampedLine - 1] ?? 0;
  const nextLineStart = clampedLine < lineStarts.length ? lineStarts[clampedLine]! - 1 : sql.length;
  return Math.max(lineStart, Math.min(lineStart + Math.max(0, column - 1), nextLineStart));
}

function matchDollarQuoteTag(sql: string, index: number): string | null {
  if (sql.charCodeAt(index) !== 36) return null; // '$'
  const rest = sql.slice(index);
  const match = /^\$([A-Za-z_][A-Za-z0-9_]*)?\$/.exec(rest);
  return match?.[0] ?? null;
}

function isWordStartChar(ch: string): boolean {
  const code = ch.charCodeAt(0);
  return (code >= 65 && code <= 90) || (code >= 97 && code <= 122) || code === 95;
}

function isWordContinueChar(ch: string): boolean {
  const code = ch.charCodeAt(0);
  return (
    (code >= 65 && code <= 90) ||
    (code >= 97 && code <= 122) ||
    (code >= 48 && code <= 57) ||
    code === 95
  );
}

interface CompoundBlockTracker {
  isInsideBlock: () => boolean;
  reset: () => void;
  onWord: (upperWord: string, precededByDot: boolean) => void;
  onSymbol: (symbol: string) => void;
}

function createCompoundBlockTracker(): CompoundBlockTracker {
  let firstWord: string | null = null;
  let parenDepth = 0;
  let isCompoundHeader = false;
  let enteredCompoundBody = false;
  let blockDepth = 0;
  let pendingEnd = false;

  function decrementBlock(): void {
    if (blockDepth > 0) {
      blockDepth -= 1;
    }
    if (blockDepth === 0) {
      enteredCompoundBody = false;
    }
  }

  function resolvePendingEndForSymbol(): void {
    if (!pendingEnd) return;
    pendingEnd = false;
    decrementBlock();
  }

  return {
    isInsideBlock: () => blockDepth > 0,
    reset() {
      firstWord = null;
      parenDepth = 0;
      isCompoundHeader = false;
      enteredCompoundBody = false;
      blockDepth = 0;
      pendingEnd = false;
    },
    onWord(upperWord: string, precededByDot: boolean) {
      if (precededByDot) {
        resolvePendingEndForSymbol();
        return;
      }

      if (pendingEnd) {
        pendingEnd = false;
        if (
          upperWord === "IF" ||
          upperWord === "LOOP" ||
          upperWord === "WHILE" ||
          upperWord === "REPEAT"
        ) {
          return;
        }
        if (upperWord === "CASE") {
          decrementBlock();
          return;
        }
        decrementBlock();
      }

      if (firstWord === null) {
        firstWord = upperWord;
        return;
      }

      if (!enteredCompoundBody) {
        if (!isCompoundHeader) {
          if (
            (firstWord === "CREATE" || firstWord === "ALTER") &&
            parenDepth === 0 &&
            (upperWord === "TRIGGER" ||
              upperWord === "PROCEDURE" ||
              upperWord === "FUNCTION" ||
              upperWord === "EVENT")
          ) {
            isCompoundHeader = true;
          }
        } else if (parenDepth === 0 && upperWord === "BEGIN") {
          enteredCompoundBody = true;
          blockDepth = 1;
        }
        return;
      }

      if (upperWord === "BEGIN" || upperWord === "CASE") {
        blockDepth += 1;
      } else if (upperWord === "END") {
        pendingEnd = true;
      }
    },
    onSymbol(symbol: string) {
      resolvePendingEndForSymbol();
      if (symbol === "(") {
        parenDepth += 1;
      } else if (symbol === ")") {
        parenDepth = Math.max(0, parenDepth - 1);
      }
    },
  };
}

/**
 * Splits a multi-statement SQL script by top-level semicolons `;`, accurately skipping
 * single quotes `'...'`, double quotes `"..."`, MySQL backticks `` `...` ``,
 * PostgreSQL `$tag$...$tag$` dollar quotes, `--` / `#` line comments, `/* ... *\/` block comments,
 * and `CREATE TRIGGER / PROCEDURE / FUNCTION / EVENT ... BEGIN ...; END` compound blocks.
 */
export function splitSqlStatementsWithRanges(sql: string): SqlStatementSegment[] {
  const segments: SqlStatementSegment[] = [];
  const lineStarts = computeLineBreaks(sql);
  const tracker = createCompoundBlockTracker();
  const len = sql.length;

  let stmtStart = 0;
  let i = 0;
  let lastSigChar = "";

  const pushSegment = (rawStart: number, rawEndExclusive: number) => {
    let trimStart = rawStart;
    while (trimStart < rawEndExclusive && /\s/.test(sql[trimStart]!)) {
      trimStart += 1;
    }
    let trimEnd = rawEndExclusive;
    while (trimEnd > trimStart && /\s/.test(sql[trimEnd - 1]!)) {
      trimEnd -= 1;
    }
    if (trimEnd <= trimStart) return;

    const slice = sql.slice(trimStart, trimEnd);
    const strippedComments = slice
      .replace(/--[^\n]*/g, "")
      .replace(/#[^\n]*/g, "")
      .replace(/\/\*[\s\S]*?\*\//g, "")
      .trim();
    if (!strippedComments || strippedComments === ";") return;

    segments.push({
      index: segments.length + 1,
      sql: slice,
      startOffset: trimStart,
      endOffset: rawEndExclusive,
      startLine: offsetToLineNumber(lineStarts, trimStart),
      endLine: offsetToLineNumber(lineStarts, Math.max(trimStart, trimEnd - 1)),
    });
  };

  while (i < len) {
    const ch = sql[i]!;
    const next = i + 1 < len ? sql[i + 1]! : "";

    if (/\s/.test(ch)) {
      i += 1;
      continue;
    }

    // Line comment: -- or #
    if ((ch === "-" && next === "-") || ch === "#") {
      i += ch === "#" ? 1 : 2;
      while (i < len && sql[i] !== "\n") i += 1;
      continue;
    }

    // Block comment: /* ... */
    if (ch === "/" && next === "*") {
      i += 2;
      while (i < len && !(sql[i] === "*" && sql[i + 1] === "/")) {
        i += 1;
      }
      i = Math.min(len, i + 2);
      continue;
    }

    // Single-quoted string: '...' (handles '' and \' escapes)
    if (ch === "'") {
      tracker.onSymbol("'");
      lastSigChar = "'";
      i += 1;
      while (i < len) {
        if (sql[i] === "\\") {
          i += 2;
          continue;
        }
        if (sql[i] === "'" && sql[i + 1] === "'") {
          i += 2;
          continue;
        }
        if (sql[i] === "'") {
          i += 1;
          break;
        }
        i += 1;
      }
      continue;
    }

    // Double-quoted identifier: "..."
    if (ch === '"') {
      tracker.onSymbol('"');
      lastSigChar = '"';
      i += 1;
      while (i < len) {
        if (sql[i] === '"' && sql[i + 1] === '"') {
          i += 2;
          continue;
        }
        if (sql[i] === '"') {
          i += 1;
          break;
        }
        i += 1;
      }
      continue;
    }

    // Backtick identifier: `...`
    if (ch === "`") {
      tracker.onSymbol("`");
      lastSigChar = "`";
      i += 1;
      while (i < len) {
        if (sql[i] === "`" && sql[i + 1] === "`") {
          i += 2;
          continue;
        }
        if (sql[i] === "`") {
          i += 1;
          break;
        }
        i += 1;
      }
      continue;
    }

    // Bracket identifier: [...]
    if (ch === "[") {
      tracker.onSymbol("[");
      lastSigChar = "]";
      i += 1;
      while (i < len) {
        if (sql[i] === "]" && sql[i + 1] === "]") {
          i += 2;
          continue;
        }
        if (sql[i] === "]") {
          i += 1;
          break;
        }
        i += 1;
      }
      continue;
    }

    // PostgreSQL Dollar-Quoted String: $$...$$ or $tag$...$tag$
    if (ch === "$") {
      const tag = matchDollarQuoteTag(sql, i);
      if (tag) {
        tracker.onSymbol("$");
        lastSigChar = "$";
        const closeIdx = sql.indexOf(tag, i + tag.length);
        if (closeIdx >= 0) {
          i = closeIdx + tag.length;
          continue;
        }
      }
    }

    // Unquoted keyword / identifier word
    if (isWordStartChar(ch)) {
      const wordStart = i;
      i += 1;
      while (i < len && isWordContinueChar(sql[i]!)) {
        i += 1;
      }
      tracker.onWord(sql.slice(wordStart, i).toUpperCase(), lastSigChar === ".");
      lastSigChar = "W";
      continue;
    }

    // Top-level statement terminator ;
    if (ch === ";") {
      tracker.onSymbol(";");
      if (tracker.isInsideBlock()) {
        lastSigChar = ";";
        i += 1;
        continue;
      }
      pushSegment(stmtStart, i + 1);
      tracker.reset();
      lastSigChar = "";
      stmtStart = i + 1;
      i += 1;
      continue;
    }

    tracker.onSymbol(ch);
    lastSigChar = ch;
    i += 1;
  }

  if (stmtStart < len) {
    pushSegment(stmtStart, len);
  }

  return segments;
}

/**
 * Locates the SQL statement containing or nearest to `cursorOffset` (0-based character offset)
 * for Navicat 18's "Run Current Statement at Cursor" feature.
 */
export function findSqlStatementAtCursor(
  sql: string,
  cursorOffset: number,
): SqlStatementSegment | null {
  const segments = splitSqlStatementsWithRanges(sql);
  if (segments.length === 0) return null;

  const clamped = Math.max(0, Math.min(cursorOffset, sql.length));

  // 1. Direct containment (including right after the trailing semicolon of a statement)
  for (const seg of segments) {
    if (clamped >= seg.startOffset && clamped <= seg.endOffset) {
      return seg;
    }
  }

  // 2. Cursor is on whitespace between statements: prefer the statement on the same line,
  // otherwise the next upcoming statement, or fallback to the preceding statement.
  const lineStarts = computeLineBreaks(sql);
  const cursorLine = offsetToLineNumber(lineStarts, clamped);
  const sameLineSeg = segments.find(
    (seg) => cursorLine >= seg.startLine && cursorLine <= seg.endLine,
  );
  if (sameLineSeg) return sameLineSeg;

  for (let idx = segments.length - 1; idx >= 0; idx -= 1) {
    const seg = segments[idx]!;
    if (clamped >= seg.endOffset) {
      const nextSeg = segments[idx + 1];
      if (!nextSeg) return seg;
      if (clamped < nextSeg.startOffset) {
        return nextSeg;
      }
    }
  }

  return segments[0] ?? null;
}

export function findSqlStatementAtLineColumn(
  sql: string,
  lineNumber: number,
  column: number,
): SqlStatementSegment | null {
  return findSqlStatementAtCursor(sql, lineColumnToOffset(sql, lineNumber, column));
}
