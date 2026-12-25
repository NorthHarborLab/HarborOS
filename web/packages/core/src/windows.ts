import { createSnowflakeId } from "./id";
import type { AppManifest, Bounds, DesktopWindow, Size, SnapSide } from "./types";
export const TASKBAR_HEIGHT = 40;
const REACHABLE_TITLE_WIDTH = 120;
export function clampBounds(bounds: Bounds, viewport: Size, minimum: Size): Bounds {
  const availableHeight = Math.max(0, viewport.height - TASKBAR_HEIGHT);
  const width = Math.max(minimum.width, Math.min(bounds.width, viewport.width));
  const height = Math.max(minimum.height, Math.min(bounds.height, availableHeight));
  const minimumX = Math.min(0, viewport.width - Math.min(width, REACHABLE_TITLE_WIDTH));
  return {
    width,
    height,
    x: Math.max(minimumX, Math.min(bounds.x, Math.max(0, viewport.width - width))),
    y: Math.max(0, Math.min(bounds.y, Math.max(0, availableHeight - height))),
  };
}
export function createWindow(
  app: AppManifest,
  viewport: Size,
  order: number,
  saved?: Bounds,
): DesktopWindow {
  const bounds = clampBounds(
    saved ?? {
      width: Math.min(app.defaultSize.width, viewport.width),
      height: Math.min(app.defaultSize.height, Math.max(0, viewport.height - TASKBAR_HEIGHT)),
      x: 100 + order * 24,
      y: 60 + order * 24,
    },
    viewport,
    app.minSize,
  );
  return {
    id: createSnowflakeId(),
    app: structuredClone(app),
    title: app.name,
    bounds,
    restoreBounds: { ...bounds },
    minimized: false,
    maximized: false,
    dirty: false,
    alwaysOnTop: false,
    settingsEnabled: false,
    settingsActive: false,
    zIndex: order + 10,
    status: "loading",
    error: "",
  };
}
export function maximizeWindow(item: DesktopWindow, viewport: Size): void {
  if (item.maximized) {
    item.bounds = clampBounds(item.restoreBounds, viewport, item.app.minSize);
    item.maximized = false;
  } else {
    if (!item.snapped) item.restoreBounds = { ...item.bounds };
    item.snapped = undefined;
    item.bounds = {
      x: 0,
      y: 0,
      width: Math.max(viewport.width, item.app.minSize.width),
      height: Math.max(viewport.height - TASKBAR_HEIGHT, item.app.minSize.height),
    };
    item.maximized = true;
  }
}
/** Keep the title bar under the pointer when breaking out of a snap layout. */
export function restoredDragBounds(
  item: DesktopWindow,
  viewport: Size,
  pointerX: number,
  pointerY: number,
  titleOffset: number,
): Bounds {
  const restored = clampBounds(item.restoreBounds, viewport, item.app.minSize);
  const ratio = Math.max(0, Math.min(1, (pointerX - item.bounds.x) / item.bounds.width));
  return clampBounds(
    {
      ...restored,
      x: Math.round(pointerX - ratio * restored.width),
      y: pointerY - titleOffset,
    },
    viewport,
    item.app.minSize,
  );
}
export function resizeBounds(
  start: Bounds,
  dx: number,
  dy: number,
  edge: string,
  minimum: Size,
  viewport: Size,
): Bounds {
  let left = start.x;
  let top = start.y;
  let right = start.x + start.width;
  let bottom = start.y + start.height;
  if (edge.includes("e")) right = Math.max(left + minimum.width, right + dx);
  if (edge.includes("s")) bottom = Math.max(top + minimum.height, bottom + dy);
  if (edge.includes("w")) left = Math.min(right - minimum.width, left + dx);
  if (edge.includes("n")) top = Math.max(0, Math.min(bottom - minimum.height, top + dy));
  return clampBounds(
    { x: left, y: top, width: right - left, height: bottom - top },
    viewport,
    minimum,
  );
}

export function windowZIndex(item: DesktopWindow): number {
  return item.zIndex;
}

export function snapBounds(side: SnapSide, viewport: Size, minimum: Size): Bounds | undefined {
  const half = Math.floor(viewport.width / 2);
  const right = side.endsWith("right");
  const width = right ? viewport.width - half : half;
  const available = viewport.height - TASKBAR_HEIGHT;
  const middle = Math.floor(available / 2);
  const y = side.startsWith("bottom-") ? middle : 0;
  const height = side.startsWith("top-") ? middle : available - y;
  if (width < minimum.width || height < minimum.height) return undefined;
  return { x: right ? half : 0, y, width, height };
}

export function dragSnapTarget(
  x: number,
  y: number,
  viewport: Size,
  minimum: Size,
): SnapSide | "top" | undefined {
  const horizontal = x <= 24 ? "left" : x >= viewport.width - 24 ? "right" : undefined;
  const vertical = y <= 24 ? "top" : y >= viewport.height - 24 ? "bottom" : undefined;
  const target =
    horizontal && vertical
      ? (`${vertical}-${horizontal}` as const)
      : y <= 12
        ? "top"
        : x <= 12
          ? "left"
          : x >= viewport.width - 12
            ? "right"
            : undefined;
  if (!target || target === "top") return target;
  return snapBounds(target, viewport, minimum) ? target : undefined;
}
export function snapWindow(
  item: DesktopWindow,
  side: SnapSide | "restore",
  viewport: Size,
): boolean {
  if (side === "restore") {
    item.bounds = clampBounds(item.restoreBounds, viewport, item.app.minSize);
    item.maximized = false;
    item.snapped = undefined;
    return true;
  }
  const bounds = snapBounds(side, viewport, item.app.minSize);
  if (!bounds) return false;
  if (!item.maximized && !item.snapped) item.restoreBounds = { ...item.bounds };
  item.bounds = bounds;
  item.maximized = false;
  item.snapped = side;
  return true;
}
