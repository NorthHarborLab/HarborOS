<script setup lang="ts">
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import { useEditorText } from "../workspace/layout";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import TextInput from "@mistyberry/desktop-sdk/ui/TextInput.vue";
import type { DesktopDevEditor, DesktopDevEditorTreeEntry } from "@mistyberry/desktop-sdk";
import {
  ArrowRight,
  ArrowUp,
  ChevronRight,
  FileCode2,
  Folder,
  Server,
  Upload,
  X,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, ref, watch } from "vue";
import { formatByteSize } from "../definitions/constants";
import type { WorkspaceOption } from "../definitions/types";
import { normalizeRootPath, validateInspectRootInput } from "../helpers/pathAndIntent";

const MAX_LOCAL_UPLOAD_BYTES = 5 * 1024 * 1024;

const feedback = useAppFeedback();
const t = useEditorText();
const props = defineProps<{
  open: boolean;
  rootPath: string;
  targetDirectory: string;
  roots: readonly WorkspaceOption[];
  reader: Pick<DesktopDevEditor, "tree" | "uploadFile" | "copyFromHost">;
}>();

const emit = defineEmits<{
  close: [];
  done: [message: string, targetDirectory: string];
}>();

const mode = ref<"local" | "server">("local");
const overwrite = ref(false);
const busy = ref(false);
const dragging = ref(false);

// Local files state
const fileInput = ref<HTMLInputElement>();
const localFiles = ref<File[]>([]);

// Server host file browser state
const sourceRoot = ref("");
const browsing = ref(false);
const browseFailed = ref(false);
const entries = ref<DesktopDevEditorTreeEntry[]>([]);
const selectedServerFiles = ref<string[]>([]);
let browseToken = 0;

const targetLabel = computed(() =>
  props.targetDirectory ? `${props.rootPath}/${props.targetDirectory}` : props.rootPath,
);

const normalizedSourceRoot = computed(() => normalizeRootPath(sourceRoot.value));
const sourcePlace = computed(() =>
  props.roots.some((r) => r.rootPath === normalizedSourceRoot.value) ||
  normalizedSourceRoot.value === "/home" ||
  normalizedSourceRoot.value === "/srv"
    ? normalizedSourceRoot.value
    : "",
);
const parentSourceRoot = computed(
  () => normalizedSourceRoot.value?.slice(0, normalizedSourceRoot.value.lastIndexOf("/")) || "",
);

const confirmDisabled = computed(() => {
  if (busy.value) return true;
  if (mode.value === "local") return localFiles.value.length === 0;
  return !normalizedSourceRoot.value || selectedServerFiles.value.length === 0;
});

function resetState(): void {
  overwrite.value = false;
  localFiles.value = [];
  selectedServerFiles.value = [];
  dragging.value = false;
  if (fileInput.value) fileInput.value.value = "";
  sourceRoot.value = props.rootPath || props.roots[0]?.rootPath || "/home";
}

watch(
  () => props.open,
  (isOpen) => {
    if (!isOpen) {
      browseToken++;
      return;
    }
    mode.value = "local";
    resetState();
  },
  { immediate: true },
);

async function loadServerDirectory(): Promise<void> {
  const root = normalizedSourceRoot.value;
  const seq = ++browseToken;
  entries.value = [];
  selectedServerFiles.value = [];
  browseFailed.value = false;
  browsing.value = false;
  if (!root || validateInspectRootInput(root)) return;
  browsing.value = true;
  try {
    const result = await props.reader.tree({
      rootPath: root,
      relativePath: "",
      includeIgnored: true,
    });
    if (seq !== browseToken) return;
    entries.value = result.items.filter(
      (item) => item.name !== ".git" && ![".", ".."].includes(item.name),
    );
  } catch (e) {
    if (seq === browseToken) {
      browseFailed.value = true;
      void feedback.notifyError(e, t("读取服务器目录失败", "Could not read the server directory"));
    }
  } finally {
    if (seq === browseToken) browsing.value = false;
  }
}

watch(
  [normalizedSourceRoot, mode, () => props.open],
  ([, currentMode, isOpen], _, cleanup) => {
    if (!isOpen || currentMode !== "server") return;
    browseToken++;
    entries.value = [];
    selectedServerFiles.value = [];
    browseFailed.value = false;
    browsing.value = Boolean(normalizedSourceRoot.value);
    const timer = setTimeout(() => void loadServerDirectory(), 160);
    cleanup(() => clearTimeout(timer));
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  browseToken++;
});

function appendLocalFiles(list: FileList | File[] | null): void {
  if (!list) return;
  const next = localFiles.value.slice();
  const seen = new Set(next.map((f) => f.name));
  for (const file of Array.from(list)) {
    if (file.size > MAX_LOCAL_UPLOAD_BYTES) {
      void feedback.tip.warning(
        t(
          `文件「${file.name}」超过单文件 5 MiB 上传上限`,
          `“${file.name}” exceeds the 5 MiB upload limit.`,
        ),
      );
      continue;
    }
    if (seen.has(file.name)) {
      const idx = next.findIndex((f) => f.name === file.name);
      if (idx >= 0) next[idx] = file;
    } else {
      seen.add(file.name);
      next.push(file);
    }
  }
  localFiles.value = next;
}

function onFileChange(event: Event): void {
  const input = event.target as HTMLInputElement;
  appendLocalFiles(input.files);
  input.value = "";
}

function onDrop(event: DragEvent): void {
  dragging.value = false;
  appendLocalFiles(event.dataTransfer?.files ?? null);
}

function removeLocalFile(name: string): void {
  localFiles.value = localFiles.value.filter((f) => f.name !== name);
}

function toggleServerFile(relativePath: string): void {
  if (selectedServerFiles.value.includes(relativePath)) {
    selectedServerFiles.value = selectedServerFiles.value.filter((p) => p !== relativePath);
  } else {
    selectedServerFiles.value = [...selectedServerFiles.value, relativePath];
  }
}

function enterServerFolder(name: string): void {
  if (!normalizedSourceRoot.value) return;
  sourceRoot.value =
    normalizedSourceRoot.value === "/" ? `/${name}` : `${normalizedSourceRoot.value}/${name}`;
}

async function fileToBase64(file: File): Promise<string> {
  const buffer = await file.arrayBuffer();
  const bytes = new Uint8Array(buffer);
  const chunkSize = 0x8000;
  let binary = "";
  for (let i = 0; i < bytes.length; i += chunkSize) {
    binary += String.fromCharCode(...bytes.subarray(i, i + chunkSize));
  }
  return btoa(binary);
}

async function submit(): Promise<void> {
  if (confirmDisabled.value || busy.value) return;
  busy.value = true;
  try {
    if (mode.value === "local") {
      let uploaded = 0;
      for (const file of localFiles.value) {
        const contentBase64 = await fileToBase64(file);
        await props.reader.uploadFile({
          rootPath: props.rootPath,
          relativeDirectory: props.targetDirectory || null,
          fileName: file.name,
          contentBase64,
          overwrite: overwrite.value,
        });
        uploaded++;
      }
      emit(
        "done",
        t(`已上传 ${uploaded} 个文件至目标目录`, `Uploaded ${uploaded} file(s)`),
        props.targetDirectory,
      );
    } else {
      const sourcePath = normalizedSourceRoot.value;
      if (!sourcePath) return;
      const result = await props.reader.copyFromHost({
        rootPath: props.rootPath,
        targetDirectory: props.targetDirectory || null,
        sourceRootPath: sourcePath,
        sourceRelativePaths: selectedServerFiles.value,
        overwrite: overwrite.value,
      });
      emit(
        "done",
        t(
          `已从服务器目录复制 ${result.copiedCount} 个文件`,
          `Copied ${result.copiedCount} file(s) from the server`,
        ),
        props.targetDirectory,
      );
    }
  } catch (e) {
    void feedback.notifyError(
      e,
      mode.value === "local"
        ? t("上传文件失败", "Upload failed")
        : t("从服务器复制失败", "Could not copy files from the server"),
    );
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <FormModal
    class="hw-compact-modal hw-upload-modal"
    :open="props.open"
    title="上传或复制文件"
    :confirm-text="mode === 'local' ? '开始上传' : '复制到目录'"
    :busy-text="mode === 'local' ? '上传中…' : '复制中…'"
    :busy="busy"
    :maximizable="false"
    :confirm-disabled="confirmDisabled"
    @reset="resetState"
    @cancel="emit('close')"
    @confirm="submit"
  >
    <div class="uf-body">
      <div class="uf-target">
        <span>目标目录</span>
        <code :title="targetLabel">{{ targetLabel }}</code>
      </div>

      <div class="uf-tabs" role="tablist" aria-label="文件来源">
        <button
          type="button"
          role="tab"
          class="uf-tab"
          :aria-selected="mode === 'local'"
          :class="{ 'is-active': mode === 'local' }"
          :disabled="busy"
          @click="mode = 'local'"
        >
          <Upload :size="14" />
          <span>从本地上传</span>
        </button>
        <button
          type="button"
          role="tab"
          class="uf-tab"
          :aria-selected="mode === 'server'"
          :class="{ 'is-active': mode === 'server' }"
          :disabled="busy"
          @click="mode = 'server'"
        >
          <Server :size="14" />
          <span>从服务器目录复制</span>
        </button>
      </div>

      <!-- 本地上传 -->
      <div v-if="mode === 'local'" class="uf-pane">
        <input
          ref="fileInput"
          type="file"
          multiple
          class="uf-hidden-input"
          @change="onFileChange"
        />
        <div
          class="uf-dropzone"
          :class="{ 'is-dragging': dragging }"
          role="button"
          tabindex="0"
          @click="fileInput?.click()"
          @keydown.enter.prevent="fileInput?.click()"
          @dragover.prevent="dragging = true"
          @dragleave.prevent="dragging = false"
          @drop.prevent="onDrop"
        >
          <Upload :size="20" />
          <strong>点击选择本地文件，或将文件拖放到此处</strong>
          <small>支持多文件上传，单文件不超过 5 MiB（支持文本与二进制文件）</small>
        </div>

        <div v-if="localFiles.length > 0" class="uf-file-list">
          <div v-for="file in localFiles" :key="file.name" class="uf-file-row">
            <FileCode2 :size="14" />
            <span class="uf-file-name" :title="file.name">{{ file.name }}</span>
            <span class="uf-file-size">{{ formatByteSize(file.size) }}</span>
            <button
              type="button"
              class="hw-icon"
              aria-label="移除文件"
              title="移除文件"
              :disabled="busy"
              @click="removeLocalFile(file.name)"
            >
              <X :size="13" />
            </button>
          </div>
        </div>
      </div>

      <!-- 从服务器目录复制 -->
      <div v-else class="uf-pane">
        <div class="uf-server-places">
          <label for="uf-source-root-select">快捷目录</label>
          <select
            id="uf-source-root-select"
            :disabled="busy"
            :value="sourcePlace"
            @change="sourceRoot = ($event.target as HTMLSelectElement).value"
          >
            <option disabled value="">选择服务器目录</option>
            <option v-for="w in roots" :key="w.key" :value="w.rootPath">{{ w.label }}</option>
            <option value="/home">用户目录 /home</option>
            <option value="/srv">服务目录 /srv</option>
          </select>
        </div>
        <div class="uf-server-path">
          <button
            type="button"
            class="hw-icon"
            :disabled="busy || !parentSourceRoot"
            title="上一级目录"
            aria-label="上一级目录"
            @click="sourceRoot = parentSourceRoot"
          >
            <ArrowUp :size="15" />
          </button>
          <TextInput
            aria-label="服务器源目录路径"
            placeholder="/home/user/files"
            :disabled="busy"
            :model-value="sourceRoot"
            @update:model-value="sourceRoot = $event"
            @keydown.enter.stop.prevent="loadServerDirectory"
          />
          <button
            type="button"
            class="hw-icon"
            :disabled="busy || !normalizedSourceRoot"
            title="浏览目录"
            aria-label="浏览目录"
            @click="loadServerDirectory"
          >
            <ArrowRight :size="15" />
          </button>
        </div>

        <div class="uf-server-list" aria-label="服务器目录内容">
          <p
            v-if="!browseFailed && (browsing || entries.length === 0)"
            class="uf-empty"
            role="status"
          >
            {{
              browsing
                ? t("正在读取服务器目录…", "Reading server directory…")
                : t("当前服务器目录为空", "This directory is empty")
            }}
          </p>
          <template v-for="entry in entries" :key="entry.relativePath">
            <button
              v-if="entry.kind === 'directory'"
              type="button"
              class="uf-server-dir"
              :disabled="busy"
              @click="enterServerFolder(entry.name)"
            >
              <Folder :size="15" />
              <span class="uf-file-name">{{ entry.name }}</span>
              <ChevronRight :size="14" />
            </button>
            <label v-else class="uf-server-file">
              <input
                type="checkbox"
                class="square-switch-input"
                :checked="selectedServerFiles.includes(entry.relativePath)"
                :disabled="busy"
                @change="toggleServerFile(entry.relativePath)"
              />
              <FileCode2 :size="14" />
              <span class="uf-file-name" :title="entry.name">{{ entry.name }}</span>
              <span class="uf-file-size">{{ formatByteSize(entry.sizeBytes) }}</span>
            </label>
          </template>
        </div>
        <div v-if="selectedServerFiles.length > 0" class="uf-selected-summary">
          <span>已选择 {{ selectedServerFiles.length }} 个服务器文件</span>
          <button
            type="button"
            class="uf-link-btn"
            :disabled="busy"
            @click="selectedServerFiles = []"
          >
            清空选择
          </button>
        </div>
      </div>

      <label class="square-switch-row uf-overwrite">
        <input v-model="overwrite" type="checkbox" class="square-switch-input" :disabled="busy" />
        <strong>若目标目录存在同名文件则覆盖</strong>
      </label>
    </div>
  </FormModal>
</template>

<style scoped>
.uf-body {
  display: grid;
  gap: 10px;
  min-width: 0;
  font: 13px/1.5 var(--font-sans);
}
.uf-target {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 6px 10px;
  border-radius: 4px;
  background: var(--surface-subtle);
  min-width: 0;
}
.uf-target span {
  color: var(--text-muted);
  white-space: nowrap;
}
.uf-target code {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-family: var(--font-mono);
  font-size: 12px;
}
.uf-tabs {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 6px;
}
.uf-tab {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  height: 32px;
  padding: 0 12px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font: 13px/1 var(--font-sans);
  cursor: pointer;
}
.uf-tab:hover:not(:disabled) {
  background: var(--control-hover);
}
.uf-tab.is-active {
  border-color: var(--accent);
  background: var(--accent-soft);
  color: var(--accent-text);
  font-weight: 600;
}
.uf-pane {
  display: grid;
  gap: 8px;
  min-width: 0;
}
.uf-hidden-input {
  display: none;
}
.uf-dropzone {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 6px;
  padding: 20px 14px;
  border: 1px dashed var(--border-strong);
  border-radius: 6px;
  background: var(--surface-subtle);
  color: var(--text);
  cursor: pointer;
  text-align: center;
}
.uf-dropzone:hover,
.uf-dropzone.is-dragging {
  border-color: var(--accent);
  background: var(--accent-soft);
}
.uf-dropzone small {
  color: var(--text-muted);
  font-size: 12px;
}
.uf-file-list,
.uf-server-list {
  display: flex;
  flex-direction: column;
  max-height: 210px;
  overflow: auto;
  border: 1px solid var(--border);
  border-radius: 5px;
  background: var(--surface);
}
.uf-file-row,
.uf-server-dir,
.uf-server-file {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 6px 10px;
  min-width: 0;
  font-size: 13px;
}
.uf-server-dir {
  width: 100%;
  border: 0;
  background: transparent;
  color: var(--text);
  cursor: pointer;
  text-align: left;
}
.uf-server-dir:hover,
.uf-server-file:hover {
  background: var(--control-hover);
}
.uf-server-file {
  cursor: pointer;
}
.uf-file-name {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.uf-file-size {
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}
.uf-server-places,
.uf-server-path {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}
.uf-server-places select,
.uf-server-path :deep(input) {
  flex: 1;
  min-width: 0;
  background: var(--surface);
  border: 1px solid var(--border-strong);
  color: var(--text);
  padding: 5px 8px;
  border-radius: 4px;
}
.uf-empty {
  margin: 14px;
  color: var(--text-muted);
  text-align: center;
}
.uf-selected-summary {
  display: flex;
  align-items: center;
  justify-content: space-between;
  font-size: 12px;
  color: var(--accent-text);
}
.uf-link-btn {
  border: 0;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
  font-size: 12px;
  text-decoration: underline;
}
.uf-overwrite {
  font-size: 12px;
}
</style>
