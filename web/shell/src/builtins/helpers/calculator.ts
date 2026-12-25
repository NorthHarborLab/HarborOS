export const CALCULATOR_INPUT_LIMIT = 80;

export type CalculationResult =
  | { ok: true; value: number; text: string }
  | { ok: false; error: "divide-by-zero" | "invalid-expression" };

class ExpressionParser {
  private index = 0;

  constructor(private readonly source: string) {}

  parse(): number {
    const value = this.parseExpression();
    this.skipWhitespace();
    if (this.index !== this.source.length || !Number.isFinite(value)) throw new Error("invalid");
    return value;
  }

  private parseExpression(): number {
    let value = this.parseTerm();
    while (true) {
      this.skipWhitespace();
      const operator = this.source[this.index];
      if (operator !== "+" && operator !== "-") return value;
      this.index += 1;
      const right = this.parseTerm();
      value = operator === "+" ? value + right : value - right;
    }
  }

  private parseTerm(): number {
    let value = this.parseUnary();
    while (true) {
      this.skipWhitespace();
      const operator = this.source[this.index];
      if (operator !== "*" && operator !== "/") return value;
      this.index += 1;
      const right = this.parseUnary();
      if (operator === "/" && right === 0) throw new Error("divide-by-zero");
      value = operator === "*" ? value * right : value / right;
    }
  }

  private parseUnary(): number {
    this.skipWhitespace();
    const operator = this.source[this.index];
    if (operator === "+" || operator === "-") {
      this.index += 1;
      const value = this.parseUnary();
      return operator === "-" ? -value : value;
    }
    return this.parsePercent();
  }

  private parsePercent(): number {
    let value = this.parseNumber();
    this.skipWhitespace();
    while (this.source[this.index] === "%") {
      value /= 100;
      this.index += 1;
      this.skipWhitespace();
    }
    return value;
  }

  private parseNumber(): number {
    this.skipWhitespace();
    const match = /^(?:\d+(?:\.\d*)?|\.\d+)(?:e[+-]?\d+)?/.exec(this.source.slice(this.index));
    if (!match) throw new Error("invalid");
    this.index += match[0].length;
    const value = Number(match[0]);
    if (!Number.isFinite(value)) throw new Error("invalid");
    return value;
  }

  private skipWhitespace() {
    while (/\s/.test(this.source[this.index] ?? "")) this.index += 1;
  }
}

function normalizeResult(value: number) {
  const rounded = Number.parseFloat(value.toPrecision(12));
  return Object.is(rounded, -0) ? 0 : rounded;
}

export function calculateExpression(expression: string): CalculationResult {
  if (expression.length > CALCULATOR_INPUT_LIMIT) return { ok: false, error: "invalid-expression" };
  try {
    const value = normalizeResult(new ExpressionParser(expression).parse());
    if (!Number.isFinite(value)) throw new Error("invalid");
    return { ok: true, value, text: String(value) };
  } catch (error) {
    return {
      ok: false,
      error:
        error instanceof Error && error.message === "divide-by-zero"
          ? "divide-by-zero"
          : "invalid-expression",
    };
  }
}

export function appendCalculatorInput(expression: string, input: string) {
  if (expression.length >= CALCULATOR_INPUT_LIMIT) return expression;
  const normalized = input === "×" ? "*" : input === "÷" ? "/" : input;
  if (/^\d$/.test(normalized)) return expression === "0" ? normalized : expression + normalized;
  if (normalized === ".") {
    const current = expression.split(/[+\-*/]/).at(-1) ?? "";
    if (current.includes(".")) return expression;
    return expression + (current ? "." : "0.");
  }
  if (normalized === "%") return /[\d%]$/.test(expression) ? expression + normalized : expression;
  if (/^[+\-*/]$/.test(normalized)) {
    if (/[+\-*/]$/.test(expression)) return expression.slice(0, -1) + normalized;
    return expression + normalized;
  }
  return expression;
}

export function toggleTrailingSign(expression: string) {
  const match = /(\d+(?:\.\d*)?(?:e[+-]?\d+)?%*)$/.exec(expression);
  if (!match || match.index === undefined) return expression;
  const value = match[1];
  if (!value) return expression;
  const numberStart = match.index;
  const signIndex = numberStart - 1;
  if (
    expression[signIndex] === "-" &&
    (signIndex === 0 || /[+\-*/]/.test(expression[signIndex - 1] ?? ""))
  )
    return expression.slice(0, signIndex) + expression.slice(numberStart);
  return expression.slice(0, numberStart) + `-${value}`;
}
