import type { Asset } from "./library";
import { describe, expect, it } from "vitest";
import { rectangle, markMatches, frame, type FaceMark } from "./faces-data";
describe("face review", () => {
  it("normalizes reverse drag and clips to the actual image", () => {
    expect(rectangle(0.8, 0.5, -0.2, 1.5)).toEqual([0, 0.5, 0.8, 0.5]);
    expect(frame([0.25, 0.25, 0.5, 0.5])).toEqual({
      left: "25%",
      top: "25%",
      width: "50%",
      height: "50%",
    });
  });
  it("keeps private and ignored observations out of general, pending and unnamed lists", () => {
    const mark: FaceMark = { id: "p", name: null, crop: [0.5, 0.5, 0.1, 0.1] };
    for (const tab of ["all", "unnamed", "pending"]) {
      expect(markMatches(mark, tab)).toBe(true);
      expect(markMatches({ ...mark, hidden: 1 }, tab)).toBe(false);
      expect(markMatches({ ...mark, ignored: 1 }, tab)).toBe(false);
    }
    expect(markMatches({ ...mark, confirmed: 1 }, "pending")).toBe(false);
    expect(markMatches({ ...mark, hidden: 1 }, "hidden")).toBe(true);
    expect(markMatches({ ...mark, ignored: 1 }, "ignored")).toBe(true);
  });
});

it("separates single sightings from uncertain or suggested matches", () => {
  const mark: FaceMark = { id: "p", name: null, crop: [0, 0, 0.5, 0.5] };
  expect(markMatches({ ...mark, publication: "single" }, "single")).toBe(true);
  for (const candidate of [
    { ...mark, publication: "review" as const },
    { ...mark, suggestion: "target" },
  ]) {
    expect(markMatches(candidate, "pending")).toBe(true);
    expect(markMatches(candidate, "all")).toBe(false);
    expect(markMatches(candidate, "single")).toBe(false);
  }
});
it("chooses the best automatic cover until the owner picks one", async () => {
  const { groupsOf } = await import("./groups");
  const items = [15, 88, 20, 99].map((quality, i) => ({
    path: String(i),
    albums: [],
    people: [
      {
        id: "p",
        crop: [0, 0, 0.5, 0.5],
        quality,
        cover: 0,
        publication: i === 3 ? "review" : "person",
      },
    ],
  }));
  const cover = () => groupsOf(items as unknown as Asset[], [], (zh) => zh)[0]?.image;
  expect(cover()).toBe(items[1]);
  items[2]!.people[0]!.cover = 1;
  expect(cover()).toBe(items[2]);
});
