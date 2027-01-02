import type * as Monaco from "monaco-editor";
import SyntaxWorker from "./nativeSyntax.worker?worker";
import { visibleSymbols } from "./nativeSymbols";
import type {
  SyntaxLanguage,
  SyntaxRequest,
  SyntaxResponse,
  SyntaxSnapshot,
} from "../definitions/nativeSyntax";

type Model = Monaco.editor.ITextModel;

export function bindNativeSyntax(
  api: typeof Monaco,
  model: Model,
  language: SyntaxLanguage,
  onFailure: () => void,
): Monaco.IDisposable {
  const owner = "mistyberry." + language;
  const worker = new SyntaxWorker();
  const subscriptions: Monaco.IDisposable[] = [];
  let disposed = false;
  let busy = false;
  let delay: ReturnType<typeof setTimeout> | undefined;
  let deadline: ReturnType<typeof setTimeout> | undefined;
  let current: Promise<SyntaxSnapshot | null> | undefined;
  let resolve: ((snapshot: SyntaxSnapshot | null) => void) | undefined;
  const clear = () => {
    clearTimeout(delay);
    resolve?.(null);
    resolve = undefined;
    current = undefined;
    if (!model.isDisposed()) api.editor.setModelMarkers(model, owner, []);
  };
  const dispose = () => {
    if (disposed) return;
    disposed = true;
    subscriptions.forEach((sub) => sub.dispose());
    clearTimeout(deadline);
    worker.terminate();
    clear();
  };
  const fail = () => {
    if (disposed) return;
    dispose();
    onFailure();
  };
  // 一次仅发送一个快照，连续输入期间只保留对最新缓冲的请求。
  function sendLatest() {
    if (busy || disposed || model.isDisposed()) return;
    busy = true;
    deadline = setTimeout(fail, 15000);
    worker.postMessage({
      language,
      version: model.getVersionId(),
      text: model.getValue(),
    } satisfies SyntaxRequest);
  }
  function analyze() {
    if (disposed || model.isDisposed()) return;
    if (!current) {
      clearTimeout(delay);
      current = new Promise<SyntaxSnapshot | null>((done) => {
        resolve = done;
      });
      sendLatest();
    }
    return current;
  }
  worker.onerror = fail;
  worker.onmessageerror = fail;
  worker.onmessage = ({ data }: MessageEvent<SyntaxResponse>) => {
    if (disposed || model.isDisposed()) return;
    clearTimeout(deadline);
    busy = false;
    if (data.version !== model.getVersionId()) {
      if (current) sendLatest();
      return;
    }
    if (!data.result) {
      fail();
      return;
    }
    api.editor.setModelMarkers(
      model,
      owner,
      data.result.issues.map((issue) => {
        const first = model.getPositionAt(issue.start);
        const last = model.getPositionAt(Math.max(issue.end, issue.start + 1));
        return {
          source: language === "python" ? "Python" : "C#",
          message: issue.message,
          severity: api.MarkerSeverity.Error,
          startLineNumber: first.lineNumber,
          startColumn: first.column,
          endLineNumber: last.lineNumber,
          endColumn: last.column,
        };
      }),
    );
    resolve?.(data.result);
    resolve = undefined;
  };

  async function symbolsAt(
    source: Model,
    position: Monaco.Position,
    token: Monaco.CancellationToken,
  ) {
    if (source !== model || token.isCancellationRequested) return;
    const version = model.getVersionId();
    const snapshot = await analyze();
    if (
      !snapshot ||
      disposed ||
      model.isDisposed() ||
      token.isCancellationRequested ||
      version !== model.getVersionId()
    )
      return;
    const word = model.getWordUntilPosition(position);
    const left = model.getLineContent(position.lineNumber).slice(0, word.startColumn - 1);
    const receiver = left.endsWith(".")
      ? (left.match(/([\p{L}\p{N}_]+)\.$/u)?.[1] ?? "")
      : undefined;
    return visibleSymbols(snapshot.symbols, model.getOffsetAt(position), receiver);
  }
  const kinds = api.languages.CompletionItemKind;
  const kindMap = {
    class: kinds.Class,
    method: kinds.Method,
    function: kinds.Function,
    property: kinds.Property,
    variable: kinds.Variable,
    parameter: kinds.Variable,
  };
  subscriptions.push(
    model.onWillDispose(dispose),
    model.onDidChangeContent(() => {
      clear();
      delay = setTimeout(analyze, 240);
    }),
    api.languages.registerCompletionItemProvider(language, {
      triggerCharacters: ["."],
      async provideCompletionItems(source, position, _context, token) {
        const matches = await symbolsAt(source, position, token);
        if (!matches?.length || disposed || token.isCancellationRequested) return;
        const word = model.getWordUntilPosition(position);
        const range = new api.Range(
          position.lineNumber,
          word.startColumn,
          position.lineNumber,
          position.column,
        );
        return {
          suggestions: matches.map((symbol) => ({
            range,
            label: symbol.name,
            kind: kindMap[symbol.kind],
            insertText: symbol.name,
            detail: [
              symbol.typeName,
              "当前文件 · 行 " + model.getPositionAt(symbol.start).lineNumber,
            ]
              .filter(Boolean)
              .join(" · "),
          })),
        };
      },
    }),
    api.languages.registerDefinitionProvider(language, {
      async provideDefinition(source, position, token) {
        const matches = await symbolsAt(source, position, token);
        if (!matches || disposed || token.isCancellationRequested) return;
        const name = model.getWordAtPosition(position)?.word;
        const target = matches.find((item) => item.name === name);
        if (!target) return;
        return {
          uri: model.uri,
          range: api.Range.fromPositions(
            model.getPositionAt(target.start),
            model.getPositionAt(target.end),
          ),
        };
      },
    }),
  );
  void analyze();
  return { dispose };
}
