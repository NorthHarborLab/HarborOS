import { it, expect } from "vitest";
import { location, sceneOf, analyze } from "./analysis";
import { groupsOf } from "./groups";
import type { Asset } from "./library";

it("classifies light and color without server data", () => {
  expect(sceneOf(new Uint8ClampedArray([20, 25, 30, 255]))).toBe("night");
  expect(sceneOf(new Uint8ClampedArray([30, 150, 32, 255]))).toBe("green");
  expect(sceneOf(new Uint8ClampedArray([80, 145, 211, 255]))).toBe("sky");
  expect(sceneOf(new Uint8ClampedArray([244, 134, 28, 255]))).toBe("warm");
});
it("coarsens GPS and excludes invalid coordinates", () => {
  expect(location(31.201, 121.493)).toBe("31.2°N 121.5°E");
  expect(location(-19.4, -50.2)).toBe("19.4°S 50.2°W");
  expect(location(91, 160)).toBeUndefined();
});
it("reads an embedded GPS IFD only on request", async () => {
  const data = Buffer.alloc(146);
  data.set([255, 216, 255, 225, 0, 140, 69, 120, 105, 102, 0, 0]);
  const tiff = data.subarray(12);
  tiff.set([73, 73, 42, 0, 8, 0, 0, 0, 1, 0, 37, 136, 4, 0, 1, 0, 0, 0, 26, 0, 0, 0]);
  tiff[26] = 4;
  for (const [i, value] of [78, 80, 69, 104].entries()) {
    tiff.set([i + 1, 0, i % 2 ? 5 : 2, 0, i % 2 ? 3 : 2, 0, 0, 0, value, 0, 0, 0], 28 + i * 12);
  }
  for (const [i, value] of [31, 12, 0, 121, 30, 0].entries()) {
    tiff.writeUInt32LE(value, 80 + i * 8);
    tiff.writeUInt32LE(1, 84 + i * 8);
  }
  data.set([255, 217], 144);
  const file = new Blob([new Uint8Array(data)], { type: "image/jpeg" });
  expect(
    (await analyze(file, { people: false, place: false, scene: false })).place,
  ).toBeUndefined();
  expect((await analyze(file, { people: false, place: true, scene: false })).place).toBe(
    "31.2°N 121.5°E",
  );
});
it("keeps empty albums and independent references to the same asset", () => {
  const items = [
    {
      albums: ["one", "two"],
      people: [{ id: "me", name: "Alex" }],
      place: "town",
      scene: "sky",
    } as Asset,
  ];
  const groups = groupsOf(
    items,
    ["one", "two", "three"].map((id) => ({ id, name: id })),
    (_, en) => en,
  );
  expect(groups.map((g) => g.name)).toEqual(["one", "two", "three", "Alex", "Blue tones", "town"]);
  expect(groups.map((g) => g.items.length)).toEqual([1, 1, 0, 1, 1, 1]);
});

it("keeps same-named folders distinct and evaluates all smart album conditions", () => {
  const base = {
    path: "Trips/photo.jpg",
    tags: ["海边"],
    scene: "sky",
    people: [],
    albums: [],
    favorite: true,
  };
  const items = [
    { ...base, source: "one" },
    { ...base, source: "two", favorite: false },
  ] as unknown as Asset[];
  const groups = groupsOf(items, [{ id: "smart", name: "海边", rule: "★ 海边 Trips" }], (zh) => zh);
  expect(groups.filter((g) => g.kind === "folder")).toHaveLength(2);
  expect(groups.find((g) => g.kind === "manual")?.items).toEqual([items[0]]);
  expect(groups.find((g) => g.kind === "tag")?.items).toHaveLength(2);
  expect(groups.find((g) => g.kind === "favorite")?.items).toHaveLength(1);
});

it("keeps color traits distinct from inferred labels and private labels out of smart rules", () => {
  const asset = {
    scene: "green",
    albums: [],
    people: [],
    path: "1.jpg",
    scenes: [
      { key: "sign", zh: "广告招牌", en: "Signboard" },
      { key: "building", zh: "建筑", en: "Building" },
    ],
  } as unknown as Asset;
  const result = groupsOf(
    [asset, { ...asset, scene: "other", scenes: null }],
    [{ id: "private", name: "旧条件", rule: "广告招牌" }],
    (zh) => zh,
  );
  expect(result.filter((row) => row.kind === "scene").map((row) => row.name)).toEqual([
    "广告招牌",
    "建筑",
  ]);
  expect(result.filter((row) => row.kind === "tone").map((row) => row.name)).toEqual(["绿色调"]);
  expect(result.find((row) => row.kind === "manual")?.items).toHaveLength(0);
});
it("uses identical thresholds for worker RGB and foreground RGBA", () => {
  for (const rgb of [
    [45, 130, 120],
    [60, 200, 30],
    [30, 108, 205],
    [220, 145, 43],
    [32, 32, 32],
  ]) {
    expect(sceneOf(new Uint8Array(rgb), 3)).toBe(sceneOf(new Uint8ClampedArray([...rgb, 255])));
  }
});
