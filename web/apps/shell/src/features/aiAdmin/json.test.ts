import { expect, it } from "vitest";
import { aiJson, jsonInteger, parseAiJson, stringifyAiJson } from "./json";

it("serializes integer versions as exact JSON numbers without normalizing them into strings", () => {
  for (const version of ["0", "9007199254740993", "9223372036854775807"]) {
    expect(stringifyAiJson({ version: jsonInteger(version), amount: "0.100000000000000001" })).toBe(
      `{"version":${version},"amount":"0.100000000000000001"}`,
    );
  }
  for (const version of ["-1", "01", "1.5", "1e3", ""]) {
    expect(() => jsonInteger(version)).toThrow("版本格式错误");
  }
});

it("keeps canvas coordinates, widgets and ComfyUI versions numeric while preserving outer version precision", () => {
  expect(
    parseAiJson(
      '{"version":9007199254740993,"unitPrice":0.7,"workflowJson":{"schemaVersion":3,"nodes":{"7":{"position":{"x":170.00001082534345,"y":-32.75},"inputs":{"threshold":0.7}}},"comfy":{"format":"ui","source":{"version":0.4,"nodes":[{"id":7,"pos":[170.00001082534345,-32.75],"widgets_values":[1,0.7]}]}}}}',
    ),
  ).toEqual({
    version: "9007199254740993",
    unitPrice: "0.7",
    workflowJson: {
      schemaVersion: 3,
      nodes: {
        "7": { position: { x: 170.00001082534345, y: -32.75 }, inputs: { threshold: 0.7 } },
      },
      comfy: {
        format: "ui",
        source: {
          version: 0.4,
          nodes: [{ id: 7, pos: [170.00001082534345, -32.75], widgets_values: [1, 0.7] }],
        },
      },
    },
  });
  expect(parseAiJson('{"workflowJson":{"version":1}}')).toEqual({ workflowJson: { version: 1 } });
});

it("normalizes JSONbig numbers after constructor names are minified", () => {
  const parsed = aiJson.parse('{"total":41}') as { total: object };
  const constructor = parsed.total.constructor;
  const originalName = constructor.name;
  Object.defineProperty(constructor, "name", { configurable: true, value: "a" });
  try {
    expect(
      parseAiJson('{"total":41,"version":9007199254740993,"schemaVersion":2,"output":{"index":0}}'),
    ).toEqual({
      total: 41,
      version: "9007199254740993",
      schemaVersion: 2,
      output: { index: 0 },
    });
  } finally {
    Object.defineProperty(constructor, "name", { configurable: true, value: originalName });
  }
});
