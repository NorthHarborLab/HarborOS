import type * as Monaco from "monaco-editor";
import type { DapSessionClient, DapVariable } from "./dapClient";

const identifier = /[$_\p{ID_Start}][$\u200c\u200d\p{ID_Continue}]*/gu;
const chain =
  /[$_\p{ID_Start}][$\u200c\u200d\p{ID_Continue}]*(?:\.[$_\p{ID_Start}][$\u200c\u200d\p{ID_Continue}]*)*/gu;

export function extractDebugExpressionAtPosition(
  lineText: string,
  column: number,
  selectedText?: string,
): string | null {
  const selection = selectedText?.trim();
  if (selection && selection.length <= 200) return selection;
  const offset = column - 1;
  if (offset < 0 || offset > lineText.length) return null;
  for (const match of lineText.matchAll(chain)) {
    const start = match.index;
    const end = start + match[0].length;
    if (offset < start || offset > end || (offset === end && end !== lineText.length)) continue;
    if (start && /[.\p{ID_Continue}]/u.test(lineText.charAt(start - 1))) return null;
    // Hovering the middle of a chain evaluates only the prefix through that property.
    const dot = lineText.indexOf(".", offset);
    const limit = dot >= 0 && dot < end ? dot : end;
    let expression = lineText.slice(start, limit);
    if (limit === end && /^\s*\(/u.test(lineText.slice(end))) {
      expression = expression.slice(0, Math.max(0, expression.lastIndexOf(".")));
    }
    return expression && expression.length <= 200 ? expression : null;
  }
  return null;
}

export function formatDebugHoverMarkdown(
  expression: string,
  value: string,
  type: string | undefined,
  children: readonly DapVariable[] = [],
): string {
  const row = (name: string, text: string, kind?: string) =>
    `${name} = ${kind ? `{${kind}} ` : ""}${text}`.replace(/[\r\n]+/gu, " ");
  const lines = [row(expression, value, type)];
  for (const child of children.slice(0, 12))
    lines.push("  " + row(child.name, child.value, child.type));
  if (children.length > 12) lines.push("  …");
  // A variable can itself contain Markdown fences or command links.
  const content = lines.join("\n");
  let length = 3;
  for (const match of content.matchAll(/`+/gu)) length = Math.max(length, match[0].length + 1);
  const fence = "`".repeat(length);
  return [fence + "text", content, fence].join("\n");
}

interface DebugHoverSession {
  isPaused: boolean;
  rootPath: string;
  activeFrameId: number | null;
  client: DapSessionClient | null;
  isFileInWorkspace: (uri: Monaco.Uri) => boolean;
}

export function createDebugHoverProvider(
  monacoApi: typeof Monaco,
  getSession: () => DebugHoverSession,
): Monaco.IDisposable {
  return monacoApi.languages.registerHoverProvider("*", {
    async provideHover(model, position, token) {
      const session = getSession();
      const { client, activeFrameId, rootPath } = session;
      if (
        !session.isPaused ||
        !client ||
        activeFrameId === null ||
        !session.isFileInWorkspace(model.uri)
      )
        return null;
      const version = model.getVersionId();
      const current = () => {
        const latest = getSession();
        return (
          !token.isCancellationRequested &&
          !model.isDisposed() &&
          version === model.getVersionId() &&
          latest.isPaused &&
          latest.client === client &&
          latest.activeFrameId === activeFrameId &&
          latest.rootPath === rootPath
        );
      };
      const selection = monacoApi.editor
        .getEditors()
        .find(
          (editor) =>
            editor.getModel() === model && editor.getSelection()?.containsPosition(position),
        )
        ?.getSelection();
      const selected =
        selection && !selection.isEmpty() && model.getValueLengthInRange(selection) <= 200
          ? model.getValueInRange(selection).trim()
          : undefined;
      const line = model.getLineContent(position.lineNumber);
      const expression = extractDebugExpressionAtPosition(line, position.column, selected);
      // Selected expressions may contain operators. Never run calls or assignments on passive hover.
      if (
        !expression ||
        /[();`{}\r\n]|\+\+|--|(?<![=!<>])=(?!=)|(?:<<|>>)=|\b(?:new|delete|await|throw|yield)\b/u.test(
          expression,
        ) ||
        !current()
      )
        return null;
      try {
        const result = await client.evaluate(expression, activeFrameId, "hover");
        if (!current()) return null;
        const children =
          result.variablesReference > 0
            ? await client.getVariables(result.variablesReference, 12).catch(() => [])
            : [];
        if (!current()) return null;
        const word = model.getWordAtPosition(position);
        return {
          range:
            selected && selection
              ? selection
              : word
                ? new monacoApi.Range(
                    position.lineNumber,
                    word.startColumn,
                    position.lineNumber,
                    word.endColumn,
                  )
                : undefined,
          contents: [
            {
              value: formatDebugHoverMarkdown(expression, result.result, result.type, children),
              isTrusted: false,
            },
          ],
        };
      } catch {
        // Unknown identifiers and frames that have resumed are normal during hover.
        return null;
      }
    },
  });
}

export function buildInlineVariableDecorations(
  monacoApi: typeof Monaco,
  model: Monaco.editor.ITextModel,
  stoppedLine: number,
  variables: readonly DapVariable[],
): Monaco.editor.IModelDeltaDecoration[] {
  const decorations: Monaco.editor.IModelDeltaDecoration[] = [];
  if (!variables.length || stoppedLine < 1 || stoppedLine > model.getLineCount())
    return decorations;
  const locals = new Map<string, string>();
  for (const variable of variables) {
    if (!locals.has(variable.name)) locals.set(variable.name, variable.value);
  }
  for (
    let line = Math.max(1, stoppedLine - 18);
    line <= Math.min(model.getLineCount(), stoppedLine + 18);
    line++
  ) {
    const source = model.getLineContent(line);
    const notes = new Set<string>();
    for (const match of source.matchAll(identifier)) {
      if (match.index && /[.\p{ID_Continue}]/u.test(source.charAt(match.index - 1))) continue;
      const raw = locals.get(match[0]);
      if (raw === undefined) continue;
      const value = raw.replace(/\s+/gu, " ");
      notes.add(`${match[0]} = ${value.length > 48 ? value.slice(0, 47) + "…" : value}`);
      if (notes.size === 3) break;
    }
    if (!notes.size) continue;
    const end = model.getLineMaxColumn(line);
    decorations.push({
      range: new monacoApi.Range(line, end, line, end),
      options: {
        showIfCollapsed: true,
        after: {
          content: "   " + [...notes].join("    "),
          inlineClassName: "hc-debug-inline-value",
        },
      },
    });
  }
  return decorations;
}
