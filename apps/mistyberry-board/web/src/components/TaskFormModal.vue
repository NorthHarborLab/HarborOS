<script setup lang="ts">
import {
  AppIcon,
  EnumTag,
  FormModal,
  createFallbackUuid,
  formatBytes,
  useDesktopFormatters,
  type DesktopEnumDictionaries,
} from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, reactive, ref, watch } from "vue";
import {
  MAX_IMAGES_PER_TASK,
  datetimeLocalInputToMs,
  getMcpActor,
  isMcpProvenance,
  isValidOptionalHttpUrl,
  msToDatetimeLocalInput,
  parseTagsCsv,
  resolveTaskSection,
  validateImageBytes,
} from "../boardDomain";
import { getTaskStatusLabel, t } from "../i18n";
import type { ImageBlobCache } from "../imageBlobCache";
import type {
  BoardEdge,
  BoardSection,
  BoardTask,
  ChecklistItem,
  CreateTaskInput,
  EdgeKind,
  TaskImage,
  TaskPriority,
  TaskStatus,
  UpdateTaskInput,
} from "../types";

export interface QueuedImageDraft {
  localId: string;
  fileName: string;
  mimeType: string;
  bytes: Uint8Array;
  previewUrl: string;
}

const props = defineProps<{
  open: boolean;
  busy?: boolean;
  uploadingImage?: boolean;
  task: BoardTask | null;
  defaultSectionId?: string | null;
  sections: readonly BoardSection[];
  allTasks: readonly BoardTask[];
  edges: readonly BoardEdge[];
  imageCache: ImageBlobCache;
  dictionaries: DesktopEnumDictionaries;
}>();

const emit = defineEmits<{
  cancel: [];
  create: [input: CreateTaskInput, pendingImages: QueuedImageDraft[]];
  update: [taskId: string, input: UpdateTaskInput];
  delete: [task: BoardTask];
  uploadImage: [taskId: string, fileName: string, mimeType: string, bytes: Uint8Array];
  deleteImage: [taskId: string, imageId: string];
  createEdge: [fromTaskId: string, toTaskId: string, kind: EdgeKind];
  deleteEdge: [edgeId: string];
  invalid: [message: string];
}>();

const { resolvedTimeZone, formatDateTime } = useDesktopFormatters();

const fileInputRef = ref<HTMLInputElement>();
const dragOverDropzone = ref(false);
const lightboxImage = ref<{ url: string; fileName: string; sizeBytes: number } | null>(null);
const lightboxDialogRef = ref<HTMLDialogElement>();

const queuedImages = ref<QueuedImageDraft[]>([]);
const newChecklistText = ref("");
const depKind = ref<EdgeKind>("depends_on");
const depTargetTaskId = ref("");

const draft = reactive<{
  title: string;
  description: string;
  status: TaskStatus;
  priority: TaskPriority;
  sectionId: string;
  tagsText: string;
  checklist: ChecklistItem[];
  startAtLocal: string;
  dueAtLocal: string;
  remindAtLocal: string;
  estimatedMinutesText: string;
  linkedPath: string;
  linkedUrl: string;
}>({
  title: "",
  description: "",
  status: "todo",
  priority: "medium",
  sectionId: "",
  tagsText: "",
  checklist: [],
  startAtLocal: "",
  dueAtLocal: "",
  remindAtLocal: "",
  estimatedMinutesText: "",
  linkedPath: "",
  linkedUrl: "",
});

function clearQueuedImages() {
  for (const item of queuedImages.value) {
    URL.revokeObjectURL(item.previewUrl);
  }
  queuedImages.value = [];
}

onBeforeUnmount(() => {
  clearQueuedImages();
});

function populate() {
  clearQueuedImages();
  newChecklistText.value = "";
  depTargetTaskId.value = "";
  const tz = resolvedTimeZone.value;

  if (props.task) {
    const resolvedSec = resolveTaskSection(props.task, props.sections);
    draft.title = props.task.title;
    draft.description = props.task.description;
    draft.status = props.task.status;
    draft.priority = props.task.priority;
    draft.sectionId = resolvedSec?.sectionId ?? "";
    draft.tagsText = props.task.tags.join(", ");
    draft.checklist = props.task.checklist.map((c) => ({ ...c }));
    draft.startAtLocal = msToDatetimeLocalInput(props.task.startAtMs, tz);
    draft.dueAtLocal = msToDatetimeLocalInput(props.task.dueAtMs, tz);
    draft.remindAtLocal = msToDatetimeLocalInput(props.task.remindAtMs, tz);
    draft.estimatedMinutesText =
      props.task.estimatedMinutes !== null ? String(props.task.estimatedMinutes) : "";
    draft.linkedPath = props.task.linkedPath ?? "";
    draft.linkedUrl = props.task.linkedUrl ?? "";
    for (const img of props.task.images) {
      void props.imageCache.ensureLoaded(img);
    }
  } else {
    const initialSecId = props.defaultSectionId ?? "";
    const matchedSec = props.sections.find((s) => s.sectionId === initialSecId);
    const defaultSec =
      matchedSec ??
      props.sections.find((s) => s.boundStatus === "todo") ??
      props.sections[0] ??
      null;

    draft.title = "";
    draft.description = "";
    draft.sectionId = defaultSec?.sectionId ?? "";
    draft.status = defaultSec?.boundStatus ?? "todo";
    draft.priority = "medium";
    draft.tagsText = "";
    draft.checklist = [];
    draft.startAtLocal = "";
    draft.dueAtLocal = "";
    draft.remindAtLocal = "";
    draft.estimatedMinutesText = "";
    draft.linkedPath = "";
    draft.linkedUrl = "";
  }
}

watch(
  () => [props.open, props.task?.taskId, props.defaultSectionId] as const,
  ([open]) => {
    if (open) populate();
    else closeLightbox();
  },
  { immediate: true },
);

watch(
  () => props.task?.images,
  (images) => {
    if (!props.open || !images) return;
    for (const img of images) {
      void props.imageCache.ensureLoaded(img);
    }
  },
  { deep: true },
);

function handleSectionChange() {
  const sec = props.sections.find((s) => s.sectionId === draft.sectionId);
  if (sec?.boundStatus) {
    draft.status = sec.boundStatus;
  }
}

function handleStatusChange() {
  const currentSec = props.sections.find((s) => s.sectionId === draft.sectionId);
  if (!currentSec || (currentSec.boundStatus && currentSec.boundStatus !== draft.status)) {
    const matching = props.sections.find((s) => s.boundStatus === draft.status);
    if (matching) {
      draft.sectionId = matching.sectionId;
    }
  }
}

const checklistDoneCount = computed(
  () => draft.checklist.filter((item) => item.done).length,
);

const totalImagesCount = computed(
  () => (props.task?.images.length ?? 0) + queuedImages.value.length,
);

const relatedEdges = computed(() => {
  if (!props.task) return [];
  const taskId = props.task.taskId;
  return props.edges
    .filter((e) => e.fromTaskId === taskId || e.toTaskId === taskId)
    .map((edge) => {
      const outgoing = edge.fromTaskId === taskId;
      const peerId = outgoing ? edge.toTaskId : edge.fromTaskId;
      const peer = props.allTasks.find((item) => item.taskId === peerId);
      return {
        edge,
        outgoing,
        peerTitle: peer?.title ?? peerId,
      };
    });
});

const linkableTasks = computed(() => {
  const selfId = props.task?.taskId;
  return props.allTasks.filter((item) => item.taskId !== selfId);
});

function addChecklistItem() {
  const text = newChecklistText.value.trim();
  if (!text) return;
  draft.checklist.push({
    id: `chk-${createFallbackUuid().slice(0, 8)}`,
    text,
    done: false,
  });
  newChecklistText.value = "";
}

function removeChecklistItem(id: string) {
  draft.checklist = draft.checklist.filter((item) => item.id !== id);
}

async function processSelectedFiles(files: Iterable<File>) {
  for (const file of files) {
    if (totalImagesCount.value >= MAX_IMAGES_PER_TASK) {
      emit("invalid", t("errImageCountLimit"));
      return;
    }
    const buffer = await file.arrayBuffer();
    const bytes = new Uint8Array(buffer);
    const check = validateImageBytes(bytes);
    if (!check.ok) {
      if (check.reason === "image_empty") {
        emit("invalid", t("errImageEmpty"));
      } else if (check.reason === "image_too_large") {
        emit("invalid", t("errImageTooLarge", { name: file.name || "image" }));
      } else {
        emit("invalid", t("errImageInvalidFormat", { name: file.name || "image" }));
      }
      continue;
    }

    const safeName = file.name?.trim() || `clipboard-${Date.now()}.png`;
    if (props.task) {
      emit("uploadImage", props.task.taskId, safeName, check.detectedMime, bytes);
    } else {
      const copy = new Uint8Array(bytes.byteLength);
      copy.set(bytes);
      const previewUrl = URL.createObjectURL(
        new Blob([copy], { type: check.detectedMime }),
      );
      queuedImages.value.push({
        localId: createFallbackUuid(),
        fileName: safeName,
        mimeType: check.detectedMime,
        bytes: copy,
        previewUrl,
      });
    }
  }
}

function handleFileInputChange(event: Event) {
  const input = event.target as HTMLInputElement;
  if (input.files?.length) {
    void processSelectedFiles(Array.from(input.files));
  }
  input.value = "";
}

function handleDrop(event: DragEvent) {
  dragOverDropzone.value = false;
  const files = event.dataTransfer?.files;
  if (files?.length) {
    void processSelectedFiles(Array.from(files));
  }
}

function handlePaste(event: ClipboardEvent) {
  const items = event.clipboardData?.items;
  if (!items) return;
  const imageFiles: File[] = [];
  for (const item of Array.from(items)) {
    if (item.kind === "file" && item.type.startsWith("image/")) {
      const file = item.getAsFile();
      if (file) imageFiles.push(file);
    }
  }
  if (imageFiles.length > 0) {
    event.preventDefault();
    void processSelectedFiles(imageFiles);
  }
}

function removeQueuedImage(localId: string) {
  const idx = queuedImages.value.findIndex((item) => item.localId === localId);
  if (idx >= 0) {
    URL.revokeObjectURL(queuedImages.value[idx]!.previewUrl);
    queuedImages.value.splice(idx, 1);
  }
}

function openExistingLightbox(img: TaskImage) {
  const url = props.imageCache.getUrl(img.imageId);
  if (!url) return;
  lightboxImage.value = {
    url,
    fileName: img.fileName,
    sizeBytes: img.sizeBytes,
  };
  if (lightboxDialogRef.value && !lightboxDialogRef.value.open) {
    lightboxDialogRef.value.showModal();
  }
}

function openQueuedLightbox(item: QueuedImageDraft) {
  lightboxImage.value = {
    url: item.previewUrl,
    fileName: item.fileName,
    sizeBytes: item.bytes.byteLength,
  };
  if (lightboxDialogRef.value && !lightboxDialogRef.value.open) {
    lightboxDialogRef.value.showModal();
  }
}

function closeLightbox() {
  lightboxImage.value = null;
  if (lightboxDialogRef.value?.open) {
    lightboxDialogRef.value.close();
  }
}

function handleAddDependency() {
  if (!props.task || !depTargetTaskId.value) return;
  if (depTargetTaskId.value === props.task.taskId) {
    emit("invalid", t("errEdgeSelfLoop"));
    return;
  }
  emit("createEdge", props.task.taskId, depTargetTaskId.value, depKind.value);
  depTargetTaskId.value = "";
}

function handleSubmit() {
  const title = draft.title.trim();
  if (!title) {
    emit("invalid", t("errTitleRequired"));
    return;
  }
  if (!isValidOptionalHttpUrl(draft.linkedUrl)) {
    emit("invalid", t("errInvalidLinkedUrl"));
    return;
  }

  const tz = resolvedTimeZone.value;
  const startAtMs = datetimeLocalInputToMs(draft.startAtLocal, tz);
  const dueAtMs = datetimeLocalInputToMs(draft.dueAtLocal, tz);
  const remindAtMs = datetimeLocalInputToMs(draft.remindAtLocal, tz);
  const parsedMinutes = draft.estimatedMinutesText.trim()
    ? Math.max(1, Math.min(100_000, Math.round(Number(draft.estimatedMinutesText))))
    : null;
  const estimatedMinutes =
    parsedMinutes !== null && Number.isFinite(parsedMinutes) ? parsedMinutes : null;

  const tags = parseTagsCsv(draft.tagsText);
  const resolvedTargetSec = resolveTaskSection(
    { sectionId: draft.sectionId || null, status: draft.status },
    props.sections,
  );
  const sectionId = resolvedTargetSec?.sectionId ?? (draft.sectionId || null);
  const linkedPath = draft.linkedPath.trim() || null;
  const linkedUrl = draft.linkedUrl.trim() || null;

  if (!props.task) {
    const pendingUploads = queuedImages.value.map((item) => ({
      ...item,
      bytes: new Uint8Array(item.bytes),
    }));
    emit(
      "create",
      {
        title,
        description: draft.description,
        sectionId,
        status: draft.status,
        priority: draft.priority,
        tags,
        checklist: draft.checklist.map((c) => ({ ...c })),
        startAtMs,
        dueAtMs,
        remindAtMs,
        estimatedMinutes,
        linkedPath,
        linkedUrl,
      },
      pendingUploads,
    );
    return;
  }

  emit("update", props.task.taskId, {
    expectedRevision: props.task.revision,
    title,
    description: draft.description,
    sectionId,
    updateSectionId: true,
    status: draft.status,
    priority: draft.priority,
    tags,
    checklist: draft.checklist.map((c) => ({ ...c })),
    startAtMs,
    updateStartAt: true,
    dueAtMs,
    updateDueAt: true,
    remindAtMs,
    updateRemindAt: true,
    estimatedMinutes,
    updateEstimatedMinutes: true,
    linkedPath,
    linkedUrl,
    updateLinkedContext: true,
  });
}
</script>

<template>
  <div @paste="handlePaste">
    <FormModal
      :open="open"
      :title="task ? t('taskModalEditTitle') : t('taskModalCreateTitle')"
      :busy="busy"
      :busy-text="t('workingBusy')"
      :confirm-text="task ? t('saveAction') : t('createAction')"
      @cancel="emit('cancel')"
      @reset="populate"
      @confirm="handleSubmit"
    >
      <template v-if="task && isMcpProvenance(task)" #title-extra>
        <span
          class="board-chip mono"
          data-tone="info"
          :title="t('taskMcpBadgeTitle', { actor: getMcpActor(task) ?? 'mcp' })"
        >
          MCP
        </span>
      </template>

      <div class="board-form-grid">
        <label class="field board-form-span-all">
          <span class="field-label">{{ t("fieldTaskTitle") }}</span>
          <input
            v-model="draft.title"
            type="text"
            maxlength="200"
            data-modal-title-field
            :placeholder="t('fieldTaskTitlePlaceholder')"
          />
        </label>

        <label class="field">
          <span class="field-label">{{ t("fieldTaskSection") }}</span>
          <select v-model="draft.sectionId" @change="handleSectionChange">
            <option v-for="sec in sections" :key="sec.sectionId" :value="sec.sectionId">
              {{ sec.name }}{{ sec.boundStatus ? ` (${getTaskStatusLabel(sec.boundStatus)})` : "" }}
            </option>
          </select>
        </label>

        <div class="task-modal-dual-select">
          <label class="field">
            <span class="field-label">{{ t("fieldTaskStatus") }}</span>
            <select v-model="draft.status" @change="handleStatusChange">
              <option value="todo">{{ t("statusTodo") }}</option>
              <option value="in_progress">{{ t("statusInProgress") }}</option>
              <option value="blocked">{{ t("statusBlocked") }}</option>
              <option value="done">{{ t("statusDone") }}</option>
              <option value="cancelled">{{ t("statusCancelled") }}</option>
            </select>
          </label>

          <label class="field">
            <span class="field-label">{{ t("fieldTaskPriority") }}</span>
            <select v-model="draft.priority">
              <option value="low">{{ t("priorityLow") }}</option>
              <option value="medium">{{ t("priorityMedium") }}</option>
              <option value="high">{{ t("priorityHigh") }}</option>
              <option value="urgent">{{ t("priorityUrgent") }}</option>
            </select>
          </label>
        </div>

        <label class="field board-form-span-all">
          <span class="field-label">{{ t("fieldTaskDescription") }}</span>
          <textarea
            v-model="draft.description"
            rows="4"
            maxlength="6000"
            :placeholder="t('fieldTaskDescriptionPlaceholder')"
          />
        </label>

        <!-- Time Schedule Section -->
        <section class="modal-section-card board-form-span-all">
          <h3 class="modal-section-title">
            <span>{{ t("sectionTimeHeading", { tz: resolvedTimeZone }) }}</span>
          </h3>
          <div class="board-form-grid">
            <label class="field">
              <span class="field-label">
                <span>{{ t("fieldStartAt") }}</span>
                <button
                  v-if="draft.startAtLocal"
                  type="button"
                  class="table-row-action"
                  @click="draft.startAtLocal = ''"
                >
                  {{ t("clearTimeBtn") }}
                </button>
              </span>
              <input v-model="draft.startAtLocal" type="datetime-local" />
            </label>

            <label class="field">
              <span class="field-label">
                <span>{{ t("fieldDueAt") }}</span>
                <button
                  v-if="draft.dueAtLocal"
                  type="button"
                  class="table-row-action"
                  @click="draft.dueAtLocal = ''"
                >
                  {{ t("clearTimeBtn") }}
                </button>
              </span>
              <input v-model="draft.dueAtLocal" type="datetime-local" />
            </label>

            <label class="field">
              <span class="field-label">
                <span>{{ t("fieldRemindAt") }}</span>
                <button
                  v-if="draft.remindAtLocal"
                  type="button"
                  class="table-row-action"
                  @click="draft.remindAtLocal = ''"
                >
                  {{ t("clearTimeBtn") }}
                </button>
              </span>
              <input v-model="draft.remindAtLocal" type="datetime-local" />
            </label>

            <label class="field">
              <span class="field-label">{{ t("fieldEstimatedMinutes") }}</span>
              <input
                v-model="draft.estimatedMinutesText"
                type="number"
                min="1"
                max="100000"
                step="5"
                placeholder="45"
              />
            </label>

            <div v-if="task" class="field board-form-span-all">
              <span class="field-label">{{ t("fieldCompletedAt") }}</span>
              <div class="readonly-time-box tabular">
                {{
                  task.completedAtMs
                    ? formatDateTime(task.completedAtMs, { includeSeconds: false })
                    : t("notCompletedYet")
                }}
              </div>
            </div>
          </div>
        </section>

        <!-- Image Attachments Section -->
        <section class="modal-section-card board-form-span-all">
          <div class="modal-section-title">
            <span>{{ t("sectionImagesHeading", { count: totalImagesCount }) }}</span>
            <button
              type="button"
              class="button compact"
              :disabled="uploadingImage || totalImagesCount >= MAX_IMAGES_PER_TASK"
              @click="fileInputRef?.click()"
            >
              <AppIcon name="lucide:image-plus" :size="14" />
              <span>{{ uploadingImage ? t("uploadingImageText") : t("selectImageBtn") }}</span>
            </button>
          </div>

          <input
            ref="fileInputRef"
            type="file"
            accept="image/png,image/jpeg,image/webp,image/gif"
            multiple
            class="sr-only-file"
            @change="handleFileInputChange"
          />

          <div
            class="image-dropzone"
            :class="{ 'is-dragover': dragOverDropzone }"
            role="button"
            tabindex="0"
            @click="fileInputRef?.click()"
            @keydown.enter.prevent="fileInputRef?.click()"
            @keydown.space.prevent="fileInputRef?.click()"
            @dragover.prevent="dragOverDropzone = true"
            @dragleave.prevent="dragOverDropzone = false"
            @drop.prevent="handleDrop"
          >
            <AppIcon name="lucide:upload" :size="18" />
            <div class="image-dropzone-copy">
              <strong>{{ t("imageDropzonePrompt") }}</strong>
              <span>{{ t("imageDropzoneSub") }}</span>
            </div>
          </div>

          <div v-if="(task && task.images.length) || queuedImages.length" class="image-gallery-grid">
            <article
              v-for="img in task?.images ?? []"
              :key="img.imageId"
              class="image-thumb-card"
            >
              <button
                type="button"
                class="image-thumb-preview"
                :title="t('previewImageTitle')"
                :aria-label="t('previewImageTitle')"
                @click="openExistingLightbox(img)"
              >
                <img
                  v-if="imageCache.urls.value[img.imageId]"
                  :src="imageCache.urls.value[img.imageId]"
                  :alt="img.fileName"
                />
                <span v-else class="image-thumb-placeholder">
                  <AppIcon name="lucide:image" :size="18" />
                </span>
              </button>
              <div class="image-thumb-footer">
                <div class="image-thumb-meta">
                  <strong :title="img.fileName">{{ img.fileName }}</strong>
                  <span class="tabular">{{ formatBytes(img.sizeBytes) }}</span>
                </div>
                <button
                  v-if="task"
                  type="button"
                  class="button icon-only compact ghost"
                  :title="t('deleteImageTitle')"
                  :aria-label="t('deleteImageTitle')"
                  @click="emit('deleteImage', task.taskId, img.imageId)"
                >
                  <AppIcon name="lucide:trash-2" :size="14" />
                </button>
              </div>
            </article>

            <article
              v-for="queued in queuedImages"
              :key="queued.localId"
              class="image-thumb-card"
            >
              <button
                type="button"
                class="image-thumb-preview"
                :title="t('previewImageTitle')"
                :aria-label="t('previewImageTitle')"
                @click="openQueuedLightbox(queued)"
              >
                <img :src="queued.previewUrl" :alt="queued.fileName" />
              </button>
              <div class="image-thumb-footer">
                <div class="image-thumb-meta">
                  <strong :title="queued.fileName">{{ queued.fileName }}</strong>
                  <span>{{ t("pendingUploadBadge") }}</span>
                </div>
                <button
                  type="button"
                  class="button icon-only compact ghost"
                  :title="t('deleteImageTitle')"
                  :aria-label="t('deleteImageTitle')"
                  @click="removeQueuedImage(queued.localId)"
                >
                  <AppIcon name="lucide:x" :size="14" />
                </button>
              </div>
            </article>
          </div>
        </section>

        <!-- Checklist Editor Section -->
        <section class="modal-section-card board-form-span-all">
          <h3 class="modal-section-title tabular">
            {{
              t("sectionChecklistHeading", {
                done: checklistDoneCount,
                total: draft.checklist.length,
              })
            }}
          </h3>

          <div class="checklist-add-row">
            <input
              v-model="newChecklistText"
              type="text"
              maxlength="240"
              :placeholder="t('checklistInputPlaceholder')"
              @keydown.enter.prevent="addChecklistItem"
            />
            <button type="button" class="button compact" @click="addChecklistItem">
              <AppIcon name="lucide:plus" :size="14" />
              <span>{{ t("addChecklistItemBtn") }}</span>
            </button>
          </div>

          <ul v-if="draft.checklist.length" class="checklist-items">
            <li v-for="item in draft.checklist" :key="item.id" class="checklist-item-row">
              <input v-model="item.done" type="checkbox" />
              <input
                v-model="item.text"
                type="text"
                class="checklist-item-text"
                :class="{ 'is-done': item.done }"
              />
              <button
                type="button"
                class="button icon-only compact ghost"
                :title="t('removeChecklistItemAria')"
                :aria-label="t('removeChecklistItemAria')"
                @click="removeChecklistItem(item.id)"
              >
                <AppIcon name="lucide:x" :size="14" />
              </button>
            </li>
          </ul>
        </section>

        <!-- Dependencies Section (Available on Saved Tasks) -->
        <section v-if="task" class="modal-section-card board-form-span-all">
          <h3 class="modal-section-title">{{ t("sectionDependenciesHeading") }}</h3>
          <div v-if="linkableTasks.length" class="dep-add-row">
            <select v-model="depKind" class="dep-kind-select">
              <option value="depends_on">{{ t("edgeDependsOn") }}</option>
              <option value="relates_to">{{ t("edgeRelatesTo") }}</option>
            </select>
            <select v-model="depTargetTaskId" class="dep-target-select">
              <option value="">{{ t("depTargetPlaceholder") }}</option>
              <option v-for="candidate in linkableTasks" :key="candidate.taskId" :value="candidate.taskId">
                {{ candidate.title }}
              </option>
            </select>
            <button
              type="button"
              class="button compact"
              :disabled="!depTargetTaskId"
              @click="handleAddDependency"
            >
              <AppIcon name="lucide:git-branch-plus" :size="14" />
              <span>{{ t("addDependencyBtn") }}</span>
            </button>
          </div>

          <ul v-if="relatedEdges.length" class="dep-list">
            <li v-for="entry in relatedEdges" :key="entry.edge.edgeId" class="dep-list-item">
              <EnumTag
                :dictionaries="dictionaries"
                dictionary="board.edgeKind"
                :value="entry.edge.kind"
                :unavailable-label="t('enumUnavailable')"
              />
              <span class="dep-direction">
                {{ entry.outgoing ? t("depOutgoingPrefix") : t("depIncomingPrefix") }}
              </span>
              <strong class="dep-peer-title">{{ entry.peerTitle }}</strong>
              <button
                type="button"
                class="table-row-action danger dep-remove-btn"
                @click="emit('deleteEdge', entry.edge.edgeId)"
              >
                {{ t("deleteAction") }}
              </button>
            </li>
          </ul>
          <p v-else class="field-hint">{{ t("noDependenciesHint") }}</p>
        </section>

        <!-- Tags & Linked Context -->
        <label class="field board-form-span-all">
          <span class="field-label">{{ t("fieldTaskTags") }}</span>
          <input
            v-model="draft.tagsText"
            type="text"
            maxlength="240"
            :placeholder="t('fieldTaskTagsPlaceholder')"
          />
        </label>

        <label class="field">
          <span class="field-label">{{ t("fieldLinkedPath") }}</span>
          <input
            v-model="draft.linkedPath"
            type="text"
            class="mono"
            maxlength="512"
            :placeholder="t('fieldLinkedPathPlaceholder')"
          />
        </label>

        <label class="field">
          <span class="field-label">{{ t("fieldLinkedUrl") }}</span>
          <input
            v-model="draft.linkedUrl"
            type="url"
            maxlength="1024"
            :placeholder="t('fieldLinkedUrlPlaceholder')"
          />
        </label>
      </div>

      <template v-if="task" #footer-actions>
        <button
          type="button"
          class="button danger-soft"
          :disabled="busy"
          @click="emit('delete', task)"
        >
          <AppIcon name="lucide:trash-2" :size="14" />
          <span>{{ t("deleteAction") }}</span>
        </button>
      </template>
    </FormModal>

    <!-- Full-Size Image Lightbox Dialog -->
    <dialog
      ref="lightboxDialogRef"
      class="lightbox-dialog"
      :aria-label="t('lightboxDialogAria')"
      @cancel.prevent="closeLightbox"
      @click.self="closeLightbox"
    >
      <div v-if="lightboxImage" class="lightbox-frame">
        <header class="lightbox-header">
          <div class="lightbox-meta">
            <strong>{{ lightboxImage.fileName }}</strong>
            <span class="tabular">{{ formatBytes(lightboxImage.sizeBytes) }}</span>
          </div>
          <button
            type="button"
            class="button icon-only compact"
            :title="t('closeAction')"
            :aria-label="t('closeAction')"
            @click="closeLightbox"
          >
            <AppIcon name="lucide:x" :size="14" />
          </button>
        </header>
        <div class="lightbox-stage">
          <img :src="lightboxImage.url" :alt="lightboxImage.fileName" />
        </div>
      </div>
    </dialog>
  </div>
</template>

<style scoped>
.task-modal-dual-select {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
}

.readonly-time-box {
  display: flex;
  align-items: center;
  min-height: 32px;
  padding: 0 10px;
  font-size: 13px;
  color: var(--text-muted);
  background-color: var(--surface);
  border: 1px solid var(--border);
  border-radius: 4px;
}

.sr-only-file {
  position: absolute;
  width: 1px;
  height: 1px;
  overflow: hidden;
  clip: rect(0 0 0 0);
  white-space: nowrap;
}

.image-dropzone {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 12px 14px;
  color: var(--text-muted);
  background-color: var(--surface);
  border: 1px dashed var(--border-strong);
  border-radius: 6px;
  cursor: pointer;
  transition:
    border-color var(--motion-fast) var(--motion-ease-standard),
    background-color var(--motion-fast) var(--motion-ease-standard);
}

.image-dropzone:hover,
.image-dropzone.is-dragover {
  color: var(--accent-text);
  background-color: var(--accent-subtle);
  border-color: var(--accent);
}

.image-dropzone:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}

.image-dropzone-copy {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.image-dropzone-copy strong {
  font-size: 13px;
  font-weight: 500;
  color: var(--text);
}

.image-dropzone-copy span {
  font-size: 12px;
  color: var(--text-muted);
}

.image-gallery-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(156px, 1fr));
  gap: 10px;
}

.image-thumb-card {
  display: flex;
  flex-direction: column;
  overflow: hidden;
  background-color: var(--surface);
  border: 1px solid var(--border);
  border-radius: 6px;
}

.image-thumb-preview {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 100%;
  height: 98px;
  padding: 0;
  overflow: hidden;
  background-color: var(--surface-subtle);
  border: 0;
  cursor: zoom-in;
}

.image-thumb-preview img {
  width: 100%;
  height: 100%;
  object-fit: cover;
  display: block;
}

.image-thumb-placeholder {
  color: var(--text-muted);
}

.image-thumb-footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  padding: 6px 8px;
  border-top: 1px solid var(--border);
}

.image-thumb-meta {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.image-thumb-meta strong {
  font-size: 12px;
  font-weight: 500;
  color: var(--text-strong);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.image-thumb-meta span {
  font-size: 11px;
  color: var(--text-muted);
}

.checklist-add-row,
.dep-add-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.checklist-add-row input {
  flex: 1 1 auto;
  min-height: 32px;
  padding: 0 10px;
  font-size: 13px;
  background-color: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}

.checklist-items,
.dep-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
  margin: 0;
  padding: 0;
  list-style: none;
}

.checklist-item-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.checklist-item-text {
  flex: 1 1 auto;
  min-height: 30px;
  padding: 0 8px;
  font-size: 13px;
  background-color: var(--surface);
  border: 1px solid var(--border);
  border-radius: 4px;
}

.checklist-item-text.is-done {
  color: var(--text-muted);
  text-decoration: line-through;
}

.dep-kind-select {
  width: 136px;
  flex: none;
  min-height: 32px;
  padding: 0 8px;
  font-size: 13px;
  background-color: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}

.dep-target-select {
  flex: 1 1 auto;
  min-width: 0;
  min-height: 32px;
  padding: 0 8px;
  font-size: 13px;
  background-color: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}

.dep-list-item {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 6px 10px;
  background-color: var(--surface);
  border: 1px solid var(--border);
  border-radius: 4px;
}

.dep-direction {
  font-size: 12px;
  color: var(--text-muted);
  white-space: nowrap;
}

.dep-peer-title {
  flex: 1 1 auto;
  min-width: 0;
  font-size: 13px;
  font-weight: 500;
  color: var(--text-strong);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.dep-remove-btn {
  margin-left: auto;
}

.lightbox-dialog {
  max-width: min(92vw, 1080px);
  max-height: 90vh;
  padding: 0;
  color: var(--text);
  background-color: var(--surface-elevated);
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
}

.lightbox-dialog::backdrop {
  background-color: var(--backdrop);
}

.lightbox-frame {
  display: flex;
  flex-direction: column;
  max-height: 88vh;
}

.lightbox-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 10px 14px;
  background-color: var(--surface-muted);
  border-bottom: 1px solid var(--border);
}

.lightbox-meta {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.lightbox-meta strong {
  font-size: 14px;
  color: var(--text-strong);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.lightbox-meta span {
  font-size: 12px;
  color: var(--text-muted);
}

.lightbox-stage {
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 16px;
  overflow: auto;
  background-color: var(--canvas);
}

.lightbox-stage img {
  max-width: 100%;
  max-height: 74vh;
  object-fit: contain;
  border-radius: 4px;
}
</style>
