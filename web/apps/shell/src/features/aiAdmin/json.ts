import JSONbig from "json-bigint";

export const aiJson = JSONbig({ strict: true, alwaysParseAsBig: true });

function isJsonBigNumber(value: object): boolean {
  const record = value as Record<string, unknown>;
  const keys = Object.keys(record).sort();
  return (
    keys.length === 3 &&
    keys[0] === "c" &&
    keys[1] === "e" &&
    keys[2] === "s" &&
    Array.isArray(record.c) &&
    record.c.every((part) => typeof part === "number" && Number.isSafeInteger(part)) &&
    typeof record.e === "number" &&
    Number.isSafeInteger(record.e) &&
    typeof record.s === "number" &&
    (record.s === -1 || record.s === 1)
  );
}

function losslessIntegerField(key: string | undefined): boolean {
  return key === "version" || (key?.endsWith("Version") === true && key !== "schemaVersion");
}

function normalize(value: unknown, key?: string, workflow = false): unknown {
  if (typeof value === "bigint") return value.toString();
  if (Array.isArray(value)) return value.map((item) => normalize(item, undefined, workflow));
  if (!value || typeof value !== "object") return value;
  // JSONbig's BigNumber constructor name is not stable after the shell production bundle is
  // minified. Its enumerable decimal representation is stable, so detect that representation
  // before walking ordinary response DTOs.
  if (isJsonBigNumber(value)) {
    const decimal = aiJson.stringify(value) as string;
    if (workflow) {
      const number = Number(decimal);
      if (!Number.isFinite(number) || (Number.isInteger(number) && !Number.isSafeInteger(number)))
        throw new Error("工作流数值超出浏览器可精确表示的范围");
      return number;
    }
    if (losslessIntegerField(key)) return decimal;
    const number = Number(decimal);
    return Number.isSafeInteger(number) ? number : decimal;
  }
  return Object.fromEntries(
    Object.entries(value).map(([childKey, item]) => [
      childKey,
      normalize(item, childKey, workflow || childKey === "workflowJson"),
    ]),
  );
}
export function parseAiJson(text: string): unknown {
  return normalize(aiJson.parse(text));
}
function normalizeNumeric(value: unknown): unknown {
  if (typeof value === "bigint") return Number(value);
  if (Array.isArray(value)) return value.map(normalizeNumeric);
  if (!value || typeof value !== "object") return value;
  if (isJsonBigNumber(value)) {
    const number = Number(aiJson.stringify(value));
    if (!Number.isFinite(number)) throw new Error("AI 数值响应格式无效");
    return number;
  }
  return Object.fromEntries(
    Object.entries(value).map(([childKey, item]) => [childKey, normalizeNumeric(item)]),
  );
}
export function parseAiNumericJson(text: string): unknown {
  return normalizeNumeric(aiJson.parse(text));
}
export function stringifyAiJson(value: unknown): string {
  return aiJson.stringify(value) as string;
}
export function jsonInteger(value: string): unknown {
  if (!/^(?:0|[1-9][0-9]*)$/.test(value)) throw new Error("版本格式错误");
  return aiJson.parse(value) as unknown;
}
export function parseSse(text: string): { events: Array<{ event: string; data: string }> } {
  const events: Array<{ event: string; data: string }> = [];
  let event = "message",
    data: string[] = [];
  for (const line of text.replaceAll("\r\n", "\n").split("\n")) {
    if (!line) {
      if (data.length) events.push({ event, data: data.join("\n") });
      event = "message";
      data = [];
    } else if (line.startsWith("event:")) event = line.slice(6).trim();
    else if (line.startsWith("data:")) data.push(line.slice(5).trimStart());
  }
  if (data.length) events.push({ event, data: data.join("\n") });
  return { events };
}

export function createSseDecoder(consume: (event: string, data: string) => void) {
  const decoder = new TextDecoder();
  let buffer = "";
  let consumed = 0;
  const drain = (final: boolean) => {
    buffer = buffer.replaceAll("\r\n", "\n");
    for (;;) {
      const boundary = buffer.indexOf("\n\n");
      if (boundary < 0) break;
      const frame = buffer.slice(0, boundary);
      consumed += frame.length;
      if (frame.length > 262_144 || consumed > 4_194_304)
        throw new Error("AI 流式响应超过安全上限");
      buffer = buffer.slice(boundary + 2);
      let event = "message";
      const data: string[] = [];
      for (const line of frame.split("\n")) {
        if (line.startsWith("event:")) event = line.slice(6).trim();
        else if (line.startsWith("data:")) data.push(line.slice(5).trimStart());
      }
      if (data.length) consume(event, data.join("\n"));
    }
    if (final && buffer.trim()) {
      buffer += "\n\n";
      drain(false);
    }
  };
  return {
    push(chunk: Uint8Array) {
      if (chunk.byteLength > 262_144) throw new Error("AI 流式响应块超过安全上限");
      buffer += decoder.decode(chunk, { stream: true });
      if (buffer.length > 524_288) throw new Error("AI 流式响应帧不完整或超过安全上限");
      drain(false);
    },
    finish() {
      buffer += decoder.decode();
      drain(true);
    },
  };
}
