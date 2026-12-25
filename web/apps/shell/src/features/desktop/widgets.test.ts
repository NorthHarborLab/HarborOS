import { expect, it } from "vitest";
import type { AppManifest } from "@desktop/core";
import { emptyLayout, restoreLayout, reconcileLayout } from "./layout";
import { widgetLayout } from "./widgets";

const definition = {
  id: "resource",
  name: "资源",
  icon: "Monitor",
  minSize: { columns: 2, rows: 2 },
  defaultSize: { columns: 3, rows: 2 },
  maxSize: { columns: 6, rows: 4 },
};
const app: AppManifest = {
  id: "app",
  name: "测试",
  description: "测试",
  icon: "Box",
  version: "1.0.0",
  entryUrl: "https://app.example/",
  protocolVersion: 1,
  permissions: [],
  defaultSize: { width: 800, height: 600 },
  minSize: { width: 400, height: 300 },
  widgets: [definition],
};
const placement = { id: "resource", appId: "app", col: 0, row: 0, columns: 1, rows: 8 };

it("restores only distinct valid placements without retaining arbitrary personal data", () => {
  const layout = restoreLayout({
    ...emptyLayout(),
    widgets: [
      { ...placement, sample: "private" },
      placement,
      { ...placement, id: "other", rows: 0 },
      { ...placement, id: "third", col: -1 },
    ],
  });
  expect(layout.widgets).toEqual([placement]);
  expect(widgetLayout(layout, [], 8).items).toEqual([]);
});
it("reserves widget cells, clamps to manifest limits and preserves the stored layout", () => {
  const layout = { ...reconcileLayout(emptyLayout(), ["app"], 8), widgets: [placement] };
  const { items, entries } = widgetLayout(layout, [app], 8);
  expect(items[0]?.placement).toMatchObject({ columns: 2, rows: 4 });
  expect(entries[0]?.cell).toEqual({ col: 2, row: 0 });
  expect(layout.entries[0]?.cell).toEqual({ col: 0, row: 0 });
  expect(layout.widgets[0]?.rows).toBe(8);
});

it("restores only pixel coordinates and ignores invalid positions without losing the widget", () => {
  const saved = (position: object) =>
    restoreLayout({
      ...emptyLayout(),
      widgets: [{ ...placement, position }],
    }).widgets?.[0];
  expect(saved({ x: 37, y: 11, extra: "private" })).toEqual({
    ...placement,
    position: { x: 37, y: 11 },
  });
  for (const position of [
    { x: -1, y: 0 },
    { x: 1.2, y: 0 },
    { x: 0, y: "1" },
    { x: 42 },
    { x: 0, y: Infinity },
  ])
    expect(saved(position)).toEqual(placement);
});

it("allows pixel placements to overlap and only reserves cells for snapping widgets", () => {
  const free = { ...definition, snapToGrid: false };
  const floating = { ...app, widgets: [free, { ...free, id: "second" }] };
  const position = { x: 13, y: 27 };
  const layout = {
    ...reconcileLayout(emptyLayout(), ["app"], 8),
    widgets: [
      { ...placement, position },
      { ...placement, id: "second", position },
    ],
  };
  const { items, entries } = widgetLayout(layout, [floating], 8);
  expect(items.map((item) => item.placement.position)).toEqual([position, position]);
  expect(entries[0]?.cell).toEqual({ col: 0, row: 0 });
  const snapped = widgetLayout(layout, [app], 8);
  expect(snapped.items[0]?.placement.position).toBeUndefined();
  expect(snapped.entries[0]?.cell).toEqual({ col: 2, row: 0 });
  expect(layout.widgets[0]?.position).toEqual(position);
});
