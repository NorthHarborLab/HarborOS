import type { Application, Rates, RouteRate } from "./definitions/types";
import { routeKey } from "./telemetry";

export const minZoom = 0.4;
export const maxZoom = 2;
export const minMapWidth = 760;
const spacing = 86;

export function mapSize(width: number, height: number, rows: number, exits: number, zoom: number) {
  const natural = Math.max(rows, exits, 1) * spacing;
  return {
    visible: (height - 1) / zoom,
    width: Math.max(minMapWidth, (width - 1) / Math.min(1, zoom)),
    height: Math.max(natural, (height - 1) / zoom),
    fit: Math.max(minZoom, Math.min(1, (width - 1) / minMapWidth, (height - 1) / natural)),
  };
}

export function flowData(
  items: Application[],
  rates: RouteRate[],
  configured: boolean,
  defaultExit: string,
  focus: string,
) {
  const paths = items.map((app) => ({
    app,
    targets: configured ? [app.binding || defaultExit] : app.actual,
    down: 0,
    up: 0,
  }));
  const ids = [...new Set(paths.flatMap((x) => x.targets))].sort();
  const exits = ids.map((id, index) => ({ id, index, down: 0, up: 0 }));
  const destinations = new Map(exits.map((exit) => [exit.id, exit]));
  const speeds = new Map<string, Rates>();
  if (!configured) for (const rate of rates) speeds.set(routeKey(rate.path, rate.outbound), rate);
  const rows = paths
    .filter(({ targets }) => !focus || targets.includes(focus))
    .sort(
      (a, b) =>
        (destinations.get(a.targets[0]!)?.index ?? Infinity) -
        (destinations.get(b.targets[0]!)?.index ?? Infinity),
    );
  const links = rows.flatMap((row, index) =>
    row.targets.map((id) => {
      const exit = destinations.get(id)!;
      const key = routeKey(row.app.path, id);
      const { down, up } = speeds.get(key) ?? { down: 0, up: 0 };
      exit.down += down;
      exit.up += up;
      row.down += down;
      row.up += up;
      return { key, app: row.app, exit, down, up, index };
    }),
  );
  return { rows, exits, links };
}

// 两栏使用独立行高。较短的一栏按滚动比例移动，避免数百个应用把少量出口推到视口外。
export function flowViewport(
  graph: ReturnType<typeof flowData>,
  size: ReturnType<typeof mapSize>,
  top: number,
) {
  const offset = Math.min(top, size.height - size.visible);
  const progress = offset / Math.max(1, size.height - size.visible);
  function column(count: number) {
    const height = Math.max(size.visible, count * spacing);
    const start = (size.height - height) * progress;
    return {
      style: { height: height + "px", transform: "translateY(" + start + "px)" },
      center: (index: number) => start + ((index + 0.5) * height) / count,
    };
  }
  const left = column(graph.rows.length);
  const right = column(graph.exits.length);
  const links = graph.links.flatMap((link) => {
    const from = left.center(link.index);
    const to = right.center(link.exit.index);
    const anchor = graph.rows.length >= graph.exits.length ? from : to;
    if (anchor < offset - 36 || anchor > offset + size.visible + 36) return [];
    return [{ ...link, d: "M0 " + from + " C 45 " + from + " 55 " + to + " 100 " + to }];
  });
  return { left: left.style, right: right.style, links };
}
