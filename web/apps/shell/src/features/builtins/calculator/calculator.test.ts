import { describe, expect, it } from "vitest";
import {
  appendCalculatorInput,
  calculateExpression,
  CALCULATOR_INPUT_LIMIT,
  toggleTrailingSign,
} from "./calculator";

describe("built-in calculator", () => {
  it("evaluates precedence, unary signs and percentages without eval rounding noise", () => {
    expect(calculateExpression("2+3*4")).toMatchObject({ ok: true, value: 14 });
    expect(calculateExpression("-5*-2")).toMatchObject({ ok: true, value: 10 });
    expect(calculateExpression("50%+0.1+0.2")).toEqual({ ok: true, value: 0.8, text: "0.8" });
  });

  it("returns visible error categories for division by zero and malformed input", () => {
    expect(calculateExpression("8/0")).toEqual({ ok: false, error: "divide-by-zero" });
    expect(calculateExpression("2+oops")).toEqual({ ok: false, error: "invalid-expression" });
  });

  it("keeps input bounded and normalizes keypad edits", () => {
    expect(appendCalculatorInput("0", "7")).toBe("7");
    expect(appendCalculatorInput("7+", "×")).toBe("7*");
    expect(appendCalculatorInput("7.2", ".")).toBe("7.2");
    expect(appendCalculatorInput("2+", ".")).toBe("2+0.");
    expect(appendCalculatorInput("1".repeat(CALCULATOR_INPUT_LIMIT), "2")).toHaveLength(
      CALCULATOR_INPUT_LIMIT,
    );
    expect(toggleTrailingSign("12+3.5")).toBe("12+-3.5");
    expect(toggleTrailingSign("12+-3.5")).toBe("12+3.5");
    expect(toggleTrailingSign("12-3.5")).toBe("12--3.5");
    expect(toggleTrailingSign("12--3.5")).toBe("12-3.5");
  });
});
