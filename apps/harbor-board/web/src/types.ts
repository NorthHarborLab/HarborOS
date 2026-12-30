export type TaskStatus = "todo" | "in_progress" | "blocked" | "done" | "cancelled";

export type TaskPriority = "low" | "medium" | "high" | "urgent";

export type WorkspaceStatus = "active" | "archived";

export type SectionColor = "neutral" | "accent" | "warning" | "success" | "danger" | "info";

export type EdgeKind = "depends_on" | "relates_to";

export type BoardViewMode = "whiteboard" | "list";

export interface BoardWorkspace {
  workspaceId: string;
  name: string;
  description: string;
  status: WorkspaceStatus;
  isDefault: boolean;
  tags: string[];
  linkedPath: string | null;
  linkedUrl: string | null;
  activeTaskCount: number;
  revision: number;
  createdBy: string;
  updatedBy: string;
  createdAtMs: number;
  updatedAtMs: number;
}

export interface WorkspaceListResponse {
  defaultWorkspaceId: string;
  items: BoardWorkspace[];
}

export interface BoardSection {
  sectionId: string;
  workspaceId: string;
  name: string;
  boundStatus: TaskStatus | null;
  color: SectionColor;
  x: number;
  y: number;
  width: number;
  height: number;
  sortOrder: number;
  updatedAtMs: number;
}

export interface ChecklistItem {
  id: string;
  text: string;
  done: boolean;
}

export interface TaskImage {
  imageId: string;
  taskId: string;
  fileName: string;
  mimeType: string;
  sizeBytes: number;
  width: number | null;
  height: number | null;
  caption: string;
  createdAtMs: number;
}

export interface BoardTask {
  taskId: string;
  workspaceId: string;
  sectionId: string | null;
  title: string;
  description: string;
  status: TaskStatus;
  priority: TaskPriority;
  tags: string[];
  checklist: ChecklistItem[];
  images: TaskImage[];
  startAtMs: number | null;
  dueAtMs: number | null;
  remindAtMs: number | null;
  reminderFiredAtMs: number | null;
  estimatedMinutes: number | null;
  completedAtMs: number | null;
  sortOrder?: number;
  x: number;
  y: number;
  width: number;
  height: number;
  color: SectionColor;
  linkedPath: string | null;
  linkedUrl: string | null;
  createdBy: string;
  updatedBy: string;
  revision: number;
  createdAtMs: number;
  updatedAtMs: number;
}

export interface StickyNote {
  noteId: string;
  workspaceId: string;
  text: string;
  color: SectionColor;
  x: number;
  y: number;
  width: number;
  height: number;
  revision: number;
  createdAtMs: number;
  updatedAtMs: number;
}

export interface BoardEdge {
  edgeId: string;
  workspaceId: string;
  fromTaskId: string;
  toTaskId: string;
  kind: EdgeKind;
  label: string;
  createdAtMs: number;
  updatedAtMs: number;
}

export interface WorkspaceBoardSnapshot {
  workspace: BoardWorkspace;
  sections: BoardSection[];
  tasks: BoardTask[];
  notes: StickyNote[];
  edges: BoardEdge[];
  serverTimeMs: number;
}

export interface WidgetSummary {
  activeWorkspaceCount: number;
  todoCount: number;
  inProgressCount: number;
  blockedCount: number;
  doneCount: number;
  overdueCount: number;
  focusTasks: BoardTask[];
}

export interface BoardUpdatedEvent {
  workspaceId?: string;
  kind?: string;
  timestampMs?: number;
}

export interface CreateWorkspaceInput {
  name: string;
  description?: string;
  tags?: string[];
  linkedPath?: string | null;
  linkedUrl?: string | null;
  createDefaultSwimlanes?: boolean;
}

export interface UpdateWorkspaceInput {
  expectedRevision: number;
  name?: string;
  description?: string;
  status?: WorkspaceStatus;
  isDefault?: boolean;
  tags?: string[];
  linkedPath?: string | null;
  linkedUrl?: string | null;
  updateLinkedContext?: boolean;
}

export interface CreateSectionInput {
  name: string;
  boundStatus?: TaskStatus | null;
  color?: SectionColor;
  x?: number;
  y?: number;
  width?: number;
  height?: number;
}

export interface UpdateSectionInput {
  name?: string;
  boundStatus?: TaskStatus | null;
  updateBoundStatus?: boolean;
  color?: SectionColor;
  x?: number;
  y?: number;
  width?: number;
  height?: number;
  sortOrder?: number;
}

export interface CreateTaskInput {
  title: string;
  description?: string;
  sectionId?: string | null;
  status?: TaskStatus;
  priority?: TaskPriority;
  tags?: string[];
  checklist?: ChecklistItem[];
  startAtMs?: number | null;
  dueAtMs?: number | null;
  remindAtMs?: number | null;
  estimatedMinutes?: number | null;
  targetIndex?: number;
  sortOrder?: number;
  x?: number;
  y?: number;
  width?: number;
  height?: number;
  color?: SectionColor;
  linkedPath?: string | null;
  linkedUrl?: string | null;
}

export interface UpdateTaskInput {
  expectedRevision: number;
  title?: string;
  description?: string;
  sectionId?: string | null;
  updateSectionId?: boolean;
  targetIndex?: number;
  sortOrder?: number;
  status?: TaskStatus;
  priority?: TaskPriority;
  tags?: string[];
  checklist?: ChecklistItem[];
  startAtMs?: number | null;
  updateStartAt?: boolean;
  dueAtMs?: number | null;
  updateDueAt?: boolean;
  remindAtMs?: number | null;
  updateRemindAt?: boolean;
  estimatedMinutes?: number | null;
  updateEstimatedMinutes?: boolean;
  x?: number;
  y?: number;
  width?: number;
  height?: number;
  color?: SectionColor;
  linkedPath?: string | null;
  linkedUrl?: string | null;
  updateLinkedContext?: boolean;
}

export interface TaskMutationResult {
  task: BoardTask;
  updatedSection: BoardSection | null;
  reorderedTasks?: BoardTask[] | null;
}

export interface UploadTaskImageResult {
  image: TaskImage;
  taskRevision: number;
}

export interface DeleteTaskImageResult {
  deleted: boolean;
  taskRevision: number;
}

export interface CreateNoteInput {
  text: string;
  color?: SectionColor;
  x?: number;
  y?: number;
  width?: number;
  height?: number;
}

export interface UpdateNoteInput {
  expectedRevision?: number;
  text?: string;
  color?: SectionColor;
  x?: number;
  y?: number;
  width?: number;
  height?: number;
}

export interface CreateEdgeInput {
  fromTaskId: string;
  toTaskId: string;
  kind: EdgeKind;
  label?: string;
}

export type BoardLaunchIntent =
  | { kind: "open-workspace"; workspaceId: string }
  | { kind: "focus-task"; workspaceId?: string; taskId: string };
