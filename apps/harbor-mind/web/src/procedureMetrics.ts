export const paths = {
  manual: "procedureManual",
  compare: "procedureCompare",
  reuse: "procedureReuse",
  replan: "procedureReplan",
} as const;

export interface ProcedureMetric {
  procedureId: string;
  version: number;
  path: keyof typeof paths;
  engine: string;
  dependency: string;
  samples: number;
  approved: number;
  rework: number;
  failed: number;
  elapsedMs: number | null;
  tokens: number | null;
  costUsd: string | number | null;
}

export function groupMetrics(rows: ProcedureMetric[]) {
  const groups = new Map<string, ProcedureMetric[]>();
  for (const row of rows) {
    const list = groups.get(row.procedureId) ?? [];
    list.push(row);
    groups.set(row.procedureId, list);
  }
  const order = Object.keys(paths);
  for (const group of groups.values()) {
    group.sort((a, b) => b.version - a.version || order.indexOf(a.path) - order.indexOf(b.path));
  }
  return groups;
}

// A missing receipt must not appear to be free.
export function reportedCost(value: ProcedureMetric["costUsd"]) {
  if (value == null || (typeof value === "string" && !value.trim())) return null;
  const cost = Number(value);
  return Number.isFinite(cost) && cost >= 0 ? cost : null;
}
