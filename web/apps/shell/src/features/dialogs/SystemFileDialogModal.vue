<script setup lang="ts">
import { computed, nextTick, onMounted, ref } from "vue";
import {
  ArrowDown,
  ArrowUp,
  Check,
  ChevronLeft,
  ChevronRight,
  File,
  Folder,
  FolderOpen,
  HardDrive,
  X,
} from "lucide-vue-next";
import type {
  DesktopLocalFileEntry,
  DesktopLocalFileList,
  DesktopLocalFilePlaces,
} from "@desktop/contracts";
import type { FileDialog } from "./fileDialogs";
import FolderPermissions from "./FolderPermissions.vue";
import { initialMediaPermissions } from "./mediaPermissions";

const { dialog } = defineProps<{ dialog: FileDialog }>();
const messages = {
  "zh-CN": {
    openFile: "打开文件",
    openFiles: "打开多个文件",
    saveFile: "另存为",
    selectDirectory: "选择文件夹",
    grant: "选择并授权",
    permissions: "查看权限",
    folders: "返回目录",
    open: "打开",
    save: "保存",
    select: "选择",
    cancel: "取消",
    filename: "文件名",
    hidden: "显示隐藏文件",
    loading: "正在加载…",
    empty: "此处没有可选项目",
    failed: "操作失败，请重试",
    up: "上一级",
    next: "下一页",
    previous: "上一页",
    selected: "已选择",
    locations: "位置",
    drives: "存储设备",
    path: "当前路径",
    retry: "重试",
    replace: "替换已有文件",
    enter: "进入文件夹",
  },
  "en-US": {
    openFile: "Open file",
    openFiles: "Open files",
    saveFile: "Save as",
    selectDirectory: "Choose folder",
    grant: "Select and allow",
    permissions: "Permissions",
    folders: "Folders",
    open: "Open",
    save: "Save",
    select: "Select",
    cancel: "Cancel",
    filename: "File name",
    hidden: "Show hidden files",
    loading: "Loading…",
    empty: "No matching items",
    failed: "Operation failed. Please try again.",
    up: "Up one level",
    next: "Next page",
    previous: "Previous page",
    selected: "Selected",
    locations: "Locations",
    drives: "Storage",
    path: "Current path",
    retry: "Retry",
    replace: "Replace existing file",
    enter: "Enter folder",
  },
};
const locale = document.documentElement.lang.startsWith("en") ? "en-US" : "zh-CN";
const t = (key: keyof (typeof messages)["en-US"]) => messages[locale][key];
const modal = ref<HTMLDialogElement>();
const places = ref<DesktopLocalFilePlaces>();
const listing = ref<DesktopLocalFileList>();
const selected = ref<string[]>([]);
const permissions = ref(initialMediaPermissions());
const showingPermissions = ref(false);
const jumpTarget = computed(() =>
  showingPermissions.value ? "folder-browser" : "folder-permissions",
);
const entryList = ref<HTMLElement>();
const crumbs = ref<HTMLElement>();
const focusedIndex = ref(0);
const filename = ref(dialog.options.suggestedName ?? "");
const hidden = ref(false);
const busy = ref(false);
const loading = ref(false);
const error = ref("");
const saving = dialog.mode === "saveFile";
const folder = dialog.mode === "selectDirectory";
const indexing = folder && dialog.options.backgroundIndex;
const multiple = dialog.mode === "openFiles";
const number = new Intl.NumberFormat(locale);
function trackScroll(event: Event) {
  const view = event.currentTarget as HTMLElement;
  const browserHeight = view.querySelector("fieldset")?.offsetHeight ?? 0;
  showingPermissions.value =
    view.scrollTop > Math.min(browserHeight, view.scrollHeight - view.clientHeight) / 2;
}
function jumpPane() {
  const target = modal.value?.querySelector<HTMLElement>("#" + jumpTarget.value);
  target?.focus({ preventScroll: true });
  target?.scrollIntoView({ block: "start" });
}
function matches(entry: DesktopLocalFileEntry) {
  if (entry.entryKind === "directory") return true;
  if (folder) return false;
  return (
    !dialog.options.accept?.length ||
    dialog.options.accept.some((filter) => {
      const pattern = filter.toLowerCase();
      if (["*", "*.*", "*/*"].includes(pattern)) return true;
      if (pattern.endsWith("/*")) return entry.contentType.startsWith(pattern.slice(0, -1));
      return (
        pattern === entry.contentType ||
        entry.name.toLowerCase().endsWith(pattern.replace(/^\*\./, "."))
      );
    })
  );
}
const rows = computed(() => listing.value?.items.filter(matches) ?? []);
const paths = computed(() => {
  const view = listing.value;
  if (!view || loading.value) return [];
  if (saving) {
    const name = filename.value;
    if (
      !view.writable ||
      !name.trim() ||
      [".", ".."].includes(name) ||
      /[/\0]/.test(name) ||
      view.items.some((item) => item.name === name && item.entryKind === "directory")
    )
      return [];
    return [view.currentPath.replace(/\/$/, "") + "/" + name];
  }
  if (folder && !selected.value.length) return [view.currentPath];
  return selected.value;
});
const replacing = computed(
  () => saving && listing.value?.items.some((item) => item.name === filename.value),
);
async function browse(path?: string, page = 1) {
  if (busy.value || loading.value) return;
  const focusList = entryList.value?.contains(document.activeElement);
  loading.value = true;
  error.value = "";
  try {
    places.value ??= await dialog.places();
    const next = await dialog.entries(path || places.value.homePath, page, hidden.value);
    if (!multiple || next.currentPath !== listing.value?.currentPath) selected.value = [];
    listing.value = next;
    focusedIndex.value = 0;
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : t("failed");
  } finally {
    loading.value = false;
    await nextTick();
    if (crumbs.value) crumbs.value.scrollLeft = crumbs.value.scrollWidth;
    if (focusList) focusEntry(0);
  }
}
function focusEntry(index: number) {
  const target = entryList.value?.querySelectorAll<HTMLButtonElement>(".entry")[index];
  if (target) target.focus();
  else if (!rows.value.length) entryList.value?.focus();
}
function navigate(event: KeyboardEvent) {
  const index = focusedIndex.value;
  const item = rows.value[index];
  switch (event.key) {
    case "ArrowUp":
      focusEntry(index - 1);
      break;
    case "ArrowDown":
      focusEntry(index + 1);
      break;
    case "Home":
      focusEntry(0);
      break;
    case "End":
      focusEntry(rows.value.length - 1);
      break;
    case "ArrowRight":
      if (item?.entryKind === "directory") void browse(item.path);
      break;
    case "ArrowLeft":
      if (listing.value?.parentPath) void browse(listing.value.parentPath);
      break;
    default:
      return;
  }
  event.preventDefault();
}
function choose(item: DesktopLocalFileEntry) {
  if (item.entryKind === "directory" && !folder) return browse(item.path);
  if (saving) filename.value = item.name;
  else if (multiple)
    selected.value = selected.value.includes(item.path)
      ? selected.value.filter((path) => path !== item.path)
      : [...selected.value, item.path];
  else selected.value = [item.path];
}
async function confirm() {
  if (busy.value || !paths.value.length) return;
  busy.value = true;
  error.value = "";
  try {
    const { preview, derive, largeVideo, allowPublish } = permissions.value;
    await dialog.confirm(paths.value, preview, derive, largeVideo, allowPublish);
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : t("failed");
  } finally {
    busy.value = false;
  }
}
onMounted(() => {
  modal.value?.showModal();
  void browse(dialog.options.initialPath);
});
</script>

<template>
  <dialog
    ref="modal"
    :class="{ indexing }"
    aria-labelledby="file-title"
    :aria-describedby="indexing ? 'index-scope' : undefined"
    @cancel.prevent="!busy && dialog.cancel()"
  >
    <form @submit.prevent="confirm">
      <header>
        <FolderOpen :size="20" />
        <h2 id="file-title">
          {{ t(dialog.mode) }}<span :title="dialog.appName">{{ dialog.appName }}</span>
        </h2>
        <button
          v-if="indexing"
          class="button secondary jump"
          type="button"
          :aria-controls="jumpTarget"
          :disabled="busy || loading"
          @click="jumpPane"
        >
          {{ t(showingPermissions ? "folders" : "permissions") }}
          <ArrowUp v-if="showingPermissions" :size="14" />
          <ArrowDown v-else :size="14" />
        </button>
        <button
          type="button"
          class="icon-button"
          :aria-label="t('cancel')"
          :disabled="busy"
          @click="dialog.cancel"
        >
          <X :size="16" />
        </button>
      </header>
      <p v-if="!indexing && dialog.options.title" class="description">{{ dialog.options.title }}</p>
      <div class="content" @scroll="trackScroll">
        <fieldset
          id="folder-browser"
          tabindex="-1"
          :aria-label="t('path')"
          :disabled="busy || loading"
        >
          <nav :aria-label="t('path')">
            <button
              type="button"
              class="icon-button"
              :aria-label="t('up')"
              :title="t('up')"
              :disabled="!listing?.parentPath"
              @click="browse(listing?.parentPath ?? undefined)"
            >
              <ArrowUp :size="16" />
            </button>
            <div ref="crumbs" class="crumbs">
              <button type="button" @click="browse('/')">/</button>
              <template v-for="crumb in listing?.breadcrumbs" :key="crumb.path">
                <button
                  v-if="crumb.path !== '/'"
                  type="button"
                  :aria-current="listing?.currentPath === crumb.path ? 'location' : undefined"
                  @click="browse(crumb.path)"
                >
                  <ChevronRight :size="14" />{{ crumb.name }}
                </button>
              </template>
            </div>
            <label class="hidden"
              ><input v-model="hidden" type="checkbox" @change="browse(listing?.currentPath)" />{{
                t("hidden")
              }}</label
            >
          </nav>
          <div class="browser">
            <aside class="places" :aria-label="t('locations')">
              <h3 v-if="places?.places.length">{{ t("locations") }}</h3>
              <button
                v-for="place in places?.places"
                :key="place.id"
                type="button"
                :title="place.path"
                :aria-pressed="listing?.currentPath === place.path"
                @click="browse(place.path)"
              >
                <Folder :size="16" /><span>{{ place.name }}</span>
              </button>
              <h3 v-if="places?.mounts.length">{{ t("drives") }}</h3>
              <button
                v-for="mount in places?.mounts"
                :key="mount.mountPath"
                type="button"
                :title="mount.mountPath"
                :aria-pressed="listing?.currentPath === mount.mountPath"
                @click="browse(mount.mountPath)"
              >
                <HardDrive :size="16" /><span>{{ mount.name }}</span>
              </button>
            </aside>
            <section
              ref="entryList"
              :key="listing?.currentPath + '-' + listing?.page"
              tabindex="-1"
              :aria-busy="loading"
              @keydown="navigate"
            >
              <p v-if="loading" role="status">{{ t("loading") }}</p>
              <p v-else-if="!rows.length" role="status">{{ t("empty") }}</p>
              <div v-for="(item, index) in rows" v-else :key="item.path" class="row">
                <button
                  class="entry"
                  type="button"
                  :tabindex="focusedIndex === index ? 0 : -1"
                  :aria-pressed="selected.includes(item.path) || (saving && filename === item.name)"
                  :title="item.name"
                  @focus="focusedIndex = index"
                  @click="choose(item)"
                  @dblclick="folder && browse(item.path)"
                >
                  <Folder v-if="item.entryKind === 'directory'" :size="16" /><File
                    v-else
                    :size="16"
                  />
                  <span>{{ item.name }}</span>
                  <small v-if="item.entryKind !== 'directory'"
                    >{{ number.format(item.sizeBytes) }} B</small
                  >
                  <Check v-if="selected.includes(item.path)" class="check" :size="16" />
                </button>
                <button
                  v-if="folder"
                  type="button"
                  class="icon-button"
                  :tabindex="focusedIndex === index ? 0 : -1"
                  :aria-label="t('enter') + ' ' + item.name"
                  :title="t('enter')"
                  @focus="focusedIndex = index"
                  @click="browse(item.path)"
                >
                  <ChevronRight :size="16" />
                </button>
              </div>
            </section>
          </div>
          <div v-if="listing && listing.total > listing.pageSize" class="pages">
            <button
              type="button"
              class="icon-button"
              :disabled="listing.page <= 1"
              :aria-label="t('previous')"
              @click="browse(listing.currentPath, listing.page - 1)"
            >
              <ChevronLeft :size="16" />
            </button>
            {{ listing.page }} / {{ Math.ceil(listing.total / listing.pageSize) }}
            <button
              type="button"
              class="icon-button"
              :disabled="listing.page * listing.pageSize >= listing.total"
              :aria-label="t('next')"
              @click="browse(listing.currentPath, listing.page + 1)"
            >
              <ChevronRight :size="16" />
            </button>
          </div>
        </fieldset>
        <FolderPermissions v-if="indexing" v-model="permissions" :locale="locale" :busy="busy" />
      </div>
      <p v-if="error" role="alert">
        {{ error }}
        <button v-if="!listing" type="button" class="button secondary" @click="browse()">
          {{ t("retry") }}
        </button>
      </p>
      <footer>
        <label v-if="saving" class="name"
          >{{ t("filename")
          }}<input v-model="filename" :disabled="busy || loading" autocomplete="off"
        /></label>
        <div v-else class="selection" role="status">
          {{ t("selected") }}
          <code :title="paths.join(', ')"
            ><bdi>{{
              paths.length > 1 ? number.format(paths.length) : (paths[0] ?? "—")
            }}</bdi></code
          >
        </div>
        <div class="actions">
          <button type="button" class="button secondary" :disabled="busy" @click="dialog.cancel">
            {{ t("cancel") }}
          </button>
          <button type="submit" class="button primary" :disabled="!paths.length || busy">
            {{
              t(
                replacing
                  ? "replace"
                  : saving
                    ? "save"
                    : indexing
                      ? "grant"
                      : folder
                        ? "select"
                        : "open",
              )
            }}
          </button>
        </div>
      </footer>
    </form>
  </dialog>
</template>

<style scoped>
dialog {
  width: min(780px, 96vw);
  height: min(620px, 94dvh);
  max-width: calc(100vw - 12px);
  max-height: calc(100dvh - 12px);
  padding: 0;
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
  background: var(--surface);
  color: var(--text);
  font-size: 13px;
  line-height: 20px;
  overflow: hidden;
}
dialog.indexing {
  width: min(1024px, 96vw);
  height: min(660px, 94dvh);
}
dialog::backdrop {
  background: var(--backdrop);
}
form,
fieldset {
  display: flex;
  flex-direction: column;
  height: 100%;
}
header,
h2,
footer,
.actions,
nav,
label,
.row,
.crumbs,
.pages,
.crumbs button,
.places button,
.entry,
.selection {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}
header,
footer {
  padding: 12px 20px;
  flex: none;
}
header {
  border-bottom: 1px solid var(--border);
}
header > svg,
.check {
  color: var(--accent);
  flex: none;
}
h2 {
  margin: 0 auto 0 0;
  color: var(--text-strong);
  font-size: 16px;
  font-weight: 600;
  white-space: nowrap;
  gap: 12px;
}
h2 span {
  padding-left: 12px;
  border-left: 1px solid var(--border-strong);
  color: var(--text-muted);
  font-size: 14px;
  font-weight: 400;
}
.description,
[role="alert"] {
  margin: 0;
  max-height: 15dvh;
  padding: 8px 20px;
  overflow: auto;
}
[role="alert"] {
  color: var(--danger);
}
.content {
  flex: 1;
  display: grid;
  min-height: 0;
  grid-template-columns: minmax(0, 1fr);
  grid-template-rows: minmax(0, 1fr);
  overflow: auto;
}
.indexing .content {
  grid-template-columns: minmax(0, 1fr) clamp(292px, 33%, 340px);
}
fieldset {
  min-width: 0;
  min-height: 200px;
  border: 0;
  margin: 0;
  padding: 16px;
  gap: 12px;
}
.icon-button {
  flex: none;
}
.crumbs,
.name input {
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  flex: 1;
  min-width: 0;
  background: var(--control);
  color: inherit;
  overflow: auto;
  gap: 0;
}
.crumbs button,
.places button,
.entry {
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: inherit;
  white-space: nowrap;
  min-height: 32px;
  padding: 0 8px;
}
.crumbs button {
  flex: none;
  padding: 0 6px;
}
.crumbs button[aria-current] {
  font-weight: 600;
}
.crumbs button:focus-visible,
.browser button:focus-visible {
  outline-offset: -2px;
}
.crumbs button:hover:enabled,
.places button:hover:enabled,
.row:hover {
  background: var(--control-hover);
}
.hidden {
  font-size: 12px;
  white-space: nowrap;
  cursor: pointer;
}
.hidden input {
  margin: 0;
  width: 18px;
  height: 18px;
  accent-color: var(--accent);
}
.browser {
  display: grid;
  grid-template-columns: clamp(108px, 26%, 168px) minmax(0, 1fr);
  flex: 1;
  min-height: 0;
  border: 1px solid var(--border);
  border-radius: 6px;
  overflow: hidden;
}
.places,
section {
  overflow: auto;
  padding: 8px;
}
.places {
  background: var(--surface-muted);
  border-right: 1px solid var(--border);
}
.places button {
  width: 100%;
  min-height: 36px;
  margin: 2px 0;
}
h3,
section p {
  font-size: 12px;
  margin: 4px 8px 8px;
  color: var(--text-muted);
}
.places button + h3 {
  border-top: 1px solid var(--border);
  margin-top: 12px;
  padding-top: 12px;
}
.row {
  border-radius: 4px;
  min-height: 36px;
  gap: 0;
}
.entry {
  flex: 1;
  min-height: 36px;
}
.places button[aria-pressed="true"],
.row:has([aria-pressed="true"]) {
  color: var(--accent-text);
  background: var(--accent-soft);
  font-weight: 600;
}
.places button[aria-pressed="true"] {
  box-shadow: inset 3px 0 var(--accent);
}
span,
code {
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
}
small,
.entry span {
  margin-right: auto;
}
small {
  font-size: 12px;
  color: var(--text-muted);
  margin-right: 0;
}
.pages {
  justify-content: flex-end;
}
footer {
  border-top: 1px solid var(--border);
  background: var(--surface-muted);
  padding-block: 16px;
  gap: 16px;
}
.name,
.selection {
  color: var(--text-muted);
  white-space: nowrap;
  flex: 1;
}
.name input {
  height: 32px;
  padding: 0 8px;
}
code {
  direction: rtl;
  text-align: left;
  color: var(--text-strong);
  font-family: var(--font-mono);
  font-weight: 600;
}
.actions .button {
  min-width: 88px;
  font-size: 13px;
}
.jump {
  display: none;
}
@media (max-width: 679px) {
  .indexing .content {
    display: block;
  }
  .indexing fieldset {
    height: clamp(220px, 42dvh, 420px);
  }
  .jump {
    display: inline-flex;
    flex: none;
    padding-inline: 8px;
  }
  .content > :focus-visible {
    outline: 2px solid var(--accent);
    outline-offset: -2px;
  }
}
@media (max-width: 880px) {
  header,
  footer,
  fieldset {
    padding: 10px 12px;
    gap: 8px;
  }
}
@media (max-width: 540px) {
  .browser {
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: auto minmax(0, 1fr);
  }
  .places {
    display: flex;
    padding: 2px 4px;
    border-right: 0;
    border-bottom: 1px solid var(--border);
  }
  .places button {
    width: auto;
    flex: none;
    min-height: 32px;
  }
  h3 {
    display: none;
  }
  footer {
    flex-direction: column;
    align-items: stretch;
  }
  .actions {
    justify-content: flex-end;
  }
}
@media (max-width: 420px) {
  .indexing header > svg {
    display: none;
  }
  .indexing h2 {
    display: block;
    font-size: 14px;
  }
  .indexing h2 span {
    display: block;
    padding-left: 0;
    border: 0;
    font-size: 12px;
  }
}
</style>
