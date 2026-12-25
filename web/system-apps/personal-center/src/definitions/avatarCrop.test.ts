import { describe, expect, it } from "vitest";
import { cropGeometry } from "./avatarCrop";

describe("avatar crop geometry", () => {
  it("covers the frame and clamps panning without revealing empty borders", () => {
    expect(cropGeometry(800, 400, { rotation: 0, zoom: 1, x: 900, y: -900 })).toEqual({
      scale: 0.72,
      x: 144,
      y: 0,
    });
    expect(cropGeometry(800, 400, { rotation: 90, zoom: 1, x: 900, y: -900 })).toEqual({
      scale: 0.72,
      x: 0,
      y: -144,
    });
  });
  it("supports zoom with bounded square image panning", () => {
    expect(cropGeometry(512, 512, { rotation: 0, zoom: 2, x: 150, y: -150 })).toEqual({
      scale: 1.125,
      x: 144,
      y: -144,
    });
  });
  it("rejects invalid dimensions and prevents shrinking below the frame", () => {
    expect(() => cropGeometry(0, 100, { rotation: 0, zoom: 1, x: 0, y: 0 })).toThrow();
    expect(cropGeometry(288, 288, { rotation: 180, zoom: 0.1, x: 3, y: 5 })).toEqual({
      scale: 1,
      x: 0,
      y: 0,
    });
  });
});
