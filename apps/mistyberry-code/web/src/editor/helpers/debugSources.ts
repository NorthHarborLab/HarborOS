import type * as Monaco from "monaco-editor";
import { computed, onScopeDispose, shallowReactive, watch } from "vue";
import type { EditorTabItem } from "../definitions/types";
import { debugLanguage } from "./debugLanguages";

export interface DebugSource {
  path: string;
  etag: string;
  lines: number[];
  dirty: boolean;
}

export interface DebugSources {
  root: string;
  active: string;
  files: DebugSource[];
}

export const breakpointHint =
  "点击行号左侧或按 F9 切换本地断点标记。调试器暂停时，请在终端手动应用或清除断点。";

type Tab = Pick<
  EditorTabItem,
  | "key"
  | "cursor"
  | "rootPath"
  | "relativePath"
  | "isBinary"
  | "isTooLarge"
  | "viewMode"
  | "etag"
  | "dirty"
  | "saving"
  | "conflict"
>;

interface Context {
  embedded: boolean;
  debugEnabled?: boolean;
  canRead: boolean;
  currentRootPath: string;
  tabs: readonly Tab[];
  activeTab: Tab | null;
}

function supported(tab: Tab, root: string) {
  return (
    tab.rootPath === root &&
    !tab.isBinary &&
    !tab.isTooLarge &&
    debugLanguage(tab.relativePath) !== undefined
  );
}

export function useDebugSources(
  props: Context,
  models: ReadonlyMap<string, Monaco.editor.ITextModel>,
  publish: (value: DebugSources) => void,
) {
  // 模型自行追踪文本变化后的行号。只把行号和文件版本交给宿主，绝不发送源码或终端指令。
  const ids = new Map<string, string[]>();
  const lines = shallowReactive(new Map<string, number[]>());
  const root = computed(() =>
    props.embedded && props.debugEnabled && props.canRead ? props.currentRootPath : "",
  );
  const active = computed(() => {
    const tab = props.activeTab;
    return root.value && tab?.viewMode === "code" && supported(tab, root.value) ? tab : null;
  });
  const activeLines = computed(() => (active.value ? (lines.get(active.value.key) ?? []) : []));
  const snapshot = computed<DebugSources | undefined>(() => {
    if (!root.value) return;
    const files: DebugSource[] = [];
    for (const tab of props.tabs) {
      if (!supported(tab, root.value)) continue;
      const marked = lines.get(tab.key);
      if (!marked?.length && tab.key !== active.value?.key) continue;
      files.push({
        path: tab.relativePath,
        etag: tab.etag,
        lines: marked?.slice() ?? [],
        dirty: tab.dirty || tab.saving || !!tab.conflict,
      });
    }
    return { root: root.value, active: active.value?.relativePath ?? "", files };
  });
  const clear = () => publish({ root: "", active: "", files: [] });
  watch(
    snapshot,
    (value, previous) => {
      if (value && previous && JSON.stringify(value) === JSON.stringify(previous)) return;
      if (value) publish(value);
      else if (previous) clear();
    },
    { immediate: true, flush: "post" },
  );

  function forget(key: string) {
    const existing = ids.get(key);
    if (!existing) return;
    const model = models.get(key);
    if (model && !model.isDisposed()) model.deltaDecorations(existing, []);
    ids.delete(key);
    lines.delete(key);
  }
  watch(
    root,
    () => {
      for (const key of ids.keys()) forget(key);
    },
    { flush: "sync" },
  );
  onScopeDispose(() => {
    if (root.value) clear();
  });

  function changed(key: string, flush: boolean) {
    const existing = ids.get(key);
    if (!existing) return;
    const model = models.get(key);
    if (flush || !model || model.isDisposed()) return forget(key);
    const unique = new Map<number, string>();
    const duplicates: string[] = [];
    for (const id of existing) {
      const line = model.getDecorationRange(id)?.startLineNumber;
      if (!line || unique.has(line)) duplicates.push(id);
      else unique.set(line, id);
    }
    if (duplicates.length) {
      model.deltaDecorations(duplicates, []);
      ids.set(key, [...unique.values()]);
    }
    const current = [...unique.keys()].sort((a, b) => a - b);
    const before = lines.get(key);
    if (!before || before.length !== current.length || current.some((n, i) => n !== before[i]))
      lines.set(key, current);
  }

  let editor: Monaco.editor.IStandaloneCodeEditor | undefined;
  let api: typeof Monaco | undefined;
  function toggle(line = editor?.getPosition()?.lineNumber) {
    const tab = active.value;
    if (!tab || !api || !editor || !line) return;
    const model = models.get(tab.key);
    if (!model || model !== editor.getModel() || line < 1 || line > model.getLineCount()) return;
    const existing = ids.get(tab.key) ?? [];
    const hit = existing.find((id) => model.getDecorationRange(id)?.startLineNumber === line);
    if (hit) {
      model.deltaDecorations([hit], []);
      ids.set(
        tab.key,
        existing.filter((id) => id !== hit),
      );
    } else {
      const column = model.getLineFirstNonWhitespaceColumn(line) || 1;
      const added = model.deltaDecorations(
        [],
        [
          {
            range: new api.Range(line, column, line, column),
            options: {
              stickiness: api.editor.TrackedRangeStickiness.NeverGrowsWhenTypingAtEdges,
              glyphMarginClassName: "cs-breakpoint",
              glyphMarginHoverMessage: { value: breakpointHint },
            },
          },
        ],
      );
      ids.set(tab.key, [...existing, ...added]);
    }
    changed(tab.key, false);
    editor.focus();
  }
  function bind(monaco: typeof Monaco, instance: Monaco.editor.IStandaloneCodeEditor) {
    editor = instance;
    api = monaco;
    instance.addCommand(monaco.KeyCode.F9, () => toggle());
    instance.onMouseDown(({ event, target }) => {
      if (
        event.leftButton &&
        target.type === monaco.editor.MouseTargetType.GUTTER_GLYPH_MARGIN &&
        target.position
      )
        toggle(target.position.lineNumber);
    });
    instance.updateOptions({ glyphMargin: !!active.value });
  }
  watch(
    () => !!active.value,
    (glyphMargin) => editor?.updateOptions({ glyphMargin }),
  );
  return { active, activeLines, bind, toggle, changed, forget };
}
