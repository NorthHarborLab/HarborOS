<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { ArrowUp, ChevronLeft, ChevronRight, File, Folder, HardDrive, X } from "lucide-vue-next";
import type {
  DesktopLocalFileEntry,
  DesktopLocalFileList,
  DesktopLocalFilePlaces,
} from "@desktop/contracts";
import type { FileDialog } from "./fileDialogs";

const { dialog } = defineProps<{ dialog: FileDialog }>();
const messages = {
  "zh-CN": {
    openFile: "打开文件",
    openFiles: "打开多个文件",
    saveFile: "另存为",
    selectDirectory: "选择文件夹",
    derive: "允许后台读取媒体、生成缩略图与视频封面，并执行你另行开启的本地分类。关闭窗口后继续。",
    largeVideo: "允许按段读取超过 128 MiB 的视频，用于播放和已授权的封面生成。",
    allowPreview:
      "允许在使用应用时读取照片和视频原件（每项最大 128 MiB）。智能分类与指定用户共享需另行操作。",
    indexConsent:
      "允许此应用在 30 天内后台索引所选目录及子目录的文件名、大小和修改时间。关闭窗口后继续，不含文件内容或 AI 分析权限。",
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
    derive:
      "Allow background reads for thumbnails, posters and separately enabled local analysis, even after closing.",
    largeVideo: "Allow video reads over 128 MiB for playback and permitted poster generation.",
    allowPreview:
      "Allow original photos and videos while using the app (up to 128 MiB each). Analysis and sharing require separate actions.",
    indexConsent:
      "Allow this app to index file names, sizes and modification times in this folder and subfolders for 30 days, even when closed. Excludes file contents and AI analysis.",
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
const preview = ref(false);
const derive = ref(false);
const largeVideo = ref(false);
const filename = ref(dialog.options.suggestedName ?? "");
const hidden = ref(false);
const busy = ref(false);
const loading = ref(false);
const error = ref("");
const saving = dialog.mode === "saveFile";
const folder = dialog.mode === "selectDirectory";
const multiple = dialog.mode === "openFiles";
const number = new Intl.NumberFormat(locale);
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
  loading.value = true;
  error.value = "";
  try {
    places.value ??= await dialog.places();
    const next = await dialog.entries(path || places.value.homePath, page, hidden.value);
    if (!multiple || next.currentPath !== listing.value?.currentPath) selected.value = [];
    listing.value = next;
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : t("failed");
  } finally {
    loading.value = false;
  }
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
    await dialog.confirm(paths.value, preview.value, derive.value, largeVideo.value);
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
  <dialog ref="modal" aria-labelledby="file-title" @cancel.prevent="!busy && dialog.cancel()">
    <form @submit.prevent="confirm">
      <header>
        <strong id="file-title">{{ t(dialog.mode) }} · {{ dialog.appName }}</strong>
        <button type="button" :aria-label="t('cancel')" :disabled="busy" @click="dialog.cancel">
          <X :size="17" />
        </button>
      </header>
      <template v-if="folder && dialog.options.backgroundIndex">
        <p>{{ t("indexConsent") }}</p>
        <label><input v-model="preview" type="checkbox" />{{ t("allowPreview") }}</label>
        <template v-if="preview">
          <label><input v-model="derive" type="checkbox" />{{ t("derive") }}</label>
          <label><input v-model="largeVideo" type="checkbox" />{{ t("largeVideo") }}</label>
        </template>
      </template>
      <p v-else-if="dialog.options.title">{{ dialog.options.title }}</p>
      <fieldset :disabled="busy || loading">
        <nav :aria-label="t('path')">
          <button
            type="button"
            :aria-label="t('up')"
            :disabled="!listing?.parentPath"
            @click="browse(listing?.parentPath ?? undefined)"
          >
            <ArrowUp :size="16" />
          </button>
          <div class="crumbs">
            <button type="button" @click="browse('/')">/</button>
            <template v-for="crumb in listing?.breadcrumbs" :key="crumb.path">
              <button v-if="crumb.path !== '/'" type="button" @click="browse(crumb.path)">
                <ChevronRight :size="14" />{{ crumb.name }}
              </button>
            </template>
          </div>
          <label
            ><input v-model="hidden" type="checkbox" @change="browse(listing?.currentPath)" />{{
              t("hidden")
            }}</label
          >
        </nav>
        <div class="browser">
          <aside :aria-label="t('locations')">
            <button
              v-for="place in places?.places"
              :key="place.id"
              type="button"
              :aria-pressed="listing?.currentPath === place.path"
              @click="browse(place.path)"
            >
              <Folder :size="17" /><span>{{ place.name }}</span>
            </button>
            <button
              v-for="mount in places?.mounts"
              :key="mount.mountPath"
              type="button"
              :title="mount.mountPath"
              @click="browse(mount.mountPath)"
            >
              <HardDrive :size="17" /><span>{{ mount.name }}</span>
            </button>
          </aside>
          <section :key="listing?.currentPath + '-' + listing?.page">
            <p v-if="loading" role="status">{{ t("loading") }}</p>
            <p v-else-if="!rows.length">{{ t("empty") }}</p>
            <div v-for="item in rows" v-else :key="item.path" class="row">
              <button
                type="button"
                :aria-pressed="selected.includes(item.path) || (saving && filename === item.name)"
                :title="item.name"
                @click="choose(item)"
                @dblclick="folder && browse(item.path)"
              >
                <Folder v-if="item.entryKind === 'directory'" :size="18" /><File
                  v-else
                  :size="18"
                />
                <span>{{ item.name }}</span>
                <small v-if="item.entryKind !== 'directory'"
                  >{{ number.format(item.sizeBytes) }} B</small
                >
              </button>
              <button
                v-if="folder"
                type="button"
                :aria-label="t('enter')"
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
            :disabled="listing.page <= 1"
            :aria-label="t('previous')"
            @click="browse(listing.currentPath, listing.page - 1)"
          >
            <ChevronLeft :size="16" />
          </button>
          {{ listing.page }} / {{ Math.ceil(listing.total / listing.pageSize) }}
          <button
            type="button"
            :disabled="listing.page * listing.pageSize >= listing.total"
            :aria-label="t('next')"
            @click="browse(listing.currentPath, listing.page + 1)"
          >
            <ChevronRight :size="16" />
          </button>
        </div>
        <label v-if="saving" class="name"
          >{{ t("filename") }}<input v-model="filename" autocomplete="off"
        /></label>
        <p v-else class="selection">
          {{ t("selected") }} · {{ paths.length > 1 ? paths.length : (paths[0] ?? "—") }}
        </p>
      </fieldset>
      <p v-if="error" role="alert">
        {{ error }}
        <button v-if="!listing" type="button" @click="browse()">{{ t("retry") }}</button>
      </p>
      <footer>
        <button type="submit" class="primary" :disabled="!paths.length || busy">
          {{ t(replacing ? "replace" : saving ? "save" : folder ? "select" : "open") }}
        </button>
        <button type="button" :disabled="busy" @click="dialog.cancel">{{ t("cancel") }}</button>
      </footer>
    </form>
  </dialog>
</template>

<style scoped>
dialog {
  width: min(760px, 94vw);
  max-height: 92dvh;
  padding: 0;
  border: 1px solid var(--border-strong);
  border-radius: 10px;
  box-shadow: var(--shadow-elevated);
  background: var(--surface);
  color: var(--text);
  font-size: 14px;
}
dialog::backdrop {
  background: var(--backdrop);
}
header,
footer,
nav,
label,
.row,
.crumbs,
.pages,
button {
  display: flex;
  align-items: center;
  gap: 8px;
}
header,
footer {
  padding: 10px 16px;
  background: var(--surface-muted);
  justify-content: space-between;
}
footer,
.pages {
  justify-content: flex-end;
}
fieldset {
  min-width: 0;
  border: 0;
  margin: 0;
  padding: 14px;
}
p {
  margin: 10px 16px;
  overflow-wrap: anywhere;
}
button {
  border: 1px solid transparent;
  background: transparent;
  color: inherit;
  border-radius: 5px;
  padding: 7px;
  min-width: 0;
  font: inherit;
  white-space: nowrap;
  cursor: pointer;
}
button:hover:enabled {
  background: var(--control-hover);
}
button[aria-pressed="true"] {
  background: color-mix(in srgb, var(--accent) 17%, transparent);
  border-color: var(--accent);
}
button:disabled {
  opacity: 0.55;
  cursor: default;
}
.crumbs,
.name input {
  border: 1px solid var(--border);
  border-radius: 5px;
  flex: 1;
  min-width: 0;
  background: var(--control);
  color: inherit;
  overflow: auto;
  gap: 0;
}
.crumbs button,
svg,
small {
  flex: none;
}
.browser {
  display: grid;
  grid-template-columns: minmax(104px, 25%) 1fr;
  height: clamp(170px, 42vh, 420px);
  border: 1px solid var(--border);
  margin: 12px 0;
  border-radius: 6px;
  overflow: hidden;
}
aside,
section {
  overflow: auto;
  padding: 6px;
}
aside {
  background: var(--surface-muted);
  border-right: 1px solid var(--border);
}
aside button,
.row button:first-child {
  width: 100%;
  text-align: left;
}
span,
.selection {
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
}
small {
  margin-left: auto;
  color: var(--text-muted);
}
.name input {
  padding: 8px;
}
[role="alert"] {
  color: var(--danger);
}
footer button {
  justify-content: center;
  min-width: 96px;
  background: var(--control);
  border-color: var(--border);
}
footer .primary,
footer .primary:hover:enabled {
  background: var(--accent);
  color: var(--on-accent);
}
</style>
