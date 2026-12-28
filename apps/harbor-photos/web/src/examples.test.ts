import { expect, it } from "vitest";
import { appearance } from "./examples";
it("extracts deterministic bounded color and gradient features from thumbnails", () => {
  const sample = new Uint8ClampedArray(64 * 64 * 4);
  const dark = appearance(sample);
  expect(dark).toHaveLength(256);
  for (let i = 0; i < sample.length; i += 4) sample[i] = 251;
  const red = appearance(sample);
  expect(red).not.toEqual(dark);
  for (let i = 0; i < 4096; i += 3) sample[i * 4 + 1] = 255;
  const striped = appearance(sample);
  expect(striped).toEqual(appearance(sample));
  expect(striped.every((v) => Number.isInteger(v) && v >= 0 && v < 256)).toBeTruthy();
  expect(striped.some((v, i) => i % 16 < 8 && v > 0)).toBeTruthy();
  expect(() => appearance(new Uint8ClampedArray())).toThrow();
});
