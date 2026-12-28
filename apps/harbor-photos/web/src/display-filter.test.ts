import { expect, it } from "vitest";
import { emptyFilter, hasLimits, screenMedia, validLimits } from "./display-filter";

it("keeps boundaries inclusive and counts overlapping file and pixel rules independently", () => {
  const rows = [
    { size: 1024, pixels: 100 },
    { size: 2048, pixels: 200 },
    { size: 1023, pixels: 99 },
    { size: 2049, pixels: 110 },
    { size: 1500, pixels: 201 },
    { size: 1800, pixels: null },
    { size: 100 },
  ];
  const active = { minPixels: 100, maxPixels: 200, minKiB: 1, maxKiB: 2 };
  expect(screenMedia(rows, active)).toEqual({
    items: [rows[0], rows[1], rows[5]],
    hidden: 4,
    pixelHits: 2,
    sizeHits: 3,
    unknown: 2,
  });
  expect(screenMedia(rows, emptyFilter()).items).toEqual(rows);
  expect(screenMedia(rows.slice(0, 2), active).hidden).toBe(0);
});

it("validates whole-number ranges and accepts zero for an unbounded side", () => {
  expect(hasLimits(emptyFilter())).toBe(false);
  expect(validLimits({ ...emptyFilter(), minPixels: 1024000 })).toBe(true);
  expect(validLimits({ ...emptyFilter(), minKiB: 4, maxKiB: 2 })).toBe(false);
  expect(validLimits({ ...emptyFilter(), maxPixels: -1 })).toBe(false);
  expect(validLimits({ ...emptyFilter(), minPixels: 9.1 })).toBe(false);
  expect(validLimits({ ...emptyFilter(), maxKiB: 2147483648 })).toBe(false);
});
