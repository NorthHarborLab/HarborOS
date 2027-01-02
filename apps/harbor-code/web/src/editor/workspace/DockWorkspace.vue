<script setup lang="ts">
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { PanelLeft, PanelRight, PanelBottom, RotateCcw } from "lucide-vue-next";
import {
  computed,
  createVNode,
  nextTick,
  provide,
  onMounted,
  onBeforeUnmount,
  ref,
  shallowRef,
  useId,
  useSlots,
  watch,
} from "vue";
import * as monaco from "monaco-editor";
import { languageToolsKey } from "../extensions/languagePacks";
import type { LanguageTools } from "../extensions/languagePacks";
import { useExtensions } from "../extensions/center";
import { syncMonacoThemeFromDocument } from "../helpers/monacoTheme";
import ProjectExplorerPane from "../components/ProjectExplorerPane.vue";
import ExplorerSidebar from "../components/ExplorerSidebar.vue";
import SolutionExplorerPanel from "../components/SolutionExplorerPanel.vue";
import {
  commitHeightKey,
  defaultCommitPrompt,
  defaultLayout,
  editorFonts,
  editorSchemes,
  editorThemeChoice,
  useEditorText,
  edges,
  labels,
  type Edge,
  type WorkspaceState,
} from "./layout";
import ActivityRail from "./ActivityRail.vue";
import PanelControls from "./PanelControls.vue";
import { useViewDrag } from "./useViewDrag";
import "./workspace.css";

const props = defineProps<{
  state: WorkspaceState;
  badges?: Record<string, number>;
  unavailable?: Record<string, string | undefined>;
  settingsNote?: string;
  customSettingsModal?: boolean;
}>();
const feedback = useAppFeedback();
watch(
  props.state.persistenceError,
  (message) => {
    if (message) void feedback.tip.error(message);
  },
  { immediate: true },
);
const { views, layout, settings, rails, active, sizes, limits, width, height } = props.state;
provide(
  commitHeightKey,
  computed({
    get: () => layout.value.commitHeight,
    set: (height) => {
      layout.value.commitHeight = height;
    },
  }),
);
const t = useEditorText();
const fontList = useId();
const extensions = useExtensions();
const themes = computed(
  () =>
    extensions?.active.value.flatMap((x) =>
      x.themes.map((theme, i) => ({ id: x.id + "/" + i, label: theme.label, theme })),
    ) ?? [],
);
provide(languageToolsKey, {
  api: shallowRef<LanguageTools>(),
  visible: () => props.state.visible("extensions"),
});
const slots = useSlots();
// 兼容旧宿主分别提供的两个插槽，保留文件树操作和解决方案的诊断定位参数。
function LegacyExplorer() {
  const explorer = slots.explorer?.();
  const files = explorer?.find((node) => node.type === ExplorerSidebar)?.props;
  const solution = slots.solution?.().find((node) => node.type === SolutionExplorerPanel)?.props;
  if (!files || !solution) return explorer;
  return createVNode(ProjectExplorerPane, {
    ...files,
    api: solution.api,
    revision: solution.revision,
    onOpenFile: solution.onOpenFile ?? files.onOpenFile,
    onRefreshExplorer: solution.onRefreshExplorer ?? files.onRefresh,
  });
}

const icons = { left: PanelLeft, right: PanelRight, bottom: PanelBottom };
const root = ref<HTMLElement>();
const { dragging, target, beginDrag, trackDrag, endDrag, lostDrag, toggleView } = useViewDrag(
  root,
  props.state,
);
const style = computed(() => ({
  "--dock-left": (active.value.left ? sizes.value.left : 0) + "px",
  "--dock-right": (active.value.right ? sizes.value.right : 0) + "px",
  "--dock-bar": rails.value.bottom.length ? "32px" : "0px",
  "--dock-bottom": (active.value.bottom ? sizes.value.bottom : 0) + "px",
}));
function applyTypography() {
  const { fontFamily, fontSize, lineHeight, fontLigatures, wordWrap, minimap } =
    layout.value.editor;
  for (const editor of monaco.editor.getEditors()) {
    if (!root.value?.contains(editor.getDomNode())) continue;
    editor.updateOptions({
      fontFamily: fontFamily === "monospace" ? fontFamily : fontFamily + ", Consolas, monospace",
      fontSize,
      lineHeight,
      fontLigatures,
      wordWrap,
      minimap: { enabled: minimap },
    });
  }
}
function applyTheme() {
  const { colorScheme, extensionThemeId } = layout.value.editor;
  const theme = extensionThemeId
    ? themes.value.find((x) => x.id === extensionThemeId)?.theme
    : extensions?.theme.value;
  syncMonacoThemeFromDocument(monaco, theme, colorScheme);
}
watch(() => layout.value.editor, applyTypography, { deep: true, flush: "post" });
watch(
  [() => layout.value.editor.colorScheme, () => layout.value.editor.extensionThemeId, themes],
  applyTheme,
  { flush: "post" },
);

let observer: ResizeObserver;
let themeObserver: MutationObserver;
let editorSubscription: monaco.IDisposable;
onMounted(() => {
  applyTypography();
  applyTheme();
  editorSubscription = monaco.editor.onDidCreateEditor(() => {
    void nextTick(() => {
      if (root.value) applyTypography();
    });
  });
  themeObserver = new MutationObserver(applyTheme);
  themeObserver.observe(document.documentElement, {
    attributes: true,
    attributeFilter: ["data-theme", "style"],
  });
  observer = new ResizeObserver(([entry]) => {
    if (entry && entry.contentRect.width > 0) {
      width.value = entry.contentRect.width;
      height.value = entry.contentRect.height;
    }
  });
  if (root.value) observer.observe(root.value);
});
onBeforeUnmount(() => {
  observer.disconnect();
  editorSubscription.dispose();
  themeObserver.disconnect();
});

let resizeStart: { edge: Edge; pointer: number; position: number; size: number } | undefined;
function begin(edge: Edge, event: PointerEvent) {
  if (event.button !== 0) return;
  (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
  resizeStart = {
    edge,
    pointer: event.pointerId,
    position: edge === "bottom" ? event.clientY : event.clientX,
    size: sizes.value[edge],
  };
}
function resize(event: PointerEvent) {
  if (resizeStart?.pointer !== event.pointerId) return;
  const { edge, position, size } = resizeStart;
  const delta = (edge === "bottom" ? event.clientY : event.clientX) - position;
  props.state.resize(edge, size + (edge === "left" ? delta : -delta));
}
function resizeKey(edge: Edge, event: KeyboardEvent) {
  const horizontal = edge === "bottom";
  const direction =
    event.key === (horizontal ? "ArrowUp" : "ArrowLeft")
      ? -1
      : event.key === (horizontal ? "ArrowDown" : "ArrowRight")
        ? 1
        : 0;
  if (!direction) return;
  event.preventDefault();
  props.state.resize(edge, sizes.value[edge] + direction * (edge === "left" ? 16 : -16));
}
const panels = computed(() => views.filter((view) => view.keep || props.state.visible(view.id)));
const hasExplorer = computed(() => views.some((v) => v.id === "explorer" || v.id === "files"));
const rows = computed(() =>
  views.flatMap((view) => {
    const draft = settings.value?.views[view.id];
    return draft ? [{ view, draft }] : [];
  }),
);
</script>

<template>
  <section
    ref="root"
    class="hw-shell"
    :class="{
      'hw-small': width < 640,
    }"
    :style="style"
    @pointermove="trackDrag"
    @pointerup="endDrag"
    @pointercancel="lostDrag"
    @lostpointercapture="lostDrag"
  >
    <ActivityRail
      v-for="edge in edges"
      :key="edge"
      v-show="edge !== 'bottom' || rails.bottom.length"
      :edge="edge"
      :state="state"
      :badges="badges"
      :dragging="dragging"
      :before="target?.edge === edge ? target.before : undefined"
      @drag="beginDrag"
      @toggle="toggleView"
    />
    <div v-show="!$slots.review" class="hw-main"><slot /></div>
    <div v-if="$slots.review" class="hw-main hw-review"><slot name="review" /></div>
    <section
      v-for="view in panels"
      :key="view.id"
      v-show="state.visible(view.id)"
      class="hw-panel"
      :data-edge="layout.views[view.id]!.edge"
      :aria-label="view.label"
    >
      <header
        v-if="layout.views[view.id]!.edge !== 'bottom'"
        class="hw-head"
        @pointerdown="beginDrag($event, view.id)"
      >
        <strong>{{ view.label }}</strong>
        <PanelControls :view="view" @hide="state.hide" />
      </header>
      <div class="hw-content">
        <p v-if="unavailable?.[view.id]" class="hw-note">{{ unavailable[view.id] }}</p>
        <LegacyExplorer v-else-if="view.id === 'explorer' && $slots.solution" />
        <slot v-else :name="view.id" />
      </div>
    </section>
    <template v-for="edge in edges" :key="edge">
      <div
        v-if="active[edge]"
        class="hw-grip"
        :data-edge="edge"
        role="separator"
        tabindex="0"
        :aria-label="'调整' + labels[edge] + '面板大小'"
        :aria-orientation="edge === 'bottom' ? 'horizontal' : 'vertical'"
        :aria-valuenow="sizes[edge]"
        :aria-valuemin="edge === 'bottom' ? 140 : 232"
        :aria-valuemax="limits[edge]"
        @pointerdown="begin(edge, $event)"
        @pointermove="resize"
        @lostpointercapture="
          resizeStart = undefined;
          state.persist();
        "
        @keydown="resizeKey(edge, $event)"
      />
    </template>
    <div v-if="dragging" class="hw-targets">
      <div
        v-for="edge in edges"
        :key="edge"
        :class="{ over: target?.edge === edge && target.before === undefined }"
        :data-edge="edge"
      >
        <component :is="icons[edge]" :size="20" />移至{{ labels[edge] }}
      </div>
    </div>
    <FormModal
      class="hw-settings-modal"
      :open="!customSettingsModal && !!settings"
      title="工作区设置"
      :maximizable="false"
      confirm-text="应用"
      @reset="state.openSettings"
      @cancel="settings = undefined"
      @confirm="state.saveSettings"
    >
      <div class="hw-settings">
        <div class="hw-settings-intro">
          <span>勾选要显示的视图，拖动活动栏图标可排序或换边</span>
          <button
            type="button"
            class="button"
            @click="
              settings = {
                ...defaultLayout(views),
                editor: settings!.editor,
                commit: settings!.commit,
                explorer: settings!.explorer,
              }
            "
          >
            <RotateCcw :size="14" />恢复默认布局
          </button>
        </div>
        <div v-if="settings && hasExplorer" class="hw-options">
          <div class="hw-setting">
            <label>
              <input
                v-model="settings.explorer.showIgnored"
                class="square-switch-input"
                type="checkbox"
              />
              显示忽略项
            </label>
          </div>
          <div class="hw-setting">
            <label>
              <input
                v-model="settings.explorer.gitColors"
                class="square-switch-input"
                type="checkbox"
              />
              按 Git 状态着色
            </label>
          </div>
        </div>
        <fieldset v-if="settings && hasExplorer" class="hw-editor-options">
          <legend>{{ t("外观与字体", "Appearance and font") }}</legend>
          <label
            >{{ t("配色主题", "Color theme") }}
            <select
              :value="
                settings.editor.colorScheme === 'extension'
                  ? settings.editor.extensionThemeId || extensions?.library.value.theme
                  : settings.editor.colorScheme
              "
              @change="
                Object.assign(
                  settings.editor,
                  editorThemeChoice(($event.target as HTMLSelectElement).value),
                )
              "
            >
              <option v-for="(name, id) in editorSchemes" :key="id" :value="id">
                {{ id === "rider-auto" ? t("跟随系统（Rider 自动）", "Rider (system)") : name }}
              </option>
              <option v-for="theme in themes" :key="theme.id" :value="theme.id">
                {{ theme.label }}
              </option>
            </select>
          </label>
          <label
            >{{ t("等宽字体", "Font family") }}
            <input
              v-model.trim="settings.editor.fontFamily"
              :list="fontList"
              maxlength="256"
              required
            />
          </label>
          <datalist :id="fontList">
            <option v-for="font in editorFonts" :key="font" :value="font" />
          </datalist>
          <label
            >{{ t("字号", "Font size") }} (px)
            <input
              v-model.number="settings.editor.fontSize"
              type="number"
              min="11"
              max="28"
              required
            />
          </label>
          <label
            >{{ t("行高", "Line height") }} (px)
            <input
              v-model.number="settings.editor.lineHeight"
              type="number"
              min="16"
              max="40"
              required
            />
          </label>
          <label
            ><input v-model="settings.editor.fontLigatures" type="checkbox" />{{
              t("连字", "Ligatures")
            }}</label
          >
          <label
            ><input
              v-model="settings.editor.wordWrap"
              type="checkbox"
              true-value="on"
              false-value="off"
            />{{ t("自动换行", "Word wrap") }}</label
          >
          <label
            ><input v-model="settings.editor.stickyScroll" type="checkbox" />{{
              t("粘性滚动", "Sticky scroll")
            }}</label
          >
          <label
            ><input v-model="settings.editor.inlayHints" type="checkbox" />{{
              t("内联提示", "Inlay hints")
            }}</label
          >
          <label
            ><input v-model="settings.editor.codeVision" type="checkbox" />{{
              t("代码透镜", "Code Vision")
            }}</label
          >
        </fieldset>
        <div v-if="settings && state.enabled('git')" class="hw-commit-settings">
          <label
            >提交消息 AI<select v-model="settings.commit.engine" aria-label="提交消息 AI">
              <option value="codex">Codex</option>
              <option value="agy">Antigravity</option>
              <option value="custom">自定义 AI</option>
            </select></label
          >
          <label
            >提交消息提示词<textarea
              v-model="settings.commit.prompt"
              maxlength="2000"
              rows="3"
              :placeholder="defaultCommitPrompt"
              aria-label="提交消息提示词"
            />
          </label>
        </div>
        <p v-if="settingsNote" class="hw-note">{{ settingsNote }}</p>
        <div class="hw-options">
          <div v-for="{ view, draft } in rows" :key="view.id" class="hw-setting">
            <label
              ><input
                v-model="draft.enabled"
                class="square-switch-input"
                type="checkbox"
              /><component :is="view.icon" :size="16" />{{ view.label }}</label
            >
            <select
              v-model="draft.edge"
              :aria-label="view.label + '停靠位置'"
              :disabled="!draft.enabled"
            >
              <option v-for="edge in edges" :key="edge" :value="edge">{{ labels[edge] }}</option>
            </select>
          </div>
        </div>
      </div>
    </FormModal>
  </section>
</template>

<style scoped>
.hw-editor-options {
  margin: 8px 0;
  padding: 12px 0;
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(240px, 100%), 1fr));
  gap: 12px 20px;
  border: 0;
  border-top: 1px solid var(--border);
  min-width: 0;
}
.hw-editor-options legend {
  padding: 0 8px 0 0;
  font-weight: 600;
}
.hw-editor-options label {
  display: flex;
  gap: 8px;
  align-items: center;
  min-width: 0;
}
.hw-editor-options :is(select, input:not([type="checkbox"])) {
  flex: 1;
  min-width: 0;
  height: 30px;
  padding: 0 6px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--surface);
  color: var(--text);
  font: inherit;
}
.hw-editor-options input[type="checkbox"] {
  accent-color: var(--accent);
  margin: 0;
}
</style>
