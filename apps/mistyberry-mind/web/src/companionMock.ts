import {
  replayDraft,
  validReplay,
  type CompanionReport,
  type Replay,
  type ReplayDraft,
} from "./companion";

// Preview-only state. Every reload starts with a single sample source and no predictions.
const reports = new Map<string, CompanionReport>();
const predictions = new Map<string, boolean>();
let sequence = 0;

function compare(input: ReplayDraft, limit: number) {
  const slots = Array<number>(limit).fill(0);
  let wait = 0;
  let late = 0;
  for (const ms of input.samples.split(/[,，]/).map(Number)) {
    const start = Math.min(...slots);
    wait = Math.max(wait, start);
    slots[slots.indexOf(start)] = start + ms;
    if (start + ms > input.deadline) late++;
  }
  return { wait, late, duration: Math.max(...slots) };
}

export function companionPreview(
  method: string,
  path: string,
  body: Record<string, unknown>,
): unknown {
  const projectId =
    method === "GET"
      ? (new URLSearchParams(path.split("?")[1]).get("projectId") ?? "")
      : String(body.projectId ?? "");
  let report = reports.get(projectId);
  if (!report) {
    report = {
      projectId,
      version: 1,
      enabled: false,
      sources: [
        { id: "preview-note", title: "批处理回顾 · Batch review", version: 1, updated: Date.now() },
      ],
      rows: [],
    };
    reports.set(projectId, report);
  }
  if (method === "GET") return structuredClone(report);
  if (method !== "POST" || report.version !== body.version) throw new Error("replay_changed");
  const row = report.rows.find((r) => r.id === body.id);
  switch (body.action) {
    case "enable":
      report.enabled = true;
      break;
    case "disable":
    case "clearPredictions":
    case "clear":
      report.enabled = false;
      for (const item of report.rows) {
        if (body.action !== "disable" || item.pending) {
          predictions.delete(item.id);
          delete item.predicted;
          delete item.chosen;
          delete item.decided;
          delete item.pending;
        }
      }
      if (body.action === "clear") report.rows = [];
      break;
    case "choose":
      if (!report.enabled || !row?.pending || typeof body.chosen !== "boolean")
        throw new Error("replay_changed");
      row.predicted = predictions.get(row.id);
      row.chosen = body.chosen;
      row.decided = Date.now();
      row.pending = false;
      predictions.delete(row.id);
      break;
    case "remove":
      if (!row) throw new Error("replay_changed");
      predictions.delete(row.id);
      report.rows = report.rows.filter((r) => r.id !== row.id);
      break;
    case "replay":
    case "correct": {
      const input = replayDraft(body as unknown as Replay);
      const source = report.sources.find(
        (note) => note.id === input.memoryId && note.version === input.memoryVersion,
      );
      if (!validReplay(input) || !source || (body.action === "correct" && !row))
        throw new Error("invalid_request");
      if (
        report.rows.some(
          (r) =>
            r !== row &&
            r.memoryId === input.memoryId &&
            r.commit === input.commit &&
            r.incident === input.incident &&
            r.occurred === input.occurred,
        )
      )
        throw new Error("replay_changed");
      const id = "preview-" + ++sequence;
      const a = compare(input, input.original);
      const b = compare(input, input.alternative);
      const created: Replay = {
        ...input,
        id,
        title: source.title,
        updated: source.updated,
        created: Date.now(),
        a,
        b,
      };
      if (body.action === "correct" && row) {
        predictions.delete(row.id);
        report.rows = report.rows.filter((r) => r.id !== row.id);
      } else if (report.enabled) {
        const prior = b.late < a.late || (b.late === a.late && input.alternative < input.original);
        const score = report.rows.reduce(
          (n, x) => {
            if (
              x.chosen === undefined ||
              x.alternative > x.original !== input.alternative > input.original
            )
              return n;
            return n + (x.chosen ? 1 : -1) * (x.predicted === x.chosen ? 1 : 2);
          },
          prior ? 1 : -1,
        );
        predictions.set(id, score === 0 ? prior : score > 0);
        created.pending = true;
      }
      report.rows.unshift(created);
      break;
    }
    default:
      throw new Error("invalid_request");
  }
  report.version++;
  return structuredClone(report);
}
