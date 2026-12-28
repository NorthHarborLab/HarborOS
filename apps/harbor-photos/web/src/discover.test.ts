import { expect, it } from "vitest";
import { matches, stacks, difference, representative } from "./discover";
import type { Asset } from "./library";
import { groupsOf } from "./groups";

const item: Asset = {
  source: "a",
  path: "旅行/山/one.jpg",
  key: "one",
  modified: Date.UTC(2026, 5, 1, 17),
  albums: ["id"],
  size: 1200,
  favorite: true,
  people: [
    { id: "1", name: "小林", alias: "林", crop: [0, 0, 1, 1] },
    { id: "2", name: "王", crop: [0, 0, 1, 1] },
  ],
  scene: "sky",
  place: null,
  scanned: true,
  taken: null,
  tags: ["海港"],
  detail: {
    camera: "Camera A",
    lens: "zoom",
    rating: 4,
    caption: "旅行",
    ocr: "航班",
    visual: "0123456789abcdef123456",
  },
};
it("matches combined conditions and dates in the account zone", () => {
  expect(
    matches(item, 'camera:"Camera A" rating:4 person:林 person:王 -person:周 tag:海港 蓝天 航班 ★'),
  ).toBe(true);
  expect(matches(item, "-person:王")).toBe(false);
  expect(matches(item, "from:2026-06-02", "Asia/Shanghai")).toBe(true);
  expect(matches(item, "from:2026-06-02", "UTC")).toBe(false);
  expect(matches(item, "rating:5")).toBe(false);
});
it("keeps album order and cover separate, builds folders and collapses related frames", () => {
  const other = {
    ...item,
    key: "other",
    covers: ["id"],
    detail: { rating: 1, visual: "1123456789abcdef123456" },
  };
  const all = groupsOf([other, item], [{ id: "id", name: "旅行", order: "rating" }], (zh) => zh);
  const book = all.find((i) => i.kind === "manual")!;
  expect(book.items.map((i) => i.key)).toEqual(["one", "other"]);
  expect(book.image).toEqual(other);
  expect(all.find((i) => i.name === "山")?.parent).toBe("a/旅行");
  expect(stacks([item, other])).toEqual([[item, other]]);
  expect(representative([item, { ...other, detail: { ...other.detail, picked: 1234 } }]).key).toBe(
    "other",
  );
  expect(difference("", "")).toBe(Infinity);
});
it("uses scene corrections only in personal search and keeps old sharing predicates stable", () => {
  const sign = {
    ...item,
    scene: "green",
    scenes: [{ key: "sign", group: "records", zh: "广告招牌", en: "Signboard", manual: true }],
  };
  expect(matches(sign, "绿植", "UTC", "browse")).toBe(false);
  expect(matches(sign, "绿色调 scene:广告招牌", "UTC", "browse")).toBe(true);
  expect(matches(sign, "scene:Signboard", "UTC", "browse")).toBe(true);
  expect(matches(sign, "scene:广告招牌")).toBe(false);
  expect(matches(sign, "绿植")).toBe(true);
});
