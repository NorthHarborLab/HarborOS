<script setup lang="ts">
import {
  Bot,
  WandSparkles,
  ArrowRightToLine,
  Eye,
  FolderKanban,
  FolderOpen,
  GitCompareArrows,
  Type,
  Minus,
  Plus,
  Lock,
  RefreshCw,
  Search,
} from "lucide-vue-next";
import { computed, inject, ref, useId } from "vue";
import { useExtensions } from "../extensions/center";
import {
  defaultEditorTypography,
  editorFonts,
  editorPrefsKey,
  editorSchemes,
  editorThemeChoice,
  useEditorText,
} from "../workspace/layout";
import type { EditorTypographyPreferences } from "../workspace/layout";
import type { EditorTabItem, WorkspaceOption } from "../definitions/types";

const props = defineProps<{
  editorPrefs?: EditorTypographyPreferences;
  themes?: readonly { id: string; label: string }[];
  embedded: boolean;
  canQuote: boolean;

  workspacesLoading: boolean;
  workspaceOptions: readonly WorkspaceOption[];
  currentRootPath: string;
  canRead: boolean;
  canWrite: boolean;
  showReadOnlyBadge: boolean;
  activeTab: EditorTabItem | null;
  activeTabEditable: boolean;
}>();

const emit = defineEmits<{
  quote: [];
  edit: [];
  nextEdit: [];

  "select-workspace": [rootPath: string];
  "refresh-workspaces": [];
  "open-workspaces": [];
  "open-directory": [];
  "quick-open": [];
  "toggle-diff": [];
  "open-ai": [];
  "update:editorPrefs": [prefs: EditorTypographyPreferences];
}>();

const t = useEditorText();
const extensions = useExtensions();
const shared = inject(editorPrefsKey, undefined);
const local = ref({ ...defaultEditorTypography });
const prefs = computed(() => props.editorPrefs ?? shared?.value ?? local.value);
const installed = computed(
  () =>
    props.themes ??
    extensions?.active.value.flatMap((x) =>
      x.themes.map((theme, i) => ({ id: x.id + "/" + i, label: theme.label })),
    ) ??
    [],
);
const themeId = computed(() =>
  prefs.value.colorScheme === "extension"
    ? prefs.value.extensionThemeId || extensions?.library.value.theme || "rider-auto"
    : prefs.value.colorScheme,
);
const appearanceId = useId();
const custom = ref(false);
const customFont = computed(() => custom.value || !editorFonts.includes(prefs.value.fontFamily));
function selectFont(event: Event) {
  const fontFamily = (event.target as HTMLSelectElement).value;
  custom.value = !fontFamily;
  if (fontFamily) update({ fontFamily });
}
const trigger = ref<HTMLButtonElement>();
const popup = ref<HTMLElement>();
function positionPopup() {
  const rect = trigger.value?.getBoundingClientRect();
  if (!rect || !popup.value) return;
  popup.value.style.right = Math.max(8, window.innerWidth - rect.right) + "px";
  popup.value.style.top = rect.bottom + 4 + "px";
}
function update(patch: Partial<EditorTypographyPreferences>) {
  const next = { ...prefs.value, ...patch };
  if (!props.editorPrefs) {
    if (shared) shared.value = next;
    else local.value = next;
  }
  emit("update:editorPrefs", next);
}
function changeNumber(event: Event, key: "fontSize" | "lineHeight") {
  const input = event.target as HTMLInputElement;
  const value = input.valueAsNumber;
  if (event.type === "input" && (!input.validity.valid || !Number.isFinite(value))) return;
  if (Number.isFinite(value)) {
    const size = Math.max(Number(input.min), Math.min(Number(input.max), Math.round(value)));
    if (prefs.value[key] !== size) update({ [key]: size });
    input.value = String(size);
  } else input.value = String(prefs.value[key]);
}
function changeFont(event: Event) {
  const input = event.target as HTMLInputElement;
  const fontFamily = input.value.trim();
  if (fontFamily && !/[;{}\p{Cc}]/u.test(fontFamily)) update({ fontFamily });
  else input.value = prefs.value.fontFamily;
}
function onWorkspaceChange(event: Event): void {
  const select = event.target as HTMLSelectElement;
  if (select.value) {
    emit("select-workspace", select.value);
  }
}
const aiDisabled = computed(
  () =>
    !props.activeTabEditable ||
    !props.activeTab ||
    props.activeTab.viewMode !== "code" ||
    props.activeTab.saving ||
    !!props.activeTab.conflict,
);
</script>

<template>
  <header class="cs-toolbar" role="toolbar" aria-label="MistyBerry Code 上下文工具栏">
    <div class="cs-toolbar-group cs-toolbar-left">
      <div v-if="!embedded" class="cs-workspace-picker">
        <select
          class="cs-workspace-select"
          aria-label="选择研发工作区"
          :value="props.currentRootPath"
          :disabled="!props.canRead || props.workspacesLoading"
          @change="onWorkspaceChange"
        >
          <option v-if="props.workspaceOptions.length === 0" value="">
            {{ props.workspacesLoading ? "正在加载工作区…" : "未选择工作区（点击右侧打开目录）" }}
          </option>
          <option v-for="item in props.workspaceOptions" :key="item.key" :value="item.rootPath">
            {{ item.label }}
          </option>
        </select>

        <button
          type="button"
          class="cs-icon-btn"
          title="刷新已登记工作区列表"
          aria-label="刷新已登记工作区列表"
          :disabled="!props.canRead || props.workspacesLoading"
          @click="emit('refresh-workspaces')"
        >
          <RefreshCw :size="14" :class="{ 'cs-spin': props.workspacesLoading }" />
        </button>

        <button
          type="button"
          class="button cs-toolbar-btn"
          :disabled="!props.canRead"
          title="打开工作空间管理与切换列表"
          @click="emit('open-workspaces')"
        >
          <FolderKanban :size="14" />
          <span>工作空间</span>
        </button>

        <button
          type="button"
          class="button cs-toolbar-btn"
          :disabled="!props.canRead"
          title="打开宿主机任意安全目录"
          @click="emit('open-directory')"
        >
          <FolderOpen :size="14" />
          <span>打开目录…</span>
        </button>
      </div>

      <span v-if="props.showReadOnlyBadge" class="cs-readonly-badge" title="当前处于只读保护模式">
        <Lock v-if="!props.canWrite" :size="12" />
        <Eye v-else :size="12" />
        <span>{{ props.canWrite ? "只读文件" : "只读权限" }}</span>
      </span>
    </div>

    <div class="cs-toolbar-group cs-toolbar-center">
      <button
        type="button"
        class="cs-quick-trigger"
        :disabled="!props.currentRootPath || !props.canRead"
        title="快速跳转文件 (Ctrl+P)"
        @click="emit('quick-open')"
      >
        <Search :size="14" />
        <span>跳转文件</span>
        <kbd class="cs-kbd">Ctrl+P</kbd>
      </button>

      <button
        type="button"
        class="button cs-toolbar-btn"
        :class="{
          'is-active':
            props.activeTab?.viewMode === 'diff' && props.activeTab?.diffSource === 'head',
        }"
        :disabled="
          !props.activeTab ||
          props.activeTab.isBinary ||
          props.activeTab.isTooLarge ||
          props.activeTab.diffLoading
        "
        aria-label="与 HEAD 对比"
        :aria-pressed="
          props.activeTab?.viewMode === 'diff' && props.activeTab.diffSource === 'head'
        "
        title="切换当前文件与 Git HEAD 并排差异对比 (Ctrl+Shift+D)"
        @click="emit('toggle-diff')"
      >
        <GitCompareArrows :size="14" />
      </button>
    </div>

    <button
      v-if="embedded && canQuote"
      type="button"
      class="button cs-toolbar-btn"
      :disabled="!activeTab || activeTab.isBinary || activeTab.isTooLarge"
      title="引用选中的代码到对话草稿 (Ctrl+L)"
      @click="emit('quote')"
    >
      <Bot :size="14" /><span>引用选区</span>
    </button>
    <button
      v-if="embedded && canQuote && canWrite"
      type="button"
      class="button cs-toolbar-btn"
      :disabled="aiDisabled"
      title="AI 编辑选区 (Ctrl+I)"
      @click="emit('edit')"
    >
      <WandSparkles :size="14" /><span>AI 编辑</span>
    </button>
    <button
      v-if="embedded && canQuote && canWrite"
      type="button"
      class="button cs-toolbar-btn"
      :disabled="aiDisabled"
      title="AI 建议下一处编辑 (Ctrl+Alt+I)"
      @click="emit('nextEdit')"
    >
      <ArrowRightToLine :size="14" /><span>下一处</span>
    </button>
    <div v-if="!embedded" class="cs-toolbar-group cs-toolbar-right">
      <button
        ref="trigger"
        type="button"
        class="button cs-toolbar-btn"
        :title="t('外观与字体', 'Appearance and font')"
        :aria-label="t('外观与字体', 'Appearance and font')"
        :popovertarget="appearanceId"
        @click="positionPopup"
      >
        <Type :size="14" /><span>Aa</span>
      </button>
      <div
        ref="popup"
        :id="appearanceId"
        popover="auto"
        class="cs-appearance"
        role="dialog"
        :aria-label="t('外观与字体', 'Appearance and font')"
      >
        <strong>{{ t("外观与字体", "Appearance and font") }}</strong>
        <label
          >{{ t("配色主题", "Color theme") }}
          <select
            :value="themeId"
            @change="update(editorThemeChoice(($event.target as HTMLSelectElement).value))"
          >
            <option v-for="(name, id) in editorSchemes" :key="id" :value="id">
              {{ id === "rider-auto" ? t("跟随系统（Rider 自动）", "Rider (system)") : name }}
            </option>
            <option v-for="theme in installed" :key="theme.id" :value="theme.id">
              {{ theme.label }}
            </option>
          </select>
        </label>
        <label
          >{{ t("等宽字体", "Font family") }}
          <select :value="customFont ? '' : prefs.fontFamily" @change="selectFont">
            <option v-for="font in editorFonts" :key="font" :value="font">{{ font }}</option>
            <option value="">{{ t("自定义输入", "Custom font") }}</option>
          </select>
        </label>
        <label v-if="customFont"
          >{{ t("字体名称", "Font name") }}
          <input
            :value="prefs.fontFamily"
            maxlength="256"
            :placeholder="t('选择或输入字体', 'Select or type a font')"
            @change="changeFont"
          />
        </label>
        <div class="cs-size">
          <label :for="appearanceId + '-size'">{{ t("字号", "Font size") }} (px)</label>
          <button
            type="button"
            class="hw-icon"
            :aria-label="t('减小字号', 'Decrease font size')"
            :disabled="prefs.fontSize <= 11"
            @click="update({ fontSize: prefs.fontSize - 1 })"
          >
            <Minus :size="14" />
          </button>
          <input
            :id="appearanceId + '-size'"
            type="number"
            min="11"
            max="28"
            :value="prefs.fontSize"
            @input="changeNumber($event, 'fontSize')"
            @change="changeNumber($event, 'fontSize')"
          />
          <button
            type="button"
            class="hw-icon"
            :aria-label="t('增大字号', 'Increase font size')"
            :disabled="prefs.fontSize >= 28"
            @click="update({ fontSize: prefs.fontSize + 1 })"
          >
            <Plus :size="14" />
          </button>
        </div>
        <label
          >{{ t("行高", "Line height") }} (px)
          <input
            type="number"
            min="16"
            max="40"
            :value="
              prefs.lineHeight <= 2
                ? Math.round(prefs.lineHeight * prefs.fontSize)
                : prefs.lineHeight
            "
            @input="changeNumber($event, 'lineHeight')"
            @change="changeNumber($event, 'lineHeight')"
          />
        </label>
        <div class="cs-switches">
          <label
            ><input
              type="checkbox"
              :checked="prefs.fontLigatures"
              @change="update({ fontLigatures: !prefs.fontLigatures })"
            />{{ t("连字", "Ligatures") }}</label
          >
          <label
            ><input
              type="checkbox"
              :checked="prefs.wordWrap === 'on'"
              @change="update({ wordWrap: prefs.wordWrap === 'on' ? 'off' : 'on' })"
            />{{ t("自动换行", "Word wrap") }}</label
          >
          <label
            ><input
              :checked="prefs.stickyScroll"
              @change="update({ stickyScroll: !prefs.stickyScroll })"
              type="checkbox"
            />{{ t("粘性滚动", "Sticky scroll") }}</label
          >
          <label
            ><input
              :checked="prefs.inlayHints"
              @change="update({ inlayHints: !prefs.inlayHints })"
              type="checkbox"
            />{{ t("内联提示", "Inlay hints") }}</label
          >
          <label
            ><input
              :checked="prefs.codeVision"
              @change="update({ codeVision: !prefs.codeVision })"
              type="checkbox"
            />{{ t("代码透镜", "Code Vision") }}</label
          >
        </div>
      </div>
      <button
        type="button"
        class="button cs-toolbar-btn"
        :disabled="!props.currentRootPath"
        title="在 MistyBerry Agent 中打开当前项目路径"
        @click="emit('open-ai')"
      >
        <Bot :size="14" />
        <span>MistyBerry Agent</span>
      </button>
    </div>
  </header>
</template>

<style scoped>
.cs-appearance {
  position: fixed;
  inset: auto 8px auto auto;
  margin: 0;
  box-sizing: border-box;
  width: min(310px, calc(100vw - 16px));
  max-height: calc(100dvh - 64px);
  padding: 14px;
  border: 1px solid var(--border-strong);
  border-radius: 9px;
  box-shadow: var(--shadow-elevated);
  background: var(--surface-elevated, var(--surface));
  color: var(--text);
  font: 13px/1.5 var(--font-sans);
}
.cs-appearance:popover-open {
  display: grid;
  gap: 10px;
}
.cs-appearance label,
.cs-size {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}
.cs-appearance :is(select, input:not([type="checkbox"])) {
  box-sizing: border-box;
  width: 60%;
  min-width: 0;
  height: 29px;
  padding-inline: 6px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  color: inherit;
  font: inherit;
  background: var(--surface);
}
.cs-appearance .cs-size input[type="number"] {
  width: 72px;
}
.cs-size label {
  margin-right: auto;
}
.cs-switches {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(125px, 100%), 1fr));
  gap: 8px;
  border-top: 1px solid var(--border);
  padding-top: 10px;
}
.cs-switches label {
  justify-content: flex-start;
  min-width: 0;
  white-space: normal;
  overflow-wrap: anywhere;
}
.cs-switches input {
  accent-color: var(--accent);
  margin: 0;
}
</style>
