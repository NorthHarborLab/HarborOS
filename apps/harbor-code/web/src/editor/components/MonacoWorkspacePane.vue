<script setup lang="ts">
import { useExtensions } from "../extensions/center";
import { registerExtensions, languageFor } from "../extensions/languages";
import { formatSource, parserFor } from "../extensions/format";
import FileIcon from "../extensions/FileIcon.vue";
import {
  CodeXml,
  Columns2,
  BookOpen,
  WandSparkles,
  ListX,
  CopyX,
  AlertTriangle,
  ArrowLeft,
  FileCode2,
  Files,
  FileWarning,
  FolderKanban,
  FolderOpen,
  GitCompareArrows,
  Lock,
  RefreshCw,
  Search,
  Save,
  SaveAll,
  X,
} from "lucide-vue-next";
import type * as Monaco from "monaco-editor";
import {
  computed,
  defineAsyncComponent,
  nextTick,
  onBeforeUnmount,
  onMounted,
  ref,
  watch,
} from "vue";
import { formatByteSize, formatLanguageLabel, gitStatusTone } from "../definitions/constants";
import type {
  EditorCursorPosition,
  EditorTabItem,
  PendingEditorReveal,
} from "../definitions/types";
import { bindCSharpProject } from "../helpers/csharpChecking";
import { bindPythonProject } from "../helpers/pythonChecking";
import { bindNativeSyntax } from "../helpers/nativeSyntax";
import {
  editorUri,
  useProjectChecking,
  type ProjectState,
  type ProjectLocation,
} from "../helpers/useProjectChecking";
import type { ProjectReader } from "../helpers/projectSources";
import { bindVueScripts } from "../helpers/scriptService";
import { diffUri } from "../helpers/diffUri";
import { ensureMonacoSetup, setScriptChecking } from "../helpers/monacoSetup";
import { syncMonacoThemeFromDocument } from "../helpers/monacoTheme";
import { toMonacoRevealTarget } from "../helpers/searchAndShortcuts";

import { captureInlineEdit } from "../helpers/inlineEdit";
import { readSelection } from "../helpers/selection";
import { breakpointHint, useDebugSources, type DebugSources } from "../helpers/debugSources";
import { MonacoLspBridge, type LspApi, type LspServerItem } from "../helpers/lspClient";
import type { DapBreakpoint, DapSessionClient, DapVariable } from "../helpers/dapClient";
import {
  buildInlineVariableDecorations,
  createDebugHoverProvider,
} from "../helpers/monacoDebugBridge";
import {
  defaultEditorTypography,
  type EditorTypographyPreferences,
} from "../workspace/layout";
const props = defineProps<{
  embedded: boolean;
  searchEnabled: boolean;
  debugEnabled?: boolean;
  checking: boolean;
  projectReader: ProjectReader;
  projectEnabled: boolean;
  nativeEnabled: boolean;
  projectRevision: number;
  syntaxChecking: boolean;
  currentRootPath: string;
  canRead: boolean;
  canWrite: boolean;
  tabs: readonly EditorTabItem[];
  activeTab: EditorTabItem | null;
  activeTabEditable: boolean;
  hasSavedTabs: boolean;
  editableDirtyCount: number;
  disambiguatedDirs: Record<string, string>;
  pendingReveal: PendingEditorReveal | null;
  breakpoints?: readonly DapBreakpoint[];
  stoppedLocation?: { relativePath: string; line: number } | null;
  lspApi?: LspApi;
  lspServers?: readonly LspServerItem[];
  editorPrefs?: EditorTypographyPreferences;
  debugContext?: {
    isPaused: boolean;
    rootPath: string;
    activeFrameId: number | null;
    client: DapSessionClient | null;
    stoppedLocation: { relativePath: string; line: number } | null;
    localVariables: DapVariable[];
  };
}>();

const emit = defineEmits<{
  debugSources: [value: DebugSources];
  quote: [];
  "project-state": [state: ProjectState];
  "project-open": [location: ProjectLocation];
  "editor-error": [message: string];
  "project-error": [message: string];
  "native-error": [message: string];
  "native-state": [state: ProjectState];
  "check-error": [kind: "syntax" | "script"];
  problems: [markers: Monaco.editor.IMarker[]];
  edit: [];
  nextEdit: [];
  "activate-tab": [tabKey: string];
  "close-tab": [tabKey: string];
  "close-other-tabs": [keepTabKey: string];
  "close-saved-tabs": [];
  "content-change": [payload: { tabKey: string; content: string }];
  "cursor-change": [payload: { tabKey: string; position: EditorCursorPosition }];
  "compare-conflict": [tabKey: string];
  "reload-disk": [tabKey: string];
  "force-overwrite": [tabKey: string];
  "exit-diff": [];
  "quick-open": [];
  "open-workspaces": [];
  "open-directory": [];
  "save-all": [];
  save: [];
  "global-search": [];
  "toggle-breakpoint": [relativePath: string, line: number];
}>();

const extensions = useExtensions();
const MarkdownPreview = defineAsyncComponent(() => import("../extensions/MarkdownPreview.vue"));
const previewMode = ref<"code" | "split" | "preview">("code");
const previewHost = ref<HTMLElement>();
const formatting = ref(false);
const stageRef = ref<HTMLElement>();
const tabStrip = ref<HTMLElement>();

// 只移动标签条，保留编辑器键盘焦点和宿主窗口的滚动位置。
function revealActiveTab() {
  const strip = tabStrip.value;
  const selected = strip?.querySelector<HTMLElement>(".cs-tab.is-active");
  if (!strip || !selected || strip.clientWidth === 0) return;
  const frame = strip.getBoundingClientRect();
  const active = selected.getBoundingClientRect();
  if (active.left < frame.left) strip.scrollLeft += active.left - frame.left;
  else if (active.right > frame.right) strip.scrollLeft += active.right - frame.right;
}
watch(
  [
    tabStrip,
    () => props.activeTab?.key,
    () => props.canWrite,
    () =>
      props.tabs.map((tab) => [tab.key, tab.dirty, tab.gitStatus, tab.readOnly, !!tab.conflict]),
  ],
  revealActiveTab,
  { flush: "post" },
);

const codeHostRef = ref<HTMLElement>();
const diffHostRef = ref<HTMLElement>();

let monacoApi: ReturnType<typeof ensureMonacoSetup> | undefined;
let codeEditor: Monaco.editor.IStandaloneCodeEditor | undefined;
let diffEditor: Monaco.editor.IStandaloneDiffEditor | undefined;
let diffOriginalModel: Monaco.editor.ITextModel | undefined;
let resizeObserver: ResizeObserver | undefined;
let themeMutationObserver: MutationObserver | undefined;
let currentBoundTabKey: string | null = null;
let suppressContentSync = false;
let dapDecorations: Monaco.editor.IEditorDecorationsCollection | undefined;
let inlineVarDecorations: Monaco.editor.IEditorDecorationsCollection | undefined;
let disposeDebugHover: Monaco.IDisposable | undefined;
const lspBridges = new Map<string, MonacoLspBridge>();
const lspOpenedDocs = new Map<string, number>();

function syncDapDecorations(): void {
  if (!monacoApi || !codeEditor || !dapDecorations) return;
  const tab = props.activeTab;
  if (!tab || tab.viewMode !== "code") {
    dapDecorations.clear();
    return;
  }
  const items: Monaco.editor.IModelDeltaDecoration[] = [];
  for (const bp of props.breakpoints ?? []) {
    if (bp.relativePath === tab.relativePath && bp.enabled) {
      items.push({
        range: new monacoApi.Range(bp.line, 1, bp.line, 1),
        options: {
          isWholeLine: false,
          glyphMarginClassName: "cs-breakpoint-glyph",
          glyphMarginHoverMessage: { value: `断点: ${bp.relativePath}:${bp.line}` },
        },
      });
    }
  }
  if (props.stoppedLocation && props.stoppedLocation.relativePath === tab.relativePath) {
    items.push({
      range: new monacoApi.Range(props.stoppedLocation.line, 1, props.stoppedLocation.line, 1),
      options: {
        isWholeLine: true,
        className: "cs-debug-stopped-line",
        glyphMarginClassName: "cs-debug-stopped-glyph",
      },
    });
  }
  dapDecorations.set(items);
  const ctx = props.debugContext;
  if (
    inlineVarDecorations &&
    ctx?.isPaused &&
    ctx.stoppedLocation &&
    ctx.stoppedLocation.relativePath === tab.relativePath &&
    ctx.localVariables.length > 0
  ) {
    const model = codeEditor.getModel();
    if (model && !model.isDisposed()) {
      inlineVarDecorations.set(
        buildInlineVariableDecorations(
          monacoApi,
          model,
          ctx.stoppedLocation.line,
          ctx.localVariables,
        ),
      );
    } else {
      inlineVarDecorations.clear();
    }
  } else {
    inlineVarDecorations?.clear();
  }
}

async function ensureLspForActiveTab(): Promise<void> {
  if (!props.lspApi || !props.currentRootPath || !props.activeTab || !monacoApi) return;
  const tab = props.activeTab;
  const server = (props.lspServers ?? []).find((s) => s.available && s.languageId === tab.language);
  if (!server) return;
  const key = `${props.currentRootPath}::${server.languageId}`;
  let bridge = lspBridges.get(key);
  if (!bridge) {
    const api = monacoApi;
    let ticket;
    try {
      ticket = await props.lspApi.createLspTicket({
        rootPath: props.currentRootPath,
        languageId: server.languageId,
      });
    } catch {
      return;
    }
    bridge = new MonacoLspBridge({
      rootPath: props.currentRootPath,
      languageId: server.languageId,
      ticket,
      onDiagnostics: (relPath, markers) => {
        const matchedTab = props.tabs.find(
          (t) => t.rootPath === props.currentRootPath && t.relativePath === relPath,
        );
        const model = matchedTab ? tabModels.get(matchedTab.key) : undefined;
        if (!model) return;
        api.editor.setModelMarkers(
          model,
          `lsp:${server.serverId}`,
          markers.map((m) => ({
            severity:
              m.severity === "error"
                ? api.MarkerSeverity.Error
                : m.severity === "warning"
                  ? api.MarkerSeverity.Warning
                  : m.severity === "hint"
                    ? api.MarkerSeverity.Hint
                    : api.MarkerSeverity.Info,
            message: m.message,
            code: m.code === undefined ? undefined : String(m.code),
            source: m.source || server.displayName,
            startLineNumber: m.startLineNumber,
            startColumn: m.startColumn,
            endLineNumber: m.endLineNumber,
            endColumn: m.endColumn,
          })),
        );
      },
    });
    lspBridges.set(key, bridge);
    try {
      await bridge.connect();
    } catch {
      lspBridges.delete(key);
      return;
    }
  }
  const docKey = `${key}::${tab.relativePath}`;
  const prevVer = lspOpenedDocs.get(docKey);
  if (prevVer === undefined) {
    lspOpenedDocs.set(docKey, 1);
    bridge.didOpen(tab.relativePath, server.languageId, 1, tab.content);
  } else {
    const nextVer = prevVer + 1;
    lspOpenedDocs.set(docKey, nextVer);
    bridge.didChange(tab.relativePath, nextVer, tab.content);
  }
}

watch(
  [
    () => props.activeTab?.key,
    () => props.activeTab?.viewMode,
    () => props.breakpoints,
    () => props.stoppedLocation,
    () => props.debugContext,
  ],
  () => syncDapDecorations(),
  { deep: true },
);
watch(
  [() => props.activeTab?.key, () => props.activeTab?.content, () => props.lspServers],
  () => void ensureLspForActiveTab(),
);
watch(
  () => props.currentRootPath,
  () => {
    for (const bridge of lspBridges.values()) bridge.dispose();
    lspBridges.clear();
    lspOpenedDocs.clear();
  },
);

const tabModels = new Map<string, Monaco.editor.ITextModel>();
const debug = useDebugSources(props, tabModels, (value) => emit("debugSources", value));
const { active: debugTab, activeLines } = debug;
const tabModelDisposables = new Map<string, Monaco.IDisposable>();
const tabViewStates = new Map<string, Monaco.editor.ICodeEditorViewState | null>();

const isSpecialCardVisible = computed(() =>
  Boolean(props.activeTab && (props.activeTab.isBinary || props.activeTab.isTooLarge)),
);

const isCodeCanvasVisible = computed(() =>
  Boolean(
    props.activeTab &&
    !props.activeTab.isBinary &&
    !props.activeTab.isTooLarge &&
    props.activeTab.viewMode === "code",
  ),
);

const isDiffCanvasVisible = computed(() =>
  Boolean(
    props.activeTab &&
    !props.activeTab.isBinary &&
    !props.activeTab.isTooLarge &&
    props.activeTab.viewMode === "diff",
  ),
);

const diffBannerTitle = computed(() => {
  const tab = props.activeTab;
  if (!tab || tab.viewMode !== "diff") return "";
  if (tab.diffSource === "conflict") {
    return `并发冲突对比：磁盘最新版本 ↔ 当前未保存编辑 (${tab.relativePath})`;
  }
  if (tab.headDiff?.headExists === false) {
    return `Git HEAD 对比：新增未提交文件 ↔ 当前工作区缓冲 (${tab.relativePath})`;
  }
  return `Git HEAD 对比：HEAD 基准 ↔ 当前工作区缓冲 (${tab.relativePath})`;
});

const markdown = computed(
  () =>
    isCodeCanvasVisible.value &&
    /\.(md|markdown|mdown|mkd)$/i.test(props.activeTab?.relativePath ?? ""),
);
const preview = computed(() => (markdown.value ? previewMode.value : "code"));
const canFormat = computed(
  () =>
    !!(
      isCodeCanvasVisible.value &&
      props.activeTabEditable &&
      props.activeTab &&
      !props.activeTab.saving &&
      parserFor(props.activeTab.relativePath) &&
      !formatting.value
    ),
);
const views = [
  { id: "code", title: "Markdown 源码", icon: CodeXml },
  { id: "split", title: "Markdown 分屏预览", icon: Columns2 },
  { id: "preview", title: "Markdown 预览", icon: BookOpen },
] as const;
watch(
  () => props.activeTab?.key,
  () => {
    previewMode.value = "code";
  },
);
watch(preview, () => nextTick(layoutEditors));
let disposeLanguages: (() => void) | undefined;
function resolveTypographyOptions(
  prefs?: EditorTypographyPreferences,
): Monaco.editor.IEditorOptions {
  const p = prefs ?? defaultEditorTypography;
  const lineHeight =
    p.lineHeight <= 2 ? Math.round(p.fontSize * p.lineHeight) : Math.round(p.lineHeight);
  return {
    fontFamily: `"${p.fontFamily.replaceAll('"', "")}", "Cascadia Code", "JetBrains Mono", Consolas, ui-monospace, monospace`,
    fontSize: p.fontSize,
    lineHeight,
    fontLigatures: p.fontLigatures,
    wordWrap: p.wordWrap,
    minimap: { enabled: p.minimap },
  };
}

function applyExtensions() {
  if (!monacoApi || !extensions) return;
  disposeLanguages?.();
  disposeLanguages = registerExtensions(monacoApi, extensions.active.value, (reason) =>
    emit("editor-error", reason),
  );
  syncMonacoThemeFromDocument(
    monacoApi,
    extensions.theme.value,
    props.editorPrefs?.colorScheme,
  );
}

watch(
  () => props.editorPrefs,
  (next) => {
    const opts = resolveTypographyOptions(next);
    codeEditor?.updateOptions(opts);
    diffEditor?.updateOptions(opts);
    if (monacoApi) {
      syncMonacoThemeFromDocument(monacoApi, extensions?.theme.value, next?.colorScheme);
    }
  },
  { deep: true },
);
watch(
  () => extensions?.library.value,
  () => {
    applyExtensions();
    syncActiveEditorBinding();
  },
);
watch(
  () => extensions?.workspace.value,
  () => {
    applyExtensions();
    syncActiveEditorBinding();
  },
);
async function formatDocument() {
  const editor = codeEditor,
    model = editor?.getModel(),
    tab = props.activeTab;
  if (!editor || !model || !tab || !canFormat.value) return;
  const version = model.getVersionId();
  const { tabSize, insertSpaces } = model.getOptions();
  formatting.value = true;
  try {
    const output = await formatSource(tab.relativePath, model.getValue(), tabSize, !insertSpaces);
    if (
      model.isDisposed() ||
      editor.getModel() !== model ||
      model.getVersionId() !== version ||
      !props.activeTabEditable ||
      props.activeTab?.key !== tab.key ||
      !isCodeCanvasVisible.value
    )
      return;
    if (output !== model.getValue()) {
      editor.pushUndoStop();
      editor.executeEdits("harbor.format", [{ range: model.getFullModelRange(), text: output }]);
      editor.pushUndoStop();
    }
    if (preview.value !== "preview") editor.focus();
  } catch (e) {
    emit(
      "editor-error",
      "格式化失败，已保留原文。" + (e instanceof Error ? e.message.split("\n")[0] : "请检查语法"),
    );
  } finally {
    formatting.value = false;
  }
}

function layoutEditors(): void {
  const stage = stageRef.value;
  if (!stage) return;
  const rect = stage.getBoundingClientRect();
  const width =
    preview.value === "split"
      ? (codeHostRef.value?.clientWidth ?? 0)
      : Math.max(0, Math.floor(rect.width));
  const height = Math.max(0, Math.floor(rect.height));
  if (width <= 0 || height <= 0) return;
  if (isCodeCanvasVisible.value) {
    codeEditor?.layout({ width, height });
  }
  if (isDiffCanvasVisible.value) {
    diffEditor?.layout({ width, height });
  }
}

function ensureTabModel(tab: EditorTabItem): Monaco.editor.ITextModel | null {
  if (!monacoApi || tab.isBinary || tab.isTooLarge) return null;
  const existing = tabModels.get(tab.key);
  const targetLanguage = languageFor(
    monacoApi,
    extensions?.active.value ?? [],
    tab.relativePath,
    tab.language,
  );
  if (existing && !existing.isDisposed()) {
    if (existing.getLanguageId() !== targetLanguage) {
      monacoApi.editor.setModelLanguage(existing, targetLanguage);
    }
    if (existing.getValue() !== tab.content) {
      suppressContentSync = true;
      try {
        existing.setValue(tab.content);
      } finally {
        suppressContentSync = false;
      }
    }
    return existing;
  }

  const uri = editorUri(monacoApi, tab.rootPath, tab.relativePath);
  const staleByUri = monacoApi.editor.getModel(uri);
  if (staleByUri && !staleByUri.isDisposed()) {
    staleByUri.dispose();
  }

  const created = monacoApi.editor.createModel(tab.content, targetLanguage, uri);
  const tabKey = tab.key;
  const sub = created.onDidChangeContent((event) => {
    debug.changed(tabKey, event.isFlush);
    if (suppressContentSync) return;
    emit("content-change", {
      tabKey,
      content: created.getValue(),
    });
  });
  tabModels.set(tabKey, created);
  tabModelDisposables.set(tabKey, sub);
  return created;
}

function pruneClosedTabModels(activeTabs: readonly EditorTabItem[]): void {
  const validKeys = new Set(activeTabs.map((item) => item.key));
  for (const [key, model] of tabModels.entries()) {
    if (validKeys.has(key)) continue;
    debug.forget(key);
    if (diffEditor?.getModel()?.modified === model) {
      diffEditor.setModel(null);
    }
    if (codeEditor?.getModel() === model) {
      codeEditor.setModel(null);
    }
    tabModelDisposables.get(key)?.dispose();
    tabModelDisposables.delete(key);
    if (!model.isDisposed()) {
      model.dispose();
    }
    tabModels.delete(key);
    tabViewStates.delete(key);
  }
}

function syncActiveEditorBinding(): void {
  if (!monacoApi || !codeEditor || !diffEditor) return;
  const tab = props.activeTab;

  if (currentBoundTabKey && currentBoundTabKey !== tab?.key && codeEditor.getModel()) {
    const state = codeEditor.saveViewState();
    // Monaco 0.52.2 在恢复旧的同词高亮时会取消新模型正在等待的请求。
    // 高亮随光标重算，只保存滚动、选区、折叠等可恢复状态。
    if (state) delete state.contributionsState["editor.contrib.wordHighlighter"];
    tabViewStates.set(currentBoundTabKey, state);
  }

  if (!tab || tab.isBinary || tab.isTooLarge) {
    currentBoundTabKey = tab?.key ?? null;
    diffEditor.setModel(null);
    codeEditor.setModel(null);
    return;
  }

  // 重载磁盘会重写缓冲。先解绑旧的差异视图，避免为即将关闭的视图启动同词高亮。
  if (tab.viewMode !== "diff" && diffEditor.getModel()) {
    diffEditor.setModel(null);
  }
  const tabModel = ensureTabModel(tab);
  if (!tabModel) return;

  const editable = props.activeTabEditable;
  codeEditor.updateOptions({ readOnly: !editable });
  diffEditor.updateOptions({ readOnly: !editable });

  if (tab.viewMode === "diff") {
    const originalText =
      tab.diffSource === "conflict"
        ? (tab.conflict?.diskContent ?? "")
        : (tab.headDiff?.originalContent ?? "");
    const targetLanguage = languageFor(
      monacoApi,
      extensions?.active.value ?? [],
      tab.relativePath,
      tab.language,
    );
    if (
      !diffOriginalModel ||
      diffOriginalModel.isDisposed() ||
      diffEditor.getModel()?.modified !== tabModel ||
      diffOriginalModel.getLanguageId() !== targetLanguage
    ) {
      diffEditor.setModel(null);
      diffOriginalModel?.dispose();
      const uri = diffUri(targetLanguage, tab.relativePath);
      diffOriginalModel = monacoApi.editor.createModel(
        originalText,
        targetLanguage,
        uri && monacoApi.Uri.from(uri),
      );
    } else if (diffOriginalModel.getValue() !== originalText) {
      diffOriginalModel.setValue(originalText);
    }
    const currentDiffModel = diffEditor.getModel();
    if (
      currentDiffModel?.original !== diffOriginalModel ||
      currentDiffModel?.modified !== tabModel
    ) {
      diffEditor.setModel({
        original: diffOriginalModel,
        modified: tabModel,
      });
    }
  } else {
    if (codeEditor.getModel() !== tabModel) {
      codeEditor.setModel(tabModel);
      const savedState = tabViewStates.get(tab.key);
      if (savedState) {
        codeEditor.restoreViewState(savedState);
      }
    }
  }

  currentBoundTabKey = tab.key;
  void nextTick(() => {
    layoutEditors();
  });
}

function applyReveal(reveal: PendingEditorReveal | null): void {
  if (!reveal || !props.activeTab || props.activeTab.isBinary || props.activeTab.isTooLarge) return;
  const target = toMonacoRevealTarget({
    line: reveal.lineNumber,
    column: reveal.column,
    matchLength: reveal.matchLength,
  });
  const editorToReveal =
    props.activeTab.viewMode === "diff" ? diffEditor?.getModifiedEditor() : codeEditor;
  if (!editorToReveal) return;

  editorToReveal.setPosition({
    lineNumber: target.lineNumber,
    column: target.column,
  });
  if (target.endColumn > target.column) {
    editorToReveal.setSelection({
      startLineNumber: target.lineNumber,
      startColumn: target.column,
      endLineNumber: target.lineNumber,
      endColumn: target.endColumn,
    });
  }
  editorToReveal.revealPositionInCenter({
    lineNumber: target.lineNumber,
    column: target.column,
  });
  editorToReveal.focus();
}

function captureSelection() {
  const tab = props.activeTab;
  const editor = tab?.viewMode === "diff" ? diffEditor?.getModifiedEditor() : codeEditor;
  const model = editor?.getModel();
  const range = editor?.getSelection();
  if (!tab || !model || !range || model !== tabModels.get(tab.key) || range.isEmpty()) return null;
  return readSelection(tab.relativePath, tab.dirty, range, model);
}
function captureEdit(next = false) {
  if (
    !codeEditor ||
    !props.activeTab ||
    codeEditor.getModel() !== tabModels.get(props.activeTab.key)
  )
    return null;
  return captureInlineEdit(
    codeEditor,
    () => props.activeTab,
    () => props.canRead && props.canWrite && props.activeTabEditable,
    next,
  );
}
let markerSubscription: Monaco.IDisposable | undefined;
let scriptBinding: Monaco.IDisposable | undefined;
let checkedModel: Monaco.editor.ITextModel | undefined;

function updateProblems() {
  const model = checkedModel;
  if (!model || !monacoApi || model.isDisposed()) {
    emit("problems", []);
    return;
  }
  const markers = monacoApi.editor.getModelMarkers({ resource: model.uri });
  emit(
    "problems",
    markers.filter((item) => item.severity >= monacoApi!.MarkerSeverity.Warning),
  );
}

function syncChecking() {
  scriptBinding?.dispose();
  scriptBinding = undefined;
  checkedModel = undefined;
  const tab = props.activeTab;
  if (monacoApi && props.canRead && tab && !tab.isTooLarge && !tab.isBinary) {
    const model = tabModels.get(tab.key);
    if (model && !model.isDisposed()) {
      const lang = model.getLanguageId();
      if (lang === "csharp" || lang === "python") {
        if (props.syntaxChecking) {
          checkedModel = model;
          try {
            const revision = props.projectRevision;
            scriptBinding = props.nativeEnabled
              ? (lang === "python" ? bindPythonProject : bindCSharpProject)(monacoApi, model, {
                  reader: props.projectReader,
                  entry: tab,
                  tabs: () => props.tabs,
                  valid: () =>
                    props.canRead &&
                    props.nativeEnabled &&
                    props.syntaxChecking &&
                    props.activeTab?.key === tab.key &&
                    props.currentRootPath === tab.rootPath &&
                    props.projectRevision === revision,
                  state: (state) => emit("native-state", state),
                  open: (target) => emit("project-open", target),
                  fail: (message) => emit("native-error", message),
                })
              : bindNativeSyntax(monacoApi, model, lang, () => emit("check-error", "syntax"));
          } catch {
            if (props.nativeEnabled) emit("native-error", "无法创建项目分析进程");
            else emit("check-error", "syntax");
          }
        }
      } else if (props.checking) {
        checkedModel = model;
        if (tab.relativePath.toLowerCase().endsWith(".vue")) {
          scriptBinding = bindVueScripts(monacoApi, model, () => emit("check-error", "script"));
        }
      }
    }
  }
  updateProblems();
}

function nextProblem() {
  const editor =
    props.activeTab?.viewMode === "diff" ? diffEditor?.getModifiedEditor() : codeEditor;
  if (!editor || !checkedModel || editor.getModel() !== checkedModel) return;
  editor.focus();
  editor.trigger("harbor", "editor.action.marker.next", null);
}

defineExpose({ captureSelection, captureEdit, nextProblem });
onMounted(() => {
  const api = ensureMonacoSetup();
  monacoApi = api;
  applyExtensions();
  if (props.checking && props.canRead) setScriptChecking(true);
  markerSubscription = api.editor.onDidChangeMarkers((resources) => {
    if (checkedModel && resources.some((uri) => uri.toString() === checkedModel?.uri.toString()))
      updateProblems();
  });

  const sharedEditorOptions: Monaco.editor.IStandaloneEditorConstructionOptions = {
    "semanticHighlighting.enabled": true,
    automaticLayout: false,
    stickyScroll: { enabled: false },
    ...resolveTypographyOptions(props.editorPrefs),
    scrollBeyondLastLine: false,
    smoothScrolling: true,
    renderWhitespace: "selection",
    tabSize: 2,
    bracketPairColorization: { enabled: true },
    padding: { top: 8, bottom: 8 },
  };

  // Monaco 0.52 在短文件整段替换后可能按旧折叠区间取行。首行可见时无需固定标题。
  function bindStickyScroll(editor: Monaco.editor.ICodeEditor) {
    let active = false;
    editor.onDidScrollChange((event) => {
      if (!event.scrollTopChanged) return;
      const enabled = event.scrollTop > 0;
      if (active === enabled) return;
      active = enabled;
      editor.updateOptions({ stickyScroll: { enabled } });
    });
  }
  if (codeHostRef.value) {
    codeEditor = api.editor.create(codeHostRef.value, {
      ...sharedEditorOptions,
      glyphMargin: true,
    });
    dapDecorations = codeEditor.createDecorationsCollection();
    inlineVarDecorations = codeEditor.createDecorationsCollection();
    disposeDebugHover = createDebugHoverProvider(api, () => {
      const ctx = props.debugContext;
      return {
        isPaused: Boolean(ctx?.isPaused),
        rootPath: ctx?.rootPath ?? props.currentRootPath,
        activeFrameId: ctx?.activeFrameId ?? null,
        client: ctx?.client ?? null,
        isFileInWorkspace: (uri) => {
          const activeModel = codeEditor?.getModel();
          return Boolean(activeModel && activeModel.uri.toString() === uri.toString()) ||
            Array.from(tabModels.values()).some((m) => m.uri.toString() === uri.toString());
        },
      };
    });
    codeEditor.onMouseDown((event) => {
      const tab = props.activeTab;
      if (!tab || tab.viewMode !== "code" || !event.target.position) return;
      if (
        event.target.type === api.editor.MouseTargetType.GUTTER_GLYPH_MARGIN ||
        event.target.type === api.editor.MouseTargetType.GUTTER_LINE_NUMBERS
      ) {
        emit("toggle-breakpoint", tab.relativePath, event.target.position.lineNumber);
      }
    });
    syncDapDecorations();
    bindStickyScroll(codeEditor);
    if (!props.embedded) {
      codeEditor.addAction({
        id: "harbor.toggleBreakpoint",
        label: "切换断点 (Toggle Breakpoint)",
        keybindings: [api.KeyCode.F9],
        contextMenuGroupId: "navigation",
        contextMenuOrder: 1.5,
        run: (ed) => {
          const tab = props.activeTab;
          const pos = ed.getPosition();
          if (tab && tab.viewMode === "code" && pos) {
            emit("toggle-breakpoint", tab.relativePath, pos.lineNumber);
          }
        },
      });
    }
    codeEditor.addCommand(api.KeyMod.Shift | api.KeyMod.Alt | api.KeyCode.KeyF, () => {
      if (canFormat.value) void formatDocument();
      else emit("editor-error", "此文件没有可用的格式化器，或文件为只读");
    });
    codeEditor.addCommand(
      api.KeyMod.CtrlCmd | api.KeyMod.Shift | api.KeyCode.KeyV,
      () => {
        if (markdown.value) previewMode.value = preview.value === "split" ? "code" : "split";
      },
      "resourceExtname == .md || resourceExtname == .markdown",
    );
    codeEditor.onDidScrollChange((e) => {
      const target = previewHost.value?.firstElementChild;
      if (!target || !e.scrollTopChanged || !codeEditor || preview.value !== "split") return;
      const range = e.scrollHeight - codeEditor.getLayoutInfo().height;
      if (range > 0)
        target.scrollTop = (e.scrollTop / range) * (target.scrollHeight - target.clientHeight);
    });
    codeEditor.onDidChangeCursorPosition((ev) => {
      if (!props.activeTab) return;
      emit("cursor-change", {
        tabKey: props.activeTab.key,
        position: {
          lineNumber: ev.position.lineNumber,
          column: ev.position.column,
        },
      });
    });
    if (props.embedded) {
      debug.bind(api, codeEditor);
      codeEditor.addCommand(api.KeyMod.CtrlCmd | api.KeyCode.KeyL, () => emit("quote"));
      codeEditor.addCommand(api.KeyMod.CtrlCmd | api.KeyCode.KeyI, () => emit("edit"));
      codeEditor.addCommand(api.KeyMod.CtrlCmd | api.KeyMod.Alt | api.KeyCode.KeyI, () =>
        emit("nextEdit"),
      );
    }
    codeEditor.addCommand(api.KeyMod.CtrlCmd | api.KeyCode.KeyS, () => {
      emit("save");
    });
    codeEditor.addCommand(api.KeyMod.CtrlCmd | api.KeyCode.KeyP, () => {
      emit("quick-open");
    });
    codeEditor.addCommand(api.KeyMod.CtrlCmd | api.KeyMod.Shift | api.KeyCode.KeyF, () => {
      emit("global-search");
    });
  }

  if (diffHostRef.value) {
    diffEditor = api.editor.createDiffEditor(diffHostRef.value, {
      ...sharedEditorOptions,
      renderSideBySide: true,
      originalEditable: false,
      enableSplitViewResizing: true,
    });
    const modifiedInner = diffEditor.getModifiedEditor();
    bindStickyScroll(modifiedInner);
    bindStickyScroll(diffEditor.getOriginalEditor());
    modifiedInner.onDidChangeCursorPosition((ev) => {
      if (!props.activeTab) return;
      emit("cursor-change", {
        tabKey: props.activeTab.key,
        position: {
          lineNumber: ev.position.lineNumber,
          column: ev.position.column,
        },
      });
    });
    if (props.embedded)
      modifiedInner.addCommand(api.KeyMod.CtrlCmd | api.KeyCode.KeyL, () => emit("quote"));
    modifiedInner.addCommand(api.KeyMod.CtrlCmd | api.KeyCode.KeyS, () => {
      emit("save");
    });
  }

  if (stageRef.value && typeof ResizeObserver !== "undefined") {
    resizeObserver = new ResizeObserver(() => {
      layoutEditors();
      revealActiveTab();
    });
    resizeObserver.observe(stageRef.value);
  }

  if (typeof document !== "undefined" && typeof MutationObserver !== "undefined") {
    themeMutationObserver = new MutationObserver(() => {
      if (monacoApi) {
        syncMonacoThemeFromDocument(
          monacoApi,
          extensions?.theme.value,
          props.editorPrefs?.colorScheme,
        );
      }
    });
    themeMutationObserver.observe(document.documentElement, {
      attributes: true,
      attributeFilter: ["data-theme", "style"],
    });
  }

  syncActiveEditorBinding();
  syncChecking();
  if (props.pendingReveal) {
    void nextTick(() => applyReveal(props.pendingReveal));
  }
});

useProjectChecking(
  props,
  () => monacoApi,
  tabModels,
  (state) => emit("project-state", state),
  (location) => emit("project-open", location),
  (message) => emit("project-error", message),
);

watch(
  () => props.tabs,
  (nextTabs) => {
    pruneClosedTabModels(nextTabs);
  },
);

watch(
  () => [
    props.activeTab?.key,
    props.activeTab?.viewMode,
    props.activeTab?.diffSource,
    props.activeTab?.content,
    props.activeTab?.language,
    props.activeTab?.headDiff?.originalContent,
    props.activeTab?.conflict?.diskContent,
    props.activeTabEditable,
  ],
  () => {
    syncActiveEditorBinding();
  },
);

watch(
  () => props.pendingReveal?.revision,
  () => {
    void nextTick(() => {
      syncActiveEditorBinding();
      applyReveal(props.pendingReveal);
    });
  },
);

watch(
  () => props.checking && props.canRead,
  (enabled) => setScriptChecking(enabled),
);
watch(
  [
    () => props.checking,
    () => props.syntaxChecking,
    () => props.nativeEnabled,
    () => (props.nativeEnabled ? props.projectRevision : 0),
    () => (props.nativeEnabled ? props.tabs.map((tab) => tab.key).join("\n") : ""),
    () => props.canRead,
    () => props.activeTab?.key,
    () => props.activeTab?.language,
    () => props.activeTab?.isTooLarge,
    () => props.activeTab?.isBinary,
  ],
  syncChecking,
  { flush: "post" },
);
onBeforeUnmount(() => {
  disposeDebugHover?.dispose();
  disposeLanguages?.();
  markerSubscription?.dispose();
  scriptBinding?.dispose();
  if (props.checking && props.canRead) setScriptChecking(false);
  resizeObserver?.disconnect();
  themeMutationObserver?.disconnect();
  diffEditor?.setModel(null);
  codeEditor?.setModel(null);
  diffEditor?.dispose();
  codeEditor?.dispose();
  if (diffOriginalModel && !diffOriginalModel.isDisposed()) {
    diffOriginalModel.dispose();
  }
  for (const sub of tabModelDisposables.values()) {
    sub.dispose();
  }
  tabModelDisposables.clear();
  for (const model of tabModels.values()) {
    if (!model.isDisposed()) {
      model.dispose();
    }
  }
  tabModels.clear();
  tabViewStates.clear();
});
</script>

<template>
  <main class="cs-editor-pane" aria-label="多标签代码编辑区">
    <!-- 多标签页栏 -->
    <div
      v-if="props.tabs.length > 0"
      class="cs-tabbar"
      role="tablist"
      aria-label="打开的文件标签页"
    >
      <div ref="tabStrip" class="cs-tabbar-scroll">
        <div
          v-for="tab in props.tabs"
          :key="tab.key"
          role="tab"
          tabindex="0"
          :aria-selected="props.activeTab?.key === tab.key"
          class="cs-tab"
          :class="{
            'is-active': props.activeTab?.key === tab.key,
            'has-conflict': Boolean(tab.conflict),
          }"
          :title="tab.relativePath"
          @click="emit('activate-tab', tab.key)"
          @keydown.enter.prevent="emit('activate-tab', tab.key)"
        >
          <FileIcon :path="tab.relativePath"><FileCode2 :size="14" class="cs-tab-icon" /></FileIcon>
          <span class="cs-tab-name">{{ tab.name }}</span>
          <span v-if="props.disambiguatedDirs[tab.key]" class="cs-tab-dir">
            {{ props.disambiguatedDirs[tab.key] }}
          </span>
          <span v-if="tab.gitStatus" class="cs-git-badge" :data-tone="gitStatusTone(tab.gitStatus)">
            {{ tab.gitStatus }}
          </span>
          <Lock
            v-if="tab.readOnly || !props.canWrite"
            :size="12"
            class="cs-tab-lock"
            title="只读"
          />
          <AlertTriangle
            v-if="tab.conflict"
            :size="12"
            class="cs-tab-conflict-icon"
            title="存在 409 并发冲突"
          />
          <span v-if="tab.dirty" class="cs-dirty-dot" title="未保存更改" aria-label="未保存" />
          <button
            type="button"
            class="cs-tab-close"
            :aria-label="`关闭标签 ${tab.name}`"
            title="关闭标签"
            @click.stop="emit('close-tab', tab.key)"
          >
            <X :size="14" />
          </button>
        </div>
      </div>

      <div class="cs-tabbar-tools">
        <template v-if="markdown"
          ><button
            v-for="mode in views"
            :key="mode.id"
            type="button"
            class="cs-tabbar-tool-btn"
            :aria-label="mode.title"
            :title="mode.title"
            :aria-pressed="preview === mode.id"
            @click="previewMode = mode.id"
          >
            <component :is="mode.icon" :size="16" /></button
        ></template>
        <button
          v-if="isCodeCanvasVisible"
          class="cs-tabbar-tool-btn"
          type="button"
          aria-label="格式化文档"
          :title="
            !parserFor(activeTab?.relativePath ?? '')
              ? '当前语言暂无格式化器'
              : '格式化文档 (Shift+Alt+F)'
          "
          :disabled="!canFormat"
          @click="formatDocument"
        >
          <WandSparkles :size="16" />
        </button>
        <button
          type="button"
          class="cs-tabbar-tool-btn"
          aria-label="保存"
          title="保存 (Ctrl+S)"
          :disabled="
            !activeTabEditable ||
            !activeTab ||
            activeTab.saving ||
            (!activeTab.dirty && !activeTab.conflict)
          "
          @click="emit('save')"
        >
          <Save :size="16" />
        </button>
        <button
          type="button"
          class="cs-tabbar-tool-btn"
          aria-label="全部保存"
          :title="'全部保存 (Ctrl+Shift+S) · ' + editableDirtyCount"
          :disabled="!canWrite || !editableDirtyCount"
          @click="emit('save-all')"
        >
          <SaveAll :size="16" />
        </button>
        <button
          v-if="debugTab"
          type="button"
          class="cs-tabbar-tool-btn cs-toggle-breakpoint"
          :aria-pressed="activeLines.includes(debugTab.cursor.lineNumber)"
          aria-keyshortcuts="F9"
          data-testid="toggle-breakpoint"
          :title="breakpointHint"
          @click="debug.toggle()"
        >
          断点 F9
        </button>
        <button
          type="button"
          class="cs-tabbar-tool-btn"
          :disabled="!props.hasSavedTabs"
          title="关闭全部已保存的干净标签"
          @click="emit('close-saved-tabs')"
        >
          <ListX :size="16" aria-label="关闭已保存" />
        </button>
        <button
          type="button"
          class="cs-tabbar-tool-btn"
          :disabled="!props.activeTab || props.tabs.length <= 1"
          title="关闭除当前活动标签外的其他标签"
          @click="props.activeTab && emit('close-other-tabs', props.activeTab.key)"
        >
          <CopyX :size="16" aria-label="关闭其他" />
        </button>
      </div>
    </div>

    <!-- 409 乐观并发冲突提示条 -->
    <div
      v-if="props.activeTab?.conflict"
      class="cs-conflict-banner"
      role="alert"
      aria-live="assertive"
    >
      <div class="cs-conflict-text">
        <AlertTriangle :size="16" class="cs-conflict-icon" />
        <span>{{ props.activeTab.conflict.message }}</span>
      </div>
      <div class="cs-conflict-actions">
        <button
          type="button"
          class="button cs-toolbar-btn"
          :disabled="props.activeTab.diffLoading || props.activeTab.saving"
          @click="emit('compare-conflict', props.activeTab.key)"
        >
          <GitCompareArrows :size="14" />
          <span>对比磁盘版本</span>
        </button>
        <button
          type="button"
          class="button cs-toolbar-btn"
          :disabled="props.activeTab.saving"
          @click="emit('reload-disk', props.activeTab.key)"
        >
          <RefreshCw :size="14" />
          <span>重新加载磁盘</span>
        </button>
        <button
          type="button"
          class="button cs-danger-btn cs-toolbar-btn"
          :disabled="!props.activeTabEditable || props.activeTab.saving"
          @click="emit('force-overwrite', props.activeTab.key)"
        >
          <span>强制覆盖保存</span>
        </button>
      </div>
    </div>

    <!-- Diff 模式信息横条 -->
    <div v-if="isDiffCanvasVisible" class="cs-diff-strip">
      <div class="cs-diff-strip-title">
        <GitCompareArrows :size="14" />
        <span>{{ diffBannerTitle }}</span>
      </div>
      <button
        type="button"
        class="hw-icon"
        title="返回代码编辑"
        aria-label="返回代码编辑"
        @click="emit('exit-diff')"
      >
        <ArrowLeft :size="14" />
      </button>
    </div>

    <!-- 编辑舞台区（含空状态、二进制/超大只读提示卡片与 Monaco 实例宿主） -->
    <div ref="stageRef" class="cs-editor-stage" :class="{ 'cs-split': preview === 'split' }">
      <!-- 未打开标签欢迎态 -->
      <div v-if="!props.activeTab" class="cs-stage-placeholder">
        <div class="cs-start">
          <FileCode2 :size="54" :stroke-width="1.25" />
          <h2>{{ props.currentRootPath ? "打开文件开始编辑" : "打开工作区" }}</h2>
          <button
            v-if="!embedded"
            class="cs-file-link"
            type="button"
            @click="emit('open-workspaces')"
          >
            <FolderKanban :size="16" />选择工作空间…
          </button>
          <button
            v-if="!embedded"
            class="cs-file-link"
            type="button"
            @click="emit('open-directory')"
          >
            <FolderOpen :size="16" />打开目录…
          </button>
          <button
            class="cs-file-link"
            type="button"
            :disabled="!props.currentRootPath"
            @click="emit('quick-open')"
          >
            <Search :size="16" /><span>快速跳转文件</span><kbd class="cs-kbd">Ctrl+P</kbd>
          </button>
          <button
            v-if="searchEnabled"
            class="cs-file-link"
            type="button"
            :disabled="!props.currentRootPath"
            @click="emit('global-search')"
          >
            <Files :size="16" /><span>全局搜索与替换</span><kbd class="cs-kbd">Ctrl+Shift+F</kbd>
          </button>
        </div>
      </div>
      <!-- 二进制或超大文件优雅只读提示卡片 -->
      <div v-else-if="isSpecialCardVisible" class="cs-stage-placeholder">
        <div class="cs-status-card">
          <div class="cs-status-card-header">
            <div class="cs-status-card-heading">
              <FileWarning :size="18" />
              <h2 class="cs-status-card-title">{{ props.activeTab.name }}</h2>
            </div>
            <span class="cs-status-pill is-warning">
              {{ props.activeTab.isBinary ? "二进制文件" : "超大文件只读保护" }}
            </span>
          </div>
          <small class="cs-status-card-desc">
            <template v-if="props.activeTab.isBinary">
              该文件包含二进制字节流，无法作为 UTF-8 纯文本在 Monaco
              编辑器中直接渲染，不会影响其他代码标签页正常编辑。
            </template>
            <template v-else>
              该文件体积超过在线编辑器单文件安全读写阈值（4
              MiB），已自动启用只读保护以免阻塞浏览器渲染线程。
            </template>
          </small>
          <div class="cs-file-meta-grid cs-tabular">
            <div>
              <span>相对路径：</span>
              <code>{{ props.activeTab.relativePath }}</code>
            </div>
            <div>
              <span>文件大小：</span>
              <strong>{{ formatByteSize(props.activeTab.sizeBytes) }}</strong>
            </div>
            <div>
              <span>识别类型：</span>
              <strong>{{ formatLanguageLabel(props.activeTab.language) }}</strong>
            </div>
          </div>
        </div>
      </div>

      <!-- Monaco 单文件与 Diff 宿主容器（v-show 保持实例存活） -->
      <div
        v-show="isCodeCanvasVisible && preview !== 'preview'"
        ref="codeHostRef"
        class="cs-monaco-host"
      />
      <div v-if="preview !== 'code' && activeTab" ref="previewHost" class="cs-md-preview">
        <MarkdownPreview :source="activeTab.content" />
      </div>
      <div v-show="isDiffCanvasVisible" ref="diffHostRef" class="cs-monaco-host" />
    </div>
  </main>
</template>
