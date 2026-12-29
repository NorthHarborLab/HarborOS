import type { LadderRuntime, LadderState, LadderApp } from "@harbor/desktop-sdk";
import type { Application, Choice, Point, RouteRate } from "./definitions/types";
export function bytes(n: number) {
  const index = Math.min(3, Math.floor(Math.log(Math.max(n, 1)) / Math.log(1024)));
  return (n / 1024 ** index).toFixed(index ? 1 : 0) + " " + ["B", "KB", "MB", "GB"][index];
}
export function exits(state: LadderState): Choice[] {
  return [
    { value: "DIRECT", label: "直连" },
    { value: "REJECT", label: "拒绝连接" },
    ...state.policy.groups.map((g) => ({ value: g.name, label: g.name })),
    ...state.nodes.map((n) => ({ value: n.id, label: n.name + (n.available ? "" : " · 已失效") })),
  ];
}
export function applications(state: LadderState, history: Map<string, number[]>): Application[] {
  const all = new Map<string, LadderApp>();
  for (const item of state.runtime.apps) all.set(item.path, item);
  for (const binding of state.policy.bindings)
    all.set(binding.path, {
      path: binding.path,
      name: binding.name,
      icon: all.get(binding.path)?.icon ?? "",
      processes: all.get(binding.path)?.processes ?? 0,
    });
  const rows = new Map<string, Application>();
  const bindings = new Map(state.policy.bindings.map((b) => [b.path, b.outbound]));
  function row(item: LadderApp): Application {
    const trend = history.get(item.path) ?? [];
    return {
      ...item,
      binding: bindings.get(item.path) ?? "",
      count: 0,
      actual: [],
      rate: trend.at(-1) ?? 0,
      trend,
    };
  }
  for (const item of all.values()) rows.set(item.path, row(item));
  for (const c of state.runtime.connections) {
    const current =
      rows.get(c.path) ??
      row({ name: c.path.split("/").pop() || "未识别进程", path: c.path, processes: 0, icon: "" });
    current.count++;
    if (c.outbound && !current.actual.includes(c.outbound)) current.actual.push(c.outbound);
    rows.set(c.path, current);
  }
  return Array.from(rows.values()).sort(
    (a, b) =>
      Number(!!b.binding) - Number(!!a.binding) ||
      Number(b.count > 0) - Number(a.count > 0) ||
      Number(b.processes > 0) - Number(a.processes > 0) ||
      a.name.localeCompare(b.name),
  );
}
export function sample(
  prev: LadderRuntime,
  now: LadderRuntime,
  dt: number,
  history: Map<string, number[]>,
): Point {
  const rates = new Map<string, number>();
  const routes = new Map<string, RouteRate>();
  const last = new Map(prev.connections.map((c) => [c.id, c]));
  for (const c of now.connections) {
    const previous = last.get(c.id);
    const down = Math.max(0, c.download - (previous?.download ?? 0)) / dt;
    const up = Math.max(0, c.upload - (previous?.upload ?? 0)) / dt;
    rates.set(c.path, (rates.get(c.path) ?? 0) + down);
    if (!down && !up) continue;
    const key = routeKey(c.path, c.outbound);
    const route = routes.get(key) ?? { path: c.path, outbound: c.outbound, down: 0, up: 0 };
    route.down += down;
    route.up += up;
    routes.set(key, route);
  }
  for (const path of new Set([...rates.keys(), ...history.keys()])) {
    const data = [...(history.get(path) ?? []), rates.get(path) ?? 0].slice(-60);
    if (data.some(Boolean) || rates.has(path)) history.set(path, data);
    else history.delete(path);
  }
  return {
    at: performance.now(),
    down: Math.max(0, now.download - prev.download) / dt,
    up: Math.max(0, now.upload - prev.upload) / dt,
    routes: [...routes.values()],
  };
}

export function routeKey(path: string, outbound: string) {
  return path + "\0" + outbound;
}
