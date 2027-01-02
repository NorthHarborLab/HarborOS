<script setup lang="ts">
import { insertMention, mentions } from "../helpers/mentions";
import type { DesktopDevWorkbench, DesktopDevExtensionCatalog } from "@mistyberry/desktop-sdk";
import { Blocks, Zap, FileText } from "lucide-vue-next";
import { isCompositionKey } from "../helpers/keyboard";
import { computed, nextTick, ref, shallowRef, watch } from "vue";
import type { DesktopDevEngineCatalog, DesktopDevSourceTarget } from "@mistyberry/desktop-sdk";
import {
  commandOptions,
  composerToken,
  type ComposerToken,
  type DraftSource,
  type SourceApi,
  type Suggestion,
} from "../helpers/composerSources";
import { formatErrorMessage } from "../helpers/validationAndState";
import SourcePreviewModal from "./SourcePreviewModal.vue";
const props = defineProps<{
  workspaceId: string;
  api?: SourceApi;
  pluginApi?: Pick<DesktopDevWorkbench, "extensions">;
  catalog?: DesktopDevEngineCatalog;
  compact: boolean;
  input?: HTMLTextAreaElement;
  draft: string;
  existing: DraftSource[];
  quoteSize?: number;
  locked: boolean;
}>();
const emit = defineEmits<{
  edit: [text: string];
  add: [source: DraftSource];
  compact: [];
  extensions: [];
}>();
const token = shallowRef<ComposerToken>();
const target = shallowRef<DesktopDevSourceTarget>();
const choices = shallowRef<Suggestion[]>([]);
const current = ref(0);
const list = ref<HTMLElement>();
const hint = ref("");
const showExtensions = ref(false);
const canMention = computed(() => !!props.api || props.catalog?.engine === "codex");
let request: Promise<DesktopDevExtensionCatalog> | undefined;
watch(
  () => [props.workspaceId, props.pluginApi, props.catalog],
  () => {
    request = undefined;
  },
  { flush: "sync" },
);
const open = computed(() => !!token.value && !target.value);
function close() {
  token.value = undefined;
  target.value = undefined;
}
watch(
  () => [props.workspaceId, props.api, props.catalog?.engine, props.locked, props.draft],
  () => {
    if (
      props.locked ||
      token.value?.text !== props.draft ||
      (token.value.marker === "@" && !canMention.value)
    )
      close();
  },
);
watch(
  [token, () => props.catalog, () => props.compact, () => props.pluginApi, () => props.api],
  ([position, catalog, compact], _, cleanup) => {
    choices.value = [];
    hint.value = "";
    showExtensions.value = false;
    current.value = 0;
    if (!position) return;
    if (position.marker !== "@") {
      if (catalog) choices.value = commandOptions(position, catalog, compact);
      if (!choices.value.length) hint.value = "没有匹配的命令或技能";
      return;
    }
    const api = props.api;
    if (position.query.length > 256) {
      hint.value = "检索词不能超过 256 个字符";
      return;
    }
    let active = true;
    let files: Suggestion[] = [];
    let engines = mentions(position, catalog);
    const plugins =
      catalog?.engine === "codex" && !position.changedOnly && !position.lines
        ? props.pluginApi
        : undefined;
    let loadingPlugins = !!plugins,
      loadingFiles = !!api;
    let pluginIssue = "",
      fileIssue = "",
      truncated = false;
    function refresh() {
      if (!active) return;
      const selected = choices.value[current.value];
      choices.value = position?.query
        ? [...engines, ...files]
        : [...engines.slice(0, 5), ...files, ...engines.slice(5)];
      current.value =
        selected && current.value > 0 ? Math.max(0, choices.value.indexOf(selected)) : 0;
      showExtensions.value = !!plugins && !loadingPlugins && !loadingFiles && !choices.value.length;
      hint.value = [
        pluginIssue,
        fileIssue,
        loadingPlugins || loadingFiles
          ? "正在查找…"
          : !choices.value.length
            ? showExtensions.value && !pluginIssue
              ? "没有匹配的文件、已启用插件或技能"
              : "未找到可用项"
            : truncated
              ? "已显示前 30 个文件，继续输入筛选"
              : "↑ ↓ 选择 · Enter 确认 · Esc 关闭",
      ]
        .filter(Boolean)
        .join(" · ");
    }
    refresh();
    const timer = setTimeout(() => {
      if (plugins) {
        request ??= plugins.extensions(props.workspaceId, "codex", "plugin");
        const pending = request;
        void pending
          .then((page) => {
            if (!active) return;
            if (
              page.workspaceId !== props.workspaceId ||
              page.engine !== "codex" ||
              page.kind !== "plugin"
            )
              throw Error();
            engines = mentions(position, catalog, page);
          })
          .catch(() => {
            if (request === pending) request = undefined;
            pluginIssue = "插件目录不可用";
          })
          .finally(() => {
            loadingPlugins = false;
            refresh();
          });
      }
      if (api)
        void api
          .sourceCandidates(props.workspaceId, position.query, position.changedOnly)
          .then((page) => {
            if (!active) return;
            files = page.items
              .filter((item) => !position.lines || item.kind === "file")
              .map((item) => ({
                label: item.path + (item.kind === "directory" ? "/" : ""),
                note: item.kind === "directory" ? "目录清单" : item.changed ? "已变更" : "文件",
                target: { path: item.path, kind: item.kind, ...position.lines },
              }));
            truncated = page.truncated;
          })
          .catch((error) => {
            fileIssue = formatErrorMessage(error, "无法读取工作区文件");
          })
          .finally(() => {
            loadingFiles = false;
            refresh();
          });
    }, 180);
    cleanup(() => {
      active = false;
      clearTimeout(timer);
    });
  },
  { flush: "sync" },
);
function track() {
  const input = props.input;
  if (!input || props.locked || input.selectionStart !== input.selectionEnd) {
    close();
    return;
  }
  const match = composerToken(input.value, input.selectionStart);
  if (!match || (match.marker === "@" ? !canMention.value : !props.catalog)) {
    close();
    return;
  }
  if (token.value?.text !== match.text || token.value.caret !== match.caret) token.value = match;
}
function replace(value: string) {
  const pos = token.value;
  close();
  if (!pos || pos.text !== props.draft || props.locked) return;
  const suffix = pos.text.slice(pos.caret);
  const next = pos.text.slice(0, pos.start) + value + suffix;
  emit("edit", next);
  const caret = pos.start + value.length;
  void nextTick(() => {
    props.input?.focus();
    props.input?.setSelectionRange(caret, caret);
  });
}
function choose(item: Suggestion) {
  if (!token.value || props.locked) return;
  if (item.skill || item.mention) {
    if (token.value.text !== props.draft) return;
    const next = insertMention(token.value, item);
    close();
    emit("edit", next.text);
    void nextTick(() => {
      props.input?.focus();
      props.input?.setSelectionRange(next.caret, next.caret);
    });
  } else if (item.target) target.value = item.target;
  else if (item.compact) {
    replace("");
    emit("compact");
  } else replace(item.label + " ");
}
function add(source: DraftSource) {
  if (!props.api || props.locked || token.value?.text !== props.draft) return;
  emit("add", source);
  replace("");
}
function cancel() {
  close();
  void nextTick(() => props.input?.focus());
}
function keydown(event: KeyboardEvent) {
  if (!open.value || isCompositionKey(event)) return false;
  if (["Control", "Meta", "Alt", "Shift"].includes(event.key)) return false;
  if (event.key === "Escape") {
    close();
    return true;
  }
  if ((event.ctrlKey || event.metaKey) && event.key === "Enter" && token.value?.marker === "@") {
    hint.value = "先选择引用，或按 Esc 后作为普通文本发送";
    return true;
  }
  if (event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) {
    close();
    return false;
  }
  const count = choices.value.length;
  if (!count) return false;
  if (event.key === "ArrowUp" || event.key === "ArrowDown") {
    current.value = (current.value + count + (event.key === "ArrowDown" ? 1 : -1)) % count;
    void nextTick(() =>
      list.value?.querySelector('[aria-selected="true"]')?.scrollIntoView({ block: "nearest" }),
    );
    return true;
  }
  if (event.key === "Enter" || event.key === "Tab") {
    const item = choices.value[current.value];
    if (item) choose(item);
    return true;
  }
  return false;
}
function blur() {
  if (!target.value) close();
}
defineExpose({ track, keydown, blur });
</script>
<template>
  <div v-if="open" class="dw-suggestions">
    <div ref="list" class="dw-suggestion-list" role="listbox" aria-label="指令补全">
      <button
        v-for="(item, i) in choices"
        :key="i"
        type="button"
        role="option"
        :aria-selected="i === current"
        :aria-description="item.label + ' · ' + item.note"
        @mousedown.prevent
        @click="choose(item)"
      >
        <span class="dw-mention-name"
          ><component :is="item.mention ? Blocks : item.target ? FileText : Zap" :size="14" /><span
            class="dw-truncate"
            >{{ item.label }}</span
          ></span
        >
        <span class="dw-truncate">{{ item.note }}</span>
      </button>
    </div>
    <span v-if="hint" class="dw-field-hint" role="status">{{ hint }}</span>
    <button
      v-if="showExtensions"
      type="button"
      class="button"
      @mousedown.prevent
      @click="
        close();
        emit('extensions');
      "
    >
      查看插件
    </button>
  </div>
  <SourcePreviewModal
    v-if="target && api"
    :api="api"
    :target="target"
    :workspace-id="workspaceId"
    :existing="existing"
    :quote-size="quoteSize"
    @cancel="cancel"
    @confirm="add"
  />
</template>
