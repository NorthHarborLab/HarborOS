export interface GridSettings {
  iconSize: number;
  cellWidth: number;
  cellHeight: number;
}

export const defaultGrid: GridSettings = { iconSize: 54, cellWidth: 96, cellHeight: 104 };
export const gridPresets = [
  { name: "小图标", grid: { iconSize: 40, cellWidth: 80, cellHeight: 88 } },
  { name: "中图标", grid: defaultGrid },
  { name: "大图标", grid: { iconSize: 72, cellWidth: 120, cellHeight: 128 } },
];

export const gridLimits = {
  iconSize: [32, 88],
  cellWidth: [72, 160],
  cellHeight: [80, 176],
} as const;

export function gridMinimum(iconSize: number) {
  return {
    cellWidth: Math.max(gridLimits.cellWidth[0], iconSize + 20),
    cellHeight: Math.max(gridLimits.cellHeight[0], iconSize + 46),
  };
}

export function restoreGrid(value: unknown): GridSettings | undefined {
  if (
    !value ||
    typeof value !== "object" ||
    !("iconSize" in value) ||
    !("cellWidth" in value) ||
    !("cellHeight" in value)
  )
    return;
  const { iconSize, cellWidth, cellHeight } = value;
  if (
    typeof iconSize !== "number" ||
    typeof cellWidth !== "number" ||
    typeof cellHeight !== "number" ||
    ![iconSize, cellWidth, cellHeight].every(Number.isSafeInteger) ||
    iconSize < gridLimits.iconSize[0] ||
    iconSize > gridLimits.iconSize[1]
  )
    return;
  const minimum = gridMinimum(iconSize);
  if (
    cellWidth < minimum.cellWidth ||
    cellWidth > gridLimits.cellWidth[1] ||
    cellHeight < minimum.cellHeight ||
    cellHeight > gridLimits.cellHeight[1]
  )
    return;
  return { iconSize, cellWidth, cellHeight };
}

export function gridColumns(viewportWidth: number, grid = defaultGrid) {
  return Math.max(1, Math.floor((viewportWidth - 48) / grid.cellWidth));
}

export const layoutKey = "desktop-layout:v1";
export const resolutionPattern = /^[1-9]\d{0,4}x[1-9]\d{0,4}$/;

export function screenResolution() {
  return `${window.screen.width || innerWidth}x${window.screen.height || innerHeight}`;
}

export function layoutResolution(key: string) {
  if (!key.startsWith(layoutKey + ":")) return;
  const resolution = key.slice(layoutKey.length + 1);
  return resolutionPattern.test(resolution) ? resolution : undefined;
}
