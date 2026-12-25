import type { StorageService } from "@desktop/contracts";
import { gridColumns, layoutKey, layoutResolution } from "./gridSettings";
import { emptyLayout, reconcileLayout, restoreLayout, type DesktopLayout } from "./layout";

export async function readScreenLayouts(storage: StorageService) {
  const layouts = new Map<string, DesktopLayout>();
  let cursor: string | undefined;
  do {
    const page = await storage.list({ prefix: layoutKey, cursor, limit: 50 });
    for (const item of page.items) {
      const screen = layoutResolution(item.key);
      if (screen) layouts.set(screen, restoreLayout(item.value));
    }
    cursor = page.cursor ?? undefined;
  } while (cursor);
  return layouts;
}

export function forScreen(
  layouts: Map<string, DesktopLayout>,
  resolution: string,
  pins: string[],
  width: number,
) {
  const saved = layouts.get(resolution);
  // 新屏幕沿用已有桌面上的文件夹和小组件，尺寸回到标准值。仅在用户编辑后创建独立记录。
  const layout = saved ?? {
    ...(layouts.values().next().value ?? emptyLayout()),
    grid: undefined,
  };
  return reconcileLayout(layout, pins, gridColumns(width, layout.grid));
}
