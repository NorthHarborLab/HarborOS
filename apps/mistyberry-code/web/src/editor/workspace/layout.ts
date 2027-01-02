import type { createDesktopClient, DesktopDevEngineKind } from "@mistyberry/desktop-sdk";
import {
  getCurrentInstance,
  onMounted,
  onBeforeUnmount,
  provide,
  computed,
  ref,
  toRaw,
  watch,
  type InjectionKey,
  type Ref,
} from "vue";
import type { LucideIcon } from "lucide-vue-next";

export const edges = ["left", "right", "bottom"] as const;
export type Edge = (typeof edges)[number];
export const labels = { left: "左侧", right: "右侧", bottom: "底部" };
export interface WorkspaceView {
  id: string;
  label: string;
  icon: LucideIcon;
  edge: Edge;
  initial?: boolean;
  transient?: boolean;
  keep?: boolean;
  testId?: string;
}
export interface Placement {
  enabled: boolean;
  edge: Edge;
}
export const defaultCommitPrompt =
  "用中文写一条简洁、具体的 Git 提交消息。首行概括本次改动，必要时空一行后说明原因和关键影响。";
export interface CommitPreferences {
  engine: DesktopDevEngineKind;
  prompt: string;
}
export interface ExplorerPreferences {
  showIgnored: boolean;
  gitColors: boolean;
}
export function useEditorText() {
  const english = ref(false);
  let observer: MutationObserver | undefined;
  onMounted(() => {
    const root = document.documentElement;
    const sync = () => {
      english.value = /^en(?:-|$)/i.test(root.lang);
    };
    sync();
    observer = new MutationObserver(sync);
    observer.observe(root, { attributes: true, attributeFilter: ["lang"] });
  });
  onBeforeUnmount(() => observer?.disconnect());
  return (zh: string, en: string) => (english.value ? en : zh);
}

export const editorFonts = [
  "Cascadia Code",
  "JetBrains Mono",
  "Fira Code",
  "Consolas",
  "monospace",
];
export const editorSchemes = {
  "rider-auto": "Rider",
  "rider-dark": "Rider Dark",
  "rider-light": "Rider Light",
  "vscode-dark": "VS Code Dark+",
};
export interface EditorTypographyPreferences {
  fontFamily: string;
  fontSize: number;
  lineHeight: number;
  fontLigatures: boolean;
  wordWrap: "off" | "on";
  minimap: boolean;
  stickyScroll: boolean;
  inlayHints: boolean;
  codeVision: boolean;
  colorScheme: keyof typeof editorSchemes | "extension";
  extensionThemeId?: string;
}
export const defaultEditorTypography: EditorTypographyPreferences = {
  fontFamily: "Cascadia Code",
  fontSize: 13,
  lineHeight: 20,
  fontLigatures: true,
  wordWrap: "off",
  minimap: false,
  stickyScroll: true,
  inlayHints: true,
  codeVision: true,
  colorScheme: "rider-auto",
};
export const editorPrefsKey: InjectionKey<Ref<EditorTypographyPreferences>> = Symbol("editorPrefs");

export function editorThemeChoice(
  id: string,
): Pick<EditorTypographyPreferences, "colorScheme" | "extensionThemeId"> {
  if (Object.hasOwn(editorSchemes, id))
    return { colorScheme: id as keyof typeof editorSchemes, extensionThemeId: undefined };
  return { colorScheme: "extension", extensionThemeId: id };
}
function restoreEditor(saved?: Partial<EditorTypographyPreferences>) {
  const editor = { ...defaultEditorTypography };
  if (!saved) return editor;
  const { fontFamily, fontSize, lineHeight, colorScheme, extensionThemeId } = saved;
  if (
    typeof fontFamily === "string" &&
    fontFamily.trim() &&
    fontFamily.length <= 256 &&
    !/[;{}\p{Cc}]/u.test(fontFamily)
  )
    editor.fontFamily = fontFamily.trim();
  if (
    typeof fontSize === "number" &&
    Number.isInteger(fontSize) &&
    fontSize >= 11 &&
    fontSize <= 28
  )
    editor.fontSize = fontSize;
  if (
    typeof lineHeight === "number" &&
    ((lineHeight >= 1.2 && lineHeight <= 2) || (lineHeight >= 16 && lineHeight <= 40))
  )
    editor.lineHeight = lineHeight;
  if (typeof saved.fontLigatures === "boolean") editor.fontLigatures = saved.fontLigatures;
  if (typeof saved.minimap === "boolean") editor.minimap = saved.minimap;
  if (typeof saved.stickyScroll === "boolean") editor.stickyScroll = saved.stickyScroll;
  if (typeof saved.inlayHints === "boolean") editor.inlayHints = saved.inlayHints;
  if (typeof saved.codeVision === "boolean") editor.codeVision = saved.codeVision;
  if (saved.wordWrap === "on" || saved.wordWrap === "off") editor.wordWrap = saved.wordWrap;
  if (
    typeof colorScheme === "string" &&
    (Object.hasOwn(editorSchemes, colorScheme) || colorScheme === "extension")
  )
    editor.colorScheme = colorScheme;
  if (
    editor.colorScheme === "extension" &&
    typeof extensionThemeId === "string" &&
    extensionThemeId.length <= 256
  )
    editor.extensionThemeId = extensionThemeId;
  return editor;
}

export const defaultCommitHeight = 86;
export const commitHeightKey: InjectionKey<Ref<number>> = Symbol("commitHeight");
export interface Layout {
  editor: EditorTypographyPreferences;
  commitHeight: number;
  explorer: ExplorerPreferences;
  gitTab: "changes" | "history" | "branches";
  commit: CommitPreferences;
  recent: "left" | "right";
  order: string[];
  views: Record<string, Placement>;
  active: Record<Edge, string>;
  sizes: Record<Edge, number>;
}

export function defaultLayout(views: WorkspaceView[]): Layout {
  const layout: Layout = {
    editor: { ...defaultEditorTypography },
    commitHeight: defaultCommitHeight,
    explorer: { showIgnored: false, gitColors: true },
    commit: { engine: "codex", prompt: defaultCommitPrompt },
    recent: "left",
    gitTab: "changes",
    order: views.map((view) => view.id),
    views: {},
    active: { left: "", right: "", bottom: "" },
    sizes: { left: 280, right: 368, bottom: 268 },
  };
  for (const view of views) {
    layout.views[view.id] = { enabled: true, edge: view.edge };
    if (view.initial) layout.active[view.edge] = view.id;
  }
  return layout;
}

const fallbackLayoutStorage = new Map<string, string>();

/** 仅用于无宿主单元测试隔离清理内存布局回退缓存。 */
export function resetFallbackLayoutStorage(): void {
  fallbackLayoutStorage.clear();
}

/** 仅用于无宿主单元测试写入初始内存布局回退快照。 */
export function seedFallbackLayoutStorage(key: string, value: string): void {
  fallbackLayoutStorage.set(key, value);
}

function restore(views: WorkspaceView[], key: string, snapshot?: string) {
  const layout = defaultLayout(views);
  try {
    const raw = snapshot ?? fallbackLayoutStorage.get(key) ?? null;
    const saved: Partial<Layout> | null = raw ? JSON.parse(raw) : null;
    if (saved?.explorer) {
      layout.explorer.showIgnored = saved.explorer.showIgnored === true;
      layout.explorer.gitColors = saved.explorer.gitColors !== false;
    }
    if (!saved) return layout;
    layout.editor = restoreEditor(saved.editor);
    const mergeSolution = !!layout.views.explorer && !layout.views.solution;
    const migrate = (id: string) => (mergeSolution && id === "solution" ? "explorer" : id);
    if (
      typeof saved.commitHeight === "number" &&
      saved.commitHeight >= 50 &&
      saved.commitHeight <= 16384
    )
      layout.commitHeight = saved.commitHeight;
    if (saved?.gitTab === "history" || saved?.gitTab === "branches") layout.gitTab = saved.gitTab;
    if (saved?.recent === "right") layout.recent = "right";
    const ai = saved?.commit;
    if (
      ai &&
      ["agy", "codex", "custom"].includes(ai.engine) &&
      typeof ai.prompt === "string" &&
      ai.prompt.trim() &&
      ai.prompt.length <= 2000
    )
      layout.commit = { engine: ai.engine, prompt: ai.prompt };
    if (Array.isArray(saved?.order)) {
      const known = new Set(layout.order);
      layout.order = [
        ...new Set([...saved.order.map(migrate).filter((id) => known.has(id)), ...layout.order]),
      ];
    }
    for (const { id } of views) {
      const oldSolution = mergeSolution && id === "explorer" ? saved.views?.solution : undefined;
      const item =
        (oldSolution && saved.active?.[oldSolution.edge] === "solution"
          ? oldSolution
          : saved.views?.[id]) ?? oldSolution;
      if (item && edges.includes(item.edge) && typeof item.enabled === "boolean")
        layout.views[id] = { edge: item.edge, enabled: item.enabled };
    }
    for (const edge of edges) {
      const size = saved?.sizes?.[edge];
      if (typeof size === "number" && Number.isFinite(size) && size >= 140 && size <= 16384)
        layout.sizes[edge] = size;
      const id = migrate(saved.active?.[edge] ?? layout.active[edge]);
      if (mergeSolution && saved.active?.[edge] === "solution")
        layout.views.explorer = { edge, enabled: true };
      const view = views.find((entry) => entry.id === id);
      const placement = layout.views[id];
      layout.active[edge] =
        view && !view.transient && placement?.enabled && placement.edge === edge ? id : "";
    }
  } catch {
    // 沙箱禁止存储或旧数据损坏时仍可使用当前窗口。
  }
  return layout;
}

type LayoutStore = Pick<ReturnType<typeof createDesktopClient>["storage"], "get" | "set">;
export function useWorkspace(name: string, views: WorkspaceView[], storage?: LayoutStore) {
  if (views.some((v) => v.id === "explorer")) views = views.filter((v) => v.id !== "solution");
  const key = "mistyberry.workspace." + name + ".v1";
  const layout = ref(storage ? defaultLayout(views) : restore(views, key));
  if (getCurrentInstance()) {
    provide(
      editorPrefsKey,
      computed({
        get: () => layout.value.editor,
        set: (value) => {
          layout.value.editor = restoreEditor(value);
        },
      }),
    );
  }
  const width = ref(1280);
  const height = ref(760);

  const settings = ref<Layout>();
  const enabled = (id: string) => !!layout.value.views[id]?.enabled;
  const byId = new Map(views.map((view) => [view.id, view]));
  const rails = computed(() => {
    const groups: Record<Edge, WorkspaceView[]> = { left: [], right: [], bottom: [] };
    for (const id of layout.value.order) {
      const view = byId.get(id);
      const placement = layout.value.views[id];
      if (view && placement?.enabled) groups[placement.edge].push(view);
    }
    return groups;
  });
  const active = computed(() => {
    const result = { ...layout.value.active };
    if (width.value < 944 && result.left && result.right)
      result[layout.value.recent === "right" ? "left" : "right"] = "";
    return result;
  });
  const visible = (id: string) => !!id && Object.values(active.value).includes(id);
  const limits = computed(() => {
    const sideCount = Number(!!active.value.left) + Number(!!active.value.right);
    const room = Math.max(232, width.value - 88 - (width.value < 640 ? 0 : 338));
    const leftMax = sideCount === 2 ? room - 248 : room;
    const left = Math.min(leftMax, Math.max(232, layout.value.sizes.left));
    return {
      left: leftMax,
      right: sideCount === 2 ? room - left : room,
      bottom: Math.max(140, height.value - 244),
    };
  });
  const sizes = computed(() => {
    const size = (edge: Edge) =>
      Math.min(
        limits.value[edge],
        Math.max(edge === "bottom" ? 140 : 232, layout.value.sizes[edge]),
      );
    return { left: size("left"), right: size("right"), bottom: size("bottom") };
  });
  function hide(id: string) {
    const edge = layout.value.views[id]?.edge;
    if (edge && layout.value.active[edge] === id) layout.value.active[edge] = "";
  }
  function show(id: string) {
    const placement = layout.value.views[id];
    if (!placement?.enabled) return;
    if (placement.edge !== "bottom") layout.value.recent = placement.edge;
    layout.value.active[placement.edge] = id;
  }
  function toggle(id: string) {
    if (visible(id)) hide(id);
    else show(id);
  }
  // 同栏排序不切换当前面板。跨栏移位时保留原栏中其他已打开的视图。
  function move(id: string, edge: Edge, before?: string) {
    const placement = layout.value.views[id];
    if (!placement?.enabled || before === id) return;
    const changed = placement.edge !== edge;
    if (!changed && before === undefined) return;
    const order = layout.value.order.filter((key) => key !== id);
    const index = before && layout.value.views[before]?.edge === edge ? order.indexOf(before) : -1;
    order.splice(index < 0 ? order.length : index, 0, id);
    layout.value.order = order;
    if (changed) {
      hide(id);
      placement.edge = edge;
      show(id);
    }
  }
  function reorder(id: string, delta: -1 | 1) {
    const placement = layout.value.views[id];
    if (!placement?.enabled) return;
    const items = rails.value[placement.edge];
    const index = items.findIndex((view) => view.id === id);
    if (!items[index + delta]) return;
    move(id, placement.edge, items[index + (delta < 0 ? -1 : 2)]?.id ?? "");
  }
  function resize(edge: Edge, size: number) {
    layout.value.sizes[edge] = Math.round(
      Math.min(limits.value[edge], Math.max(edge === "bottom" ? 140 : 232, size)),
    );
  }
  function openSettings() {
    const draft = structuredClone(toRaw(layout.value));
    if (draft.editor.lineHeight <= 2) {
      draft.editor.lineHeight = Math.min(
        40,
        Math.max(16, Math.round(draft.editor.lineHeight * draft.editor.fontSize)),
      );
    }
    settings.value = draft;
  }
  function saveSettings() {
    if (!settings.value) return;
    // 展开响应式草稿会把嵌套代理写回布局，导致下次打开设置时无法克隆。
    const draft = toRaw(settings.value);
    draft.editor = restoreEditor(draft.editor);
    const recent = draft.recent;
    draft.commit.prompt = draft.commit.prompt.trim() || defaultCommitPrompt;
    // 先恢复原位视图，主动移位的视图在目标区优先展示。
    const open = Object.values(draft.active).filter(Boolean);
    layout.value = { ...draft, active: { left: "", right: "", bottom: "" } };
    for (const id of open) if (draft.active[layout.value.views[id]!.edge] === id) show(id);
    layout.value.recent = recent;
    for (const id of open) if (draft.active[layout.value.views[id]!.edge] !== id) show(id);
    settings.value = undefined;
  }
  const persistenceError = ref("");
  let edited = false;
  let restoring = false;
  let writes = Promise.resolve();
  let timer: ReturnType<typeof setTimeout> | undefined;
  function persist() {
    if (!edited) return;
    clearTimeout(timer);
    const snapshot = JSON.stringify(layout.value);
    // 宿主以用户和应用隔离存储并双写服务器；无宿主时仅保留内存状态。
    if (!storage) {
      fallbackLayoutStorage.set(key, snapshot);
      return;
    }
    writes = writes.then(async () => {
      try {
        await storage.set(key, JSON.parse(snapshot), { ttlMs: null });
        persistenceError.value = "";
      } catch {
        persistenceError.value = "工作区设置未能保存，请稍后重试";
      }
    });
  }
  const restored = storage
    ?.get(key)
    .then(async (saved) => {
      if (edited || settings.value) return;
      restoring = true;
      try {
        layout.value = restore(views, key, saved ? JSON.stringify(saved.value) : undefined);
      } finally {
        restoring = false;
      }
    })
    .catch(() => {
      persistenceError.value = "无法读取已保存的工作区设置";
    });
  watch(
    layout,
    () => {
      if (restoring) return;
      edited = true;
      clearTimeout(timer);
      timer = setTimeout(persist, 140);
    },
    { deep: true, flush: "sync" },
  );
  // 用户操作完成后立即保存，连续调整尺寸时合并写入。
  watch(
    () =>
      JSON.stringify([
        layout.value.order,
        layout.value.views,
        layout.value.active,
        layout.value.commit,
        layout.value.explorer,
        layout.value.editor,
        layout.value.commitHeight,
        layout.value.gitTab,
        layout.value.recent,
      ]),
    () => {
      if (edited) persist();
    },
  );
  return {
    restored,
    persistenceError,
    persist,
    views,
    layout,
    settings,
    rails,
    reorder,
    active,
    enabled,
    visible,
    width,
    height,
    sizes,
    limits,
    toggle,
    show,
    hide,
    move,
    resize,
    openSettings,
    saveSettings,
  };
}
export type WorkspaceState = ReturnType<typeof useWorkspace>;
