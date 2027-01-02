import {
  formatUtcToDatetimeLocal,
  parseDatetimeLocalToUtcIso,
  resolveDesktopTimeZone,
  type DesktopLocaleCode,
} from "@mistyberry/desktop-sdk";
import type {
  BoardLaunchIntent,
  BoardSection,
  BoardTask,
  StickyNote,
  TaskPriority,
  TaskStatus,
  UpdateTaskInput,
} from "./types";

export const MIN_CANVAS_ZOOM = 0.4;
export const MAX_CANVAS_ZOOM = 2.0;
export const MIN_SECTION_WIDTH = 260;
export const MAX_SECTION_WIDTH = 560;
export const MIN_SECTION_HEIGHT = 240;
export const DEFAULT_TASK_WIDTH = 280;
export const DEFAULT_TASK_HEIGHT = 136;
export const DOCKED_CARD_PADDING_X = 12;
export const DOCKED_CARD_FIRST_TOP = 54;
export const DOCKED_CARD_STRIDE_Y = 148;
export const MAGNETIC_SNAP_MARGIN_X = 140;
export const MAGNETIC_SNAP_MARGIN_Y = 100;
export const MAX_IMAGE_BYTES = 8 * 1024 * 1024;
export const MAX_IMAGES_PER_TASK = 12;

export interface Rect {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface CanvasViewport {
  panX: number;
  panY: number;
  zoom: number;
}

export interface DragDropOutcome {
  targetSection: BoardSection;
  hitSection: BoardSection;
  nextSectionId: string;
  originSectionId: string;
  originIndex: number;
  targetIndex: number;
  snappedBack: boolean;
  nextStatus: TaskStatus;
  statusWillChange: boolean;
  previewStatus: TaskStatus | null;
  putPayload: UpdateTaskInput;
}

export interface EdgeBezierGeometry {
  d: string;
  fromX: number;
  fromY: number;
  toX: number;
  toY: number;
  midX: number;
  midY: number;
}

export type ImageValidationResult =
  | { ok: true; detectedMime: "image/png" | "image/jpeg" | "image/gif" | "image/webp" }
  | { ok: false; reason: "image_empty" | "image_too_large" | "image_invalid_format" };

export function clampZoom(zoom: number): number {
  if (!Number.isFinite(zoom)) return 1;
  return Math.min(MAX_CANVAS_ZOOM, Math.max(MIN_CANVAS_ZOOM, Math.round(zoom * 100) / 100));
}

export function clampSectionWidth(width: number): number {
  if (!Number.isFinite(width)) return 312;
  return Math.min(MAX_SECTION_WIDTH, Math.max(MIN_SECTION_WIDTH, Math.round(width)));
}

export function clampSectionHeight(height: number): number {
  if (!Number.isFinite(height)) return 560;
  return Math.max(MIN_SECTION_HEIGHT, Math.round(height));
}

export function zoomAroundPoint(
  viewport: CanvasViewport,
  nextZoomRaw: number,
  anchorScreenX: number,
  anchorScreenY: number,
): CanvasViewport {
  const nextZoom = clampZoom(nextZoomRaw);
  const worldX = (anchorScreenX - viewport.panX) / viewport.zoom;
  const worldY = (anchorScreenY - viewport.panY) / viewport.zoom;
  return {
    zoom: nextZoom,
    panX: Math.round(anchorScreenX - worldX * nextZoom),
    panY: Math.round(anchorScreenY - worldY * nextZoom),
  };
}

/**
 * Deterministic vertical comparator for tasks inside a swimlane:
 * `sortOrder ASC, createdAtMs ASC, taskId ASC`.
 */
export function compareSwimlaneTasks(
  a: Pick<BoardTask, "sortOrder" | "createdAtMs"> & { taskId?: string },
  b: Pick<BoardTask, "sortOrder" | "createdAtMs"> & { taskId?: string },
): number {
  const hasSortA = typeof a.sortOrder === "number" && Number.isFinite(a.sortOrder);
  const hasSortB = typeof b.sortOrder === "number" && Number.isFinite(b.sortOrder);
  if (hasSortA || hasSortB) {
    const orderA = hasSortA ? a.sortOrder! : Number.MAX_SAFE_INTEGER;
    const orderB = hasSortB ? b.sortOrder! : Number.MAX_SAFE_INTEGER;
    if (orderA !== orderB) return orderA - orderB;
  }
  const createdDiff = (a.createdAtMs ?? 0) - (b.createdAtMs ?? 0);
  if (createdDiff !== 0) return createdDiff;
  return (a.taskId ?? "").localeCompare(b.taskId ?? "");
}

/**
 * Resolves the swimlane a task docks into.
 * Any task whose `sectionId` is missing or unknown automatically docks into
 * the swimlane matching its `status` (or the first swimlane by `sortOrder`).
 * Tasks NEVER sit outside swimlanes when at least one swimlane exists.
 */
export function resolveTaskSection(
  task: Pick<BoardTask, "sectionId" | "status">,
  sections: readonly BoardSection[],
): BoardSection | null {
  if (!sections.length) return null;
  if (task.sectionId) {
    const exact = sections.find((s) => s.sectionId === task.sectionId);
    if (exact) return exact;
  }
  const ordered = [...sections].sort((a, b) => a.sortOrder - b.sortOrder);
  const byStatus = ordered.find((s) => s.boundStatus === task.status);
  return byStatus ?? ordered[0]!;
}

/**
 * Groups all tasks into swimlane buckets ordered by `sortOrder ASC, createdAtMs ASC`.
 * Guarantees zero orphan tasks whenever `sections.length > 0`.
 */
export function groupTasksBySection<
  T extends Pick<BoardTask, "taskId" | "sectionId" | "status" | "sortOrder" | "createdAtMs">,
>(tasks: readonly T[], sections: readonly BoardSection[]): Map<string, T[]> {
  const grouped = new Map<string, T[]>();
  for (const section of sections) {
    grouped.set(section.sectionId, []);
  }
  if (!sections.length) return grouped;

  for (const task of tasks) {
    const resolved = resolveTaskSection(task, sections);
    if (resolved) {
      const bucket = grouped.get(resolved.sectionId);
      if (bucket) {
        bucket.push(task);
      }
    }
  }
  for (const bucket of grouped.values()) {
    bucket.sort(compareSwimlaneTasks);
  }
  return grouped;
}

/**
 * Pure world-coordinate fallback rectangle for a docked task card inside a swimlane
 * (`section.x + 12, section.y + 54 + index * 148, section.width - 24, 136`)
 * used in SSR / headless unit tests when DOM layout dimensions are 0x0.
 */
export function computeFallbackTaskWorldRect(
  section: Pick<BoardSection, "x" | "y" | "width">,
  indexInSection: number,
): Rect {
  return {
    x: section.x + DOCKED_CARD_PADDING_X,
    y: section.y + DOCKED_CARD_FIRST_TOP + Math.max(0, indexInSection) * DOCKED_CARD_STRIDE_Y,
    width: Math.max(180, section.width - DOCKED_CARD_PADDING_X * 2),
    height: DEFAULT_TASK_HEIGHT,
  };
}

function readLookupNumber(
  lookup: ReadonlyMap<string, number> | Record<string, number> | undefined,
  key: string,
): number {
  if (!lookup) return 0;
  if (typeof (lookup as ReadonlyMap<string, number>).get === "function") {
    return (lookup as ReadonlyMap<string, number>).get(key) ?? 0;
  }
  return (lookup as Record<string, number>)[key] ?? 0;
}

export function computeEffectiveSectionHeight(
  section: Pick<BoardSection, "sectionId" | "height">,
  taskCount: number,
  measuredHeights?: ReadonlyMap<string, number> | Record<string, number>,
): number {
  const fallbackStackHeight =
    taskCount > 0
      ? DOCKED_CARD_FIRST_TOP + taskCount * DOCKED_CARD_STRIDE_Y + 16
      : section.height;
  const measured = readLookupNumber(measuredHeights, section.sectionId);
  return Math.max(MIN_SECTION_HEIGHT, section.height, fallbackStackHeight, measured);
}

export interface MagneticSwimlaneOptions {
  snapMarginX?: number;
  snapMarginY?: number;
  sectionHeights?: ReadonlyMap<string, number> | Record<string, number>;
  taskCountsBySection?: ReadonlyMap<string, number> | Record<string, number>;
}

/**
 * Magnetic swimlane hit-test for pointer `(worldX, worldY)`:
 * 1. Direct containment inside `[section.x, section.x + section.width] x [section.y, section.y + effectiveHeight]`.
 * 2. Nearest swimlane within magnetic snap margins (`140px` horizontally / `100px` vertically).
 * 3. Returns `null` when dropped far out in empty canvas so caller snaps back to origin swimlane.
 */
export function findMagneticSwimlane(
  worldPoint: { x: number; y: number },
  sections: readonly BoardSection[],
  options?: MagneticSwimlaneOptions,
): BoardSection | null {
  if (!sections.length) return null;
  const snapMarginX = options?.snapMarginX ?? MAGNETIC_SNAP_MARGIN_X;
  const snapMarginY = options?.snapMarginY ?? MAGNETIC_SNAP_MARGIN_Y;
  const orderedDesc = [...sections].sort((a, b) => b.sortOrder - a.sortOrder);

  const getHeight = (section: BoardSection): number => {
    const count = readLookupNumber(options?.taskCountsBySection, section.sectionId);
    return computeEffectiveSectionHeight(section, count, options?.sectionHeights);
  };

  for (const section of orderedDesc) {
    const h = getHeight(section);
    if (
      worldPoint.x >= section.x &&
      worldPoint.x <= section.x + section.width &&
      worldPoint.y >= section.y &&
      worldPoint.y <= section.y + h
    ) {
      return section;
    }
  }

  let bestSection: BoardSection | null = null;
  let bestDist = Infinity;
  for (const section of orderedDesc) {
    const h = getHeight(section);
    const dx =
      worldPoint.x < section.x
        ? section.x - worldPoint.x
        : worldPoint.x > section.x + section.width
          ? worldPoint.x - (section.x + section.width)
          : 0;
    const dy =
      worldPoint.y < section.y
        ? section.y - worldPoint.y
        : worldPoint.y > section.y + h
          ? worldPoint.y - (section.y + h)
          : 0;
    if (dx <= snapMarginX && dy <= snapMarginY) {
      const dist = Math.hypot(dx, dy);
      if (dist < bestDist) {
        bestDist = dist;
        bestSection = section;
      }
    }
  }

  return bestSection;
}

/**
 * Legacy rect hit-test alias delegating to center-point magnetic swimlane resolution.
 */
export function findHitSwimlane(
  cardRect: Rect,
  sections: readonly BoardSection[],
  options?: MagneticSwimlaneOptions,
): BoardSection | null {
  return findMagneticSwimlane(
    {
      x: cardRect.x + cardRect.width / 2,
      y: cardRect.y + cardRect.height / 2,
    },
    sections,
    options,
  );
}

/**
 * Computes `targetIndex` (`0..peerCardRects.length`) inside `targetSection`
 * by comparing `worldY` against the vertical midpoints of rendered peer task cards.
 */
export function computeSwimlaneTargetIndex(
  worldY: number,
  peerCardRects: readonly Pick<Rect, "y" | "height">[],
): number {
  let index = 0;
  for (const rect of peerCardRects) {
    const midY = rect.y + rect.height / 2;
    if (worldY >= midY) {
      index += 1;
    } else {
      break;
    }
  }
  return index;
}

export interface ComputeDragDropOptions extends MagneticSwimlaneOptions {
  cardWorldRects?: ReadonlyMap<string, Rect>;
}

export type DragTaskDescriptor = Pick<BoardTask, "revision" | "status" | "sectionId"> & {
  taskId?: string;
  sortOrder?: number;
  createdAtMs?: number;
};

/**
 * Computes magnetic swimlane snap, vertical `targetIndex`, empty-canvas snap-back,
 * status auto-transition preview, and aligned `PUT /tasks/{taskId}` payload.
 * Guarantees `nextSectionId` is NEVER `null` when `sections.length > 0`.
 */
export function computeDragDropOutcome(
  task: DragTaskDescriptor,
  worldPoint: { x: number; y: number },
  sections: readonly BoardSection[],
  allTasks?: readonly DragTaskDescriptor[],
  options?: ComputeDragDropOptions,
): DragDropOutcome {
  if (!sections.length) {
    throw new Error("computeDragDropOutcome requires at least one BoardSection");
  }

  const normalizedTaskId = task.taskId ?? "__dragged_task__";
  const normalizedSelf = {
    taskId: normalizedTaskId,
    revision: task.revision,
    status: task.status,
    sectionId: task.sectionId,
    sortOrder: task.sortOrder,
    createdAtMs: task.createdAtMs ?? 0,
  };

  const taskPool = (allTasks && allTasks.length > 0 ? allTasks : [normalizedSelf]).map(
    (item, idx) => ({
      taskId: item.taskId ?? `__task_${idx}__`,
      revision: item.revision,
      status: item.status,
      sectionId: item.sectionId,
      sortOrder: item.sortOrder,
      createdAtMs: item.createdAtMs ?? idx,
    }),
  );
  if (!taskPool.some((item) => item.taskId === normalizedTaskId)) {
    taskPool.push(normalizedSelf);
  }

  const originSection = resolveTaskSection(normalizedSelf, sections)!;
  const grouped = groupTasksBySection(taskPool, sections);
  const originLane = grouped.get(originSection.sectionId) ?? [];
  const foundOriginIdx = originLane.findIndex((item) => item.taskId === normalizedTaskId);
  const originIndex = foundOriginIdx >= 0 ? foundOriginIdx : originLane.length;

  const taskCountsBySection = new Map<string, number>();
  for (const [secId, bucket] of grouped) {
    taskCountsBySection.set(secId, bucket.length);
  }

  const magneticHit = findMagneticSwimlane(worldPoint, sections, {
    ...options,
    taskCountsBySection: options?.taskCountsBySection ?? taskCountsBySection,
  });

  if (!magneticHit) {
    // Dropped far out in empty canvas away from all swimlanes -> snap back cleanly to original slot!
    const nextStatus = task.status;
    const putPayload: UpdateTaskInput = {
      expectedRevision: task.revision,
      sectionId: originSection.sectionId,
      updateSectionId: true,
      targetIndex: originIndex,
      sortOrder: originIndex,
      status: nextStatus,
    };
    return {
      targetSection: originSection,
      hitSection: originSection,
      nextSectionId: originSection.sectionId,
      originSectionId: originSection.sectionId,
      originIndex,
      targetIndex: originIndex,
      snappedBack: true,
      nextStatus,
      statusWillChange: false,
      previewStatus: null,
      putPayload,
    };
  }

  const targetSection = magneticHit;
  const fullTargetLane = grouped.get(targetSection.sectionId) ?? [];
  const peerRects: Rect[] = [];
  fullTargetLane.forEach((candidate, fullIdx) => {
    if (candidate.taskId === normalizedTaskId) return;
    const measured = options?.cardWorldRects?.get(candidate.taskId);
    peerRects.push(measured ?? computeFallbackTaskWorldRect(targetSection, fullIdx));
  });

  const targetIndex = computeSwimlaneTargetIndex(worldPoint.y, peerRects);
  const boundStatus = targetSection.boundStatus;
  const crossingSection = targetSection.sectionId !== originSection.sectionId;
  const nextStatus: TaskStatus =
    boundStatus !== null && (crossingSection || boundStatus !== task.status)
      ? boundStatus
      : task.status;
  const statusWillChange = nextStatus !== task.status;
  const previewStatus: TaskStatus | null = statusWillChange ? nextStatus : null;

  const putPayload: UpdateTaskInput = {
    expectedRevision: task.revision,
    sectionId: targetSection.sectionId,
    updateSectionId: true,
    targetIndex,
    sortOrder: targetIndex,
    status: nextStatus,
  };

  return {
    targetSection,
    hitSection: targetSection,
    nextSectionId: targetSection.sectionId,
    originSectionId: originSection.sectionId,
    originIndex,
    targetIndex,
    snappedBack: false,
    nextStatus,
    statusWillChange,
    previewStatus,
    putPayload,
  };
}

/**
 * Pure immutable task list reorderer that moves `movedTaskId` into `(targetSection, targetIndex)`,
 * compacts `sortOrder` (`0, 1, 2, ...`) in both source and destination swimlanes, syncs `status`
 * & `completedAtMs`, and preserves sibling `revision` numbers untouched.
 */
export function applyTaskReorder(
  tasks: readonly BoardTask[],
  movedTaskId: string,
  targetSection: BoardSection,
  targetIndex: number,
  sections: readonly BoardSection[],
  options?: { nextStatus?: TaskStatus; nowMs?: number },
): BoardTask[] {
  if (!sections.length) return [...tasks];
  const existing = tasks.find((item) => item.taskId === movedTaskId);
  if (!existing) return [...tasks];

  const nowMs = options?.nowMs ?? Date.now();
  const grouped = groupTasksBySection(tasks, sections);

  // Remove moved task from all buckets first
  for (const [secId, bucket] of grouped) {
    const filtered = bucket.filter((item) => item.taskId !== movedTaskId);
    grouped.set(secId, filtered);
  }

  const destBucket = grouped.get(targetSection.sectionId) ?? [];
  const clampedIndex = Math.max(0, Math.min(destBucket.length, Math.round(targetIndex)));
  const resolvedNextStatus: TaskStatus =
    options?.nextStatus ?? (targetSection.boundStatus ?? existing.status);
  const nextCompletedAtMs =
    resolvedNextStatus === "done" ? (existing.completedAtMs ?? nowMs) : null;

  const updatedMoved: BoardTask = {
    ...existing,
    sectionId: targetSection.sectionId,
    status: resolvedNextStatus,
    completedAtMs: nextCompletedAtMs,
    sortOrder: clampedIndex,
  };
  destBucket.splice(clampedIndex, 0, updatedMoved);
  grouped.set(targetSection.sectionId, destBucket);

  const orderedSections = [...sections].sort((a, b) => a.sortOrder - b.sortOrder);
  const result: BoardTask[] = [];
  for (const section of orderedSections) {
    const bucket = grouped.get(section.sectionId) ?? [];
    bucket.forEach((item, idx) => {
      const normalizedRect = computeFallbackTaskWorldRect(section, idx);
      result.push({
        ...item,
        sectionId: section.sectionId,
        sortOrder: idx,
        x: normalizedRect.x,
        y: normalizedRect.y,
        width: normalizedRect.width,
      });
    });
  }
  return result;
}

export function computeNextSlotInSection(
  section: BoardSection,
  existingTasks: readonly Pick<
    BoardTask,
    "taskId" | "sectionId" | "status" | "sortOrder" | "createdAtMs"
  >[],
  excludeTaskId?: string,
): { x: number; y: number; sortOrder: number; requiredSectionHeight: number } {
  const laneTasks = existingTasks.filter(
    (item) => item.sectionId === section.sectionId && item.taskId !== excludeTaskId,
  );
  const sortOrder = laneTasks.length;
  const fallback = computeFallbackTaskWorldRect(section, sortOrder);
  return {
    x: fallback.x,
    y: fallback.y,
    sortOrder,
    requiredSectionHeight: computeEffectiveSectionHeight(section, sortOrder + 1),
  };
}

export function computeFitViewport(
  viewportWidth: number,
  viewportHeight: number,
  sections: readonly BoardSection[],
  tasks: readonly BoardTask[],
  notes: readonly StickyNote[],
  measuredSectionHeights?: ReadonlyMap<string, number> | Record<string, number>,
): CanvasViewport {
  const grouped = groupTasksBySection(tasks, sections);
  const rects: Rect[] = [
    ...sections.map((s) => ({
      x: s.x,
      y: s.y,
      width: s.width,
      height: computeEffectiveSectionHeight(
        s,
        grouped.get(s.sectionId)?.length ?? 0,
        measuredSectionHeights,
      ),
    })),
    ...(sections.length === 0
      ? tasks.map((t) => ({
          x: t.x,
          y: t.y,
          width: t.width || DEFAULT_TASK_WIDTH,
          height: t.height || DEFAULT_TASK_HEIGHT,
        }))
      : []),
    ...notes.map((n) => ({
      x: n.x,
      y: n.y,
      width: n.width || 220,
      height: n.height || 150,
    })),
  ];

  if (!rects.length || viewportWidth <= 0 || viewportHeight <= 0) {
    return { panX: 24, panY: 20, zoom: 1 };
  }

  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  for (const r of rects) {
    minX = Math.min(minX, r.x);
    minY = Math.min(minY, r.y);
    maxX = Math.max(maxX, r.x + r.width);
    maxY = Math.max(maxY, r.y + r.height);
  }

  const padding = 32;
  const contentWidth = Math.max(200, maxX - minX);
  const contentHeight = Math.max(160, maxY - minY);
  const scaleX = (viewportWidth - padding * 2) / contentWidth;
  const scaleY = (viewportHeight - padding * 2) / contentHeight;
  const zoom = clampZoom(Math.min(1, scaleX, scaleY));

  const panX = Math.round((viewportWidth - contentWidth * zoom) / 2 - minX * zoom);
  const panY = Math.round(
    Math.max(14, (viewportHeight - contentHeight * zoom) / 2) - minY * zoom,
  );
  return { panX, panY, zoom };
}

export function computeFocusTaskViewport(
  taskRect: Pick<Rect, "x" | "y" | "width" | "height">,
  viewportWidth: number,
  viewportHeight: number,
  preferredZoom = 1,
): CanvasViewport {
  const zoom = clampZoom(Math.max(0.85, Math.min(1.15, preferredZoom)));
  const w = taskRect.width > 0 ? taskRect.width : DEFAULT_TASK_WIDTH;
  const h = taskRect.height > 0 ? taskRect.height : DEFAULT_TASK_HEIGHT;
  const centerX = taskRect.x + w / 2;
  const centerY = taskRect.y + h / 2;
  return {
    zoom,
    panX: Math.round(viewportWidth / 2 - centerX * zoom),
    panY: Math.round(viewportHeight / 2 - centerY * zoom),
  };
}

export function computeEdgeBezierPath(
  fromTask: Pick<Rect, "x" | "y" | "width" | "height">,
  toTask: Pick<Rect, "x" | "y" | "width" | "height">,
): EdgeBezierGeometry {
  const fromW = fromTask.width > 0 ? fromTask.width : DEFAULT_TASK_WIDTH;
  const fromH = fromTask.height > 0 ? fromTask.height : DEFAULT_TASK_HEIGHT;
  const toW = toTask.width > 0 ? toTask.width : DEFAULT_TASK_WIDTH;
  const toH = toTask.height > 0 ? toTask.height : DEFAULT_TASK_HEIGHT;

  const fromCenterX = fromTask.x + fromW / 2;
  const fromCenterY = fromTask.y + fromH / 2;
  const toCenterX = toTask.x + toW / 2;
  const toCenterY = toTask.y + toH / 2;

  const dx = toCenterX - fromCenterX;
  const dy = toCenterY - fromCenterY;

  let fromX: number;
  let fromY: number;
  let toX: number;
  let toY: number;
  let c1X: number;
  let c1Y: number;
  let c2X: number;
  let c2Y: number;

  if (Math.abs(dx) >= Math.abs(dy) * 0.65) {
    if (dx >= 0) {
      fromX = fromTask.x + fromW;
      fromY = fromCenterY;
      toX = toTask.x;
      toY = toCenterY;
      const bend = Math.max(54, Math.min(180, Math.abs(toX - fromX) * 0.48));
      c1X = fromX + bend;
      c1Y = fromY;
      c2X = toX - bend;
      c2Y = toY;
    } else {
      fromX = fromTask.x;
      fromY = fromCenterY;
      toX = toTask.x + toW;
      toY = toCenterY;
      const bend = Math.max(54, Math.min(180, Math.abs(toX - fromX) * 0.48));
      c1X = fromX - bend;
      c1Y = fromY;
      c2X = toX + bend;
      c2Y = toY;
    }
  } else if (dy >= 0) {
    fromX = fromCenterX;
    fromY = fromTask.y + fromH;
    toX = toCenterX;
    toY = toTask.y;
    const bend = Math.max(44, Math.min(150, Math.abs(toY - fromY) * 0.48));
    c1X = fromX;
    c1Y = fromY + bend;
    c2X = toX;
    c2Y = toY - bend;
  } else {
    fromX = fromCenterX;
    fromY = fromTask.y;
    toX = toCenterX;
    toY = toTask.y + toH;
    const bend = Math.max(44, Math.min(150, Math.abs(toY - fromY) * 0.48));
    c1X = fromX;
    c1Y = fromY - bend;
    c2X = toX;
    c2Y = toY + bend;
  }

  const midX = Math.round(0.125 * fromX + 0.375 * c1X + 0.375 * c2X + 0.125 * toX);
  const midY = Math.round(0.125 * fromY + 0.375 * c1Y + 0.375 * c2Y + 0.125 * toY);
  const d = `M ${Math.round(fromX)} ${Math.round(fromY)} C ${Math.round(c1X)} ${Math.round(c1Y)}, ${Math.round(c2X)} ${Math.round(c2Y)}, ${Math.round(toX)} ${Math.round(toY)}`;

  return { d, fromX, fromY, toX, toY, midX, midY };
}

export function isTaskOverdue(
  task: Pick<BoardTask, "dueAtMs" | "status">,
  nowMs = Date.now(),
): boolean {
  if (task.dueAtMs === null || !Number.isFinite(task.dueAtMs) || task.dueAtMs <= 0) {
    return false;
  }
  if (task.status === "done" || task.status === "cancelled") {
    return false;
  }
  return task.dueAtMs < nowMs;
}

export function formatTaskChipTime(
  timestampMs: number | null | undefined,
  locale: DesktopLocaleCode,
  timeZone: string,
): string {
  if (timestampMs === null || timestampMs === undefined || !Number.isFinite(timestampMs)) {
    return "";
  }
  const resolvedZone = resolveDesktopTimeZone(timeZone);
  return new Intl.DateTimeFormat(locale, {
    timeZone: resolvedZone,
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
    hourCycle: "h23",
  }).format(new Date(timestampMs));
}

export function formatDurationBadge(
  estimatedMinutes: number | null | undefined,
  locale: DesktopLocaleCode,
): string {
  if (
    estimatedMinutes === null ||
    estimatedMinutes === undefined ||
    !Number.isFinite(estimatedMinutes) ||
    estimatedMinutes <= 0
  ) {
    return "";
  }
  const mins = Math.round(estimatedMinutes);
  if (mins < 60) {
    return locale === "en-US" ? `${mins}m` : `${mins}m`;
  }
  const hours = Math.floor(mins / 60);
  const rem = mins % 60;
  return rem > 0 ? `${hours}h ${rem}m` : `${hours}h`;
}

export function msToDatetimeLocalInput(
  timestampMs: number | null | undefined,
  timeZone: string,
): string {
  if (timestampMs === null || timestampMs === undefined || !Number.isFinite(timestampMs)) {
    return "";
  }
  return formatUtcToDatetimeLocal(timestampMs, resolveDesktopTimeZone(timeZone));
}

export function datetimeLocalInputToMs(
  localValue: string | null | undefined,
  timeZone: string,
): number | null {
  if (!localValue || !localValue.trim()) {
    return null;
  }
  const iso = parseDatetimeLocalToUtcIso(localValue, resolveDesktopTimeZone(timeZone));
  if (!iso) return null;
  const ms = Date.parse(iso);
  return Number.isFinite(ms) ? ms : null;
}

export function isMcpProvenance(
  entity: Pick<BoardTask, "createdBy" | "updatedBy">,
): boolean {
  return entity.createdBy.startsWith("mcp:") || entity.updatedBy.startsWith("mcp:");
}

export function getMcpActor(
  entity: Pick<BoardTask, "createdBy" | "updatedBy">,
): string | null {
  if (entity.updatedBy.startsWith("mcp:")) return entity.updatedBy;
  if (entity.createdBy.startsWith("mcp:")) return entity.createdBy;
  return null;
}

export function detectImageMagicMime(
  bytes: Uint8Array,
): "image/png" | "image/jpeg" | "image/gif" | "image/webp" | null {
  if (bytes.byteLength < 8) return null;
  if (
    bytes[0] === 0x89 &&
    bytes[1] === 0x50 &&
    bytes[2] === 0x4e &&
    bytes[3] === 0x47 &&
    bytes[4] === 0x0d &&
    bytes[5] === 0x0a &&
    bytes[6] === 0x1a &&
    bytes[7] === 0x0a
  ) {
    return "image/png";
  }
  if (bytes[0] === 0xff && bytes[1] === 0xd8 && bytes[2] === 0xff) {
    return "image/jpeg";
  }
  if (
    bytes[0] === 0x47 &&
    bytes[1] === 0x49 &&
    bytes[2] === 0x46 &&
    bytes[3] === 0x38 &&
    (bytes[4] === 0x37 || bytes[4] === 0x39) &&
    bytes[5] === 0x61
  ) {
    return "image/gif";
  }
  if (
    bytes.byteLength >= 12 &&
    bytes[0] === 0x52 &&
    bytes[1] === 0x49 &&
    bytes[2] === 0x46 &&
    bytes[3] === 0x46 &&
    bytes[8] === 0x57 &&
    bytes[9] === 0x45 &&
    bytes[10] === 0x42 &&
    bytes[11] === 0x50
  ) {
    return "image/webp";
  }
  return null;
}

export function validateImageBytes(bytes: Uint8Array): ImageValidationResult {
  if (bytes.byteLength === 0) {
    return { ok: false, reason: "image_empty" };
  }
  if (bytes.byteLength > MAX_IMAGE_BYTES) {
    return { ok: false, reason: "image_too_large" };
  }
  const detectedMime = detectImageMagicMime(bytes);
  if (!detectedMime) {
    return { ok: false, reason: "image_invalid_format" };
  }
  return { ok: true, detectedMime };
}

export interface TaskFilterCriteria {
  query?: string;
  status?: TaskStatus | "all";
  priority?: TaskPriority | "all";
  overdueOnly?: boolean;
  nowMs?: number;
}

export function filterTasks(
  tasks: readonly BoardTask[],
  criteria: TaskFilterCriteria,
): BoardTask[] {
  const q = (criteria.query ?? "").trim().toLowerCase();
  const status = criteria.status ?? "all";
  const priority = criteria.priority ?? "all";
  const overdueOnly = criteria.overdueOnly === true;
  const nowMs = criteria.nowMs ?? Date.now();

  return tasks.filter((task) => {
    if (status !== "all" && task.status !== status) return false;
    if (priority !== "all" && task.priority !== priority) return false;
    if (overdueOnly && !isTaskOverdue(task, nowMs)) return false;
    if (!q) return true;
    if (task.title.toLowerCase().includes(q)) return true;
    if (task.description.toLowerCase().includes(q)) return true;
    if (task.tags.some((tag) => tag.toLowerCase().includes(q))) return true;
    if (task.checklist.some((item) => item.text.toLowerCase().includes(q))) return true;
    return false;
  });
}

export function parseTagsCsv(raw: string): string[] {
  const seen = new Set<string>();
  const tags: string[] = [];
  for (const part of raw.split(/[,，]/)) {
    const trimmed = part.trim();
    if (!trimmed) continue;
    const key = trimmed.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    tags.push(trimmed.slice(0, 40));
    if (tags.length >= 12) break;
  }
  return tags;
}

export function isValidOptionalHttpUrl(raw: string | null | undefined): boolean {
  if (!raw || !raw.trim()) return true;
  try {
    const parsed = new URL(raw.trim());
    return parsed.protocol === "http:" || parsed.protocol === "https:";
  } catch {
    return false;
  }
}

export function parseBoardIntent(raw: unknown): BoardLaunchIntent | null {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) return null;
  const record = raw as Record<string, unknown>;
  const payload =
    record.payload && typeof record.payload === "object" && !Array.isArray(record.payload)
      ? (record.payload as Record<string, unknown>)
      : record;
  const intentName =
    typeof record.intent === "string"
      ? record.intent
      : typeof record.kind === "string"
        ? record.kind
        : "";

  const workspaceId =
    typeof payload.workspaceId === "string" && payload.workspaceId.trim()
      ? payload.workspaceId.trim()
      : typeof record.workspaceId === "string" && record.workspaceId.trim()
        ? record.workspaceId.trim()
        : undefined;
  const taskId =
    typeof payload.taskId === "string" && payload.taskId.trim()
      ? payload.taskId.trim()
      : typeof record.taskId === "string" && record.taskId.trim()
        ? record.taskId.trim()
        : undefined;

  if ((intentName === "focus-task" || taskId) && taskId) {
    return {
      kind: "focus-task",
      ...(workspaceId ? { workspaceId } : {}),
      taskId,
    };
  }
  if ((intentName === "open-workspace" || workspaceId) && workspaceId) {
    return {
      kind: "open-workspace",
      workspaceId,
    };
  }
  return null;
}
