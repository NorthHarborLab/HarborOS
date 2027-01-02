<script setup lang="ts">
import {
  AppIcon,
  AppSidebarLayout,
  MistyBerryBackendError,
  SearchBox,
  createAppClient,
  useAppFeedback,
  useAppLoading,
  useMistyBerryDesktop,
  useWindowIntent,
  type AppNavItem,
} from "@mistyberry/desktop-sdk";
import { computed, nextTick, onBeforeUnmount, ref, watch } from "vue";
import { createBoardApi } from "./api";
import {
  applyTaskReorder,
  clampZoom,
  filterTasks,
  groupTasksBySection,
  isMcpProvenance,
  parseBoardIntent,
  resolveTaskSection,
  type CanvasViewport,
  type DragDropOutcome,
} from "./boardDomain";
import BoardListView from "./components/BoardListView.vue";
import BoardWidgetView from "./components/BoardWidgetView.vue";
import NoteFormModal from "./components/NoteFormModal.vue";
import SectionFormModal from "./components/SectionFormModal.vue";
import TaskFormModal, { type QueuedImageDraft } from "./components/TaskFormModal.vue";
import WhiteboardCanvas from "./components/WhiteboardCanvas.vue";
import WorkspaceFormModal from "./components/WorkspaceFormModal.vue";
import { createBoardEnumDictionaries, getTaskStatusLabel, t } from "./i18n";
import { createImageBlobCache } from "./imageBlobCache";
import type {
  BoardEdge,
  BoardLaunchIntent,
  BoardSection,
  BoardTask,
  BoardViewMode,
  BoardWorkspace,
  CreateSectionInput,
  CreateTaskInput,
  CreateWorkspaceInput,
  EdgeKind,
  StickyNote,
  TaskPriority,
  TaskStatus,
  UpdateNoteInput,
  UpdateSectionInput,
  UpdateTaskInput,
  UpdateWorkspaceInput,
  WidgetSummary,
} from "./types";

const boardIconUrl = `${import.meta.env.BASE_URL}icon.svg`;
const appClient = createAppClient();
const feedback = useAppFeedback(appClient);
const loading = useAppLoading({ delayMs: 100 });
const enumDictionaries = createBoardEnumDictionaries();
const api = createBoardApi(appClient.appBackend);
const imageCache = createImageBlobCache((imageId, signal) =>
  api.fetchImageBytes(imageId, signal),
);

const workspaces = ref<BoardWorkspace[]>([]);
const activeWorkspaceId = ref("");
const sections = ref<BoardSection[]>([]);
const tasks = ref<BoardTask[]>([]);
const notes = ref<StickyNote[]>([]);
const edges = ref<BoardEdge[]>([]);

const sidebarCollapsed = ref(false);
const showArchivedWorkspaces = ref(false);
const viewMode = ref<BoardViewMode>("whiteboard");
const searchQuery = ref("");
const statusFilter = ref<TaskStatus | "all">("all");
const priorityFilter = ref<TaskPriority | "all">("all");
const overdueOnly = ref(false);

const viewport = ref<CanvasViewport>({ panX: 24, panY: 16, zoom: 1 });
const canvasRef = ref<InstanceType<typeof WhiteboardCanvas>>();
const focusedTaskId = ref<string | null>(null);
let focusHighlightTimer: number | undefined;

const linkMode = ref(false);
const linkKind = ref<EdgeKind>("depends_on");
const linkSourceTaskId = ref<string | null>(null);

// Modals
const modalBusy = ref(false);
const uploadingImage = ref(false);
const workspaceModalOpen = ref(false);
const editingWorkspace = ref<BoardWorkspace | null>(null);

const sectionModalOpen = ref(false);
const editingSection = ref<BoardSection | null>(null);

const taskModalOpen = ref(false);
const editingTaskId = ref<string | null>(null);
const defaultCreateSectionId = ref<string | null>(null);

const noteModalOpen = ref(false);
const editingNote = ref<StickyNote | null>(null);

// Widget state
const widgetSummary = ref<WidgetSummary | null>(null);
const widgetState = ref<"loading" | "ready" | "error">("loading");
const widgetBusy = ref(false);
let widgetTimer: number | undefined;

// Live clock for overdue chips & SSE controller
const nowMs = ref(Date.now());
let clockTimer: number | undefined;
let sseAbortController: AbortController | null = null;
let sseReconnectTimer: number | undefined;
let pendingLaunchIntent: BoardLaunchIntent | null = null;
let disposed = false;

const activeWorkspace = computed<BoardWorkspace | null>(
  () => workspaces.value.find((w) => w.workspaceId === activeWorkspaceId.value) ?? null,
);

const editingTask = computed<BoardTask | null>(() =>
  editingTaskId.value
    ? (tasks.value.find((item) => item.taskId === editingTaskId.value) ?? null)
    : null,
);

const navItems = computed<readonly AppNavItem[]>(() =>
  workspaces.value
    .filter((ws) => showArchivedWorkspaces.value || ws.status === "active" || ws.workspaceId === activeWorkspaceId.value)
    .map((ws) => ({
      id: ws.workspaceId,
      label: ws.name,
      icon: ws.isDefault ? "lucide:inbox" : ws.status === "archived" ? "lucide:archive" : "lucide:kanban",
      badge: ws.activeTaskCount > 0 ? ws.activeTaskCount : ws.isDefault ? t("inboxBadge") : undefined,
      group: ws.isDefault
        ? t("groupInbox")
        : ws.status === "archived"
          ? t("groupArchived")
          : t("groupWorkspaces"),
      title: ws.description ? `${ws.name} — ${ws.description}` : ws.name,
    })),
);

const hasArchivedWorkspaces = computed(() =>
  workspaces.value.some((ws) => ws.status === "archived"),
);

const filteredTasks = computed(() =>
  filterTasks(tasks.value, {
    query: searchQuery.value,
    status: statusFilter.value,
    priority: priorityFilter.value,
    overdueOnly: overdueOnly.value,
    nowMs: nowMs.value,
  }),
);

const zoomPercentText = computed(() => `${Math.round(viewport.value.zoom * 100)}%`);

const { client, isWidget, isReady } = useMistyBerryDesktop({
  client: appClient,
  destroyOnDispose: true,
  onReady: async () => {
    clockTimer = window.setInterval(() => {
      nowMs.value = Date.now();
    }, 30_000);

    if (isWidget.value) {
      await refreshWidget();
      return;
    }
    await initializeBoard();
  },
});

// Watch mode switches (e.g., standalone preview toolbar toggling Widget <-> Window)
watch(isWidget, (widgetMode) => {
  if (!isReady.value || disposed) return;
  if (widgetMode) {
    stopSseStream();
    void refreshWidget();
  } else {
    window.clearTimeout(widgetTimer);
    if (!workspaces.value.length) {
      void initializeBoard();
    } else if (activeWorkspaceId.value) {
      startSseStream(activeWorkspaceId.value);
    }
  }
});

useWindowIntent<BoardLaunchIntent>(client, {
  parse: (params) => parseBoardIntent(params),
  onIntent: (intent) => {
    void applyLaunchIntent(intent);
  },
  onEnvelope: (envelope) => {
    const parsed = parseBoardIntent(envelope);
    if (parsed) {
      void applyLaunchIntent(parsed);
    }
  },
});

const stopCommandSub = client.commands.onExecute(({ id }) => {
  if (disposed || isWidget.value) return;
  if (id === "new-task") {
    openCreateTaskModal(null);
  } else if (id === "new-workspace") {
    openCreateWorkspaceModal();
  }
});

onBeforeUnmount(() => {
  disposed = true;
  stopCommandSub();
  stopSseStream();
  window.clearInterval(clockTimer);
  window.clearTimeout(widgetTimer);
  window.clearTimeout(focusHighlightTimer);
  imageCache.dispose();
});

async function initializeBoard() {
  await loading.withLoading(async () => {
    try {
      const res = await api.listWorkspaces();
      workspaces.value = res.items;
      const targetWsId =
        pendingLaunchIntent?.workspaceId &&
        res.items.some((w) => w.workspaceId === pendingLaunchIntent?.workspaceId)
          ? pendingLaunchIntent.workspaceId
          : res.defaultWorkspaceId || res.items[0]?.workspaceId || "";
      if (targetWsId) {
        await selectWorkspace(targetWsId, { fitAfterLoad: !pendingLaunchIntent });
      }
      if (pendingLaunchIntent) {
        const queued = pendingLaunchIntent;
        pendingLaunchIntent = null;
        await applyLaunchIntent(queued);
      }
    } catch (err) {
      await feedback.notifyError(err, t("loadBoardFailed"));
    }
  }, t("loadingBoard"));
}

function normalizeTasksAgainstSections(
  rawTasks: readonly BoardTask[],
  rawSections: readonly BoardSection[],
): BoardTask[] {
  if (!rawSections.length) return [...rawTasks];
  const grouped = groupTasksBySection(rawTasks, rawSections);
  const orderedSections = [...rawSections].sort((a, b) => a.sortOrder - b.sortOrder);
  const normalized: BoardTask[] = [];
  for (const sec of orderedSections) {
    const bucket = grouped.get(sec.sectionId) ?? [];
    bucket.forEach((task, idx) => {
      normalized.push({
        ...task,
        sectionId: sec.sectionId,
        sortOrder: idx,
      });
    });
  }
  return normalized;
}

function applySnapshotData(snapshot: Awaited<ReturnType<typeof api.getWorkspaceSnapshot>>) {
  sections.value = snapshot.sections;
  tasks.value = normalizeTasksAgainstSections(snapshot.tasks, snapshot.sections);
  notes.value = snapshot.notes;
  edges.value = snapshot.edges;

  const activeCount = snapshot.tasks.filter(
    (item) => item.status !== "done" && item.status !== "cancelled",
  ).length;
  const updatedWs: BoardWorkspace = {
    ...snapshot.workspace,
    activeTaskCount: activeCount,
  };
  const idx = workspaces.value.findIndex((w) => w.workspaceId === updatedWs.workspaceId);
  if (idx >= 0) {
    workspaces.value.splice(idx, 1, updatedWs);
  } else {
    workspaces.value.push(updatedWs);
  }

  // Prune Blob ObjectURLs no longer referenced in active workspace
  const keepIds = new Set<string>();
  for (const task of snapshot.tasks) {
    for (const img of task.images) {
      keepIds.add(img.imageId);
    }
  }
  imageCache.prune(keepIds);
}

async function selectWorkspace(
  workspaceId: string,
  options?: { fitAfterLoad?: boolean; silent?: boolean },
) {
  if (!workspaceId) return;
  const switched = activeWorkspaceId.value !== workspaceId;
  activeWorkspaceId.value = workspaceId;
  linkMode.value = false;
  linkSourceTaskId.value = null;

  const runner = async () => {
    const snapshot = await api.getWorkspaceSnapshot(workspaceId);
    applySnapshotData(snapshot);
    if (switched) {
      startSseStream(workspaceId);
    }
    if (options?.fitAfterLoad) {
      await nextTick();
      canvasRef.value?.fitToContent();
    }
  };

  try {
    if (options?.silent) {
      await runner();
    } else {
      await loading.withLoading(runner, t("loadingBoard"));
    }
  } catch (err) {
    await feedback.notifyError(err, t("loadBoardFailed"));
  }
}

function stopSseStream() {
  window.clearTimeout(sseReconnectTimer);
  if (sseAbortController) {
    sseAbortController.abort();
    sseAbortController = null;
  }
}

function startSseStream(workspaceId: string) {
  stopSseStream();
  if (disposed || isWidget.value || !workspaceId) return;

  const controller = new AbortController();
  sseAbortController = controller;

  void (async () => {
    try {
      for await (const frame of api.streamWorkspaceEvents(workspaceId, controller.signal)) {
        if (disposed || controller.signal.aborted) return;
        if (frame.event === "board-updated" || frame.event === "message") {
          const wsList = await api.listWorkspaces();
          if (!controller.signal.aborted) {
            workspaces.value = wsList.items;
            if (activeWorkspaceId.value === workspaceId) {
              const snapshot = await api.getWorkspaceSnapshot(workspaceId);
              applySnapshotData(snapshot);
            }
          }
        }
      }
    } catch (err) {
      const status =
        err instanceof MistyBerryBackendError
          ? err.status
          : err && typeof err === "object" && "status" in err && typeof err.status === "number"
            ? err.status
            : 0;
      if (status === 400 || status === 403 || status === 404) {
        return;
      }
      // Graceful reconnect on transient stream closure unless aborted
    }
    if (!disposed && !controller.signal.aborted && activeWorkspaceId.value === workspaceId) {
      sseReconnectTimer = window.setTimeout(() => {
        if (!disposed && activeWorkspaceId.value === workspaceId) {
          startSseStream(workspaceId);
        }
      }, 4_000);
    }
  })();
}

async function applyLaunchIntent(intent: BoardLaunchIntent) {
  if (!isReady.value || isWidget.value || !workspaces.value.length) {
    pendingLaunchIntent = intent;
    return;
  }

  if (intent.kind === "open-workspace") {
    if (intent.workspaceId !== activeWorkspaceId.value) {
      await selectWorkspace(intent.workspaceId, { fitAfterLoad: true });
    }
    return;
  }

  if (intent.kind === "focus-task") {
    if (intent.workspaceId && intent.workspaceId !== activeWorkspaceId.value) {
      await selectWorkspace(intent.workspaceId, { fitAfterLoad: false });
    }
    let found = tasks.value.find((item) => item.taskId === intent.taskId);
    if (!found && !intent.workspaceId) {
      for (const ws of workspaces.value) {
        if (ws.workspaceId === activeWorkspaceId.value) continue;
        const snap = await api.getWorkspaceSnapshot(ws.workspaceId);
        const match = snap.tasks.find((item) => item.taskId === intent.taskId);
        if (match) {
          activeWorkspaceId.value = ws.workspaceId;
          applySnapshotData(snap);
          startSseStream(ws.workspaceId);
          found = match;
          break;
        }
      }
    }
    if (found) {
      highlightAndPanToTask(found);
    }
  }
}

function highlightAndPanToTask(task: BoardTask) {
  viewMode.value = "whiteboard";
  searchQuery.value = "";
  statusFilter.value = "all";
  priorityFilter.value = "all";
  overdueOnly.value = false;
  focusedTaskId.value = task.taskId;
  window.clearTimeout(focusHighlightTimer);
  focusHighlightTimer = window.setTimeout(() => {
    if (focusedTaskId.value === task.taskId) {
      focusedTaskId.value = null;
    }
  }, 4_500);
  void nextTick(() => {
    canvasRef.value?.focusOnTask(task);
  });
}

// Widget operations
async function refreshWidget() {
  if (disposed || widgetBusy.value) return;
  window.clearTimeout(widgetTimer);
  widgetBusy.value = true;
  try {
    widgetSummary.value = await api.getWidgetSummary();
    widgetState.value = "ready";
    if (!disposed && isWidget.value) {
      widgetTimer = window.setTimeout(() => void refreshWidget(), 25_000);
    }
  } catch {
    widgetState.value = "error";
    if (!disposed && isWidget.value) {
      widgetTimer = window.setTimeout(() => void refreshWidget(), 10_000);
    }
  } finally {
    widgetBusy.value = false;
  }
}

async function handleWidgetFocusTask(task: BoardTask) {
  const payload = {
    workspaceId: task.workspaceId,
    taskId: task.taskId,
  };
  try {
    await client.intents.send({
      appId: "mistyberry-board",
      intent: "focus-task",
      payload,
    });
  } catch {
    // Fallback to widget host openApp portal when widget sandbox restricts intents.send
    await client.widgets.openApp({
      intent: "focus-task",
      ...payload,
    });
  }
}

//Revision-conflict recovery helper
async function handleMutationError(err: unknown) {
  if (err instanceof MistyBerryBackendError && err.status === 409) {
    if (activeWorkspaceId.value) {
      await selectWorkspace(activeWorkspaceId.value, { silent: true });
    }
    await feedback.tip.warning(t("tipRevisionReloaded"));
    return;
  }
  await feedback.notifyError(err, t("saveBoardFailed"));
}

// Zoom toolbar actions
function adjustZoom(delta: number) {
  const size = canvasRef.value?.getContainerSize() ?? { width: 960, height: 600 };
  const nextZoom = clampZoom(viewport.value.zoom + delta);
  const worldCenterX = (size.width / 2 - viewport.value.panX) / viewport.value.zoom;
  const worldCenterY = (size.height / 2 - viewport.value.panY) / viewport.value.zoom;
  viewport.value = {
    zoom: nextZoom,
    panX: Math.round(size.width / 2 - worldCenterX * nextZoom),
    panY: Math.round(size.height / 2 - worldCenterY * nextZoom),
  };
}

function resetZoom100() {
  const size = canvasRef.value?.getContainerSize() ?? { width: 960, height: 600 };
  const worldCenterX = (size.width / 2 - viewport.value.panX) / viewport.value.zoom;
  const worldCenterY = (size.height / 2 - viewport.value.panY) / viewport.value.zoom;
  viewport.value = {
    zoom: 1,
    panX: Math.round(size.width / 2 - worldCenterX),
    panY: Math.round(size.height / 2 - worldCenterY),
  };
}

// Workspace CRUD
function openCreateWorkspaceModal() {
  editingWorkspace.value = null;
  workspaceModalOpen.value = true;
}

function openEditWorkspaceModal() {
  if (!activeWorkspace.value) return;
  editingWorkspace.value = activeWorkspace.value;
  workspaceModalOpen.value = true;
}

async function handleCreateWorkspace(input: CreateWorkspaceInput) {
  modalBusy.value = true;
  try {
    const snap = await api.createWorkspace(input);
    const res = await api.listWorkspaces();
    workspaces.value = res.items;
    activeWorkspaceId.value = snap.workspace.workspaceId;
    applySnapshotData(snap);
    startSseStream(snap.workspace.workspaceId);
    workspaceModalOpen.value = false;
    await nextTick();
    canvasRef.value?.fitToContent();
    await feedback.tip.success(t("tipWorkspaceCreated", { name: snap.workspace.name }));
  } catch (err) {
    await handleMutationError(err);
  } finally {
    modalBusy.value = false;
  }
}

async function handleUpdateWorkspace(workspaceId: string, input: UpdateWorkspaceInput) {
  modalBusy.value = true;
  try {
    const updated = await api.updateWorkspace(workspaceId, input);
    const idx = workspaces.value.findIndex((w) => w.workspaceId === workspaceId);
    if (idx >= 0) {
      workspaces.value.splice(idx, 1, {
        ...updated,
        activeTaskCount: workspaces.value[idx]!.activeTaskCount,
      });
    }
    workspaceModalOpen.value = false;
    await feedback.tip.success(t("tipWorkspaceSaved"));
  } catch (err) {
    await handleMutationError(err);
  } finally {
    modalBusy.value = false;
  }
}

async function handleDeleteWorkspace(ws: BoardWorkspace) {
  const decision = await feedback.message.confirm({
    type: "warning",
    title: t("confirmDeleteWorkspaceTitle"),
    content: t("confirmDeleteWorkspaceBody", { name: ws.name }),
    buttons: [
      { id: "cancel", label: t("cancelAction"), variant: "secondary" },
      { id: "delete", label: t("deleteAction"), variant: "danger" },
    ],
  });
  if (decision.buttonId !== "delete") return;

  modalBusy.value = true;
  try {
    await api.deleteWorkspace(ws.workspaceId);
    workspaceModalOpen.value = false;
    const res = await api.listWorkspaces();
    workspaces.value = res.items;
    const nextWsId = res.defaultWorkspaceId || res.items[0]?.workspaceId || "";
    if (nextWsId) {
      await selectWorkspace(nextWsId, { fitAfterLoad: true });
    }
    await feedback.tip.success(t("tipWorkspaceDeleted"));
  } catch (err) {
    await handleMutationError(err);
  } finally {
    modalBusy.value = false;
  }
}

// Swimlane / Section CRUD
function openCreateSectionModal() {
  editingSection.value = null;
  sectionModalOpen.value = true;
}

function openEditSectionModal(section: BoardSection) {
  editingSection.value = section;
  sectionModalOpen.value = true;
}

async function handleCreateSection(input: CreateSectionInput) {
  if (!activeWorkspaceId.value) return;
  modalBusy.value = true;
  try {
    const created = await api.createSection(activeWorkspaceId.value, input);
    sections.value = [...sections.value, created];
    sectionModalOpen.value = false;
    await feedback.tip.success(t("tipSectionSaved"));
  } catch (err) {
    await handleMutationError(err);
  } finally {
    modalBusy.value = false;
  }
}

async function handleUpdateSection(sectionId: string, input: UpdateSectionInput) {
  modalBusy.value = true;
  try {
    const updated = await api.updateSection(sectionId, input);
    sections.value = sections.value.map((s) =>
      s.sectionId === sectionId ? updated : s,
    );
    sectionModalOpen.value = false;
    await feedback.tip.success(t("tipSectionSaved"));
  } catch (err) {
    await handleMutationError(err);
  } finally {
    modalBusy.value = false;
  }
}

async function handleMoveSection(sectionId: string, x: number, y: number) {
  sections.value = sections.value.map((s) =>
    s.sectionId === sectionId ? { ...s, x, y } : s,
  );
  try {
    const updated = await api.updateSection(sectionId, { x, y });
    sections.value = sections.value.map((s) =>
      s.sectionId === sectionId ? updated : s,
    );
  } catch (err) {
    await handleMutationError(err);
  }
}

async function handleResizeSection(sectionId: string, width: number, height: number) {
  sections.value = sections.value.map((s) =>
    s.sectionId === sectionId ? { ...s, width, height } : s,
  );
  try {
    const updated = await api.updateSection(sectionId, { width, height });
    sections.value = sections.value.map((s) =>
      s.sectionId === sectionId ? updated : s,
    );
  } catch (err) {
    await handleMutationError(err);
  }
}

async function handleDeleteSection(section: BoardSection) {
  if (sections.value.length <= 1) {
    await feedback.tip.warning(t("cannotDeleteLastSectionHint"));
    return;
  }

  const decision = await feedback.message.confirm({
    type: "warning",
    title: t("confirmDeleteSectionTitle"),
    content: t("confirmDeleteSectionBody", { name: section.name }),
    buttons: [
      { id: "cancel", label: t("cancelAction"), variant: "secondary" },
      { id: "delete", label: t("deleteAction"), variant: "danger" },
    ],
  });
  if (decision.buttonId !== "delete") return;

  modalBusy.value = true;
  try {
    await api.deleteSection(section.sectionId);
    sectionModalOpen.value = false;
    if (activeWorkspaceId.value) {
      await selectWorkspace(activeWorkspaceId.value, { silent: true });
    } else {
      const remaining = sections.value.filter((s) => s.sectionId !== section.sectionId);
      sections.value = remaining;
      tasks.value = normalizeTasksAgainstSections(tasks.value, remaining);
    }
    await feedback.tip.success(t("tipSectionDeleted"));
  } catch (err) {
    await handleMutationError(err);
  } finally {
    modalBusy.value = false;
  }
}

// Task CRUD, Drag-to-Status & Image Upload
function openCreateTaskModal(sectionId: string | null = null) {
  editingTaskId.value = null;
  defaultCreateSectionId.value = sectionId;
  taskModalOpen.value = true;
}

function openEditTaskModal(task: BoardTask) {
  editingTaskId.value = task.taskId;
  defaultCreateSectionId.value = null;
  taskModalOpen.value = true;
}

function mergeTaskMutation(result: {
  task: BoardTask;
  updatedSection: BoardSection | null;
  reorderedTasks?: BoardTask[] | null;
}) {
  if (result.updatedSection) {
    const hasSec = sections.value.some(
      (s) => s.sectionId === result.updatedSection!.sectionId,
    );
    sections.value = hasSec
      ? sections.value.map((s) =>
          s.sectionId === result.updatedSection!.sectionId ? result.updatedSection! : s,
        )
      : [...sections.value, result.updatedSection];
  }

  if (result.reorderedTasks && result.reorderedTasks.length > 0) {
    const reorderedById = new Map<string, BoardTask>();
    for (const item of result.reorderedTasks) {
      reorderedById.set(item.taskId, item);
    }
    reorderedById.set(result.task.taskId, result.task);

    const existingIds = new Set(tasks.value.map((t) => t.taskId));
    const mergedList = tasks.value.map((existing) => {
      const incoming = reorderedById.get(existing.taskId);
      if (!incoming) return existing;
      return {
        ...incoming,
        images: incoming.images.length > 0 ? incoming.images : existing.images,
      };
    });
    for (const incoming of reorderedById.values()) {
      if (!existingIds.has(incoming.taskId)) {
        mergedList.push(incoming);
      }
    }
    tasks.value = normalizeTasksAgainstSections(mergedList, sections.value);
  } else {
    const nextList = [...tasks.value];
    const idx = nextList.findIndex((item) => item.taskId === result.task.taskId);
    if (idx >= 0) {
      nextList.splice(idx, 1, result.task);
    } else {
      nextList.push(result.task);
    }
    const targetSec = resolveTaskSection(result.task, sections.value);
    tasks.value = targetSec
      ? applyTaskReorder(
          nextList,
          result.task.taskId,
          targetSec,
          result.task.sortOrder ?? Number.MAX_SAFE_INTEGER,
          sections.value,
          { nextStatus: result.task.status },
        )
      : nextList;
  }

  const activeCount = tasks.value.filter(
    (item) => item.status !== "done" && item.status !== "cancelled",
  ).length;
  workspaces.value = workspaces.value.map((w) =>
    w.workspaceId === activeWorkspaceId.value
      ? { ...w, activeTaskCount: activeCount }
      : w,
  );
}

async function handleCreateTask(
  input: CreateTaskInput,
  pendingImages: QueuedImageDraft[],
) {
  if (!activeWorkspaceId.value) return;
  modalBusy.value = true;
  try {
    const created = await api.createTask(activeWorkspaceId.value, input);
    let currentTask = created.task;
    for (const img of pendingImages) {
      const uploaded = await api.uploadTaskImage(
        currentTask.taskId,
        img.fileName,
        img.mimeType,
        img.bytes,
      );
      currentTask = {
        ...currentTask,
        revision: uploaded.taskRevision,
        images: [...currentTask.images, uploaded.image],
      };
      void imageCache.ensureLoaded(uploaded.image);
    }
    mergeTaskMutation({ task: currentTask, updatedSection: created.updatedSection });
    taskModalOpen.value = false;
    await feedback.tip.success(t("tipTaskCreated"));
  } catch (err) {
    await handleMutationError(err);
  } finally {
    modalBusy.value = false;
  }
}

async function handleUpdateTask(taskId: string, input: UpdateTaskInput) {
  modalBusy.value = true;
  try {
    const updated = await api.updateTask(taskId, input);
    mergeTaskMutation(updated);
    taskModalOpen.value = false;
    await feedback.tip.success(t("tipTaskSaved"));
  } catch (err) {
    await handleMutationError(err);
  } finally {
    modalBusy.value = false;
  }
}

async function handleDropTask(task: BoardTask, outcome: DragDropOutcome) {
  let fullTargetIndex = outcome.targetIndex;
  if (filteredTasks.value.length !== tasks.value.length) {
    const visiblePeers = (
      groupTasksBySection(filteredTasks.value, sections.value).get(outcome.nextSectionId) ?? []
    ).filter((item) => item.taskId !== task.taskId);
    const allPeers = (
      groupTasksBySection(tasks.value, sections.value).get(outcome.nextSectionId) ?? []
    ).filter((item) => item.taskId !== task.taskId);
    if (outcome.targetIndex < visiblePeers.length) {
      const anchorId = visiblePeers[outcome.targetIndex]!.taskId;
      const anchorFullIdx = allPeers.findIndex((item) => item.taskId === anchorId);
      fullTargetIndex = anchorFullIdx >= 0 ? anchorFullIdx : allPeers.length;
    } else {
      fullTargetIndex = allPeers.length;
    }
  }

  // Immediate zero-flicker optimistic reorder into (targetSection.sectionId, targetIndex)
  tasks.value = applyTaskReorder(
    tasks.value,
    task.taskId,
    outcome.targetSection,
    fullTargetIndex,
    sections.value,
    { nextStatus: outcome.nextStatus },
  );

  if (
    outcome.snappedBack &&
    task.sectionId === outcome.nextSectionId &&
    (task.sortOrder ?? outcome.originIndex) === fullTargetIndex &&
    !outcome.statusWillChange
  ) {
    return;
  }

  try {
    const updated = await api.updateTask(task.taskId, {
      ...outcome.putPayload,
      targetIndex: fullTargetIndex,
      sortOrder: fullTargetIndex,
    });
    mergeTaskMutation(updated);
    if (outcome.statusWillChange && outcome.hitSection) {
      await feedback.tip.success(
        t("statusAutoTransitionTip", {
          section: outcome.hitSection.name,
          status: getTaskStatusLabel(updated.task.status),
        }),
      );
    }
  } catch (err) {
    await handleMutationError(err);
  }
}

async function handleQuickToggleDone(task: BoardTask) {
  const nextStatus: TaskStatus = task.status === "done" ? "todo" : "done";
  await handleChangeTaskStatus(task, nextStatus);
}

async function handleChangeTaskStatus(task: BoardTask, nextStatus: TaskStatus) {
  try {
    const updated = await api.updateTask(task.taskId, {
      expectedRevision: task.revision,
      status: nextStatus,
    });
    mergeTaskMutation(updated);
  } catch (err) {
    await handleMutationError(err);
  }
}

async function handleDeleteTask(task: BoardTask) {
  const decision = await feedback.message.confirm({
    type: "warning",
    title: t("confirmDeleteTaskTitle"),
    content: t("confirmDeleteTaskBody", { title: task.title }),
    buttons: [
      { id: "cancel", label: t("cancelAction"), variant: "secondary" },
      { id: "delete", label: t("deleteAction"), variant: "danger" },
    ],
  });
  if (decision.buttonId !== "delete") return;

  modalBusy.value = true;
  try {
    await api.deleteTask(task.taskId);
    for (const img of task.images) {
      imageCache.evict(img.imageId);
    }
    tasks.value = tasks.value.filter((item) => item.taskId !== task.taskId);
    edges.value = edges.value.filter(
      (e) => e.fromTaskId !== task.taskId && e.toTaskId !== task.taskId,
    );
    taskModalOpen.value = false;
    const activeCount = tasks.value.filter(
      (item) => item.status !== "done" && item.status !== "cancelled",
    ).length;
    workspaces.value = workspaces.value.map((w) =>
      w.workspaceId === activeWorkspaceId.value
        ? { ...w, activeTaskCount: activeCount }
        : w,
    );
    await feedback.tip.success(t("tipTaskDeleted"));
  } catch (err) {
    await handleMutationError(err);
  } finally {
    modalBusy.value = false;
  }
}

async function handleUploadImage(
  taskId: string,
  fileName: string,
  mimeType: string,
  bytes: Uint8Array,
) {
  uploadingImage.value = true;
  try {
    const res = await api.uploadTaskImage(taskId, fileName, mimeType, bytes);
    tasks.value = tasks.value.map((item) =>
      item.taskId === taskId
        ? {
            ...item,
            revision: res.taskRevision,
            images: [...item.images, res.image],
          }
        : item,
    );
    await imageCache.ensureLoaded(res.image);
    await feedback.tip.success(t("tipImageUploaded", { name: fileName }));
  } catch (err) {
    await handleMutationError(err);
  } finally {
    uploadingImage.value = false;
  }
}

async function handleDeleteImage(taskId: string, imageId: string) {
  try {
    const res = await api.deleteTaskImage(taskId, imageId);
    imageCache.evict(imageId);
    tasks.value = tasks.value.map((item) =>
      item.taskId === taskId
        ? {
            ...item,
            revision: res.taskRevision,
            images: item.images.filter((img) => img.imageId !== imageId),
          }
        : item,
    );
    await feedback.tip.success(t("tipImageDeleted"));
  } catch (err) {
    await handleMutationError(err);
  }
}

// Sticky Notes CRUD
async function handleAddStickyNote() {
  if (!activeWorkspaceId.value) return;
  const size = canvasRef.value?.getContainerSize() ?? { width: 960, height: 600 };
  const centerX = Math.round((size.width / 2 - viewport.value.panX) / viewport.value.zoom - 120);
  const centerY = Math.round((size.height / 2 - viewport.value.panY) / viewport.value.zoom - 70);
  try {
    const created = await api.createNote(activeWorkspaceId.value, {
      text: t("noteDefaultText"),
      color: "warning",
      x: centerX,
      y: centerY,
      width: 248,
      height: 136,
    });
    notes.value = [...notes.value, created];
    editingNote.value = created;
    noteModalOpen.value = true;
    await feedback.tip.success(t("tipNoteCreated"));
  } catch (err) {
    await handleMutationError(err);
  }
}

function openEditNoteModal(note: StickyNote) {
  editingNote.value = note;
  noteModalOpen.value = true;
}

async function handleSaveNote(noteId: string, input: UpdateNoteInput) {
  modalBusy.value = true;
  try {
    const updated = await api.updateNote(noteId, input);
    notes.value = notes.value.map((n) => (n.noteId === noteId ? updated : n));
    noteModalOpen.value = false;
  } catch (err) {
    await handleMutationError(err);
  } finally {
    modalBusy.value = false;
  }
}

async function handleMoveNote(noteId: string, x: number, y: number) {
  const existing = notes.value.find((n) => n.noteId === noteId);
  notes.value = notes.value.map((n) => (n.noteId === noteId ? { ...n, x, y } : n));
  try {
    const updated = await api.updateNote(noteId, {
      expectedRevision: existing?.revision,
      x,
      y,
    });
    notes.value = notes.value.map((n) => (n.noteId === noteId ? updated : n));
  } catch (err) {
    await handleMutationError(err);
  }
}

async function handleDeleteNote(note: StickyNote) {
  try {
    await api.deleteNote(note.noteId);
    notes.value = notes.value.filter((n) => n.noteId !== note.noteId);
    noteModalOpen.value = false;
    await feedback.tip.success(t("tipNoteDeleted"));
  } catch (err) {
    await handleMutationError(err);
  }
}

// Edges / Dependencies CRUD
function toggleLinkMode() {
  linkMode.value = !linkMode.value;
  linkSourceTaskId.value = null;
}

function handleLinkPickTask(taskId: string) {
  if (!linkSourceTaskId.value) {
    linkSourceTaskId.value = taskId;
    return;
  }
  if (linkSourceTaskId.value === taskId) {
    linkSourceTaskId.value = null;
    return;
  }
  const fromId = linkSourceTaskId.value;
  linkSourceTaskId.value = null;
  linkMode.value = false;
  void handleCreateEdge(fromId, taskId, linkKind.value);
}

async function handleCreateEdge(fromTaskId: string, toTaskId: string, kind: EdgeKind) {
  if (!activeWorkspaceId.value) return;
  if (fromTaskId === toTaskId) {
    await feedback.tip.warning(t("errEdgeSelfLoop"));
    return;
  }
  try {
    const created = await api.createEdge(activeWorkspaceId.value, {
      fromTaskId,
      toTaskId,
      kind,
    });
    if (!edges.value.some((e) => e.edgeId === created.edgeId)) {
      edges.value = [...edges.value, created];
    }
    await feedback.tip.success(t("tipEdgeCreated"));
  } catch (err) {
    await handleMutationError(err);
  }
}

async function handleDeleteEdge(edgeId: string) {
  try {
    await api.deleteEdge(edgeId);
    edges.value = edges.value.filter((e) => e.edgeId !== edgeId);
    await feedback.tip.success(t("tipEdgeDeleted"));
  } catch (err) {
    await handleMutationError(err);
  }
}
</script>

<template>
  <!-- Desktop Widget Mode -->
  <BoardWidgetView
    v-if="isWidget"
    :summary="widgetSummary"
    :state="widgetState"
    :busy="widgetBusy"
    :now-ms="nowMs"
    @open-board="client.widgets.openApp()"
    @focus-task="handleWidgetFocusTask"
    @retry="refreshWidget"
  />

  <!-- Main Window Mode (AppSidebarLayout + 40-44px Context Toolbar) -->
  <AppSidebarLayout
    v-else
    :model-value="activeWorkspaceId"
    v-model:collapsed="sidebarCollapsed"
    :items="navItems"
    :aria-label="t('sidebarAriaLabel')"
    :loading="loading.visible.value"
    :loading-text="loading.text.value"
    :content-padding="false"
    :animated="false"
    :auto-collapse-width="880"
    persistence-key="mistyberry-board:sidebar"
    @select="(item) => selectWorkspace(item.id, { fitAfterLoad: true })"
  >
    <template #sidebar-header="{ collapsed }">
      <button
        type="button"
        class="button sidebar-new-ws-btn"
        :class="{ 'is-rail-collapsed': collapsed }"
        :title="t('newWorkspaceShort')"
        :aria-label="t('newWorkspaceShort')"
        @click="openCreateWorkspaceModal"
      >
        <AppIcon name="lucide:folder-plus" :size="16" />
        <span v-if="!collapsed">{{ t("newWorkspaceBtn") }}</span>
      </button>
    </template>

    <template v-if="hasArchivedWorkspaces" #sidebar-footer="{ collapsed }">
      <button
        v-if="!collapsed"
        type="button"
        class="button compact ghost sidebar-archive-toggle"
        :class="{ 'is-active': showArchivedWorkspaces }"
        @click="showArchivedWorkspaces = !showArchivedWorkspaces"
      >
        <AppIcon name="lucide:archive" :size="14" />
        <span>{{ t("showArchivedSwitch") }}</span>
      </button>
    </template>

    <template #toolbar>
      <div class="board-toolbar">
        <!-- Left: Workspace Context & Tags & Settings -->
        <div class="board-toolbar-left">
          <img
            :src="boardIconUrl"
            alt=""
            aria-hidden="true"
            width="18"
            height="18"
            class="toolbar-board-mark"
          />
          <strong
            v-if="activeWorkspace"
            class="toolbar-ws-name"
            :title="activeWorkspace.description || activeWorkspace.name"
          >
            {{ activeWorkspace.name }}
          </strong>
          <span
            v-if="activeWorkspace && isMcpProvenance(activeWorkspace)"
            class="board-chip mono toolbar-ws-mcp"
            data-tone="info"
          >
            MCP
          </span>
          <div v-if="activeWorkspace?.tags.length" class="toolbar-ws-tags">
            <span
              v-for="tag in activeWorkspace.tags.slice(0, 2)"
              :key="tag"
              class="board-chip"
            >
              #{{ tag }}
            </span>
          </div>
          <button
            v-if="activeWorkspace"
            type="button"
            class="button icon-only compact ghost"
            :title="t('editWorkspaceBtn')"
            :aria-label="t('editWorkspaceBtn')"
            @click="openEditWorkspaceModal"
          >
            <AppIcon name="lucide:sliders-horizontal" :size="14" />
          </button>
        </div>

        <!-- Middle: Responsive View Switcher, Search & Filters, Canvas Tools -->
        <div class="board-toolbar-middle">
          <div class="view-segmented" role="group" :aria-label="t('viewSwitcherAria')">
            <button
              type="button"
              class="button compact tb-view-btn"
              :class="{ 'is-active': viewMode === 'whiteboard' }"
              :title="t('viewWhiteboard')"
              :aria-label="t('viewWhiteboard')"
              @click="viewMode = 'whiteboard'"
            >
              <AppIcon name="lucide:kanban" :size="14" />
              <span class="tb-view-label">{{ t("viewWhiteboard") }}</span>
            </button>
            <button
              type="button"
              class="button compact tb-view-btn"
              :class="{ 'is-active': viewMode === 'list' }"
              :title="t('viewList')"
              :aria-label="t('viewList')"
              @click="viewMode = 'list'"
            >
              <AppIcon name="lucide:table-properties" :size="14" />
              <span class="tb-view-label">{{ t("viewList") }}</span>
            </button>
          </div>

          <SearchBox
            v-model="searchQuery"
            compact
            :placeholder="t('searchPlaceholder')"
          />

          <select
            v-model="statusFilter"
            class="toolbar-filter-select tb-status-select"
            :aria-label="t('filterAllStatus')"
          >
            <option value="all">{{ t("filterAllStatus") }}</option>
            <option value="todo">{{ t("statusTodo") }}</option>
            <option value="in_progress">{{ t("statusInProgress") }}</option>
            <option value="blocked">{{ t("statusBlocked") }}</option>
            <option value="done">{{ t("statusDone") }}</option>
            <option value="cancelled">{{ t("statusCancelled") }}</option>
          </select>

          <select
            v-model="priorityFilter"
            class="toolbar-filter-select tb-priority-select"
            :aria-label="t('filterAllPriority')"
          >
            <option value="all">{{ t("filterAllPriority") }}</option>
            <option value="urgent">{{ t("priorityUrgent") }}</option>
            <option value="high">{{ t("priorityHigh") }}</option>
            <option value="medium">{{ t("priorityMedium") }}</option>
            <option value="low">{{ t("priorityLow") }}</option>
          </select>

          <button
            type="button"
            class="button compact tb-secondary-btn"
            :class="{ 'is-active': overdueOnly }"
            :title="t('filterOverdueOnly')"
            :aria-label="t('filterOverdueOnly')"
            @click="overdueOnly = !overdueOnly"
          >
            <AppIcon name="lucide:clock-alert" :size="14" />
            <span class="tb-secondary-label">{{ t("filterOverdueOnly") }}</span>
          </button>

          <template v-if="viewMode === 'whiteboard'">
            <div class="zoom-cluster">
              <button
                type="button"
                class="button icon-only compact tb-zoom-step"
                :title="t('zoomOut')"
                :aria-label="t('zoomOut')"
                @click="adjustZoom(-0.15)"
              >
                <AppIcon name="lucide:minus" :size="14" />
              </button>
              <button
                type="button"
                class="button compact tabular zoom-readout tb-zoom-step"
                :title="t('zoomReset')"
                :aria-label="t('zoomReset')"
                @click="resetZoom100"
              >
                {{ zoomPercentText }}
              </button>
              <button
                type="button"
                class="button icon-only compact tb-zoom-step"
                :title="t('zoomIn')"
                :aria-label="t('zoomIn')"
                @click="adjustZoom(0.15)"
              >
                <AppIcon name="lucide:plus" :size="14" />
              </button>
              <button
                type="button"
                class="button compact tb-secondary-btn"
                :title="t('fitCanvasAria')"
                :aria-label="t('fitCanvasAria')"
                @click="canvasRef?.fitToContent()"
              >
                <AppIcon name="lucide:maximize-2" :size="14" />
                <span class="tb-secondary-label">{{ t("fitCanvas") }}</span>
              </button>
            </div>

            <button
              type="button"
              class="button compact tb-secondary-btn"
              :class="{ 'is-active': linkMode }"
              :title="t('linkModeBtn')"
              :aria-label="t('linkModeBtn')"
              @click="toggleLinkMode"
            >
              <AppIcon name="lucide:git-branch-plus" :size="14" />
              <span class="tb-secondary-label">{{ t("linkModeBtn") }}</span>
            </button>

            <button
              type="button"
              class="button compact tb-secondary-btn"
              :title="t('addSectionAria')"
              :aria-label="t('addSectionAria')"
              @click="openCreateSectionModal"
            >
              <AppIcon name="lucide:columns-3" :size="14" />
              <span class="tb-secondary-label">{{ t("addSectionBtn") }}</span>
            </button>

            <button
              type="button"
              class="button compact tb-secondary-btn"
              :title="t('addNoteAria')"
              :aria-label="t('addNoteAria')"
              @click="handleAddStickyNote"
            >
              <AppIcon name="lucide:sticky-note" :size="14" />
              <span class="tb-secondary-label">{{ t("addNoteBtn") }}</span>
            </button>
          </template>
        </div>

        <!-- Pinned Right: Single Primary CTA in Context Bar (never clipped) -->
        <button
          type="button"
          class="button primary compact tb-primary-cta"
          data-testid="new-task-cta"
          @click="openCreateTaskModal(null)"
        >
          <AppIcon name="lucide:plus" :size="14" />
          <span>{{ t("addTaskBtn") }}</span>
        </button>
      </div>
    </template>

    <!-- Main Content Area: Interactive Whiteboard or Compact List View -->
    <div class="board-stage-body">
      <WhiteboardCanvas
        v-if="viewMode === 'whiteboard'"
        ref="canvasRef"
        v-model:viewport="viewport"
        :sections="sections"
        :tasks="filteredTasks"
        :all-tasks-count="tasks.length"
        :notes="notes"
        :edges="edges"
        :image-cache="imageCache"
        :dictionaries="enumDictionaries"
        :focused-task-id="focusedTaskId"
        :link-mode="linkMode"
        :link-kind="linkKind"
        :link-source-task-id="linkSourceTaskId"
        :now-ms="nowMs"
        @open-task="openEditTaskModal"
        @create-task-in-section="openCreateTaskModal"
        @quick-toggle-done="handleQuickToggleDone"
        @drop-task="handleDropTask"
        @edit-section="openEditSectionModal"
        @move-section="handleMoveSection"
        @resize-section="handleResizeSection"
        @edit-note="openEditNoteModal"
        @move-note="handleMoveNote"
        @delete-note="handleDeleteNote"
        @create-edge="handleCreateEdge"
        @delete-edge="handleDeleteEdge"
        @link-pick-task="handleLinkPickTask"
        @cancel-link-mode="
          linkMode = false;
          linkSourceTaskId = null;
        "
      />

      <BoardListView
        v-else
        :tasks="filteredTasks"
        :total-count="tasks.length"
        :sections="sections"
        :dictionaries="enumDictionaries"
        :now-ms="nowMs"
        @open-task="openEditTaskModal"
        @change-status="handleChangeTaskStatus"
        @focus-on-canvas="highlightAndPanToTask"
        @delete-task="handleDeleteTask"
      />
    </div>

    <!-- FormModals -->
    <WorkspaceFormModal
      :open="workspaceModalOpen"
      :busy="modalBusy"
      :workspace="editingWorkspace"
      :can-delete="workspaces.length > 1"
      @cancel="workspaceModalOpen = false"
      @create="handleCreateWorkspace"
      @update="handleUpdateWorkspace"
      @delete="handleDeleteWorkspace"
      @invalid="(msg) => feedback.tip.warning(msg)"
    />

    <SectionFormModal
      :open="sectionModalOpen"
      :busy="modalBusy"
      :section="editingSection"
      :can-delete="sections.length > 1"
      @cancel="sectionModalOpen = false"
      @create="handleCreateSection"
      @update="handleUpdateSection"
      @delete="handleDeleteSection"
      @invalid="(msg) => feedback.tip.warning(msg)"
    />

    <NoteFormModal
      :open="noteModalOpen"
      :busy="modalBusy"
      :note="editingNote"
      @cancel="noteModalOpen = false"
      @save="handleSaveNote"
      @delete="handleDeleteNote"
    />

    <TaskFormModal
      :open="taskModalOpen"
      :busy="modalBusy"
      :uploading-image="uploadingImage"
      :task="editingTask"
      :default-section-id="defaultCreateSectionId"
      :sections="sections"
      :all-tasks="tasks"
      :edges="edges"
      :image-cache="imageCache"
      :dictionaries="enumDictionaries"
      @cancel="taskModalOpen = false"
      @create="handleCreateTask"
      @update="handleUpdateTask"
      @delete="handleDeleteTask"
      @upload-image="handleUploadImage"
      @delete-image="handleDeleteImage"
      @create-edge="handleCreateEdge"
      @delete-edge="handleDeleteEdge"
      @invalid="(msg) => feedback.tip.warning(msg)"
    />
  </AppSidebarLayout>
</template>

<style scoped>
.sidebar-new-ws-btn {
  width: 100%;
  min-height: 36px;
}

.sidebar-new-ws-btn.is-rail-collapsed {
  width: 38px;
  min-width: 38px;
  height: 38px;
  min-height: 38px;
  padding: 0;
}

.sidebar-archive-toggle {
  width: 100%;
  justify-content: flex-start;
}

.board-toolbar {
  container-type: inline-size;
  display: flex;
  align-items: center;
  gap: 8px;
  width: 100%;
  min-width: 0;
}

.board-toolbar-left {
  display: flex;
  align-items: center;
  gap: 6px;
  flex: 1 1 90px;
  min-width: 72px;
  overflow: hidden;
}

.toolbar-board-mark {
  display: block;
  width: 18px;
  height: 18px;
  flex: none;
  border-radius: 4px;
}

.toolbar-ws-name {
  font-size: 13px;
  font-weight: 600;
  line-height: 20px;
  color: var(--text-strong);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.toolbar-ws-tags {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  flex: none;
}

.board-toolbar-middle {
  display: flex;
  align-items: center;
  gap: 5px;
  flex: 0 1 auto;
  min-width: 0;
  overflow-x: auto;
  scrollbar-width: none;
}

.board-toolbar-middle::-webkit-scrollbar {
  display: none;
}

.board-toolbar-middle :deep(.mistyberry-search-box) {
  width: 160px;
  min-width: 128px;
  flex: 0 1 160px;
}

.tb-primary-cta {
  flex: none;
}

.view-segmented,
.zoom-cluster {
  display: inline-flex;
  align-items: center;
  gap: 2px;
  flex: none;
}

.zoom-readout {
  min-width: 46px;
  padding: 0 7px;
}

.toolbar-filter-select {
  min-height: 30px;
  max-width: 104px;
  padding: 0 6px;
  flex: none;
  font-family: var(--font-sans);
  font-size: 12px;
  color: var(--text);
  background-color: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 6px;
}

@container (max-width: 1260px) {
  .toolbar-ws-tags {
    display: none;
  }

  .tb-secondary-label {
    display: none;
  }

  .tb-secondary-btn {
    width: 30px;
    min-width: 30px;
    padding: 0;
  }
}

@container (max-width: 920px) {
  .toolbar-ws-mcp,
  .tb-priority-select,
  .tb-zoom-step {
    display: none;
  }

  .tb-view-label {
    display: none;
  }

  .tb-view-btn {
    width: 30px;
    min-width: 30px;
    padding: 0;
  }

  .board-toolbar-middle :deep(.mistyberry-search-box) {
    width: 116px;
    min-width: 88px;
  }

  .tb-status-select {
    max-width: 82px;
  }
}

@container (max-width: 560px) {
  .board-toolbar-left {
    flex: 0 1 68px;
    min-width: 48px;
  }
}

.board-stage-body {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  width: 100%;
  height: 100%;
  min-width: 0;
  min-height: 0;
}
</style>
