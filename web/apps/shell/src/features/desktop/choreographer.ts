import {
  clampBounds,
  snapBounds,
  TASKBAR_HEIGHT,
  type AppManifest,
  type Bounds,
  type DesktopWindow,
  type Size,
  type SnapSide,
} from "@desktop/core";
import {
  encodeAppIntent,
  isDesktopChoreographyPlan,
  type DesktopAppIntent,
  type DesktopChoreographyPlan,
  type DesktopChoreographyResult,
  type DesktopChoreographyStepOutcome,
  type DesktopOpenParams,
  type DesktopWindowTopologyItem,
} from "@desktop/contracts";

interface WindowSnapshot {
  restoreRuntime?: () => void;
  bounds: Bounds;
  restoreBounds: Bounds;
  minimized: boolean;
  maximized: boolean;
  snapped?: SnapSide;
  alwaysOnTop: boolean;
  zIndex: number;
  title: string;
}

export interface ChoreographyDependencies {
  viewport(): Size;
  windows: DesktopWindow[];
  availableApps(): AppManifest[];
  canOpen(app: AppManifest): boolean;
  openApp(app: AppManifest, params?: DesktopOpenParams): Promise<DesktopWindow | undefined>;
  closeWindow(item: DesktopWindow, force?: boolean): Promise<boolean>;
  focusWindow(item: DesktopWindow): void;
  deliverIntent?(windowId: string, intent: DesktopAppIntent): Promise<boolean> | boolean;
  persistBounds?(item: DesktopWindow): void;
  getActiveWindowId?(): string | undefined;
  captureRuntime?(item: DesktopWindow): (() => void) | undefined;
  setWindowTitle?(item: DesktopWindow, title: string): void;
}

const STACK_OFFSET_X = 32;
const STACK_OFFSET_Y = 28;

export function getDesktopTopology(
  windows: readonly DesktopWindow[],
  activeWindowId?: string,
): DesktopWindowTopologyItem[] {
  const resolvedActiveId =
    activeWindowId ??
    windows
      .filter((item) => !item.minimized)
      .reduce<DesktopWindow | undefined>(
        (top, item) => (!top || item.zIndex > top.zIndex ? item : top),
        undefined,
      )?.id;

  return [...windows]
    .sort((a, b) => a.zIndex - b.zIndex)
    .map((item) => ({
      windowId: item.id,
      appId: item.app.id,
      title: item.title,
      bounds: { ...item.bounds },
      minimized: item.minimized,
      maximized: item.maximized,
      ...(item.snapped ? { snapped: item.snapped } : {}),
      alwaysOnTop: item.alwaysOnTop,
      zIndex: item.zIndex,
      focused: item.id === resolvedActiveId && !item.minimized,
      status: item.status,
      dirty: item.dirty,
    }));
}

export function centerSlotBounds(viewport: Size, defaultSize: Size, minSize: Size): Bounds {
  const availableHeight = Math.max(0, viewport.height - TASKBAR_HEIGHT);
  const width = Math.max(minSize.width, Math.min(defaultSize.width, viewport.width));
  const height = Math.max(minSize.height, Math.min(defaultSize.height, availableHeight));
  return clampBounds(
    {
      x: Math.round((viewport.width - width) / 2),
      y: Math.round((availableHeight - height) / 2),
      width,
      height,
    },
    viewport,
    minSize,
  );
}

export function stackedSlotBounds(
  index: number,
  viewport: Size,
  defaultSize: Size,
  minSize: Size,
): Bounds {
  const availableHeight = Math.max(0, viewport.height - TASKBAR_HEIGHT);
  const width = Math.max(minSize.width, Math.min(defaultSize.width, viewport.width));
  const height = Math.max(minSize.height, Math.min(defaultSize.height, availableHeight));
  const maxX = Math.max(0, viewport.width - width);
  const maxY = Math.max(0, availableHeight - height);
  const stepX = maxX > 0 ? (24 + index * STACK_OFFSET_X) % (maxX + 1) : 0;
  const stepY = maxY > 0 ? (24 + index * STACK_OFFSET_Y) % (maxY + 1) : 0;
  return clampBounds(
    {
      x: stepX,
      y: stepY,
      width,
      height,
    },
    viewport,
    minSize,
  );
}

function captureSnapshots(deps: ChoreographyDependencies): Map<string, WindowSnapshot> {
  const map = new Map<string, WindowSnapshot>();
  for (const item of deps.windows) {
    map.set(item.id, {
      restoreRuntime: deps.captureRuntime?.(item),
      bounds: { ...item.bounds },
      restoreBounds: { ...item.restoreBounds },
      minimized: item.minimized,
      maximized: item.maximized,
      snapped: item.snapped,
      alwaysOnTop: item.alwaysOnTop,
      zIndex: item.zIndex,
      title: item.title,
    });
  }
  return map;
}

async function rollbackBatch(
  deps: ChoreographyDependencies,
  snapshots: Map<string, WindowSnapshot>,
  openedIds: readonly string[],
): Promise<boolean> {
  let complete = true;
  for (const openedId of [...openedIds].reverse()) {
    const win = deps.windows.find((item) => item.id === openedId);
    if (win) {
      try {
        if (!(await deps.closeWindow(win, true))) complete = false;
      } catch {
        complete = false;
      }
    }
  }
  for (const [id, snapshot] of snapshots) {
    const win = deps.windows.find((item) => item.id === id);
    if (!win) {
      complete = false;
      continue;
    }
    win.bounds = { ...snapshot.bounds };
    win.restoreBounds = { ...snapshot.restoreBounds };
    win.minimized = snapshot.minimized;
    win.maximized = snapshot.maximized;
    win.snapped = snapshot.snapped;
    win.alwaysOnTop = snapshot.alwaysOnTop;
    win.zIndex = snapshot.zIndex;
    win.title = snapshot.title;
    try {
      snapshot.restoreRuntime?.();
      deps.persistBounds?.(win);
    } catch {
      complete = false;
    }
  }
  return complete;
}

export async function executeChoreography(
  plan: DesktopChoreographyPlan,
  deps: ChoreographyDependencies,
): Promise<DesktopChoreographyResult> {
  const rollbackOnFailure = plan.rollbackOnFailure !== false;
  const fallbackToStack = plan.fallbackToStack !== false;
  const snapshots = captureSnapshots(deps);
  const openedIds: string[] = [];
  const outcomes: DesktopChoreographyStepOutcome[] = [];
  const rejectedAppIds: string[] = [];
  const touchedIds = new Set<string>();
  let usedStackFallback = false;
  let stackIndex = 0;

  const abortWithRollback = async (errorMessage: string): Promise<DesktopChoreographyResult> => {
    const rolledBack = rollbackOnFailure && (await rollbackBatch(deps, snapshots, openedIds));
    return {
      ok: false,
      rolledBack,
      usedStackFallback,
      outcomes,
      rejectedAppIds,
      topology: getDesktopTopology(deps.windows, deps.getActiveWindowId?.()),
      error: errorMessage,
    };
  };

  if (!isDesktopChoreographyPlan(plan)) {
    return {
      ok: false,
      rolledBack: false,
      usedStackFallback,
      outcomes,
      rejectedAppIds,
      topology: getDesktopTopology(deps.windows, deps.getActiveWindowId?.()),
      error: "invalid_plan",
    };
  }

  const strict = plan.rollbackOnFailure === true;
  const checkAccess = () => {
    for (const step of plan.steps) {
      const app = deps.availableApps().find((candidate) => candidate.id === step.appId);
      if (app && deps.canOpen(app)) continue;
      rejectedAppIds.push(step.appId);
      outcomes.push({
        appId: step.appId,
        slot: step.slot,
        status: "rejected",
        reason: app ? "permission_denied" : "app_unavailable",
      });
    }
    return rejectedAppIds.length === 0;
  };
  if (strict && !checkAccess()) return abortWithRollback("layout_access_denied");

  for (const step of plan.steps) {
    const app = deps.availableApps().find((entry) => entry.id === step.appId);
    if (!app || !deps.canOpen(app)) {
      rejectedAppIds.push(step.appId);
      outcomes.push({
        appId: step.appId,
        slot: step.slot,
        status: "rejected",
        reason: app ? "permission_denied" : "app_unavailable",
      });
      if (strict) return abortWithRollback("layout_access_denied");
      continue;
    }

    const viewport = deps.viewport();
    let targetBounds: Bounds | undefined;
    let appliedSlot: DesktopChoreographyStepOutcome["appliedSlot"] = step.slot;
    let stacked = false;

    if (step.slot === "center") {
      targetBounds = centerSlotBounds(viewport, app.defaultSize, app.minSize);
    } else {
      targetBounds = snapBounds(step.slot, viewport, app.minSize);
      if (!targetBounds) {
        if (!fallbackToStack) {
          outcomes.push({
            appId: step.appId,
            slot: step.slot,
            status: "failed",
            reason: "viewport_too_small",
          });
          return abortWithRollback(`Viewport is too small for ${step.appId} in slot ${step.slot}`);
        }
        targetBounds = stackedSlotBounds(stackIndex++, viewport, app.defaultSize, app.minSize);
        appliedSlot = "stack";
        stacked = true;
        usedStackFallback = true;
      }
    }

    let win: DesktopWindow | undefined;
    let delivering = false;
    try {
      const encoded = step.intent && encodeAppIntent(step.intent);
      const params = encoded || step.params ? { ...step.params, ...encoded } : undefined;
      win = await deps.openApp(app, params);
      if (!win) throw new Error("open_failed");
      if (!snapshots.has(win.id) && !touchedIds.has(win.id)) openedIds.push(win.id);
      touchedIds.add(win.id);
      if (strict && !checkAccess()) return abortWithRollback("layout_access_denied");

      if (!win.maximized && !win.snapped) {
        win.restoreBounds = { ...win.bounds };
      }
      win.bounds = { ...targetBounds };
      win.maximized = false;
      win.minimized = false;
      win.snapped = step.slot === "center" || stacked ? undefined : step.slot;
      if (step.title !== undefined) {
        if (deps.setWindowTitle) deps.setWindowTitle(win, step.title);
        else win.title = step.title.slice(0, 120);
      }
      if (step.focus !== false) {
        deps.focusWindow(win);
      }
      deps.persistBounds?.(win);

      if (step.intent && deps.deliverIntent) {
        delivering = true;
        if (!(await deps.deliverIntent(win.id, step.intent))) {
          throw new Error("intent_delivery_failed");
        }
        // An application can lose access while the last intent is in flight.
        if (strict && !checkAccess()) return abortWithRollback("layout_access_denied");
      }
      outcomes.push({
        appId: step.appId,
        slot: step.slot,
        status: stacked ? "stacked" : "placed",
        windowId: win.id,
        appliedSlot,
        ...(step.intent ? { intentDelivered: true } : {}),
      });
    } catch (error) {
      const reason =
        error instanceof Error
          ? error.message
          : delivering
            ? "intent_delivery_failed"
            : "open_failed";
      outcomes.push({
        appId: step.appId,
        slot: step.slot,
        status: "failed",
        ...(win ? { windowId: win.id } : {}),
        ...(delivering ? { intentDelivered: false } : {}),
        reason,
      });
      return abortWithRollback(reason);
    }
  }

  if (plan.minimizeOthers && touchedIds.size) {
    for (const win of deps.windows) {
      if (!touchedIds.has(win.id)) {
        win.minimized = true;
        try {
          deps.persistBounds?.(win);
        } catch (error) {
          return abortWithRollback(error instanceof Error ? error.message : "persist_failed");
        }
      }
    }
  }

  return {
    ok: true,
    rolledBack: false,
    usedStackFallback,
    outcomes,
    rejectedAppIds,
    topology: getDesktopTopology(deps.windows, deps.getActiveWindowId?.()),
  };
}
