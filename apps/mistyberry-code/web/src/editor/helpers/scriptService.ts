import type * as Monaco from "monaco-editor";
import { projectTemplate } from "./vueTemplate";
import type { VueProjection } from "./vueProjection";
import { inspectVue, isVueMacro, type VueScript } from "./vueScript";

type Model = Monaco.editor.ITextModel;
type Marker = Monaco.editor.IMarkerData;

interface Mirror extends VueScript {
  projection?: VueProjection;
  model: Model;
}

interface CompletionResult {
  entries: { name: string; kind: string; sortText: string }[];
}

const owner = "mistyberry.vue";
let serial = 0;

function locate(mirrors: Mirror[], offset: number) {
  for (const mirror of mirrors) {
    if (mirror.projection) {
      const position = mirror.projection.generatedPosition(offset);
      if (position !== undefined) return { mirror, position };
    } else if (offset >= mirror.start && offset <= mirror.end) {
      return { mirror, position: offset - mirror.start };
    }
  }
}

function original(mirror: Mirror, from: number, to: number, definition = false) {
  return mirror.projection
    ? mirror.projection.sourceRange(from, to, definition)
    : { start: mirror.start + from, end: mirror.start + to };
}

function range(model: Model, start: number, end: number): Monaco.IRange {
  const first = model.getPositionAt(start);
  const last = model.getPositionAt(Math.max(start + 1, end));
  return {
    startLineNumber: first.lineNumber,
    startColumn: first.column,
    endLineNumber: last.lineNumber,
    endColumn: last.column,
  };
}

// 只为当前 Vue 标签创建脚本镜像。切换文件、撤销权限或关闭检查时释放，避免被写入工作区。
export function bindVueScripts(
  api: typeof Monaco,
  source: Model,
  onFailure: () => void,
): Monaco.IDisposable {
  let mirrors: Mirror[] = [];
  let structural: Marker[] = [];
  let version = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;
  let disposed = false;

  function clear() {
    clearTimeout(timer);
    const old = mirrors;
    mirrors = [];
    for (const mirror of old) mirror.model.dispose();
    if (!source.isDisposed()) api.editor.setModelMarkers(source, owner, []);
  }

  function publish() {
    if (disposed || source.isDisposed() || version !== source.getVersionId()) return;
    const result = [...structural];
    for (const item of mirrors) {
      const { model, setup, projection } = item;
      for (const marker of api.editor.getModelMarkers({ resource: model.uri })) {
        const from = model.getOffsetAt({
          lineNumber: marker.startLineNumber,
          column: marker.startColumn,
        });
        const to = model.getOffsetAt({
          lineNumber: marker.endLineNumber,
          column: marker.endColumn,
        });
        const mapped = original(item, from, to);
        if (!mapped) continue;
        const code = typeof marker.code === "string" ? marker.code : marker.code?.value;
        if (!projection && setup && isVueMacro(code, model.getValueInRange(marker))) continue;
        result.push({
          ...range(source, mapped.start, mapped.end),
          severity: marker.severity,
          code,
          message: marker.message,
          source: projection ? "Vue · 模板" : "Vue · " + model.getLanguageId(),
        });
      }
    }
    api.editor.setModelMarkers(source, owner, result);
  }

  function sync() {
    if (disposed || source.isDisposed() || version === source.getVersionId()) return;
    clear();
    version = source.getVersionId();
    try {
      const text = source.getValue();
      const { scripts, issues, template } = inspectVue(text);
      structural = issues.map((issue) => ({
        ...range(source, issue.start, issue.end),
        severity: api.MarkerSeverity.Error,
        message: issue.message,
        source: "Vue",
      }));
      const templateScript = scripts.find((item) => item.setup) ?? scripts[0];
      for (const script of scripts) {
        const uri = api.Uri.from({
          scheme: source.uri.scheme,
          authority: source.uri.authority,
          path: source.uri.path + ".script-" + ++serial + "." + script.extension,
        });
        const model = api.editor.createModel(
          text.slice(script.start, script.end),
          script.extension.startsWith("t") ? "typescript" : "javascript",
          uri,
        );
        mirrors.push({ ...script, model });
        if (script === templateScript && template?.length) {
          let projection: VueProjection | undefined;
          try {
            projection = projectTemplate(text, script, template);
          } catch (error) {
            // 编辑中的脚本可能暂时无法解析，仍要保留脚本自身的诊断和补全。
            if (!(error instanceof SyntaxError)) throw error;
          }
          if (projection) {
            const extension = script.extension.endsWith("x") ? "tsx" : "ts";
            const target = uri.with({
              path: source.uri.path + ".template-" + serial + "." + extension,
            });
            const model = api.editor.createModel(projection.text, "typescript", target);
            mirrors.push({ ...script, model, projection });
          }
        }
      }
      publish();
    } catch {
      clear();
      onFailure();
    }
  }

  const subscriptions = [
    source.onDidChangeContent(() => {
      clear();
      timer = setTimeout(sync, 250);
    }),
    api.editor.onDidChangeMarkers((resources) => {
      if (
        resources.some((resource) =>
          mirrors.some((item) => item.model.uri.toString() === resource.toString()),
        )
      )
        publish();
    }),
    api.languages.registerDefinitionProvider("html", {
      async provideDefinition(model, position, token) {
        if (disposed || model !== source || token.isCancellationRequested) return;
        sync();
        const offset = model.getOffsetAt(position);
        const script = locate(mirrors, offset);
        if (!script) return;
        const mirror = script.mirror.model;
        const ts = api.languages.typescript;
        const stale = () =>
          disposed ||
          token.isCancellationRequested ||
          mirror.isDisposed() ||
          source.isDisposed() ||
          version !== source.getVersionId();
        try {
          const factory = await (mirror.getLanguageId() === "typescript"
            ? ts.getTypeScriptWorker()
            : ts.getJavaScriptWorker());
          if (stale()) return;
          const worker = await factory(mirror.uri);
          if (stale()) return;
          const locations:
            | readonly { fileName: string; textSpan: { start: number; length: number } }[]
            | undefined = await worker.getDefinitionAtPosition(
            mirror.uri.toString(),
            script.position,
          );
          if (stale() || !locations) return;
          const result: Monaco.languages.Location[] = [];
          for (const { fileName, textSpan } of locations) {
            const uri = api.Uri.parse(fileName);
            if (uri.scheme !== source.uri.scheme || uri.authority !== source.uri.authority)
              continue;
            if (fileName === mirror.uri.toString()) {
              const mapped = original(
                script.mirror,
                textSpan.start,
                textSpan.start + textSpan.length,
                true,
              );
              if (!mapped) continue;
              result.push({
                uri: source.uri,
                range: range(source, mapped.start, mapped.end),
              });
              continue;
            }
            const lib = ts.typescriptDefaults.getExtraLibs()[fileName];
            if (!lib) continue;
            const target =
              api.editor.getModel(uri) ?? api.editor.createModel(lib.content, "typescript", uri);
            result.push({
              uri,
              range: range(target, textSpan.start, textSpan.start + textSpan.length),
            });
          }
          return result;
        } catch {
          if (!stale()) onFailure();
        }
      },
    }),
    api.languages.registerCompletionItemProvider("html", {
      triggerCharacters: ["."],
      async provideCompletionItems(model, position, _context, token) {
        if (disposed || model !== source || token.isCancellationRequested) return;
        sync();
        const offset = source.getOffsetAt(position);
        const script = locate(mirrors, offset);
        if (!script) return;
        const ts = api.languages.typescript;
        const mirror = script.mirror.model;
        const stale = () =>
          disposed ||
          token.isCancellationRequested ||
          mirror.isDisposed() ||
          source.isDisposed() ||
          version !== source.getVersionId();
        try {
          const getWorker = await (mirror.getLanguageId() === "typescript"
            ? ts.getTypeScriptWorker()
            : ts.getJavaScriptWorker());
          if (stale()) return;
          const worker = await getWorker(mirror.uri);
          if (stale()) return;
          const response: CompletionResult | undefined = await worker.getCompletionsAtPosition(
            mirror.uri.toString(),
            script.position,
          );
          if (stale() || !response) return;
          const word = source.getWordUntilPosition(position);
          const replace = new api.Range(
            position.lineNumber,
            word.startColumn,
            position.lineNumber,
            position.column,
          );
          const kinds = api.languages.CompletionItemKind;
          return {
            suggestions: response.entries
              .filter(
                (entry) => !script.mirror.projection || !/^__(?:mistyberry|MistyBerry)/.test(entry.name),
              )
              .map((entry) => ({
                label: entry.name,
                insertText: entry.name,
                range: replace,
                sortText: entry.sortText,
                kind:
                  entry.kind === "method"
                    ? kinds.Method
                    : entry.kind === "property"
                      ? kinds.Property
                      : kinds.Variable,
              })),
          };
        } catch {
          if (!stale()) onFailure();
          return;
        }
      },
    }),
  ];
  sync();
  return {
    dispose() {
      disposed = true;
      subscriptions.forEach((sub) => sub.dispose());
      clear();
    },
  };
}
