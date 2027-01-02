import type { MindSystemPulseDto } from "./types";
import { reportedCost } from "./procedureMetrics";

export type Rating = "useful" | "saved" | "redo" | "interrupt";
export interface Receipt {
  id: string;
  engine: string;
  kind: string;
  time: number;
  ms: number;
  version?: string;
  executor?: string;
  procedure?: number;
  rating?: Rating;
  route?: string;
  outcome?: string;
  tokens?: number;
  attribution?: "format" | "scope" | "rework" | "rollback";
  cost?: string;
}
export interface Entry {
  id: string;
  kind: "file" | "note" | "clip" | "digest";
  title: string;
  body: string;
  day: string;
  excerpt: string;
  time: number;
  star: number;
  feedback?: Rating;
  sourceTitle?: string;
  sourceText?: string;
}
export interface Report {
  revision: number;
  now: number;
  focus: number;
  quiet: number;
  rest: number;
  moodUntil: number;
  mood: number;
  delegated: number;
  limit: number;
  used: number;
  reward: number;
  lastRun: number;
  pulse: MindSystemPulseDto;
  items: Entry[];
  archives: { id: string; version: number; title: string; body: string; until: number }[];
  actions: {
    id: string;
    stage: string;
    time: number;
    reason: string;
    evidence: number;
    verdict?: string;
    ready: number;
    expires: number;
  }[];
  cases: { id: string; incident: string; scenario?: string; state?: string }[];
  daily: { key: string; time: number; value: number; count: number }[];
  drift: { time: number; reason: Rating; values: number[] }[];
  receipts: Receipt[];
  tasks: Receipt[];
}

// Rank within one project and task type. Scores never bypass dispatch checks.
export function standings(rows: Receipt[], pulse: MindSystemPulseDto) {
  const groups = new Map<string, Receipt[]>();
  for (const row of rows) {
    const key = JSON.stringify([row.kind, row.engine, row.executor, row.version, row.procedure]);
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key)!.push(row);
  }
  return [...groups.entries()]
    .map(([key, list]) => {
      const { engine, kind, version, executor, procedure } = list[0]!;
      const clean = engine.replace(/^cli-cleanroom:/, "");
      const cli =
        pulse.availableCliEngines.includes(clean) &&
        (!executor || pulse.cliVersions?.includes(executor)) &&
        (!version || pulse.cliVersions?.includes(clean + " " + version.split("/")[1]));
      const api =
        engine.startsWith("api:") &&
        pulse.availableApiModels.includes(engine.slice(4)) &&
        Number(pulse.remainingBudgetUsd) > 0;
      const eligible =
        engine === "offline" || !!(pulse.budgetKnown && pulse.diskCount != null && (api || cli));
      let adopted = 0,
        rejected = 0,
        duration = 0,
        cost: number | null = 0;
      for (const row of list) {
        const usd = reportedCost(row.cost ?? null);
        cost = cost == null || usd == null ? null : cost + usd;
        duration += row.ms;
        if (
          row.attribution === "rework" ||
          row.attribution === "rollback" ||
          row.rating === "redo" ||
          row.rating === "interrupt" ||
          (row.outcome && !["approved", "completed"].includes(row.outcome))
        )
          rejected++;
        else if (row.rating || row.outcome) adopted++;
      }
      const ms = Math.round(duration / list.length);
      const score = (adopted + 1) / (adopted + rejected + 2);
      return {
        key,
        kind,
        engine,
        version,
        executor,
        procedure,
        eligible,
        count: list.length,
        adopted,
        rejected,
        ms,
        cost,
        score,
      };
    })
    .sort(
      (a, b) =>
        a.kind.localeCompare(b.kind) ||
        Number(b.eligible) - Number(a.eligible) ||
        b.score - a.score ||
        a.ms - b.ms ||
        (a.cost ?? Infinity) - (b.cost ?? Infinity),
    );
}

export function excerpts(name: string, bytes: Uint8Array) {
  if (!/\.(?:txt|md|csv)$/i.test(name) || bytes.length > 65536) return [];
  try {
    const text = new TextDecoder("utf-8", { fatal: true }).decode(bytes);
    if (text.includes("\0")) return [];
    return text
      .split(/\r?\n/)
      .filter((line) => line.trim() && line.length <= 2000)
      .slice(0, 100);
  } catch {
    return [];
  }
}

export async function grayscale(file: File) {
  if (file.size > 4194304 || !["image/png", "image/jpeg"].includes(file.type))
    throw new Error("image");
  const bitmap = await createImageBitmap(file);
  try {
    const scale = Math.min(
      1,
      1024 / Math.max(bitmap.width, bitmap.height),
      Math.sqrt(524288 / (bitmap.width * bitmap.height)),
    );
    const canvas = document.createElement("canvas");
    const width = (canvas.width = Math.floor(bitmap.width * scale));
    const height = (canvas.height = Math.floor(bitmap.height * scale));
    const ctx = canvas.getContext("2d");
    if (!ctx || width < 16 || height < 16) throw new Error("image");
    ctx.fillStyle = "white";
    ctx.fillRect(0, 0, width, height);
    ctx.drawImage(bitmap, 0, 0, width, height);
    const bytes = ctx.getImageData(0, 0, width, height).data;
    const pixels = new Uint8Array(width * height);
    for (let i = 0; i < pixels.length; i++)
      pixels[i] = (77 * bytes[i * 4]! + 150 * bytes[i * 4 + 1]! + 29 * bytes[i * 4 + 2]!) >> 8;
    let raw = "";
    for (let i = 0; i < pixels.length; i += 8192)
      raw += String.fromCharCode(...pixels.subarray(i, i + 8192));
    return { pixels: btoa(raw), width, height };
  } finally {
    bitmap.close();
  }
}
