import type { DesktopDevGitCommitItem } from "@mistyberry/desktop-sdk";
export interface CommitRefBadge {
  raw: string;
  label: string;
  kind: "head" | "tag" | "remote" | "branch";
  tone: "success" | "warning" | "danger" | "info" | "neutral";
}

export interface CommitGraphSegment {
  d: string;
  colorVar: string;
  dashed?: boolean;
}

export interface CommitGraphRow {
  commit: DesktopDevGitCommitItem;
  rowIndex: number;
  nodeLane: number;
  laneCount: number;
  svgWidth: number;
  svgHeight: number;
  nodeCx: number;
  nodeCy: number;
  nodeRadius: number;
  nodeColorVar: string;
  isMerge: boolean;
  isRoot: boolean;
  segments: CommitGraphSegment[];
  refBadges: CommitRefBadge[];
}

export interface CommitGraphLayout {
  rows: CommitGraphRow[];
  maxLanes: number;
  rowHeight: number;
  laneWidth: number;
}

/**
 * 严格使用明暗双模语义 CSS Token 绘制 Commit Graph 轨道线与节点，零硬编码字面量色值。
 */
export const COMMIT_GRAPH_LANE_COLORS = [
  "var(--accent)",
  "var(--success)",
  "var(--warning)",
  "var(--info)",
  "var(--danger)",
  "var(--accent-text)",
] as const;

export const DEFAULT_GRAPH_ROW_HEIGHT = 36;
export const DEFAULT_GRAPH_LANE_WIDTH = 14;
export const DEFAULT_GRAPH_PAD_X = 10;

interface ActiveLaneState {
  hash: string;
  colorIndex: number;
}

function laneCenterX(lane: number, laneWidth: number, padX: number): number {
  return padX + lane * laneWidth;
}

function buildVerticalPath(x: number, y1: number, y2: number): string {
  return `M ${x} ${y1} L ${x} ${y2}`;
}

function buildSmoothCurvePath(x1: number, y1: number, x2: number, y2: number): string {
  if (x1 === x2) {
    return buildVerticalPath(x1, y1, y2);
  }
  const midY = Number(((y1 + y2) / 2).toFixed(2));
  return `M ${x1} ${y1} C ${x1} ${midY}, ${x2} ${midY}, ${x2} ${y2}`;
}

function allocateFreeLane(lanes: Array<ActiveLaneState | null>): number {
  const idx = lanes.findIndex((item) => item === null);
  if (idx !== -1) return idx;
  lanes.push(null);
  return lanes.length - 1;
}

function trimTrailingEmptyLanes(lanes: Array<ActiveLaneState | null>): void {
  while (lanes.length > 0 && lanes[lanes.length - 1] === null) {
    lanes.pop();
  }
}

/**
 * 解析 Git log 的 refs 装饰数组（如 "HEAD -> main", "origin/main", "tag: v1.1.0"）为语义徽章。
 */
export function parseCommitRefBadges(refs: readonly string[] | null | undefined): CommitRefBadge[] {
  if (!refs || refs.length === 0) return [];
  const badges: CommitRefBadge[] = [];

  for (const rawEntry of refs) {
    const trimmed = rawEntry.trim();
    if (!trimmed) continue;

    if (trimmed.startsWith("HEAD -> ")) {
      const targetBranch = trimmed.slice("HEAD -> ".length).trim();
      badges.push({
        raw: "HEAD",
        label: "HEAD",
        kind: "head",
        tone: "info",
      });
      if (targetBranch) {
        badges.push({
          raw: trimmed,
          label: targetBranch,
          kind: "branch",
          tone: "success",
        });
      }
      continue;
    }

    if (trimmed === "HEAD") {
      badges.push({
        raw: trimmed,
        label: "HEAD",
        kind: "head",
        tone: "info",
      });
      continue;
    }

    if (trimmed.toLowerCase().startsWith("tag:")) {
      const tagName = trimmed.slice(4).trim();
      badges.push({
        raw: trimmed,
        label: tagName || trimmed,
        kind: "tag",
        tone: "warning",
      });
      continue;
    }

    if (trimmed.includes("/")) {
      badges.push({
        raw: trimmed,
        label: trimmed,
        kind: "remote",
        tone: "neutral",
      });
      continue;
    }

    badges.push({
      raw: trimmed,
      label: trimmed,
      kind: "branch",
      tone: "success",
    });
  }

  return badges;
}

/**
 * 纯函数拓扑布局算法：按拓扑时间序列提交计算各节点的分支轨道（lane）与父子合并连线 SVG 路径。
 */
export function buildCommitGraphLayout(
  commits: readonly DesktopDevGitCommitItem[],
  options?: {
    rowHeight?: number;
    laneWidth?: number;
    padX?: number;
  },
): CommitGraphLayout {
  const rowHeight = options?.rowHeight ?? DEFAULT_GRAPH_ROW_HEIGHT;
  const laneWidth = options?.laneWidth ?? DEFAULT_GRAPH_LANE_WIDTH;
  const padX = options?.padX ?? DEFAULT_GRAPH_PAD_X;
  const midY = rowHeight / 2;

  if (!commits || commits.length === 0) {
    return {
      rows: [],
      maxLanes: 0,
      rowHeight,
      laneWidth,
    };
  }

  const activeLanes: Array<ActiveLaneState | null> = [];
  let nextColorSeed = 0;
  let globalMaxLanes = 1;
  const rows: CommitGraphRow[] = [];

  const colorAt = (index: number): string =>
    COMMIT_GRAPH_LANE_COLORS[index % COMMIT_GRAPH_LANE_COLORS.length] ?? "var(--accent)";

  for (let rowIndex = 0; rowIndex < commits.length; rowIndex += 1) {
    const commit = commits[rowIndex]!;
    const segments: CommitGraphSegment[] = [];

    // 1. 查找当前提交是否已被上方子提交预约在一条或多条轨道中
    const matchingLanes: number[] = [];
    for (let i = 0; i < activeLanes.length; i += 1) {
      if (activeLanes[i]?.hash === commit.hash) {
        matchingLanes.push(i);
      }
    }

    let nodeLane: number;
    let nodeColorIndex: number;
    const hadIncoming = matchingLanes.length > 0;

    if (hadIncoming) {
      nodeLane = matchingLanes[0]!;
      nodeColorIndex = activeLanes[nodeLane]!.colorIndex;
    } else {
      nodeLane = allocateFreeLane(activeLanes);
      nodeColorIndex = nextColorSeed;
      nextColorSeed += 1;
      activeLanes[nodeLane] = {
        hash: commit.hash,
        colorIndex: nodeColorIndex,
      };
    }

    const nodeX = laneCenterX(nodeLane, laneWidth, padX);

    // 2. 绘制上半行输入边：所有指向当前 commit 的轨道汇聚到 (nodeX, midY)，其余活跃轨道在各自列上半段直通
    const lanesBeforeParentsCount = activeLanes.length;
    const preExistingOtherLanes: Array<{ lane: number; colorIndex: number }> = [];

    for (let col = 0; col < lanesBeforeParentsCount; col += 1) {
      const state = activeLanes[col];
      if (!state) continue;

      if (state.hash === commit.hash) {
        if (hadIncoming) {
          const fromX = laneCenterX(col, laneWidth, padX);
          segments.push({
            d: buildSmoothCurvePath(fromX, 0, nodeX, midY),
            colorVar: colorAt(state.colorIndex),
          });
        }
        if (col !== nodeLane) {
          // 额外汇聚轨道在汇入当前节点后释放
          activeLanes[col] = null;
        }
      } else {
        preExistingOtherLanes.push({ lane: col, colorIndex: state.colorIndex });
      }
    }

    // 其余不指向当前节点的活跃轨道贯穿整行 (0 -> rowHeight)
    for (const item of preExistingOtherLanes) {
      const x = laneCenterX(item.lane, laneWidth, padX);
      segments.push({
        d: buildVerticalPath(x, 0, rowHeight),
        colorVar: colorAt(item.colorIndex),
      });
    }

    // 3. 处理父提交（第一父提交延续主轨或汇入已有父轨，附加合并父提交分配或复用分支轨）
    const parents = commit.parents ?? [];
    if (parents.length === 0) {
      activeLanes[nodeLane] = null;
    } else {
      const firstParent = parents[0]!;
      const existingFirstIdx = activeLanes.findIndex(
        (item, idx) => idx !== nodeLane && item?.hash === firstParent,
      );

      if (existingFirstIdx !== -1) {
        const targetX = laneCenterX(existingFirstIdx, laneWidth, padX);
        segments.push({
          d: buildSmoothCurvePath(nodeX, midY, targetX, rowHeight),
          colorVar: colorAt(nodeColorIndex),
        });
        activeLanes[nodeLane] = null;
      } else {
        activeLanes[nodeLane] = {
          hash: firstParent,
          colorIndex: nodeColorIndex,
        };
        segments.push({
          d: buildVerticalPath(nodeX, midY, rowHeight),
          colorVar: colorAt(nodeColorIndex),
        });
      }

      for (let pIdx = 1; pIdx < parents.length; pIdx += 1) {
        const mergeParent = parents[pIdx]!;
        const existingParentLane = activeLanes.findIndex((item) => item?.hash === mergeParent);

        if (existingParentLane !== -1) {
          const existingState = activeLanes[existingParentLane]!;
          const targetX = laneCenterX(existingParentLane, laneWidth, padX);
          segments.push({
            d: buildSmoothCurvePath(nodeX, midY, targetX, rowHeight),
            colorVar: colorAt(existingState.colorIndex),
          });
        } else {
          const mergeLane = allocateFreeLane(activeLanes);
          const mergeColorIndex = nextColorSeed;
          nextColorSeed += 1;
          activeLanes[mergeLane] = {
            hash: mergeParent,
            colorIndex: mergeColorIndex,
          };
          const targetX = laneCenterX(mergeLane, laneWidth, padX);
          segments.push({
            d: buildSmoothCurvePath(nodeX, midY, targetX, rowHeight),
            colorVar: colorAt(mergeColorIndex),
          });
        }
      }
    }

    const rowMaxLanes = Math.max(1, lanesBeforeParentsCount, activeLanes.length, nodeLane + 1);
    if (rowMaxLanes > globalMaxLanes) {
      globalMaxLanes = rowMaxLanes;
    }

    trimTrailingEmptyLanes(activeLanes);

    const isMerge = parents.length > 1;
    const isRoot = parents.length === 0;
    const svgWidth = padX * 2 + Math.max(0, rowMaxLanes - 1) * laneWidth;

    rows.push({
      commit,
      rowIndex,
      nodeLane,
      laneCount: rowMaxLanes,
      svgWidth,
      svgHeight: rowHeight,
      nodeCx: nodeX,
      nodeCy: midY,
      nodeRadius: isMerge ? 4.5 : 3.75,
      nodeColorVar: colorAt(nodeColorIndex),
      isMerge,
      isRoot,
      segments,
      refBadges: parseCommitRefBadges(commit.refs),
    });
  }

  // 统一各行或保留紧凑宽度，同时记录全局最大轨道数
  return {
    rows,
    maxLanes: globalMaxLanes,
    rowHeight,
    laneWidth,
  };
}
