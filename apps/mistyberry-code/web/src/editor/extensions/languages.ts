import type * as Monaco from "monaco-editor";
import type { Extension, Grammar } from "./types";
import { categories } from "./tokens";
import SyntaxWorker from "./syntax.worker?worker";
import { resolveMonacoLanguage } from "../definitions/constants";
type Api = typeof Monaco;

export function languageFor(api: Api, extensions: Extension[], path: string, language: string) {
  const name = path.split("/").pop()!.toLowerCase();
  const matches = (item: { extensions?: string[]; filenames?: string[] }) =>
    item.filenames?.some((s) => name === s.toLowerCase()) ||
    item.extensions?.some((s) => name.endsWith(s.toLowerCase()));
  const fallback = resolveMonacoLanguage(language, path);
  // 保留现有诊断、Vue 脚本和语言服务使用的模型标识。
  if (["typescript", "javascript", "csharp", "python", "html", "css", "json"].includes(fallback))
    return fallback;
  for (const x of extensions) {
    const declared = x.languages.find(matches);
    if (declared) return declared.id;
  }
  if (fallback !== "plaintext" && api.languages.getLanguages().some((x) => x.id === fallback))
    return fallback;
  return api.languages.getLanguages().find(matches)?.id ?? fallback;
}

function tokenizer(grammars: Grammar[], report: (reason: string) => void) {
  let worker: Worker | undefined,
    seq = 0;
  const pending = new Map<
    number,
    {
      resolve: (value: Monaco.languages.SemanticTokens | null) => void;
      timer: ReturnType<typeof setTimeout>;
    }
  >();
  function dispose() {
    worker?.terminate();
    worker = undefined;
    for (const job of pending.values()) {
      clearTimeout(job.timer);
      job.resolve(null);
    }
    pending.clear();
  }
  function fail() {
    dispose();
    report("扩展语法加载失败或超时，已保留基础着色");
  }
  function highlight(
    model: Monaco.editor.ITextModel,
    scope: string,
    cancel: Monaco.CancellationToken,
  ) {
    if (model.getValueLength() > 600000 || cancel.isCancellationRequested) return null;
    const first = !worker;
    if (!worker) {
      worker = new SyntaxWorker();
      worker.onerror = fail;
      worker.onmessage = ({
        data,
      }: MessageEvent<{ id: number; packed: Uint32Array; error?: boolean }>) => {
        const job = pending.get(data.id);
        if (!job) return;
        clearTimeout(job.timer);
        pending.delete(data.id);
        if (data.error) report("此 TextMate 语法无法解析，已保留基础着色");
        job.resolve(data.error ? null : { data: data.packed });
      };
    }
    const id = ++seq;
    return new Promise<Monaco.languages.SemanticTokens | null>((resolve) => {
      const timer = setTimeout(fail, 5000);
      pending.set(id, {
        timer,
        resolve: (value) => resolve(cancel.isCancellationRequested ? null : value),
      });
      worker!.postMessage({
        id,
        scope,
        text: model.getValue(),
        grammars: first ? grammars : undefined,
      });
    });
  }
  return { highlight, dispose };
}
export function registerExtensions(
  api: Api,
  active: Extension[],
  report: (reason: string) => void,
) {
  const registrations: Monaco.IDisposable[] = [];
  const grammars = active.flatMap((item) => item.grammars);
  const engine = tokenizer(grammars, report);
  registrations.push(engine);
  const known = new Set(api.languages.getLanguages().map((x) => x.id));
  const provided = new Set<string>();
  for (const item of active) {
    for (const language of item.languages) {
      const id = language.id;
      if (!known.has(id)) {
        api.languages.register({ id });
        known.add(id);
      }
      if (language.comments || language.brackets.length)
        registrations.push(
          api.languages.setLanguageConfiguration(id, {
            comments: language.comments,
            brackets: language.brackets.length ? language.brackets : undefined,
          }),
        );
    }
    for (const grammar of item.grammars) {
      const id = grammar.language;
      if (!id || provided.has(id)) continue;
      if (!known.has(id)) {
        api.languages.register({ id });
        known.add(id);
      }
      provided.add(id);
      registrations.push(
        api.languages.registerDocumentSemanticTokensProvider(id, {
          getLegend: () => ({ tokenTypes: categories, tokenModifiers: [] }),
          provideDocumentSemanticTokens: (model, _last, cancel) =>
            engine.highlight(model, grammar.scope, cancel),
          releaseDocumentSemanticTokens() {},
        }),
      );
    }
    if (item.snippets.length)
      registrations.push(
        api.languages.registerCompletionItemProvider("*", {
          provideCompletionItems(model, position) {
            const word = model.getWordUntilPosition(position);
            const range = new api.Range(
              position.lineNumber,
              word.startColumn,
              position.lineNumber,
              position.column,
            );
            return {
              suggestions: item.snippets
                .filter(
                  (s) =>
                    !s.language ||
                    s.language
                      .split(",")
                      .map((l) => l.trim())
                      .includes(model.getLanguageId()),
                )
                .map((s) => ({
                  label: s.prefix,
                  detail: s.title,
                  kind: api.languages.CompletionItemKind.Snippet,
                  insertText: s.body,
                  insertTextRules: api.languages.CompletionItemInsertTextRule.InsertAsSnippet,
                  range,
                })),
            };
          },
        }),
      );
  }
  return () => registrations.forEach((x) => x.dispose());
}
