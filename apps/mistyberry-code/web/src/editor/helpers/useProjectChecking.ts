import type * as Monaco from "monaco-editor";
import { onBeforeUnmount, onMounted, watch } from "vue";
import type { EditorTabItem } from "../definitions/types";
import { setScriptChecking } from "./monacoSetup";
import type { ProjectReader, ProjectAnalysis } from "./projectSources";

export interface ProjectState {
  label: string;
  detail: string;
}
export interface ProjectLocation {
  path: string;
  line: number;
  column: number;
  valid: () => boolean;
}

interface ProjectContext {
  currentRootPath: string;
  checking: boolean;
  canRead: boolean;
  projectEnabled: boolean;
  projectRevision: number;
  activeTab: EditorTabItem | null;
  tabs: readonly EditorTabItem[];
  projectReader: ProjectReader;
}

export function editorUri(api: typeof Monaco, root: string, path: string) {
  return api.Uri.from({
    scheme: "inmemory",
    authority: "mistyberry-editor",
    path: "/" + encodeURIComponent(root) + "/" + path,
  });
}

export function useProjectChecking(
  props: ProjectContext,
  getApi: () => typeof Monaco | undefined,
  models: ReadonlyMap<string, Monaco.editor.ITextModel>,
  status: (state: ProjectState) => void,
  navigate: (target: ProjectLocation) => void,
  failure: (message: string) => void,
) {
  let sequence = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;
  let clear: (() => void) | undefined;
  let previous = "";
  let mounted = false;

  function release() {
    clear?.();
    clear = undefined;
    previous = "";
  }
  function bind(api: typeof Monaco, root: string, analysis: ProjectAnalysis) {
    const owned = new Map<string, string>();
    const handles: Monaco.IDisposable[] = [];
    const ts = api.languages.typescript;
    let active = true;
    const valid = () =>
      active &&
      props.projectEnabled &&
      props.canRead &&
      props.checking &&
      props.currentRootPath === root;
    clear = () => {
      active = false;
      for (const item of handles) item.dispose();
      // Monaco 在悬停、定义与引用查询时可能为附加库创建模型，保留已经成为标签页的缓冲。
      const opened = new Set(models.values());
      for (const model of api.editor.getModels()) {
        if (owned.has(model.uri.toString()) && !opened.has(model)) model.dispose();
      }
      setScriptChecking(props.canRead && props.checking);
    };
    const baseUrl = editorUri(api, root, "").toString().slice(0, -1);
    const directory = props.activeTab?.relativePath.split("/").slice(0, -1).join("/") ?? "";
    for (const [path, text] of analysis.dependencies) {
      const key = editorUri(api, root, path).toString();
      owned.set(key, path);
      // Monaco 使用转义后的模型 URI，TS 模块解析器则按导入字面量拼接相对路径。
      const names = new Set([baseUrl + "/" + path]);
      if (directory && path.startsWith(directory + "/")) {
        names.add(editorUri(api, root, directory).toString() + path.slice(directory.length));
      }
      for (const name of names) {
        for (const defaults of [ts.typescriptDefaults, ts.javascriptDefaults])
          handles.push(defaults.addExtraLib(text, name));
      }
    }
    handles.push(
      api.editor.registerEditorOpener({
        openCodeEditor(editor, resource, position) {
          const path = owned.get(resource.toString());
          const source = props.activeTab;
          if (
            !path ||
            !valid() ||
            !source ||
            source.rootPath !== root ||
            editor.getModel() !== models.get(source.key)
          )
            return false;
          const model = editor.getModel();
          const version = model?.getVersionId();
          const line =
            position && ("lineNumber" in position ? position.lineNumber : position.startLineNumber);
          const column =
            position && ("column" in position ? position.column : position.startColumn);
          navigate({
            path,
            line: line ?? 1,
            column: column ?? 1,
            valid: () =>
              valid() && props.activeTab?.key === source.key && model?.getVersionId() === version,
          });
          return true;
        },
      }),
    );
    setScriptChecking(true, {
      baseUrl,
      options: analysis.options,
    });
  }

  function schedule(reset: boolean) {
    const token = ++sequence;
    clearTimeout(timer);
    if (reset) release();
    const tab = props.activeTab;
    const root = props.currentRootPath;
    const api = getApi();
    if (
      !mounted ||
      !api ||
      !props.projectEnabled ||
      !props.checking ||
      !props.canRead ||
      !tab ||
      tab.rootPath !== root ||
      tab.isBinary ||
      tab.isTooLarge ||
      !/(?:\.[cm]?[jt]sx?|\.vue)$/i.test(tab.relativePath)
    ) {
      release();
      status({ label: "待命", detail: "请选择 TS、JS 或 Vue 脚本" });
      return;
    }
    const current = () =>
      token === sequence &&
      mounted &&
      props.projectEnabled &&
      props.checking &&
      props.canRead &&
      props.currentRootPath === root &&
      props.activeTab?.key === tab.key;
    if (reset) status({ label: "读取中", detail: "正在读取项目配置和导入依赖" });
    timer = setTimeout(
      async () => {
        try {
          const { loadProject, importSignature } = await import("./projectSources");
          if (!current()) return;
          const key = importSignature(tab.relativePath, tab.content);
          if (!reset && clear && key === previous) return;
          status({ label: "读取中", detail: "正在读取项目配置和导入依赖" });
          const analysis = await loadProject(props.projectReader, tab, props.tabs, current);
          if (!current()) return;
          release();
          bind(api, root, analysis);
          previous = key;
          const { limited, partial, missing, dependencies, bytes, options } = analysis;
          const detail = [
            options.config ?? "默认配置",
            dependencies.size + " 个依赖",
            Math.ceil(bytes / 1024) + " KiB",
          ];
          if (limited) detail.push("已达分析上限");
          if (partial) detail.push("部分语法或配置未解析");
          if (missing) detail.push(missing + " 个导入未解析");
          status({
            label: (limited || partial || missing ? "部分 " : "") + dependencies.size,
            detail: detail.join(" · "),
          });
        } catch (error) {
          if (!current()) return;
          release();
          failure(error instanceof Error ? error.message : "请核对工作区和文件读取权限");
        }
      },
      reset ? 0 : 500,
    );
  }
  watch(
    [
      () => props.projectEnabled,
      () => props.canRead,
      () => props.checking,
      () => props.currentRootPath,
      () => props.activeTab?.key,
      () => props.projectRevision,
    ],
    () => schedule(true),
    { flush: "sync" },
  );
  watch(
    () => props.activeTab?.content,
    () => schedule(false),
  );
  watch(
    () => props.tabs.map((tab) => tab.key).join("\n"),
    () => schedule(true),
  );
  onMounted(() => {
    mounted = true;
    schedule(true);
  });
  onBeforeUnmount(() => {
    mounted = false;
    sequence++;
    clearTimeout(timer);
    release();
  });
}
