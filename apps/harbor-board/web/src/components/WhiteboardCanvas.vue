<script setup lang="ts">
import {
  AppIcon,
  EmptyState,
  EnumTag,
  useDesktopFormatters,
  type DesktopEnumDictionaries,
} from "@mistyberry/desktop-sdk";
import {
  computed,
  nextTick,
  onBeforeUnmount,
  onMounted,
  ref,
  watch,
  type ComponentPublicInstance,
} from "vue";
import {
  DOCKED_CARD_PADDING_X,
  clampSectionHeight,
  clampSectionWidth,
  clampZoom,
  computeDragDropOutcome,
  computeEdgeBezierPath,
  computeFallbackTaskWorldRect,
  computeFitViewport,
  computeFocusTaskViewport,
  formatDurationBadge,
  formatTaskChipTime,
  getMcpActor,
  groupTasksBySection,
  isMcpProvenance,
  isTaskOverdue,
  resolveTaskSection,
  zoomAroundPoint,
  type CanvasViewport,
  type DragDropOutcome,
  type Rect,
} from "../boardDomain";
import { getEdgeKindLabel, getTaskStatusLabel, t } from "../i18n";
import type { ImageBlobCache } from "../imageBlobCache";
import type {
  BoardEdge,
  BoardSection,
  BoardTask,
  EdgeKind,
  StickyNote,
  TaskStatus,
} from "../types";

const props = defineProps<{
  sections: readonly BoardSection[];
  tasks: readonly BoardTask[];
  allTasksCount: number;
  notes: readonly StickyNote[];
  edges: readonly BoardEdge[];
  imageCache: ImageBlobCache;
  dictionaries: DesktopEnumDictionaries;
  viewport: CanvasViewport;
  focusedTaskId: string | null;
  linkMode: boolean;
  linkKind: EdgeKind;
  linkSourceTaskId: string | null;
  nowMs: number;
}>();

const emit = defineEmits<{
  "update:viewport": [next: CanvasViewport];
  openTask: [task: BoardTask];
  createTaskInSection: [sectionId: string];
  quickToggleDone: [task: BoardTask];
  dropTask: [task: BoardTask, outcome: DragDropOutcome];
  editSection: [section: BoardSection];
  moveSection: [sectionId: string, x: number, y: number];
  resizeSection: [sectionId: string, width: number, height: number];
  editNote: [note: StickyNote];
  moveNote: [noteId: string, x: number, y: number];
  deleteNote: [note: StickyNote];
  createEdge: [fromTaskId: string, toTaskId: string, kind: EdgeKind];
  deleteEdge: [edgeId: string];
  linkPickTask: [taskId: string];
  cancelLinkMode: [];
}>();

const { locale, resolvedTimeZone } = useDesktopFormatters();
const containerRef = ref<HTMLElement>();
const spacePressed = ref(false);

interface RelativeCardBox {
  sectionId: string;
  left: number;
  top: number;
  width: number;
  height: number;
}

const sectionElMap = new Map<string, HTMLElement>();
const cardElMap = new Map<string, HTMLElement>();
const measuredSectionHeights = ref<Record<string, number>>({});
const measuredCardRelativeRects = ref<Record<string, RelativeCardBox>>({});
let elementResizeObserver: ResizeObserver | undefined;
let measureQueued = false;

type ActiveInteraction =
  | {
      kind: "pan";
      startClientX: number;
      startClientY: number;
      originPanX: number;
      originPanY: number;
    }
  | {
      kind: "task";
      task: BoardTask;
      startClientX: number;
      startClientY: number;
      pointerWorldX: number;
      pointerWorldY: number;
      originCardX: number;
      originCardY: number;
      previewX: number;
      previewY: number;
      snapshotCardRects: Map<string, Rect>;
      snapshotSectionHeights: Record<string, number>;
      moved: boolean;
    }
  | {
      kind: "section-move";
      section: BoardSection;
      startClientX: number;
      startClientY: number;
      originX: number;
      originY: number;
      currentX: number;
      currentY: number;
      moved: boolean;
    }
  | {
      kind: "section-resize";
      section: BoardSection;
      startClientX: number;
      startClientY: number;
      originW: number;
      originH: number;
      currentW: number;
      currentH: number;
      moved: boolean;
    }
  | {
      kind: "note-move";
      note: StickyNote;
      startClientX: number;
      startClientY: number;
      originX: number;
      originY: number;
      currentX: number;
      currentY: number;
      moved: boolean;
    }
  | {
      kind: "port-link";
      fromTask: BoardTask;
      worldX: number;
      worldY: number;
      hoverTaskId: string | null;
    };

const interaction = ref<ActiveInteraction | null>(null);

function resolveHtmlElement(raw: Element | ComponentPublicInstance | null): HTMLElement | null {
  if (!raw) return null;
  if (raw instanceof HTMLElement) return raw;
  if ("$el" in raw && raw.$el instanceof HTMLElement) return raw.$el;
  return null;
}

function setSectionRef(sectionId: string, raw: Element | ComponentPublicInstance | null) {
  const prev = sectionElMap.get(sectionId);
  const el = resolveHtmlElement(raw);
  if (prev === el) return;
  if (prev) {
    elementResizeObserver?.unobserve(prev);
    sectionElMap.delete(sectionId);
  }
  if (el) {
    sectionElMap.set(sectionId, el);
    elementResizeObserver?.observe(el);
    scheduleLayoutMeasure();
  }
}

function setCardRef(taskId: string, raw: Element | ComponentPublicInstance | null) {
  const prev = cardElMap.get(taskId);
  const el = resolveHtmlElement(raw);
  if (prev === el) return;
  if (prev) {
    elementResizeObserver?.unobserve(prev);
    cardElMap.delete(taskId);
  }
  if (el) {
    cardElMap.set(taskId, el);
    elementResizeObserver?.observe(el);
    scheduleLayoutMeasure();
  }
}

function measureSwimlaneLayout() {
  measureQueued = false;

  let heightsChanged = false;
  const nextHeights: Record<string, number> = {};
  for (const [sectionId, secEl] of sectionElMap) {
    const h = secEl.offsetHeight;
    if (h > 0) {
      nextHeights[sectionId] = h;
      if (Math.abs((measuredSectionHeights.value[sectionId] ?? 0) - h) >= 0.5) {
        heightsChanged = true;
      }
    }
  }
  if (
    heightsChanged ||
    Object.keys(nextHeights).length !== Object.keys(measuredSectionHeights.value).length
  ) {
    measuredSectionHeights.value = nextHeights;
  }

  let cardsChanged = false;
  const nextCards: Record<string, RelativeCardBox> = {};
  for (const [taskId, cardEl] of cardElMap) {
    const w = cardEl.offsetWidth;
    const h = cardEl.offsetHeight;
    if (w <= 0 || h <= 0) continue;

    const swimlaneEl = cardEl.closest<HTMLElement>(".wb-swimlane");
    const sectionId = swimlaneEl?.getAttribute("data-section-id") ?? "";
    if (!swimlaneEl || !sectionId) continue;

    let left = 0;
    let top = 0;
    let cursor: HTMLElement | null = cardEl;
    while (cursor && cursor !== swimlaneEl) {
      left += cursor.offsetLeft;
      top += cursor.offsetTop;
      const parent = cursor.offsetParent as HTMLElement | null;
      if (parent && parent !== swimlaneEl) {
        left += parent.clientLeft;
        top += parent.clientTop;
      }
      cursor = parent;
    }
    left += swimlaneEl.clientLeft;
    top += swimlaneEl.clientTop;

    const box: RelativeCardBox = { sectionId, left, top, width: w, height: h };
    nextCards[taskId] = box;
    const prev = measuredCardRelativeRects.value[taskId];
    if (
      !prev ||
      prev.sectionId !== box.sectionId ||
      Math.abs(prev.left - box.left) >= 0.5 ||
      Math.abs(prev.top - box.top) >= 0.5 ||
      Math.abs(prev.width - box.width) >= 0.5 ||
      Math.abs(prev.height - box.height) >= 0.5
    ) {
      cardsChanged = true;
    }
  }
  if (
    cardsChanged ||
    Object.keys(nextCards).length !== Object.keys(measuredCardRelativeRects.value).length
  ) {
    measuredCardRelativeRects.value = nextCards;
  }
}

function scheduleLayoutMeasure() {
  if (measureQueued) return;
  measureQueued = true;
  void nextTick(() => {
    measureSwimlaneLayout();
  });
}

watch(
  () => props.tasks,
  (tasks) => {
    for (const task of tasks) {
      const cover = task.images[0];
      if (cover) {
        void props.imageCache.ensureLoaded(cover);
      }
    }
    scheduleLayoutMeasure();
  },
  { immediate: true, deep: true },
);

watch(
  () => props.sections,
  () => {
    scheduleLayoutMeasure();
  },
  { deep: true },
);

function getContainerSize(): { width: number; height: number } {
  const rect = containerRef.value?.getBoundingClientRect();
  return {
    width: rect && rect.width > 0 ? rect.width : 980,
    height: rect && rect.height > 0 ? rect.height : 640,
  };
}

const effectiveSections = computed<BoardSection[]>(() => {
  const active = interaction.value;
  return props.sections.map((section) => {
    if (active?.kind === "section-move" && active.section.sectionId === section.sectionId) {
      return { ...section, x: active.currentX, y: active.currentY };
    }
    if (active?.kind === "section-resize" && active.section.sectionId === section.sectionId) {
      return { ...section, width: active.currentW, height: active.currentH };
    }
    return section;
  });
});

const tasksBySectionMap = computed<Map<string, BoardTask[]>>(() =>
  groupTasksBySection(props.tasks, effectiveSections.value),
);

const sectionTaskCounts = computed<Record<string, number>>(() => {
  const counts: Record<string, number> = {};
  for (const [secId, list] of tasksBySectionMap.value) {
    counts[secId] = list.length;
  }
  return counts;
});

const cardWorldRectMap = computed<Map<string, Rect>>(() => {
  const map = new Map<string, Rect>();
  const relMap = measuredCardRelativeRects.value;
  for (const section of effectiveSections.value) {
    const laneTasks = tasksBySectionMap.value.get(section.sectionId) ?? [];
    laneTasks.forEach((task, idx) => {
      const rel = relMap[task.taskId];
      if (rel && rel.sectionId === section.sectionId && rel.width > 0 && rel.height > 0) {
        map.set(task.taskId, {
          x: section.x + rel.left,
          y: section.y + rel.top,
          width: rel.width,
          height: rel.height,
        });
      } else {
        map.set(task.taskId, computeFallbackTaskWorldRect(section, idx));
      }
    });
  }
  return map;
});

function fitToContent() {
  const { width, height } = getContainerSize();
  emit(
    "update:viewport",
    computeFitViewport(
      width,
      height,
      effectiveSections.value,
      props.tasks,
      props.notes,
      measuredSectionHeights.value,
    ),
  );
}

function focusOnTask(task: BoardTask) {
  const { width, height } = getContainerSize();
  const measuredRect = cardWorldRectMap.value.get(task.taskId);
  let targetRect = measuredRect;
  if (!targetRect) {
    const sec = resolveTaskSection(task, effectiveSections.value);
    targetRect = sec
      ? computeFallbackTaskWorldRect(sec, task.sortOrder ?? 0)
      : { x: task.x, y: task.y, width: task.width, height: task.height };
  }
  emit(
    "update:viewport",
    computeFocusTaskViewport(targetRect, width, height, props.viewport.zoom),
  );
}

defineExpose({
  fitToContent,
  focusOnTask,
  getContainerSize,
});

function clientToWorld(clientX: number, clientY: number): { x: number; y: number } {
  const rect = containerRef.value?.getBoundingClientRect();
  const localX = clientX - (rect?.left ?? 0);
  const localY = clientY - (rect?.top ?? 0);
  return {
    x: (localX - props.viewport.panX) / props.viewport.zoom,
    y: (localY - props.viewport.panY) / props.viewport.zoom,
  };
}

const effectiveNotes = computed<StickyNote[]>(() => {
  const active = interaction.value;
  if (active?.kind !== "note-move" || !active.moved) return [...props.notes];
  return props.notes.map((note) =>
    note.noteId === active.note.noteId
      ? { ...note, x: active.currentX, y: active.currentY }
      : note,
  );
});

const activeDragOutcome = computed<DragDropOutcome | null>(() => {
  const active = interaction.value;
  if (active?.kind !== "task" || !active.moved || !effectiveSections.value.length) {
    return null;
  }
  return computeDragDropOutcome(
    active.task,
    { x: active.pointerWorldX, y: active.pointerWorldY },
    effectiveSections.value,
    props.tasks,
    {
      cardWorldRects: active.snapshotCardRects,
      sectionHeights: active.snapshotSectionHeights,
    },
  );
});

type SectionRenderEntry =
  | { kind: "task"; key: string; task: BoardTask; isDragSource: boolean }
  | {
      kind: "drop-slot";
      key: string;
      previewStatus: TaskStatus | null;
      snappedBack: boolean;
      sectionName: string;
    };

const sectionRenderEntriesMap = computed<Map<string, SectionRenderEntry[]>>(() => {
  const out = new Map<string, SectionRenderEntry[]>();
  const active = interaction.value;
  const isTaskDragging = active?.kind === "task" && active.moved;
  const draggedTaskId = isTaskDragging ? active.task.taskId : null;
  const outcome = activeDragOutcome.value;

  for (const section of effectiveSections.value) {
    const laneTasks = tasksBySectionMap.value.get(section.sectionId) ?? [];
    if (!isTaskDragging || !outcome || outcome.targetSection.sectionId !== section.sectionId) {
      out.set(
        section.sectionId,
        laneTasks.map((task) => ({
          kind: "task",
          key: task.taskId,
          task,
          isDragSource: task.taskId === draggedTaskId,
        })),
      );
      continue;
    }

    const entries: SectionRenderEntry[] = [];
    const targetIdx = outcome.targetIndex;
    let slotInserted = false;
    let peerCursor = 0;

    for (const task of laneTasks) {
      const isDragSource = task.taskId === draggedTaskId;
      if (!slotInserted && peerCursor === targetIdx) {
        entries.push({
          kind: "drop-slot",
          key: `drop-slot-${section.sectionId}`,
          previewStatus: outcome.previewStatus,
          snappedBack: outcome.snappedBack,
          sectionName: section.name,
        });
        slotInserted = true;
      }
      entries.push({
        kind: "task",
        key: task.taskId,
        task,
        isDragSource,
      });
      if (!isDragSource) {
        peerCursor += 1;
      }
    }

    if (!slotInserted) {
      entries.push({
        kind: "drop-slot",
        key: `drop-slot-${section.sectionId}`,
        previewStatus: outcome.previewStatus,
        snappedBack: outcome.snappedBack,
        sectionName: section.name,
      });
    }

    out.set(section.sectionId, entries);
  }
  return out;
});

const dragPreviewGeometry = computed(() => {
  const active = interaction.value;
  if (active?.kind !== "task" || !active.moved) return null;
  const targetSec =
    activeDragOutcome.value?.targetSection ??
    resolveTaskSection(active.task, effectiveSections.value);
  const innerWidth = Math.max(180, (targetSec?.width ?? 312) - DOCKED_CARD_PADDING_X * 2 - 2);
  return {
    task: active.task,
    x: active.previewX,
    y: active.previewY,
    width: innerWidth,
    outcome: activeDragOutcome.value,
  };
});

const taskMap = computed(() => {
  const map = new Map<string, BoardTask>();
  for (const task of props.tasks) {
    map.set(task.taskId, task);
  }
  return map;
});

const renderedEdges = computed(() => {
  const list: Array<{
    edge: BoardEdge;
    geometry: ReturnType<typeof computeEdgeBezierPath>;
    upstreamBlocked: boolean;
  }> = [];
  for (const edge of props.edges) {
    const fromTask = taskMap.value.get(edge.fromTaskId);
    const toTask = taskMap.value.get(edge.toTaskId);
    const fromRect = cardWorldRectMap.value.get(edge.fromTaskId);
    const toRect = cardWorldRectMap.value.get(edge.toTaskId);
    if (!fromTask || !toTask || !fromRect || !toRect) continue;
    list.push({
      edge,
      geometry: computeEdgeBezierPath(fromRect, toRect),
      upstreamBlocked: edge.kind === "depends_on" && fromTask.status !== "done",
    });
  }
  return list;
});

const portDraftCurve = computed<string | null>(() => {
  const active = interaction.value;
  if (active?.kind !== "port-link") return null;
  const fromRect = cardWorldRectMap.value.get(active.fromTask.taskId);
  if (!fromRect) return null;
  const fromX = fromRect.x + fromRect.width;
  const fromY = fromRect.y + fromRect.height / 2;
  const toX = active.worldX;
  const toY = active.worldY;
  const bend = Math.max(48, Math.abs(toX - fromX) * 0.45);
  return `M ${Math.round(fromX)} ${Math.round(fromY)} C ${Math.round(fromX + bend)} ${Math.round(fromY)}, ${Math.round(toX - bend)} ${Math.round(toY)}, ${Math.round(toX)} ${Math.round(toY)}`;
});

const worldTransformStyle = computed(() => ({
  transform: `translate3d(${props.viewport.panX}px, ${props.viewport.panY}px, 0) scale(${props.viewport.zoom})`,
}));

function startPan(clientX: number, clientY: number) {
  interaction.value = {
    kind: "pan",
    startClientX: clientX,
    startClientY: clientY,
    originPanX: props.viewport.panX,
    originPanY: props.viewport.panY,
  };
}

function handleCanvasPointerDown(event: PointerEvent) {
  if (event.button === 1 || (event.button === 0 && spacePressed.value)) {
    event.preventDefault();
    startPan(event.clientX, event.clientY);
    return;
  }
  if (event.button !== 0) return;
  const target = event.target as HTMLElement | null;
  if (
    target &&
    target.closest(
      ".wb-task-card, .wb-swimlane-header, .wb-swimlane-resize, .wb-sticky-note, .wb-edge-pill, button, input, select, textarea",
    )
  ) {
    return;
  }
  startPan(event.clientX, event.clientY);
}

function handleWheel(event: WheelEvent) {
  if (event.ctrlKey || event.metaKey) {
    event.preventDefault();
    const rect = containerRef.value?.getBoundingClientRect();
    const anchorX = event.clientX - (rect?.left ?? 0);
    const anchorY = event.clientY - (rect?.top ?? 0);
    const factor = event.deltaY < 0 ? 1.1 : 0.9;
    emit(
      "update:viewport",
      zoomAroundPoint(props.viewport, props.viewport.zoom * factor, anchorX, anchorY),
    );
    return;
  }
  event.preventDefault();
  emit("update:viewport", {
    zoom: clampZoom(props.viewport.zoom),
    panX: Math.round(props.viewport.panX - event.deltaX),
    panY: Math.round(props.viewport.panY - event.deltaY),
  });
}

function handleTaskPointerDown(event: PointerEvent, task: BoardTask) {
  if (event.button === 1 || spacePressed.value) {
    event.preventDefault();
    startPan(event.clientX, event.clientY);
    return;
  }
  if (event.button !== 0) return;
  const target = event.target as HTMLElement | null;
  if (target?.closest("button, input, a, .wb-card-port")) return;

  if (props.linkMode) {
    event.stopPropagation();
    emit("linkPickTask", task.taskId);
    return;
  }

  event.stopPropagation();
  measureSwimlaneLayout();
  const snapshotCardRects = new Map(cardWorldRectMap.value);
  const snapshotSectionHeights = { ...measuredSectionHeights.value };
  const resolvedSec = resolveTaskSection(task, effectiveSections.value);
  const originRect =
    snapshotCardRects.get(task.taskId) ??
    (resolvedSec
      ? computeFallbackTaskWorldRect(resolvedSec, task.sortOrder ?? 0)
      : { x: task.x, y: task.y, width: 280, height: 136 });
  const startWorld = clientToWorld(event.clientX, event.clientY);

  interaction.value = {
    kind: "task",
    task,
    startClientX: event.clientX,
    startClientY: event.clientY,
    pointerWorldX: startWorld.x,
    pointerWorldY: startWorld.y,
    originCardX: originRect.x,
    originCardY: originRect.y,
    previewX: originRect.x,
    previewY: originRect.y,
    snapshotCardRects,
    snapshotSectionHeights,
    moved: false,
  };
}

function handlePortPointerDown(event: PointerEvent, task: BoardTask) {
  if (event.button !== 0) return;
  event.stopPropagation();
  event.preventDefault();
  measureSwimlaneLayout();
  const pt = clientToWorld(event.clientX, event.clientY);
  interaction.value = {
    kind: "port-link",
    fromTask: task,
    worldX: pt.x,
    worldY: pt.y,
    hoverTaskId: null,
  };
}

function handleSectionHeaderPointerDown(event: PointerEvent, section: BoardSection) {
  if (event.button !== 0 || spacePressed.value) return;
  const target = event.target as HTMLElement | null;
  if (target?.closest("button")) return;
  event.stopPropagation();
  interaction.value = {
    kind: "section-move",
    section,
    startClientX: event.clientX,
    startClientY: event.clientY,
    originX: section.x,
    originY: section.y,
    currentX: section.x,
    currentY: section.y,
    moved: false,
  };
}

function handleSectionResizePointerDown(event: PointerEvent, section: BoardSection) {
  if (event.button !== 0) return;
  event.stopPropagation();
  event.preventDefault();
  interaction.value = {
    kind: "section-resize",
    section,
    startClientX: event.clientX,
    startClientY: event.clientY,
    originW: section.width,
    originH: section.height,
    currentW: section.width,
    currentH: section.height,
    moved: false,
  };
}

function handleNotePointerDown(event: PointerEvent, note: StickyNote) {
  if (event.button !== 0 || spacePressed.value) return;
  const target = event.target as HTMLElement | null;
  if (target?.closest("button")) return;
  event.stopPropagation();
  interaction.value = {
    kind: "note-move",
    note,
    startClientX: event.clientX,
    startClientY: event.clientY,
    originX: note.x,
    originY: note.y,
    currentX: note.x,
    currentY: note.y,
    moved: false,
  };
}

function onWindowPointerMove(event: PointerEvent) {
  const active = interaction.value;
  if (!active) return;

  if (active.kind === "pan") {
    const dx = event.clientX - active.startClientX;
    const dy = event.clientY - active.startClientY;
    emit("update:viewport", {
      zoom: props.viewport.zoom,
      panX: Math.round(active.originPanX + dx),
      panY: Math.round(active.originPanY + dy),
    });
    return;
  }

  const dxScreen = event.clientX - ("startClientX" in active ? active.startClientX : 0);
  const dyScreen = event.clientY - ("startClientY" in active ? active.startClientY : 0);
  const dist = Math.hypot(dxScreen, dyScreen);

  if (active.kind === "task") {
    if (!active.moved && dist <= 4) return;
    active.moved = true;
    const pt = clientToWorld(event.clientX, event.clientY);
    active.pointerWorldX = pt.x;
    active.pointerWorldY = pt.y;
    active.previewX = Math.round(active.originCardX + dxScreen / props.viewport.zoom);
    active.previewY = Math.round(active.originCardY + dyScreen / props.viewport.zoom);
    return;
  }

  if (active.kind === "section-move") {
    if (!active.moved && dist <= 4) return;
    active.moved = true;
    active.currentX = Math.round(active.originX + dxScreen / props.viewport.zoom);
    active.currentY = Math.round(active.originY + dyScreen / props.viewport.zoom);
    return;
  }

  if (active.kind === "section-resize") {
    active.moved = true;
    active.currentW = clampSectionWidth(active.originW + dxScreen / props.viewport.zoom);
    active.currentH = clampSectionHeight(active.originH + dyScreen / props.viewport.zoom);
    scheduleLayoutMeasure();
    return;
  }

  if (active.kind === "note-move") {
    if (!active.moved && dist <= 4) return;
    active.moved = true;
    active.currentX = Math.round(active.originX + dxScreen / props.viewport.zoom);
    active.currentY = Math.round(active.originY + dyScreen / props.viewport.zoom);
    return;
  }

  if (active.kind === "port-link") {
    const pt = clientToWorld(event.clientX, event.clientY);
    active.worldX = pt.x;
    active.worldY = pt.y;
    let hovered: string | null = null;
    for (const candidate of props.tasks) {
      if (candidate.taskId === active.fromTask.taskId) continue;
      const rect = cardWorldRectMap.value.get(candidate.taskId);
      if (!rect) continue;
      if (
        pt.x >= rect.x &&
        pt.x <= rect.x + rect.width &&
        pt.y >= rect.y &&
        pt.y <= rect.y + rect.height
      ) {
        hovered = candidate.taskId;
        break;
      }
    }
    active.hoverTaskId = hovered;
  }
}

function onWindowPointerUp() {
  const active = interaction.value;
  if (!active) return;

  if (active.kind === "task") {
    if (!active.moved) {
      interaction.value = null;
      emit("openTask", active.task);
      return;
    }
    if (!effectiveSections.value.length) {
      interaction.value = null;
      return;
    }
    const outcome = computeDragDropOutcome(
      active.task,
      { x: active.pointerWorldX, y: active.pointerWorldY },
      effectiveSections.value,
      props.tasks,
      {
        cardWorldRects: active.snapshotCardRects,
        sectionHeights: active.snapshotSectionHeights,
      },
    );
    interaction.value = null;
    emit("dropTask", active.task, outcome);
    scheduleLayoutMeasure();
    return;
  }

  interaction.value = null;

  if (active.kind === "section-move" && active.moved) {
    emit("moveSection", active.section.sectionId, active.currentX, active.currentY);
    scheduleLayoutMeasure();
    return;
  }

  if (active.kind === "section-resize" && active.moved) {
    emit("resizeSection", active.section.sectionId, active.currentW, active.currentH);
    scheduleLayoutMeasure();
    return;
  }

  if (active.kind === "note-move") {
    if (!active.moved) {
      emit("editNote", active.note);
    } else {
      emit("moveNote", active.note.noteId, active.currentX, active.currentY);
    }
    return;
  }

  if (active.kind === "port-link" && active.hoverTaskId) {
    emit("createEdge", active.fromTask.taskId, active.hoverTaskId, props.linkKind);
  }
}

function onKeyDown(event: KeyboardEvent) {
  const tag = (event.target as HTMLElement | null)?.tagName;
  if (tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT") return;
  if (event.code === "Space") {
    spacePressed.value = true;
  } else if (event.key === "Escape" && props.linkMode) {
    emit("cancelLinkMode");
  }
}

function onKeyUp(event: KeyboardEvent) {
  if (event.code === "Space") {
    spacePressed.value = false;
  }
}

let containerResizeObserver: ResizeObserver | undefined;
let pendingAutoFit = true;

watch(
  () => props.sections,
  (secs) => {
    if (pendingAutoFit && secs.length > 0 && containerRef.value) {
      const rect = containerRef.value.getBoundingClientRect();
      if (rect.width > 100 && rect.height > 100) {
        pendingAutoFit = false;
        measureSwimlaneLayout();
        fitToContent();
      }
    }
  },
);

onMounted(() => {
  window.addEventListener("pointermove", onWindowPointerMove);
  window.addEventListener("pointerup", onWindowPointerUp);
  window.addEventListener("pointercancel", onWindowPointerUp);
  window.addEventListener("keydown", onKeyDown);
  window.addEventListener("keyup", onKeyUp);
  if (typeof ResizeObserver !== "undefined") {
    elementResizeObserver = new ResizeObserver(() => {
      scheduleLayoutMeasure();
    });
    for (const secEl of sectionElMap.values()) {
      elementResizeObserver.observe(secEl);
    }
    for (const cardEl of cardElMap.values()) {
      elementResizeObserver.observe(cardEl);
    }

    if (containerRef.value) {
      containerResizeObserver = new ResizeObserver((entries) => {
        const box = entries[0]?.contentRect;
        if (
          pendingAutoFit &&
          box &&
          box.width > 100 &&
          box.height > 100 &&
          props.sections.length > 0
        ) {
          pendingAutoFit = false;
          measureSwimlaneLayout();
          fitToContent();
        }
      });
      containerResizeObserver.observe(containerRef.value);
    }
  }
  scheduleLayoutMeasure();
});

onBeforeUnmount(() => {
  containerResizeObserver?.disconnect();
  elementResizeObserver?.disconnect();
  sectionElMap.clear();
  cardElMap.clear();
  window.removeEventListener("pointermove", onWindowPointerMove);
  window.removeEventListener("pointerup", onWindowPointerUp);
  window.removeEventListener("pointercancel", onWindowPointerUp);
  window.removeEventListener("keydown", onKeyDown);
  window.removeEventListener("keyup", onKeyUp);
});

function checklistDone(task: BoardTask): number {
  return task.checklist.filter((c) => c.done).length;
}

function checklistProgressRatio(task: BoardTask): number {
  if (!task.checklist.length) return 0;
  return Math.min(1, Math.max(0, checklistDone(task) / task.checklist.length));
}
</script>

<template>
  <div
    ref="containerRef"
    class="wb-viewport"
    :class="{
      'is-panning': interaction?.kind === 'pan' || spacePressed,
      'is-linking': linkMode || interaction?.kind === 'port-link',
    }"
    role="region"
    :aria-label="t('canvasAriaLabel')"
    @pointerdown="handleCanvasPointerDown"
    @wheel="handleWheel"
  >
    <!-- Link mode contextual pill (floating canvas HUD, not an error/result banner) -->
    <div v-if="linkMode" class="wb-hud-pill" role="status">
      <AppIcon name="lucide:git-branch-plus" :size="14" />
      <span>
        {{
          linkSourceTaskId
            ? t("linkSourcePickedHint", {
                title: taskMap.get(linkSourceTaskId)?.title ?? linkSourceTaskId,
              })
            : t("linkModeActiveHint")
        }}
      </span>
      <button type="button" class="table-row-action" @click="emit('cancelLinkMode')">
        {{ t("cancelAction") }}
      </button>
    </div>

    <!-- Hardware-composited world stage -->
    <div class="wb-world" :style="worldTransformStyle">
      <!-- Layer 1: Free-Draggable Swimlanes Containing Strictly Docked Task Cards -->
      <section
        v-for="section in effectiveSections"
        :key="section.sectionId"
        :ref="(el) => setSectionRef(section.sectionId, el)"
        class="wb-swimlane swimlane-section"
        :class="{
          'is-drop-target':
            activeDragOutcome?.targetSection.sectionId === section.sectionId &&
            !activeDragOutcome.snappedBack,
          'is-moving':
            (interaction?.kind === 'section-move' || interaction?.kind === 'section-resize') &&
            interaction.section.sectionId === section.sectionId,
        }"
        :data-section-id="section.sectionId"
        :data-bound-status="section.boundStatus ?? 'unbound'"
        :data-tone="section.color"
        :style="{
          transform: `translate3d(${section.x}px, ${section.y}px, 0)`,
          width: `${section.width}px`,
          minHeight: `${section.height}px`,
        }"
      >
        <header
          class="wb-swimlane-header"
          @pointerdown="handleSectionHeaderPointerDown($event, section)"
          @dblclick="emit('editSection', section)"
        >
          <div class="wb-swimlane-title-row">
            <strong class="wb-swimlane-name" :title="section.name">{{ section.name }}</strong>
            <span class="board-chip tabular">
              {{
                t("sectionTaskCount", {
                  count: sectionTaskCounts[section.sectionId] ?? 0,
                })
              }}
            </span>
          </div>

          <div class="wb-swimlane-actions">
            <EnumTag
              :dictionaries="dictionaries"
              dictionary="board.sectionBoundStatus"
              :value="section.boundStatus ?? 'unbound'"
              :unavailable-label="t('enumUnavailable')"
            />
            <button
              type="button"
              class="button icon-only compact ghost"
              :title="t('sectionAddTaskTitle')"
              :aria-label="t('sectionAddTaskTitle')"
              @click.stop="emit('createTaskInSection', section.sectionId)"
            >
              <AppIcon name="lucide:plus" :size="14" />
            </button>
            <button
              type="button"
              class="button icon-only compact ghost"
              :title="t('sectionEditTitle')"
              :aria-label="t('sectionEditTitle')"
              @click.stop="emit('editSection', section)"
            >
              <AppIcon name="lucide:settings-2" :size="14" />
            </button>
          </div>
        </header>

        <!-- Vertical Flex Stack of Docked Full-Width Task Cards & Drop Slot Indicator -->
        <div class="swimlane-tasks-list" data-testid="swimlane-tasks-list">
          <template
            v-for="entry in sectionRenderEntriesMap.get(section.sectionId) ?? []"
            :key="entry.key"
          >
            <!-- Magnetic Drop Insertion Indicator Slot -->
            <div
              v-if="entry.kind === 'drop-slot'"
              class="wb-swimlane-drop-slot"
              :class="{ 'is-snap-back': entry.snappedBack }"
              data-testid="swimlane-drop-slot"
            >
              <AppIcon
                :name="
                  entry.snappedBack
                    ? 'lucide:undo-2'
                    : entry.previewStatus
                      ? 'lucide:sparkles'
                      : 'lucide:magnet'
                "
                :size="14"
              />
              <span v-if="entry.snappedBack">{{ t("dragSnapBackOrigin") }}</span>
              <span v-else-if="entry.previewStatus">
                {{
                  t("dragTransitionPreview", {
                    status: getTaskStatusLabel(entry.previewStatus),
                  })
                }}
              </span>
              <span v-else>{{ t("dragSnapHere") }}</span>
            </div>

            <!-- Docked Full-Width Task Card (Zero Resize Handles, Locked Left/Right) -->
            <article
              v-else
              :ref="(el) => setCardRef(entry.task.taskId, el)"
              class="wb-task-card"
              :class="{
                'is-drag-source': entry.isDragSource,
                'is-done': entry.task.status === 'done',
                'is-focused': focusedTaskId === entry.task.taskId,
                'is-link-source': linkSourceTaskId === entry.task.taskId,
                'is-link-target':
                  interaction?.kind === 'port-link' &&
                  interaction.hoverTaskId === entry.task.taskId,
              }"
              :data-task-id="entry.task.taskId"
              :data-task-status="entry.task.status"
              :data-task-sort-order="entry.task.sortOrder ?? 0"
              @pointerdown="handleTaskPointerDown($event, entry.task)"
              @dblclick.stop="emit('openTask', entry.task)"
            >
              <!-- Top Status, Priority & MCP Provenance Row -->
              <div class="wb-card-top">
                <input
                  type="checkbox"
                  :checked="entry.task.status === 'done'"
                  :aria-label="t('taskQuickToggleAria', { title: entry.task.title })"
                  @click.stop="emit('quickToggleDone', entry.task)"
                />
                <EnumTag
                  :dictionaries="dictionaries"
                  dictionary="board.taskStatus"
                  :value="entry.task.status"
                  :unavailable-label="t('enumUnavailable')"
                />
                <EnumTag
                  :dictionaries="dictionaries"
                  dictionary="board.taskPriority"
                  :value="entry.task.priority"
                  :unavailable-label="t('enumUnavailable')"
                />
                <span
                  v-if="isMcpProvenance(entry.task)"
                  class="board-chip mono wb-mcp-chip"
                  data-tone="info"
                  :title="
                    t('taskMcpBadgeTitle', {
                      actor: getMcpActor(entry.task) ?? 'mcp',
                    })
                  "
                >
                  MCP
                </span>
              </div>

              <!-- Cover Image Thumbnail (First Attached Image via Safe Blob ObjectURL) -->
              <div v-if="entry.task.images.length > 0" class="wb-card-cover">
                <img
                  v-if="imageCache.urls.value[entry.task.images[0]!.imageId]"
                  class="wb-card-cover-img"
                  :src="imageCache.urls.value[entry.task.images[0]!.imageId]"
                  :alt="t('taskCoverAlt', { title: entry.task.title })"
                />
                <div v-else class="wb-card-cover-loading">
                  <AppIcon name="lucide:image" :size="18" />
                </div>
                <span class="wb-card-image-badge tabular">
                  <AppIcon name="lucide:camera" :size="12" />
                  <span>{{ entry.task.images.length }}</span>
                </span>
              </div>

              <!-- Title & Description Excerpt -->
              <strong class="wb-card-title">{{ entry.task.title }}</strong>
              <p v-if="entry.task.description" class="wb-card-desc">
                {{ entry.task.description }}
              </p>

              <!-- Time Metadata Chips -->
              <div
                v-if="
                  entry.task.dueAtMs ||
                  entry.task.startAtMs ||
                  entry.task.remindAtMs ||
                  entry.task.estimatedMinutes
                "
                class="wb-card-meta-row"
              >
                <span
                  v-if="entry.task.dueAtMs"
                  class="board-chip tabular"
                  :data-tone="isTaskOverdue(entry.task, nowMs) ? 'danger' : 'neutral'"
                  data-testid="task-due-chip"
                >
                  <AppIcon
                    :name="
                      isTaskOverdue(entry.task, nowMs)
                        ? 'lucide:alert-circle'
                        : 'lucide:calendar-clock'
                    "
                    :size="12"
                  />
                  <span>
                    {{
                      isTaskOverdue(entry.task, nowMs)
                        ? t("taskOverdueLabel", {
                            time: formatTaskChipTime(
                              entry.task.dueAtMs,
                              locale,
                              resolvedTimeZone,
                            ),
                          })
                        : t("taskDueLabel", {
                            time: formatTaskChipTime(
                              entry.task.dueAtMs,
                              locale,
                              resolvedTimeZone,
                            ),
                          })
                    }}
                  </span>
                </span>
                <span v-else-if="entry.task.startAtMs" class="board-chip tabular">
                  <AppIcon name="lucide:play-circle" :size="12" />
                  <span>
                    {{
                      t("taskStartLabel", {
                        time: formatTaskChipTime(
                          entry.task.startAtMs,
                          locale,
                          resolvedTimeZone,
                        ),
                      })
                    }}
                  </span>
                </span>

                <span
                  v-if="entry.task.remindAtMs"
                  class="board-chip"
                  data-tone="accent"
                  :title="
                    t('taskReminderSetTitle', {
                      time: formatTaskChipTime(
                        entry.task.remindAtMs,
                        locale,
                        resolvedTimeZone,
                      ),
                    })
                  "
                >
                  <AppIcon name="lucide:bell-ring" :size="12" />
                </span>

                <span v-if="entry.task.estimatedMinutes" class="board-chip tabular">
                  <AppIcon name="lucide:timer" :size="12" />
                  <span>{{ formatDurationBadge(entry.task.estimatedMinutes, locale) }}</span>
                </span>
              </div>

              <!-- Checklist Progress Bar (Composited scaleX) -->
              <div v-if="entry.task.checklist.length > 0" class="wb-card-checklist">
                <div class="wb-card-checklist-label tabular">
                  <AppIcon name="lucide:list-checks" :size="12" />
                  <span>{{ checklistDone(entry.task) }}/{{ entry.task.checklist.length }}</span>
                </div>
                <div class="wb-card-progress-track">
                  <div
                    class="wb-card-progress-fill"
                    :style="{ transform: `scaleX(${checklistProgressRatio(entry.task)})` }"
                  />
                </div>
              </div>

              <!-- Tags & Linked Context Footer -->
              <div
                v-if="
                  entry.task.tags.length > 0 ||
                  entry.task.linkedPath ||
                  entry.task.linkedUrl
                "
                class="wb-card-footer"
              >
                <div class="wb-card-tags">
                  <span
                    v-for="tag in entry.task.tags.slice(0, 3)"
                    :key="tag"
                    class="wb-tag-pill"
                  >
                    {{ tag }}
                  </span>
                </div>
                <span
                  v-if="entry.task.linkedPath || entry.task.linkedUrl"
                  class="wb-card-link-icon"
                >
                  <AppIcon
                    :name="
                      entry.task.linkedUrl ? 'lucide:external-link' : 'lucide:folder-git-2'
                    "
                    :size="12"
                  />
                </span>
              </div>

              <!-- Right Connection Port Handle for Dependency Linking -->
              <button
                type="button"
                class="wb-card-port"
                data-testid="task-link-port"
                :title="t('taskPortTitle')"
                :aria-label="t('taskPortTitle')"
                @pointerdown="handlePortPointerDown($event, entry.task)"
              />
            </article>
          </template>

          <button
            v-if="(sectionRenderEntriesMap.get(section.sectionId)?.length ?? 0) === 0"
            type="button"
            class="wb-swimlane-empty-add"
            @click.stop="emit('createTaskInSection', section.sectionId)"
          >
            <AppIcon name="lucide:plus" :size="14" />
            <span>{{ t("emptySwimlaneHint") }}</span>
          </button>
        </div>

        <button
          type="button"
          class="wb-swimlane-resize"
          :title="t('sectionResizeTitle')"
          :aria-label="t('sectionResizeTitle')"
          @pointerdown="handleSectionResizePointerDown($event, section)"
        >
          <AppIcon name="lucide:scaling" :size="12" />
        </button>
      </section>

      <!-- Layer 2: SVG Cubic-Bezier Dependency & Relation Overlay -->
      <svg class="wb-edges-svg" width="6000" height="4000" viewBox="0 0 6000 4000">
        <defs>
          <marker
            id="wb-arrow-accent"
            viewBox="0 0 10 10"
            refX="8.5"
            refY="5"
            markerWidth="6"
            markerHeight="6"
            orient="auto-start-reverse"
          >
            <path d="M 0 1.5 L 9 5 L 0 8.5 z" class="wb-marker-accent" />
          </marker>
          <marker
            id="wb-arrow-warning"
            viewBox="0 0 10 10"
            refX="8.5"
            refY="5"
            markerWidth="6"
            markerHeight="6"
            orient="auto-start-reverse"
          >
            <path d="M 0 1.5 L 9 5 L 0 8.5 z" class="wb-marker-warning" />
          </marker>
          <marker
            id="wb-arrow-muted"
            viewBox="0 0 10 10"
            refX="8.5"
            refY="5"
            markerWidth="6"
            markerHeight="6"
            orient="auto-start-reverse"
          >
            <path d="M 0 1.5 L 9 5 L 0 8.5 z" class="wb-marker-muted" />
          </marker>
        </defs>

        <g v-for="entry in renderedEdges" :key="entry.edge.edgeId" class="wb-edge-group">
          <path
            :d="entry.geometry.d"
            class="wb-edge-path"
            :class="{
              'is-depends': entry.edge.kind === 'depends_on',
              'is-blocked-dep': entry.upstreamBlocked,
              'is-relates': entry.edge.kind === 'relates_to',
            }"
            :marker-end="
              entry.edge.kind === 'relates_to'
                ? 'url(#wb-arrow-muted)'
                : entry.upstreamBlocked
                  ? 'url(#wb-arrow-warning)'
                  : 'url(#wb-arrow-accent)'
            "
          />
        </g>

        <path
          v-if="portDraftCurve"
          :d="portDraftCurve"
          class="wb-edge-path is-draft"
          marker-end="url(#wb-arrow-accent)"
        />
      </svg>

      <!-- Interactive Edge Pills (Delete / Label) -->
      <button
        v-for="entry in renderedEdges"
        :key="`pill-${entry.edge.edgeId}`"
        type="button"
        class="wb-edge-pill"
        :data-kind="entry.edge.kind"
        :title="t('edgeDeleteTitle')"
        :aria-label="t('edgeDeleteTitle')"
        :style="{
          transform: `translate3d(${entry.geometry.midX}px, ${entry.geometry.midY}px, 0) translate(-50%, -50%)`,
        }"
        @click.stop="emit('deleteEdge', entry.edge.edgeId)"
      >
        <span>{{ getEdgeKindLabel(entry.edge.kind) }}</span>
        <AppIcon name="lucide:x" :size="12" />
      </button>

      <!-- Layer 3: Freeform Draggable Sticky Notes -->
      <article
        v-for="note in effectiveNotes"
        :key="note.noteId"
        class="wb-sticky-note"
        :data-note-id="note.noteId"
        :data-tone="note.color"
        :style="{
          transform: `translate3d(${note.x}px, ${note.y}px, 0)`,
          width: `${note.width}px`,
          minHeight: `${note.height}px`,
        }"
        @pointerdown="handleNotePointerDown($event, note)"
      >
        <div class="wb-sticky-note-top">
          <AppIcon name="lucide:sticky-note" :size="14" />
          <div class="wb-sticky-note-btns">
            <button
              type="button"
              class="button icon-only compact ghost"
              :title="t('noteEditTitle')"
              :aria-label="t('noteEditTitle')"
              @click.stop="emit('editNote', note)"
            >
              <AppIcon name="lucide:pencil" :size="12" />
            </button>
            <button
              type="button"
              class="button icon-only compact ghost"
              :title="t('noteDeleteTitle')"
              :aria-label="t('noteDeleteTitle')"
              @click.stop="emit('deleteNote', note)"
            >
              <AppIcon name="lucide:trash-2" :size="12" />
            </button>
          </div>
        </div>
        <p class="wb-sticky-note-body">{{ note.text || t("notePlaceholder") }}</p>
      </article>

      <!-- Layer 4: Floating Cursor Drag Preview Overlay (Only Active During Card Drag) -->
      <div
        v-if="dragPreviewGeometry"
        class="wb-task-drag-preview"
        data-testid="task-drag-preview"
        :style="{
          transform: `translate3d(${dragPreviewGeometry.x}px, ${dragPreviewGeometry.y}px, 0)`,
          width: `${dragPreviewGeometry.width}px`,
        }"
      >
        <div
          v-if="dragPreviewGeometry.outcome?.previewStatus"
          class="wb-card-transition-chip"
          data-testid="drag-status-preview"
        >
          <AppIcon name="lucide:sparkles" :size="12" />
          <span>
            {{
              t("dragTransitionPreview", {
                status: getTaskStatusLabel(dragPreviewGeometry.outcome.previewStatus),
              })
            }}
          </span>
        </div>

        <div class="wb-card-top">
          <EnumTag
            :dictionaries="dictionaries"
            dictionary="board.taskStatus"
            :value="dragPreviewGeometry.outcome?.nextStatus ?? dragPreviewGeometry.task.status"
            :unavailable-label="t('enumUnavailable')"
          />
          <EnumTag
            :dictionaries="dictionaries"
            dictionary="board.taskPriority"
            :value="dragPreviewGeometry.task.priority"
            :unavailable-label="t('enumUnavailable')"
          />
        </div>

        <strong class="wb-card-title">{{ dragPreviewGeometry.task.title }}</strong>
        <p v-if="dragPreviewGeometry.task.description" class="wb-card-desc">
          {{ dragPreviewGeometry.task.description }}
        </p>
      </div>
    </div>

    <!-- Empty Overlay when workspace has 0 swimlanes and 0 tasks -->
    <div v-if="tasks.length === 0 && sections.length === 0" class="wb-empty-overlay">
      <EmptyState
        icon="lucide:kanban"
        :title="t('emptyBoardTitle')"
        :description="t('emptyBoardDesc')"
      />
    </div>
  </div>
</template>

<style scoped>
.wb-viewport {
  position: relative;
  width: 100%;
  height: 100%;
  min-height: 420px;
  overflow: hidden;
  user-select: none;
  touch-action: none;
  background-color: var(--canvas);
  background-image: radial-gradient(var(--border-strong) 1px, transparent 1px);
  background-size: 20px 20px;
  cursor: grab;
}

.wb-viewport.is-panning {
  cursor: grabbing;
}

.wb-viewport.is-linking {
  cursor: crosshair;
}

.wb-hud-pill {
  position: absolute;
  top: 12px;
  left: 50%;
  z-index: 25;
  display: inline-flex;
  align-items: center;
  gap: 10px;
  padding: 6px 14px;
  font-size: 12px;
  font-weight: 500;
  color: var(--text-strong);
  background-color: var(--surface-elevated);
  border: 1px solid var(--accent-border);
  border-radius: 999px;
  box-shadow: var(--shadow-soft);
  transform: translateX(-50%);
}

.wb-world {
  position: absolute;
  top: 0;
  left: 0;
  width: 1px;
  height: 1px;
  transform-origin: 0 0;
  will-change: transform;
}

/* Free-Draggable Swimlanes Auto-Stretching Vertically to Enclose All Docked Cards */
.wb-swimlane {
  position: absolute;
  top: 0;
  left: 0;
  z-index: 2;
  height: auto;
  display: flex;
  flex-direction: column;
  box-sizing: border-box;
  background-color: color-mix(in srgb, var(--surface-muted) 88%, var(--canvas));
  border: 1px solid var(--border-strong);
  border-top: 3px solid var(--border-strong);
  border-radius: 8px;
  transition:
    border-color var(--motion-fast) var(--motion-ease-standard),
    background-color var(--motion-fast) var(--motion-ease-standard);
}

.wb-swimlane.is-moving {
  z-index: 12;
  box-shadow: var(--shadow-elevated);
}

.wb-swimlane[data-tone="accent"] {
  border-top-color: var(--accent);
}

.wb-swimlane[data-tone="warning"] {
  border-top-color: var(--warning);
}

.wb-swimlane[data-tone="success"] {
  border-top-color: var(--success);
}

.wb-swimlane[data-tone="danger"] {
  border-top-color: var(--danger);
}

.wb-swimlane[data-tone="info"] {
  border-top-color: var(--info);
}

.wb-swimlane.is-drop-target {
  background-color: var(--accent-subtle);
  border-color: var(--accent);
  border-top-color: var(--accent);
  box-shadow: 0 0 0 2px var(--focus-ring);
}

.wb-swimlane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 44px;
  padding: 6px 10px 6px 12px;
  flex: none;
  background-color: var(--surface);
  border-bottom: 1px solid var(--border);
  border-radius: 7px 7px 0 0;
  cursor: move;
}

.wb-swimlane-title-row {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.wb-swimlane-name {
  font-size: 13px;
  font-weight: 600;
  line-height: 20px;
  color: var(--text-strong);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.wb-swimlane-actions {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  flex: none;
}

/* Vertical Flex Column Inside Swimlane — Strictly Locks Left/Right Alignment */
.swimlane-tasks-list {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  gap: 10px;
  width: 100%;
  padding: 12px 12px 28px;
  box-sizing: border-box;
}

.wb-swimlane-drop-slot {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  width: 100%;
  min-height: 44px;
  padding: 8px 10px;
  box-sizing: border-box;
  font-size: 12px;
  font-weight: 600;
  color: var(--accent-text);
  background-color: var(--accent-soft);
  border: 2px dashed var(--accent);
  border-radius: 8px;
}

.wb-swimlane-drop-slot.is-snap-back {
  color: var(--text-muted);
  background-color: var(--surface-subtle);
  border-color: var(--border-strong);
}

.wb-swimlane-empty-add {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  width: 100%;
  min-height: 44px;
  padding: 8px 10px;
  box-sizing: border-box;
  font-family: var(--font-sans);
  font-size: 12px;
  font-weight: 500;
  color: var(--text-muted);
  background-color: transparent;
  border: 1px dashed var(--border-strong);
  border-radius: 6px;
  cursor: pointer;
  transition:
    color var(--motion-fast) var(--motion-ease-standard),
    border-color var(--motion-fast) var(--motion-ease-standard),
    background-color var(--motion-fast) var(--motion-ease-standard);
}

.wb-swimlane-empty-add:hover {
  color: var(--accent-text);
  background-color: var(--accent-subtle);
  border-color: var(--accent-border);
}

.wb-swimlane-resize {
  position: absolute;
  right: 4px;
  bottom: 4px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
  padding: 0;
  color: var(--text-subtle);
  background: transparent;
  border: 0;
  border-radius: 4px;
  cursor: nwse-resize;
}

.wb-swimlane-resize:hover {
  color: var(--text);
  background-color: var(--control-hover);
}

/* Docked Task Cards — Always 100% Width of Swimlane Inner Column, Zero Resize Handles */
.wb-task-card {
  position: relative;
  display: flex;
  flex-direction: column;
  gap: 8px;
  width: 100%;
  max-width: 100%;
  min-width: 0;
  flex: none;
  margin: 0;
  padding: 12px;
  box-sizing: border-box;
  background-color: var(--surface-elevated);
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  box-shadow: var(--shadow-soft);
  cursor: grab;
  transition:
    opacity var(--motion-fast) var(--motion-ease-standard),
    border-color var(--motion-fast) var(--motion-ease-standard),
    background-color var(--motion-fast) var(--motion-ease-standard);
}

.wb-task-card:hover {
  border-color: var(--accent-border);
}

.wb-task-card.is-drag-source {
  opacity: 0.36;
  border-style: dashed;
  border-color: var(--accent-border);
  box-shadow: none;
}

.wb-task-card.is-focused,
.wb-task-card.is-link-source,
.wb-task-card.is-link-target {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring), var(--shadow-soft);
}

.wb-task-card.is-done .wb-card-title {
  color: var(--text-muted);
  text-decoration: line-through;
}

/* Floating Drag Preview Overlay Following Pointer */
.wb-task-drag-preview {
  position: absolute;
  top: 0;
  left: 0;
  z-index: 30;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 12px;
  box-sizing: border-box;
  background-color: var(--surface-elevated);
  border: 1.5px solid var(--accent);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
  opacity: 0.94;
  pointer-events: none;
}

.wb-card-transition-chip {
  position: absolute;
  top: -30px;
  left: 8px;
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 4px 10px;
  font-size: 12px;
  font-weight: 600;
  line-height: 1;
  color: var(--on-accent);
  white-space: nowrap;
  background-color: var(--accent);
  border-radius: 999px;
  box-shadow: var(--shadow-soft);
  pointer-events: none;
}

.wb-card-top {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 6px;
}

.wb-mcp-chip {
  margin-left: auto;
  font-weight: 600;
}

.wb-card-cover {
  position: relative;
  width: 100%;
  height: 98px;
  overflow: hidden;
  background-color: var(--surface-subtle);
  border: 1px solid var(--border);
  border-radius: 6px;
}

.wb-card-cover-img {
  width: 100%;
  height: 100%;
  object-fit: cover;
  display: block;
  pointer-events: none;
}

.wb-card-cover-loading {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 100%;
  height: 100%;
  color: var(--text-muted);
}

.wb-card-image-badge {
  position: absolute;
  right: 6px;
  bottom: 6px;
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 7px;
  font-size: 11px;
  font-weight: 600;
  color: var(--text-strong);
  background-color: var(--surface-glass);
  backdrop-filter: blur(12px);
  border: 1px solid var(--border-strong);
  border-radius: 999px;
}

.wb-card-title {
  font-size: 13px;
  font-weight: 600;
  line-height: 19px;
  color: var(--text-strong);
  overflow-wrap: anywhere;
}

.wb-card-desc {
  display: -webkit-box;
  margin: 0;
  font-size: 12px;
  line-height: 17px;
  color: var(--text-muted);
  overflow: hidden;
  -webkit-box-orient: vertical;
  -webkit-line-clamp: 2;
}

.wb-card-meta-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 5px;
}

.wb-card-checklist {
  display: flex;
  align-items: center;
  gap: 8px;
}

.wb-card-checklist-label {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  flex: none;
  font-size: 11px;
  font-weight: 500;
  color: var(--text-muted);
}

.wb-card-progress-track {
  flex: 1 1 auto;
  height: 5px;
  overflow: hidden;
  background-color: var(--surface-subtle);
  border-radius: 999px;
}

.wb-card-progress-fill {
  width: 100%;
  height: 100%;
  background-color: var(--accent);
  transform-origin: left center;
  transition: transform var(--motion-normal) var(--motion-ease-standard);
}

.wb-card-footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
}

.wb-card-tags {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px;
  min-width: 0;
}

.wb-tag-pill {
  padding: 1px 7px;
  font-size: 11px;
  line-height: 16px;
  color: var(--text-muted);
  background-color: var(--surface-subtle);
  border-radius: 999px;
}

.wb-card-link-icon {
  display: inline-flex;
  color: var(--text-muted);
}

.wb-card-port {
  position: absolute;
  top: 50%;
  right: -6px;
  width: 12px;
  height: 12px;
  margin-top: -6px;
  padding: 0;
  background-color: var(--surface-elevated);
  border: 2px solid var(--accent);
  border-radius: 999px;
  opacity: 0;
  cursor: crosshair;
  transition: opacity var(--motion-fast) var(--motion-ease-standard);
}

.wb-task-card:hover .wb-card-port,
.wb-card-port:focus-visible,
.wb-viewport.is-linking .wb-card-port {
  opacity: 1;
}

/* SVG Dependency Overlay */
.wb-edges-svg {
  position: absolute;
  top: 0;
  left: 0;
  overflow: visible;
  pointer-events: none;
  z-index: 4;
}

.wb-marker-accent {
  fill: var(--accent);
}

.wb-marker-warning {
  fill: var(--warning);
}

.wb-marker-muted {
  fill: var(--text-muted);
}

.wb-edge-path {
  fill: none;
  stroke: var(--accent);
  stroke-width: 2.1;
}

.wb-edge-path.is-blocked-dep {
  stroke: var(--warning);
}

.wb-edge-path.is-relates {
  stroke: var(--text-muted);
  stroke-width: 1.75;
  stroke-dasharray: 6 4;
}

.wb-edge-path.is-draft {
  stroke: var(--accent);
  stroke-width: 2;
  stroke-dasharray: 5 3;
}

.wb-edge-pill {
  position: absolute;
  top: 0;
  left: 0;
  z-index: 6;
  display: inline-flex;
  align-items: center;
  gap: 4px;
  width: max-content;
  min-height: 22px;
  padding: 0 8px;
  font-family: var(--font-sans);
  font-size: 11px;
  font-weight: 500;
  color: var(--text-muted);
  white-space: nowrap;
  background-color: var(--surface-elevated);
  border: 1px solid var(--border-strong);
  border-radius: 999px;
  box-shadow: var(--shadow-soft);
  cursor: pointer;
}

.wb-edge-pill:hover {
  color: var(--danger);
  border-color: var(--danger);
}

/* Sticky Notes */
.wb-sticky-note {
  position: absolute;
  top: 0;
  left: 0;
  z-index: 5;
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 10px 12px;
  box-sizing: border-box;
  color: var(--text);
  background-color: var(--warning-soft);
  border: 1px solid color-mix(in srgb, var(--warning) 35%, var(--border));
  border-radius: 6px;
  box-shadow: var(--shadow-soft);
  cursor: grab;
}

.wb-sticky-note[data-tone="info"] {
  background-color: var(--info-soft);
  border-color: color-mix(in srgb, var(--info) 35%, var(--border));
}

.wb-sticky-note[data-tone="accent"] {
  background-color: var(--accent-soft);
  border-color: var(--accent-border);
}

.wb-sticky-note[data-tone="success"] {
  background-color: var(--success-soft);
  border-color: color-mix(in srgb, var(--success) 35%, var(--border));
}

.wb-sticky-note[data-tone="neutral"] {
  background-color: var(--surface-elevated);
  border-color: var(--border-strong);
}

.wb-sticky-note[data-tone="danger"] {
  background-color: var(--danger-soft);
  border-color: color-mix(in srgb, var(--danger) 35%, var(--border));
}

.wb-sticky-note-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  color: var(--text-muted);
}

.wb-sticky-note-btns {
  display: inline-flex;
  align-items: center;
  gap: 2px;
}

.wb-sticky-note-body {
  margin: 0;
  font-size: 12px;
  line-height: 18px;
  color: var(--text-strong);
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}

.wb-empty-overlay {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  pointer-events: none;
}

@media (prefers-reduced-motion: reduce) {
  .wb-swimlane,
  .wb-swimlane-empty-add,
  .wb-task-card,
  .wb-card-progress-fill,
  .wb-card-port {
    transition: none;
  }
}
</style>
