export interface Source {
  id: string;
  version: number;
  title: string;
  updated: number;
}

export interface ReplayDraft {
  memoryId: string;
  memoryVersion: number;
  commit: string;
  committed: string;
  incident: string;
  occurred: string;
  samples: string;
  deadline: number;
  original: number;
  alternative: number;
}

export interface ReplayMetrics {
  duration: number;
  wait: number;
  late: number;
}

export interface Replay extends ReplayDraft {
  id: string;
  title: string;
  updated: number;
  created: number;
  a: ReplayMetrics;
  b: ReplayMetrics;
  pending?: boolean;
  predicted?: boolean;
  chosen?: boolean;
  decided?: number;
}

export interface CompanionReport {
  projectId: string;
  version: number;
  enabled: boolean;
  locked?: boolean;
  sources: Source[];
  rows: Replay[];
}

export function replayDraft(row?: Replay): ReplayDraft {
  return {
    memoryId: row?.memoryId ?? "",
    memoryVersion: row?.memoryVersion ?? 0,
    commit: row?.commit ?? "",
    committed: row?.committed ?? "",
    incident: row?.incident ?? "",
    occurred: row?.occurred ?? "",
    samples: row?.samples ?? "",
    deadline: row?.deadline ?? 1000,
    original: row?.original ?? 1,
    alternative: row?.alternative ?? 2,
  };
}

export function validReplay(input: ReplayDraft, today = new Date().toISOString().slice(0, 10)) {
  const validInt = (n: number, max: number) => Number.isInteger(n) && n >= 1 && n <= max;
  const date = (value: string) => {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value > today) return false;
    const parsed = new Date(value);
    return !Number.isNaN(parsed.getTime()) && parsed.toISOString().slice(0, 10) === value;
  };
  const samples = input.samples.split(/[,，]/).map((x) => x.trim());
  return (
    !!input.memoryId &&
    /^[a-fA-F\d]{7,64}$/.test(input.commit.trim()) &&
    /^[\p{L}\p{Nd}#_.-]{1,80}$/u.test(input.incident.trim()) &&
    date(input.committed) &&
    date(input.occurred) &&
    input.committed <= input.occurred &&
    validInt(input.original, 64) &&
    validInt(input.alternative, 64) &&
    input.original !== input.alternative &&
    validInt(input.deadline, 3600000) &&
    samples.length >= 2 &&
    samples.length <= 64 &&
    samples.every((x) => /^\d+$/.test(x) && validInt(Number(x), 3600000))
  );
}

export function predictionStats(rows: Replay[]) {
  const complete = rows.filter(
    (r) => typeof r.chosen === "boolean" && typeof r.predicted === "boolean",
  );
  return { count: complete.length, hits: complete.filter((r) => r.chosen === r.predicted).length };
}
