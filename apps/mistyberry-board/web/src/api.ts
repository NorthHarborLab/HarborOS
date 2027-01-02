import type { DesktopAppBackend, DesktopSseMessage } from "@mistyberry/desktop-sdk";
import type {
  BoardEdge,
  BoardSection,
  BoardTask,
  BoardUpdatedEvent,
  BoardWorkspace,
  ChecklistItem,
  CreateEdgeInput,
  CreateNoteInput,
  CreateSectionInput,
  CreateTaskInput,
  CreateWorkspaceInput,
  DeleteTaskImageResult,
  EdgeKind,
  SectionColor,
  StickyNote,
  TaskImage,
  TaskMutationResult,
  TaskPriority,
  TaskStatus,
  UpdateNoteInput,
  UpdateSectionInput,
  UpdateTaskInput,
  UpdateWorkspaceInput,
  UploadTaskImageResult,
  WidgetSummary,
  WorkspaceBoardSnapshot,
  WorkspaceListResponse,
  WorkspaceStatus,
} from "./types";

const TASK_STATUSES = new Set<TaskStatus>([
  "todo",
  "in_progress",
  "blocked",
  "done",
  "cancelled",
]);
const TASK_PRIORITIES = new Set<TaskPriority>(["low", "medium", "high", "urgent"]);
const SECTION_COLORS = new Set<SectionColor>([
  "neutral",
  "accent",
  "warning",
  "success",
  "danger",
  "info",
]);

function asRecord(raw: unknown): Record<string, unknown> {
  return raw && typeof raw === "object" && !Array.isArray(raw)
    ? (raw as Record<string, unknown>)
    : {};
}

function str(raw: unknown, fallback = ""): string {
  return typeof raw === "string" ? raw : fallback;
}

function nullableStr(raw: unknown): string | null {
  return typeof raw === "string" && raw.trim() ? raw : null;
}

function num(raw: unknown, fallback = 0): number {
  return typeof raw === "number" && Number.isFinite(raw) ? raw : fallback;
}

function nullableNum(raw: unknown): number | null {
  return typeof raw === "number" && Number.isFinite(raw) ? raw : null;
}

function normalizeTaskStatus(raw: unknown, fallback: TaskStatus = "todo"): TaskStatus {
  return typeof raw === "string" && TASK_STATUSES.has(raw as TaskStatus)
    ? (raw as TaskStatus)
    : fallback;
}

function normalizeNullableStatus(raw: unknown): TaskStatus | null {
  return typeof raw === "string" && TASK_STATUSES.has(raw as TaskStatus)
    ? (raw as TaskStatus)
    : null;
}

function normalizePriority(raw: unknown): TaskPriority {
  return typeof raw === "string" && TASK_PRIORITIES.has(raw as TaskPriority)
    ? (raw as TaskPriority)
    : "medium";
}

function normalizeColor(raw: unknown, fallback: SectionColor = "neutral"): SectionColor {
  return typeof raw === "string" && SECTION_COLORS.has(raw as SectionColor)
    ? (raw as SectionColor)
    : fallback;
}

function normalizeWorkspaceStatus(raw: unknown): WorkspaceStatus {
  return raw === "archived" ? "archived" : "active";
}

function normalizeTags(raw: unknown): string[] {
  if (!Array.isArray(raw)) return [];
  return raw.filter((item): item is string => typeof item === "string" && item.trim().length > 0);
}

export function normalizeWorkspace(raw: unknown): BoardWorkspace {
  const rec = asRecord(raw);
  return {
    workspaceId: str(rec.workspaceId) || str(rec.id),
    name: str(rec.name, "Workspace"),
    description: str(rec.description),
    status: normalizeWorkspaceStatus(rec.status),
    isDefault: Boolean(rec.isDefault),
    tags: normalizeTags(rec.tags),
    linkedPath: nullableStr(rec.linkedPath),
    linkedUrl: nullableStr(rec.linkedUrl),
    activeTaskCount: num(rec.activeTaskCount ?? rec.taskCount, 0),
    revision: Math.max(1, num(rec.revision, 1)),
    createdBy: str(rec.createdBy, "user"),
    updatedBy: str(rec.updatedBy, "user"),
    createdAtMs: num(rec.createdAtMs, Date.now()),
    updatedAtMs: num(rec.updatedAtMs, Date.now()),
  };
}

export function normalizeSection(raw: unknown): BoardSection {
  const rec = asRecord(raw);
  return {
    sectionId: str(rec.sectionId) || str(rec.id),
    workspaceId: str(rec.workspaceId),
    name: str(rec.name, "Section"),
    boundStatus: normalizeNullableStatus(rec.boundStatus),
    color: normalizeColor(rec.color),
    x: num(rec.x, 40),
    y: num(rec.y, 60),
    width: Math.min(560, Math.max(260, num(rec.width, 312))),
    height: Math.max(240, num(rec.height, 560)),
    sortOrder: num(rec.sortOrder, 0),
    updatedAtMs: num(rec.updatedAtMs, Date.now()),
  };
}

export function normalizeChecklistItem(raw: unknown, idx: number): ChecklistItem {
  const rec = asRecord(raw);
  return {
    id: str(rec.id) || str(rec.itemId) || `chk-${idx}`,
    text: str(rec.text) || str(rec.label),
    done: Boolean(rec.done ?? rec.completed),
  };
}

export function normalizeTaskImage(raw: unknown): TaskImage {
  const rec = asRecord(raw);
  return {
    imageId: str(rec.imageId) || str(rec.id),
    taskId: str(rec.taskId),
    fileName: str(rec.fileName, "image.png"),
    mimeType: str(rec.mimeType, "image/png"),
    sizeBytes: num(rec.sizeBytes, 0),
    width: nullableNum(rec.width),
    height: nullableNum(rec.height),
    caption: str(rec.caption),
    createdAtMs: num(rec.createdAtMs, Date.now()),
  };
}

export function normalizeTask(raw: unknown): BoardTask {
  const rec = asRecord(raw);
  const checklist = Array.isArray(rec.checklist)
    ? rec.checklist.map((item, idx) => normalizeChecklistItem(item, idx))
    : [];
  const images = Array.isArray(rec.images) ? rec.images.map(normalizeTaskImage) : [];
  return {
    taskId: str(rec.taskId) || str(rec.id),
    workspaceId: str(rec.workspaceId),
    sectionId: nullableStr(rec.sectionId),
    title: str(rec.title, "Untitled"),
    description: str(rec.description),
    status: normalizeTaskStatus(rec.status),
    priority: normalizePriority(rec.priority),
    tags: normalizeTags(rec.tags),
    checklist,
    images,
    startAtMs: nullableNum(rec.startAtMs),
    dueAtMs: nullableNum(rec.dueAtMs),
    remindAtMs: nullableNum(rec.remindAtMs),
    reminderFiredAtMs: nullableNum(rec.reminderFiredAtMs),
    estimatedMinutes: nullableNum(rec.estimatedMinutes),
    completedAtMs: nullableNum(rec.completedAtMs),
    sortOrder: typeof rec.sortOrder === "number" && Number.isFinite(rec.sortOrder) ? Math.max(0, Math.round(rec.sortOrder)) : 0,
    x: num(rec.x, 60),
    y: num(rec.y, 120),
    width: Math.max(220, num(rec.width, 280)),
    height: Math.max(120, num(rec.height, 176)),
    color: normalizeColor(rec.color),
    linkedPath: nullableStr(rec.linkedPath),
    linkedUrl: nullableStr(rec.linkedUrl),
    createdBy: str(rec.createdBy, "user"),
    updatedBy: str(rec.updatedBy, "user"),
    revision: Math.max(1, num(rec.revision, 1)),
    createdAtMs: num(rec.createdAtMs, Date.now()),
    updatedAtMs: num(rec.updatedAtMs, Date.now()),
  };
}

export function normalizeNote(raw: unknown): StickyNote {
  const rec = asRecord(raw);
  return {
    noteId: str(rec.noteId) || str(rec.id),
    workspaceId: str(rec.workspaceId),
    text: str(rec.text ?? rec.content),
    color: normalizeColor(rec.color, "warning"),
    x: num(rec.x, 80),
    y: num(rec.y, 660),
    width: Math.max(160, num(rec.width, 240)),
    height: Math.max(110, num(rec.height, 152)),
    revision: Math.max(1, num(rec.revision, 1)),
    createdAtMs: num(rec.createdAtMs, Date.now()),
    updatedAtMs: num(rec.updatedAtMs, Date.now()),
  };
}

export function normalizeEdge(raw: unknown): BoardEdge {
  const rec = asRecord(raw);
  const kind: EdgeKind = rec.kind === "relates_to" ? "relates_to" : "depends_on";
  return {
    edgeId: str(rec.edgeId) || str(rec.id),
    workspaceId: str(rec.workspaceId),
    fromTaskId: str(rec.fromTaskId),
    toTaskId: str(rec.toTaskId),
    kind,
    label: str(rec.label),
    createdAtMs: num(rec.createdAtMs, Date.now()),
    updatedAtMs: num(rec.updatedAtMs, Date.now()),
  };
}

export function normalizeBoardSnapshot(raw: unknown): WorkspaceBoardSnapshot {
  const rec = asRecord(raw);
  const workspace = normalizeWorkspace(rec.workspace ?? rec);
  const sections = Array.isArray(rec.sections)
    ? rec.sections.map(normalizeSection).sort((a, b) => a.sortOrder - b.sortOrder)
    : [];
  const tasks = Array.isArray(rec.tasks) ? rec.tasks.map(normalizeTask) : [];
  const notes = Array.isArray(rec.notes) ? rec.notes.map(normalizeNote) : [];
  const edges = Array.isArray(rec.edges) ? rec.edges.map(normalizeEdge) : [];
  return {
    workspace,
    sections,
    tasks,
    notes,
    edges,
    serverTimeMs: num(rec.serverTimeMs, Date.now()),
  };
}

export function createBoardApi(backend: DesktopAppBackend) {
  return {
    async listWorkspaces(): Promise<WorkspaceListResponse> {
      const raw = await backend.getJson<unknown>("/workspaces");
      const rec = asRecord(raw);
      const items = Array.isArray(rec.items)
        ? rec.items.map(normalizeWorkspace)
        : Array.isArray(raw)
          ? raw.map(normalizeWorkspace)
          : [];
      const defaultWorkspaceId =
        str(rec.defaultWorkspaceId) ||
        items.find((w) => w.isDefault)?.workspaceId ||
        items[0]?.workspaceId ||
        "";
      return { defaultWorkspaceId, items };
    },

    async createWorkspace(input: CreateWorkspaceInput): Promise<WorkspaceBoardSnapshot> {
      const raw = await backend.postJson<unknown>("/workspaces", input);
      return normalizeBoardSnapshot(raw);
    },

    async getWorkspaceSnapshot(workspaceId: string): Promise<WorkspaceBoardSnapshot> {
      const raw = await backend.getJson<unknown>(
        `/workspaces/${encodeURIComponent(workspaceId)}`,
      );
      return normalizeBoardSnapshot(raw);
    },

    async updateWorkspace(
      workspaceId: string,
      input: UpdateWorkspaceInput,
    ): Promise<BoardWorkspace> {
      const raw = await backend.putJson<unknown>(
        `/workspaces/${encodeURIComponent(workspaceId)}`,
        input,
      );
      const rec = asRecord(raw);
      return normalizeWorkspace(rec.workspace ?? rec);
    },

    async deleteWorkspace(workspaceId: string): Promise<void> {
      await backend.deleteJson(`/workspaces/${encodeURIComponent(workspaceId)}`);
    },

    async createSection(
      workspaceId: string,
      input: CreateSectionInput,
    ): Promise<BoardSection> {
      const raw = await backend.postJson<unknown>(
        `/workspaces/${encodeURIComponent(workspaceId)}/sections`,
        input,
      );
      const rec = asRecord(raw);
      return normalizeSection(rec.section ?? rec);
    },

    async updateSection(sectionId: string, input: UpdateSectionInput): Promise<BoardSection> {
      const raw = await backend.putJson<unknown>(
        `/sections/${encodeURIComponent(sectionId)}`,
        input,
      );
      const rec = asRecord(raw);
      return normalizeSection(rec.section ?? rec);
    },

    async deleteSection(sectionId: string): Promise<void> {
      await backend.deleteJson(`/sections/${encodeURIComponent(sectionId)}`);
    },

    async createTask(
      workspaceId: string,
      input: CreateTaskInput,
    ): Promise<TaskMutationResult> {
      const raw = await backend.postJson<unknown>(
        `/workspaces/${encodeURIComponent(workspaceId)}/tasks`,
        input,
      );
      const rec = asRecord(raw);
      const reorderedRaw = Array.isArray(rec.reorderedTasks)
        ? rec.reorderedTasks
        : Array.isArray(rec.sectionTasks)
          ? rec.sectionTasks
          : null;
      return {
        task: normalizeTask(rec.task ?? rec),
        updatedSection: rec.updatedSection ? normalizeSection(rec.updatedSection) : null,
        reorderedTasks: reorderedRaw ? reorderedRaw.map(normalizeTask) : null,
      };
    },

    async updateTask(taskId: string, input: UpdateTaskInput): Promise<TaskMutationResult> {
      const raw = await backend.putJson<unknown>(
        `/tasks/${encodeURIComponent(taskId)}`,
        input,
      );
      const rec = asRecord(raw);
      const reorderedRaw = Array.isArray(rec.reorderedTasks)
        ? rec.reorderedTasks
        : Array.isArray(rec.sectionTasks)
          ? rec.sectionTasks
          : null;
      return {
        task: normalizeTask(rec.task ?? rec),
        updatedSection: rec.updatedSection ? normalizeSection(rec.updatedSection) : null,
        reorderedTasks: reorderedRaw ? reorderedRaw.map(normalizeTask) : null,
      };
    },

    async deleteTask(taskId: string): Promise<void> {
      await backend.deleteJson(`/tasks/${encodeURIComponent(taskId)}`);
    },

    async uploadTaskImage(
      taskId: string,
      fileName: string,
      mimeType: string,
      bytes: Uint8Array,
      caption = "",
    ): Promise<UploadTaskImageResult> {
      const params = new URLSearchParams({ fileName });
      if (caption) params.set("caption", caption);
      const path = `/tasks/${encodeURIComponent(taskId)}/images?${params.toString()}`;
      const respBytes = await backend.requestBytes(path, {
        method: "POST",
        headers: {
          "Content-Type": mimeType,
          Accept: "application/json",
        },
        body: bytes,
      });
      const parsed: unknown = JSON.parse(new TextDecoder().decode(respBytes));
      const rec = asRecord(parsed);
      return {
        image: normalizeTaskImage(rec.image ?? rec),
        taskRevision: Math.max(1, num(rec.taskRevision, 1)),
      };
    },

    async fetchImageBytes(imageId: string, signal?: AbortSignal): Promise<Uint8Array> {
      return backend.requestBytes(`/images/${encodeURIComponent(imageId)}`, {
        method: "GET",
        signal,
      });
    },

    async deleteTaskImage(taskId: string, imageId: string): Promise<DeleteTaskImageResult> {
      const raw = await backend.deleteJson<unknown>(
        `/tasks/${encodeURIComponent(taskId)}/images/${encodeURIComponent(imageId)}`,
      );
      const rec = asRecord(raw);
      return {
        deleted: rec.deleted !== false,
        taskRevision: Math.max(1, num(rec.taskRevision, 1)),
      };
    },

    async createNote(workspaceId: string, input: CreateNoteInput): Promise<StickyNote> {
      const raw = await backend.postJson<unknown>(
        `/workspaces/${encodeURIComponent(workspaceId)}/notes`,
        input,
      );
      const rec = asRecord(raw);
      return normalizeNote(rec.note ?? rec);
    },

    async updateNote(noteId: string, input: UpdateNoteInput): Promise<StickyNote> {
      const raw = await backend.putJson<unknown>(
        `/notes/${encodeURIComponent(noteId)}`,
        input,
      );
      const rec = asRecord(raw);
      return normalizeNote(rec.note ?? rec);
    },

    async deleteNote(noteId: string): Promise<void> {
      await backend.deleteJson(`/notes/${encodeURIComponent(noteId)}`);
    },

    async createEdge(workspaceId: string, input: CreateEdgeInput): Promise<BoardEdge> {
      const raw = await backend.postJson<unknown>(
        `/workspaces/${encodeURIComponent(workspaceId)}/edges`,
        input,
      );
      const rec = asRecord(raw);
      return normalizeEdge(rec.edge ?? rec);
    },

    async deleteEdge(edgeId: string): Promise<void> {
      await backend.deleteJson(`/edges/${encodeURIComponent(edgeId)}`);
    },

    async getWidgetSummary(): Promise<WidgetSummary> {
      const raw = await backend.getJson<unknown>("/widget/summary");
      const rec = asRecord(raw);
      return {
        activeWorkspaceCount: num(rec.activeWorkspaceCount, 0),
        todoCount: num(rec.todoCount, 0),
        inProgressCount: num(rec.inProgressCount, 0),
        blockedCount: num(rec.blockedCount, 0),
        doneCount: num(rec.doneCount, 0),
        overdueCount: num(rec.overdueCount, 0),
        focusTasks: Array.isArray(rec.focusTasks) ? rec.focusTasks.map(normalizeTask) : [],
      };
    },

    streamWorkspaceEvents(
      workspaceId: string,
      signal: AbortSignal,
    ): AsyncGenerator<DesktopSseMessage<BoardUpdatedEvent>, void, void> {
      return backend.streamSse<BoardUpdatedEvent>("/events/stream", {
        query: { workspaceId },
        signal,
        parse: (rawData) => {
          try {
            return asRecord(JSON.parse(rawData)) as BoardUpdatedEvent;
          } catch {
            return { workspaceId };
          }
        },
      });
    },
  };
}

export type BoardApi = ReturnType<typeof createBoardApi>;
