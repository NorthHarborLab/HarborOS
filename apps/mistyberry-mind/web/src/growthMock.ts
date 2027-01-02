import type { MindSystemPulseDto } from "./types";
import type { Report } from "./growth";
export function previewGrowth(pulse: MindSystemPulseDto) {
  const projects = new Map<string, Report>();
  return (method: string, path: string, data: Record<string, unknown>) => {
    const key =
      method === "GET"
        ? (new URL(path, "http://localhost").searchParams.get("projectId") ?? "")
        : String(data.projectId ?? "");
    const now = Date.now();
    const state: Report = projects.get(key) ?? {
      now,
      revision: 1,
      rest: 0,
      quiet: 0,
      focus: 0,
      mood: 0,
      moodUntil: 0,
      delegated: 1,
      limit: 0,
      reward: 0,
      used: 0,
      lastRun: 0,
      pulse: { ...pulse, diskCount: 1, diskAlerts: 0, budgetKnown: true },
      actions: [],
      items: [],
      archives: [],
      cases: [],
      daily: [],
      tasks: [],
      receipts: [{ id: "demo", kind: "chat", engine: "offline", ms: 16, cost: "0", time: now }],
      drift: [],
    };
    projects.set(key, state);
    state.now = now;
    if (method === "GET") return state;
    state.revision++;
    const id = String(data.id || state.revision);
    if (data.action === "save") {
      state.items = state.items.filter((i) => i.id !== id);
      state.items.unshift({
        id,
        day: String(data.day),
        kind: data.choice === "file" ? "file" : "note",
        star: 0,
        excerpt: String(data.excerpt),
        title: String(data.title),
        body: String(data.text),
        time: now,
      });
    }
    if (data.action === "delete") state.items = state.items.filter((i) => i.id !== id);
    if (data.action === "star")
      state.items = state.items.map((i) => (i.id === id ? { ...i, star: 1 - i.star } : i));
    if (data.action === "allowance") state.limit = Number(data.limit);
    if (data.action === "focus") state.focus = now + 3600000 * Number(data.hours);
    if (data.action === "propose")
      state.actions.unshift({
        id,
        stage: "waiting",
        reason: String(data.choice),
        time: now,
        ready: now + 180000,
        expires: now + 86400000,
        evidence: 0,
      });
    if (data.action === "reject" && state.actions[0]) state.actions[0].stage = "rejected";
    if (data.action === "rate" && state.receipts[0]) {
      state.receipts[0].rating = "useful";
      state.drift.push({ reason: "useful", time: now, values: [-0.01, 0.015, 0, 0.005, 0.025] });
    }
    if (data.action === "reset") state.drift = [];
  };
}
