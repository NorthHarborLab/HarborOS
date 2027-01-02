import { expect, it } from "vitest";
import type { Asset } from "./library";
import { namePins, pinLocations, readMap } from "./places";
it("groups actual rounded coordinates across folders and rejects invalid values", () => {
  const pins = pinLocations([
    { place: "31.2°N 121.5°E" },
    { place: "31.2°N 121.5°E" },
    { place: "93°S 122°W" },
    { place: "no GPS" },
  ] as Asset[]);
  expect(pins).toHaveLength(1);
  expect(pins[0]).toMatchObject({ count: 2, lat: 31.2, lon: 121.5 });
  const map = readMap("latitude,longitude,name\n31,121.6,远\n31.22,121.51,近");
  expect(namePins(pins, map.names, 25).get(pins[0]!.place)).toBe("近");
  pins[0]!.name = "手工";
  expect(namePins(pins, map.names, 25).size).toBe(0);
});
it("only accepts numeric geometry, including locations at the date line", () => {
  const map = readMap(
    JSON.stringify({
      type: "FeatureCollection",
      features: [
        {
          geometry: {
            type: "LineString",
            coordinates: [
              [170, 1],
              [-175, 1],
            ],
          },
        },
        {
          geometry: { type: "Point", coordinates: [-179.94, 0] },
          properties: { name: "Date line" },
        },
      ],
    }),
  );
  expect(map.lines[0]).toMatch(/^M.* M/);
  expect(
    namePins([{ lat: 0, lon: 179.95, name: "", place: "here", count: 1 }], map.names, 25).get(
      "here",
    ),
  ).toBe("Date line");
  expect(() => readMap("31,181,out-of-range")).toThrow();
  expect(() => readMap("1,,missing")).toThrow();
});
