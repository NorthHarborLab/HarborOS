<script setup lang="ts" generic="T extends ChangedPath">
import FileIcon from "../extensions/FileIcon.vue";
import { useGitMenu, type MenuEvent, type GitAction } from "../helpers/gitMenu";
import type { DesktopDevGitFileStatus } from "@mistyberry/desktop-sdk";
import { Eye, FilePenLine, Copy, Plus, Minus, RotateCcw } from "lucide-vue-next";
import { computed, nextTick, ref } from "vue";
import {
  ArrowUp,
  ArrowDown,
  ChevronRight,
  ChevronDown,
  ChevronsDownUp,
  ChevronsUpDown,
  Folder,
  File,
  FileCode2,
  FileJson,
  FileText,
  FolderTree,
  List,
  Search,
  X,
} from "lucide-vue-next";
import { changeRows, type ChangeGroup, type ChangedPath } from "../helpers/changeTree";
const props = defineProps<{
  groups: ChangeGroup<T>[];
  selected?: string;
  writable?: boolean;
  editable?: boolean;
  indexFiles?: ReadonlyMap<string, DesktopDevGitFileStatus>;
  discardable?: boolean;
  busy?: boolean;
  empty?: string;
}>();
const emit = defineEmits<{
  edit: [file: T];
  discard: [file: T];
  select: [file: T];
  preview: [file: T];
  stage: [paths: string[], unstage: boolean];
}>();
const search = ref(""),
  flat = ref(false),
  filtering = ref(false);
const input = ref<HTMLInputElement>(),
  list = ref<HTMLElement>();
const closed = ref(new Set<string>());
const all = computed(() => changeRows(props.groups, search.value, flat.value));
const rows = computed(() =>
  all.value.filter((row) => !row.parents.some((id) => closed.value.has(id))),
);
const files = computed(() => all.value.filter((row) => row.file));
const index = computed(() => files.value.findIndex((row) => row.file?.key === props.selected));
const folded = computed(() => all.value.some((row) => !row.file && closed.value.has(row.key)));
const menu = useGitMenu();
function fileMenu(event: MenuEvent, row: (typeof rows.value)[number]) {
  const { file, files, staged } = row;
  const list: GitAction[] = [];
  const disabled = props.busy ? "正在执行 Git 操作" : "";
  if (file) {
    emit("select", file);
    list.push({ label: "在主工作区预览差异", icon: Eye, run: () => emit("preview", file) });
    if (props.editable)
      list.push({ label: "打开文件编辑", icon: FilePenLine, run: () => emit("edit", file) });
  } else
    list.push({
      label: closed.value.has(row.key) ? "展开" : "折叠",
      icon: Folder,
      run: () => toggle(row.key),
    });
  for (const unstage of [false, true]) {
    const paths = files
      .filter((f) => {
        if (props.writable) return unstage === staged;
        const status = props.indexFiles?.get(f.path);
        return unstage ? status?.staged : status?.unstaged || status?.untracked;
      })
      .map((f) => f.path);
    if (paths.length)
      list.push({
        label:
          (unstage ? "取消暂存" : "暂存") + (file ? "文件" : "所列文件 (" + paths.length + ")"),
        icon: unstage ? Minus : Plus,
        disabled,
        run: () => emit("stage", paths, unstage),
      });
  }
  list.push({
    label: file ? "复制相对路径" : "复制所列文件路径",
    icon: Copy,
    divider: true,
    run: () => menu.value?.copy(files.map((f) => f.path).join("\n")),
  });
  if (file && props.writable && props.discardable && !staged)
    list.push({
      label: "放弃变更…",
      icon: RotateCcw,
      disabled,
      danger: true,
      run: () => emit("discard", file),
    });
  menu.value?.open(event, file?.path ?? row.label, list);
}
function toggle(id: string) {
  if (closed.value.has(id)) closed.value.delete(id);
  else closed.value.add(id);
}
async function step(delta: number) {
  const row =
    files.value[index.value < 0 ? (delta < 0 ? files.value.length - 1 : 0) : index.value + delta];
  if (!row?.file) return;
  for (const id of row.parents) closed.value.delete(id);
  emit("select", row.file);
  emit("preview", row.file);
  await nextTick();
  list.value?.children.item(rows.value.indexOf(row))?.scrollIntoView({ block: "nearest" });
}
async function toggleSearch() {
  filtering.value = !filtering.value;
  search.value = "";
  await nextTick();
  input.value?.focus();
}
function icon(path: string) {
  if (/\.jsonc?$/i.test(path)) return FileJson;
  if (/\.(md|txt|log)$/i.test(path)) return FileText;
  if (/\.(vue|[jt]sx?|cs|css|html|xml|py|rs|go|sh)$/i.test(path)) return FileCode2;
  return File;
}
</script>
<template>
  <section class="hg-tree" aria-label="Git 变更文件列表">
    <div class="hg-tools">
      <button
        class="hw-icon"
        type="button"
        title="筛选文件"
        aria-label="筛选文件"
        :aria-pressed="filtering"
        @click="toggleSearch"
      >
        <Search :size="14" />
      </button>
      <button
        class="hw-icon"
        type="button"
        :title="flat ? '按目录分组' : '平铺文件路径'"
        :aria-label="flat ? '按目录分组' : '平铺文件路径'"
        @click="
          flat = !flat;
          closed.clear();
        "
      >
        <component :is="flat ? FolderTree : List" :size="16" />
      </button>
      <button
        class="hw-icon"
        type="button"
        :title="folded ? '展开全部' : '折叠全部'"
        :aria-label="folded ? '展开全部' : '折叠全部'"
        @click="closed = folded ? new Set() : new Set(all.filter((r) => !r.file).map((r) => r.key))"
      >
        <component :is="folded ? ChevronsUpDown : ChevronsDownUp" :size="16" />
      </button>
      <i />
      <button
        class="hw-icon"
        type="button"
        title="上一个变更"
        aria-label="上一个变更"
        :disabled="!files.length || index === 0"
        @click="step(-1)"
      >
        <ArrowUp :size="16" />
      </button>
      <button
        class="hw-icon"
        type="button"
        title="下一个变更"
        aria-label="下一个变更"
        :disabled="!files.length || index === files.length - 1"
        @click="step(1)"
      >
        <ArrowDown :size="16" />
      </button>
      <span class="hg-index">{{
        index < 0 ? files.length : index + 1 + " / " + files.length
      }}</span>
      <slot name="tools" />
    </div>
    <div v-if="filtering" class="hg-search">
      <input
        ref="input"
        v-model="search"
        placeholder="按文件名或路径筛选"
        aria-label="按文件名或路径筛选"
        @input="closed.clear()"
        @keydown.esc="toggleSearch"
        @keydown.enter="step(1)"
      />
      <button
        type="button"
        class="hw-icon"
        title="关闭筛选"
        aria-label="关闭筛选"
        @click="toggleSearch"
      >
        <X :size="14" />
      </button>
    </div>
    <div ref="list" class="hg-list" @contextmenu.self="editable && menu?.branch($event)">
      <div
        v-for="row in rows"
        :key="row.key"
        class="hg-line"
        @contextmenu="fileMenu($event, row)"
        @keydown.shift.f10="fileMenu($event, row)"
        :class="{ 'hg-group': !row.level, 'hg-active': row.file && selected === row.file.key }"
        :style="{ paddingInlineStart: row.level * 12 + 3 + 'px' }"
      >
        <button
          v-if="!row.file"
          class="hg-fold"
          type="button"
          :aria-label="(closed.has(row.key) ? '展开 ' : '折叠 ') + row.label"
          :aria-expanded="!closed.has(row.key)"
          @click="toggle(row.key)"
        >
          <component :is="closed.has(row.key) ? ChevronRight : ChevronDown" :size="14" />
        </button>
        <span v-else class="hg-fold-space" aria-hidden="true" />
        <input
          v-if="writable"
          type="checkbox"
          :checked="row.staged"
          :disabled="busy"
          :aria-label="(row.staged ? '取消暂存 ' : '暂存 ') + (row.file?.path ?? row.label)"
          :title="
            (row.staged ? '取消暂存 ' : '暂存 ') +
            (row.file?.path ?? row.label + ' · ' + row.files.length + ' 个文件')
          "
          @change="
            ($event.target as HTMLInputElement).checked = row.staged;
            emit(
              'stage',
              row.files.map((f) => f.path),
              row.staged,
            );
          "
        />
        <button
          v-if="!row.file"
          type="button"
          class="hg-name"
          :title="row.label"
          :aria-expanded="!closed.has(row.key)"
          @click="toggle(row.key)"
        >
          <FileIcon
            v-if="row.level"
            :path="row.label"
            folder
            :expanded="!closed.has(row.key)"
            :size="14"
            ><Folder :size="14" /></FileIcon
          ><span>{{ row.label }}</span
          ><small>{{ row.files.length }}</small>
        </button>
        <template v-else>
          <button
            type="button"
            class="hg-name"
            :aria-pressed="selected === row.file.key"
            :title="row.file.path"
            :data-code="row.file.badge.trim().slice(-1)"
            @click="emit('select', row.file)"
            @dblclick="emit('preview', row.file)"
            @keydown.enter.prevent="emit('preview', row.file)"
          >
            <FileIcon :path="row.file.path" :size="14"
              ><component :is="icon(row.file.path)" :size="14" /></FileIcon
            ><span>{{ row.label }}</span
            ><b>{{ row.file.badge }}</b>
          </button>
          <div class="hg-actions"><slot name="actions" :file="row.file" /></div>
        </template>
      </div>
      <p v-if="!rows.length" class="hw-note">
        {{ search ? "没有匹配的文件" : (empty ?? "没有待提交的变更") }}
      </p>
    </div>
  </section>
</template>
<style scoped>
.hg-tree,
.hg-list {
  flex: 1;
  min-width: 0;
  min-height: 0;
}
.hg-tree {
  display: flex;
  flex-direction: column;
  background: var(--surface);
  container-type: inline-size;
}
.hg-tools,
.hg-line,
.hg-name,
.hg-actions,
.hg-fold,
.hg-search {
  display: flex;
  align-items: center;
  min-width: 0;
  gap: 4px;
}
.hg-tools,
.hg-search {
  padding: 2px 5px;
  gap: 0;
  flex-wrap: wrap;
  border-bottom: 1px solid var(--border);
}
.hg-index {
  font-size: 11px;
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
  margin: 0 auto 0 3px;
}
.hg-search input {
  min-width: 0;
  flex: 1;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  padding: 4px 6px;
  font: inherit;
}
.hg-tools i {
  height: 15px;
  border-left: 1px solid var(--border-strong);
  margin: 0 4px;
}
.hg-list {
  overflow: auto;
  overscroll-behavior: contain;
  padding: 3px 4px 6px;
  scrollbar-width: thin;
}
.hg-line {
  height: 26px;
  padding-right: 3px;
  font: 400 12px/18px var(--font-sans);
  font-variant-numeric: tabular-nums;
  color: var(--text);
  border-radius: 3px;
}
.hg-line:hover,
.hg-line:focus-within {
  background: var(--control-hover);
}
.hg-line.hg-active {
  background: var(--accent-soft, var(--info-soft));
  box-shadow: inset 2px 0 var(--accent);
}
.hg-line input {
  margin: 0 2px 0 0;
  appearance: auto;
  accent-color: var(--accent);
  width: 14px;
  height: 14px;
  flex: none;
  cursor: pointer;
}
.hg-fold,
.hg-name {
  height: 100%;
  background: none;
  border: 0;
  padding: 0;
  color: inherit;
  cursor: pointer;
  text-align: left;
  font: inherit;
  gap: 6px;
}
.hg-fold,
.hg-fold-space {
  width: 14px;
  flex: none;
}
.hg-name {
  flex: 1;
  min-width: 72px;
}
.hg-name svg {
  flex: none;
  color: var(--text-muted);
}
.hg-name span {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.hg-name b,
.hg-name small {
  font: inherit;
  font-variant-numeric: tabular-nums;
  flex: none;
  font-weight: 400;
  color: var(--text-muted);
}
.hg-name b {
  margin-left: auto;
  font-weight: 500;
  color: inherit;
}
.hg-group {
  font-weight: 600;
  color: var(--text-strong);
}
.hg-name[data-code="M"],
.hg-name[data-code="R"] {
  color: var(--info);
}
.hg-name:is([data-code="A"], [data-code="U"], [data-code="?"]) {
  color: var(--success);
}
.hg-name[data-code="D"] {
  color: var(--danger);
}
.hg-actions {
  gap: 0;
}
.hg-actions :deep(button) {
  height: 23px;
  width: 24px;
}
@media (hover: hover) {
  .hg-line:not(:hover, :focus-within, .hg-active) .hg-actions {
    width: 0;
    overflow: hidden;
  }
}
@container (max-width:320px) {
  .hg-tools :deep(button) {
    width: 23px;
  }
  .hg-index {
    display: none;
  }
  .hg-tools i {
    margin: 0 2px;
  }
}
</style>
