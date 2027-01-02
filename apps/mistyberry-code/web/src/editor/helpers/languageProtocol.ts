import type * as Monaco from "monaco-editor";
import { object } from "./projectConfig";
function point(value: unknown) {
  if (!object(value)) return;
  const { line, character } = value;
  if (
    typeof line !== "number" ||
    !Number.isSafeInteger(line) ||
    line < 0 ||
    typeof character !== "number" ||
    !Number.isSafeInteger(character) ||
    character < 0
  )
    return;
  return { lineNumber: line + 1, column: character + 1 };
}

export function languageRange(value: unknown): Monaco.IRange | undefined {
  if (!object(value)) return;
  const start = point(value.start),
    end = point(value.end);
  if (
    !start ||
    !end ||
    start.lineNumber > end.lineNumber ||
    (start.lineNumber === end.lineNumber && start.column > end.column)
  )
    return;
  return {
    startLineNumber: start.lineNumber,
    startColumn: start.column,
    endLineNumber: end.lineNumber,
    endColumn: end.column,
  };
}

export function definitionPath(uri: unknown, files: ReadonlyMap<string, string>) {
  if (typeof uri !== "string" || !uri.startsWith("file:///project/")) return;
  try {
    const name = decodeURIComponent(uri.slice("file:///project/".length));
    if (files.has(name)) return name;
  } catch {
    return;
  }
}
