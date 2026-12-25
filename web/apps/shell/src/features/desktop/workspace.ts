import {
  clampBounds,
  maximizeWindow,
  snapWindow,
  type Bounds,
  snapSides,
  type SnapSide,
  type DesktopWindow,
  type Size,
} from "@desktop/core";
export interface WorkspaceWindow {
  appId: string;
  bounds: Bounds;
  restoreBounds: Bounds;
  maximized: boolean;
  minimized: boolean;
  alwaysOnTop: boolean;
  snapped?: SnapSide;
}
export interface Workspace {
  version: 1;
  windows: WorkspaceWindow[];
}
function bounds(value: unknown): value is Bounds {
  if (!value || typeof value !== "object") return false;
  const item = value as Partial<Bounds>;
  return (
    [item.x, item.y, item.width, item.height].every(
      (v) => typeof v === "number" && Number.isFinite(v) && Math.abs(v) <= 100_000,
    ) &&
    typeof item.width === "number" &&
    item.width > 0 &&
    typeof item.height === "number" &&
    item.height > 0
  );
}
export function parseWorkspace(value: unknown): WorkspaceWindow[] {
  if (
    !value ||
    typeof value !== "object" ||
    !("version" in value) ||
    value.version !== 1 ||
    !("windows" in value) ||
    !Array.isArray(value.windows)
  )
    return [];
  const seen = new Set<string>();
  return value.windows.slice(0, 100).flatMap((raw: unknown) => {
    if (!raw || typeof raw !== "object") return [];
    const item = raw as Partial<WorkspaceWindow>;
    if (
      typeof item.appId !== "string" ||
      !item.appId ||
      item.appId === "builtin-lock" ||
      seen.has(item.appId) ||
      !bounds(item.bounds) ||
      !bounds(item.restoreBounds)
    )
      return [];
    seen.add(item.appId);
    return [
      {
        appId: item.appId,
        bounds: { ...item.bounds },
        restoreBounds: { ...item.restoreBounds },
        maximized: item.maximized === true,
        minimized: item.minimized === true,
        alwaysOnTop: item.alwaysOnTop === true,
        snapped: item.snapped && snapSides.includes(item.snapped) ? item.snapped : undefined,
      },
    ];
  });
}
export function snapshotWorkspace(windows: DesktopWindow[]): Workspace {
  return {
    version: 1,
    windows: [...windows]
      .sort((a, b) => a.zIndex - b.zIndex)
      .map((item) => ({
        appId: item.app.id,
        bounds: { ...item.bounds },
        restoreBounds: { ...item.restoreBounds },
        maximized: item.maximized,
        minimized: item.minimized,
        alwaysOnTop: item.alwaysOnTop,
        ...(item.snapped ? { snapped: item.snapped } : {}),
      })),
  };
}
export function restoreWindow(item: DesktopWindow, saved: WorkspaceWindow, viewport: Size) {
  item.maximized = false;
  item.snapped = undefined;
  item.bounds = clampBounds(saved.restoreBounds, viewport, item.app.minSize);
  item.restoreBounds = { ...item.bounds };
  if (saved.maximized) maximizeWindow(item, viewport);
  else if (saved.snapped) snapWindow(item, saved.snapped, viewport);
  else item.bounds = clampBounds(saved.bounds, viewport, item.app.minSize);
  item.minimized = saved.minimized;
  item.alwaysOnTop = saved.alwaysOnTop;
}
