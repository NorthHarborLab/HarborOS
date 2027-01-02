import { languageRange, definitionPath } from "./languageProtocol";
import type * as Monaco from "monaco-editor";
import { object } from "./projectConfig";
import { editorUri, type ProjectLocation } from "./useProjectChecking";
import type { ProjectBuffer, ProjectReader } from "./projectFiles";
import type { ProjectState } from "./useProjectChecking";
export interface LanguageContext {
  reader: ProjectReader;
  entry: ProjectBuffer;
  tabs: () => readonly ProjectBuffer[];
  valid: () => boolean;
  state: (state: ProjectState) => void;
  open: (target: ProjectLocation) => void;
  fail: (message: string) => void;
}

interface LanguageClient {
  query(
    kind: "completion" | "definition" | "hover",
    line: number,
    column: number,
  ): Promise<unknown>;
}
type Model = Monaco.editor.ITextModel;

export function publishDiagnostics(
  api: typeof Monaco,
  model: Model,
  items: unknown[],
  source: "Pyright" | "Roslyn",
) {
  if (model.isDisposed()) return;
  const markers: Monaco.editor.IMarkerData[] = [];
  for (const item of items) {
    if (
      !object(item) ||
      typeof item.message !== "string" ||
      (item.severity !== 1 && item.severity !== 2)
    )
      continue;
    const range = languageRange(item.range);
    if (!range) continue;
    markers.push({
      ...range,
      source,
      message: item.message.slice(0, 4000),
      code: typeof item.code === "string" ? item.code : undefined,
      severity: item.severity === 1 ? api.MarkerSeverity.Error : api.MarkerSeverity.Warning,
    });
    if (markers.length >= 500) break;
  }
  api.editor.setModelMarkers(model, "mistyberry." + source.toLowerCase(), markers);
}

export function bindProjectLanguage(
  language: "csharp" | "python",
  api: typeof Monaco,
  model: Model,
  root: string,
  getClient: () => Promise<LanguageClient | undefined>,
  valid: () => boolean,
  files: () => ReadonlyMap<string, string>,
  navigate: (target: ProjectLocation) => void,
) {
  const links = new Map<string, { path: string; version: number }>();
  const previews = new Set<Model>();
  function clearPreviews() {
    links.clear();
    for (const preview of previews) if (!preview.isDisposed()) preview.dispose();
    previews.clear();
  }
  async function ask(
    kind: "completion" | "definition" | "hover",
    source: Model,
    pos: Monaco.Position,
    token: Monaco.CancellationToken,
  ) {
    const version = model.getVersionId();
    const active = () =>
      model === source &&
      valid() &&
      !model.isDisposed() &&
      !token.isCancellationRequested &&
      model.getVersionId() === version;
    if (!active()) return;
    const client = await getClient();
    if (!client || !active()) return;
    const response = await client.query(kind, pos.lineNumber - 1, pos.column - 1);
    if (active()) return response;
  }
  const kinds = api.languages.CompletionItemKind;
  const types: Record<number, Monaco.languages.CompletionItemKind> = {
    2: kinds.Method,
    3: kinds.Function,
    4: kinds.Constructor,
    5: kinds.Field,
    6: kinds.Variable,
    7: kinds.Class,
    8: kinds.Interface,
    9: kinds.Module,
    10: kinds.Property,
    13: kinds.Enum,
    14: kinds.Keyword,
    21: kinds.Constant,
  };
  const subscriptions = [
    model.onDidChangeContent(clearPreviews),
    api.languages.registerCompletionItemProvider(language, {
      triggerCharacters: ["."],
      async provideCompletionItems(source, pos, _context, token) {
        const result = await ask("completion", source, pos, token);
        const items = object(result) ? result.items : result;
        if (!Array.isArray(items)) return;
        const word = model.getWordUntilPosition(pos);
        const range = new api.Range(pos.lineNumber, word.startColumn, pos.lineNumber, pos.column);
        const suggestions: Monaco.languages.CompletionItem[] = [];
        for (const item of items) {
          if (!object(item) || typeof item.label !== "string" || item.label.length > 256) continue;
          suggestions.push({
            range,
            label: item.label,
            insertText: item.label,
            kind: (typeof item.kind === "number" ? types[item.kind] : undefined) ?? kinds.Text,
            sortText: typeof item.sortText === "string" ? item.sortText : undefined,
            detail: language === "python" ? "Python · Pyright" : "C# · Roslyn",
          });
          if (suggestions.length >= 512) break;
        }
        return { suggestions };
      },
    }),
    api.languages.registerHoverProvider(language, {
      async provideHover(source, pos, token) {
        const result = await ask("hover", source, pos, token);
        if (
          !object(result) ||
          !object(result.contents) ||
          typeof result.contents.value !== "string"
        )
          return;
        const value = result.contents.value.slice(0, 3000).replaceAll("\u0060", "\u02cb");
        return {
          range: languageRange(result.range),
          contents: [
            {
              value: "\u0060\u0060\u0060" + language + "\n" + value + "\n\u0060\u0060\u0060",
              isTrusted: false,
              supportHtml: false,
            },
          ],
        };
      },
    }),
    api.languages.registerDefinitionProvider(language, {
      async provideDefinition(source, pos, token) {
        const result = await ask("definition", source, pos, token);
        if (!result) return;
        for (const item of Array.isArray(result) ? result : [result]) {
          if (!object(item)) continue;
          const path =
              language === "python"
                ? definitionPath(item.uri, files())
                : typeof item.path === "string"
                  ? item.path
                  : undefined,
            range = languageRange(item.range);
          if (!path || !range) continue;
          const uri = editorUri(api, root, path);
          // Ctrl 悬停预览早于编辑器打开请求，只为已获准的依赖提供临时模型。
          const text = files().get(path);
          if (text === undefined) continue;
          if (!api.editor.getModel(uri)) previews.add(api.editor.createModel(text, language, uri));
          links.set(uri.toString(), { path, version: model.getVersionId() });
          return { uri, range };
        }
      },
    }),
    api.editor.registerEditorOpener({
      openCodeEditor(editor, resource, position) {
        const target = links.get(resource.toString());
        if (!target || editor.getModel() !== model) return false;
        const active = () =>
          valid() &&
          !model.isDisposed() &&
          model.getVersionId() === target.version &&
          files().has(target.path);
        if (!active()) return false;
        navigate({
          path: target.path,
          valid: active,
          line: position
            ? "lineNumber" in position
              ? position.lineNumber
              : position.startLineNumber
            : 1,
          column: position ? ("column" in position ? position.column : position.startColumn) : 1,
        });
        return true;
      },
    }),
  ];
  return {
    dispose() {
      subscriptions.forEach((subscription) => subscription.dispose());
      clearPreviews();
    },
  };
}
