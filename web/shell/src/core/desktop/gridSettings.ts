export interface GridSettings {
  readonly iconSize: number;
  readonly cellWidth: number;
  readonly cellHeight: number;
}

export const DEFAULT_GRID: GridSettings = {
  iconSize: 44,
  cellWidth: 96,
  cellHeight: 98,
};

export const GRID_LIMITS = {
  iconSize: [32, 68] as const,
  cellWidth: [76, 148] as const,
  cellHeight: [78, 148] as const,
};

export const GRID_PRESETS: ReadonlyArray<{
  readonly id: string;
  readonly labelZh: string;
  readonly labelEn: string;
  readonly grid: GridSettings;
}> = [
  {
    id: "compact",
    labelZh: "紧凑",
    labelEn: "Compact",
    grid: { iconSize: 36, cellWidth: 82, cellHeight: 84 },
  },
  {
    id: "default",
    labelZh: "默认",
    labelEn: "Default",
    grid: DEFAULT_GRID,
  },
  {
    id: "large",
    labelZh: "大图标",
    labelEn: "Large",
    grid: { iconSize: 56, cellWidth: 114, cellHeight: 116 },
  },
];

export function gridMinimum(iconSize: number): { cellWidth: number; cellHeight: number } {
  return {
    cellWidth: Math.max(GRID_LIMITS.cellWidth[0], Math.round(iconSize + 36)),
    cellHeight: Math.max(GRID_LIMITS.cellHeight[0], Math.round(iconSize + 40)),
  };
}

export function restoreGrid(raw: unknown): GridSettings | undefined {
  if (!raw || typeof raw !== "object") {
    return undefined;
  }
  const obj = raw as Record<string, unknown>;
  const iconSize = Number(obj.iconSize);
  const cellWidth = Number(obj.cellWidth);
  const cellHeight = Number(obj.cellHeight);
  if (
    !Number.isFinite(iconSize) ||
    !Number.isFinite(cellWidth) ||
    !Number.isFinite(cellHeight)
  ) {
    return undefined;
  }
  const clampedIcon = Math.max(GRID_LIMITS.iconSize[0], Math.min(GRID_LIMITS.iconSize[1], Math.round(iconSize)));
  const min = gridMinimum(clampedIcon);
  return {
    iconSize: clampedIcon,
    cellWidth: Math.max(min.cellWidth, Math.min(GRID_LIMITS.cellWidth[1], Math.round(cellWidth))),
    cellHeight: Math.max(min.cellHeight, Math.min(GRID_LIMITS.cellHeight[1], Math.round(cellHeight))),
  };
}

export function currentScreenResolution(): string {
  if (typeof window === "undefined") {
    return "1920x1080";
  }
  return `${window.innerWidth}x${window.innerHeight}`;
}

export function layoutStorageKey(resolution: string): string {
  return `desktop-layout:v1:${resolution}`;
}

export function computeGridColumns(viewportWidth: number, grid: GridSettings): number {
  return Math.max(4, Math.floor(Math.max(320, viewportWidth - 24) / grid.cellWidth));
}
