import { it, expect, vi } from "vitest";
import { readSelection } from "../helpers/selection";

const range = { startLineNumber: 5, startColumn: 1, endLineNumber: 6, endColumn: 1 };
const model = { getValueLengthInRange: () => 5, getValueInRange: () => "abc\r\n" };
it("keeps the exact buffer, dirty flag and inclusive line numbers", () => {
  expect(readSelection("a.ts", true, range, model)).toEqual({
    path: "a.ts",
    dirty: true,
    start: 5,
    end: 5,
    text: "abc\r\n",
  });
  expect(readSelection("a.ts", false, { ...range, endColumn: 2 }, model)?.end).toBe(6);
});
it("limits the range before copying a large selection", () => {
  const getValueInRange = vi.fn(() => "x");
  expect(
    readSelection("x", false, { ...range, endLineNumber: 126 }, { ...model, getValueInRange }),
  ).toBeNull();
  expect(
    readSelection("x", false, range, { getValueInRange, getValueLengthInRange: () => 8193 }),
  ).toBeNull();
  expect(getValueInRange).not.toHaveBeenCalled();
  expect(readSelection("x", false, range, { ...model, getValueInRange: () => "   " })).toBeNull();
});
