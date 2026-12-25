import { priorityTone } from "./journal";

type Tone = "key" | "success" | "plain" | ReturnType<typeof priorityTone>;
interface Segment {
  value: string;
  tone: Tone;
}
interface Field {
  label: string;
  value: string;
}

const severity =
  /^(?:emerg|alert|crit(?:ical)?|fatal|err(?:or)?|warn(?:ing)?|notice|info(?:rmation)?|debug|trace)$/i;
const parts =
  /\b[\w.-]+(?==)|\b(?:GET|HEAD|POST|PUT|PATCH|DELETE|OPTIONS)\b|\b\d+(?:\.\d+)?(?:ns|us|ms|s|min|KiB|MiB|GiB)\b|\b(?:\d{1,3}\.){3}\d{1,3}(?::\d+)?\b|\b[1-5]\d\d\b|\b(?:emerg|alert|crit(?:ical)?|fatal|err(?:or)?|warn(?:ing)?|notice|info(?:rmation)?|debug|trace|failed|failure|timeout|denied|success|succeeded|started)\b|失败|异常|错误|拒绝|超时|警告|成功|完成/gi;

function toneFor(word: string, key: boolean): Tone {
  if (key) return "key";
  if (severity.test(word)) return priorityTone(word);
  if (/^(?:5\d\d|failed|failure|timeout|denied|失败|异常|错误|拒绝|超时)$/i.test(word))
    return "danger";
  if (/^(?:4\d\d|警告)$/.test(word)) return "warning";
  if (/^(?:2\d\d|success|succeeded|started|成功|完成)$/i.test(word)) return "success";
  return "info";
}

export function highlight(text: string, field?: string): Segment[] {
  if (field && /(?:^|\.)(?:pid|uid|gid|id|port|traceId|requestId)$/i.test(field))
    return [{ value: text, tone: "plain" }];
  const segments: Segment[] = [];
  let start = 0;
  for (const match of text.slice(0, 8192).matchAll(parts)) {
    const value = match[0];
    const end = match.index + value.length;
    if (
      /^\d{3}$/.test(value) &&
      /(?:pid|uid|gid|id|port)=\s*$/i.test(text.slice(Math.max(0, match.index - 12), match.index))
    )
      continue;
    if (start < match.index)
      segments.push({ value: text.slice(start, match.index), tone: "plain" });
    segments.push({ value, tone: toneFor(value, text[end] === "=") });
    start = end;
    if (segments.length >= 128) break;
  }
  if (start < text.length) segments.push({ value: text.slice(start), tone: "plain" });
  return segments;
}

// Some services already send an object as MESSAGE. Extract its fields without
// changing the original payload or converting text logs into another format.
function serviceFields(text: string): Field[] {
  const fields: Field[] = [];
  const parsed: object = JSON.parse(
    text,
    (_key: string, value: unknown, context?: { source?: string }) =>
      typeof value === "number" && context?.source ? context.source : value,
  );
  function collect(value: unknown, label: string, depth: number) {
    if (depth > 6 || fields.length >= 64) return;
    if (value !== null && typeof value === "object") {
      for (const [name, part] of Object.entries(value)) {
        collect(part, label ? label + "." + name : name, depth + 1);
      }
      return;
    }
    fields.push({ label, value: String(value) });
  }
  collect(parsed, "", 0);
  return fields;
}

const terminalColors = new RegExp(String.fromCharCode(27) + "\\[[0-9;]*m", "g");
export function describeMessage(message: string) {
  const text = message.replaceAll(terminalColors, "");
  if (text.length <= 65536 && text.trimStart().startsWith("{")) {
    try {
      const fields = serviceFields(text);
      const main = fields.findIndex(
        ({ label, value }) => /^(message|msg|@m|body)$/i.test(label) && value.trim(),
      );
      const body = main >= 0 ? fields.splice(main, 1)[0]?.value : undefined;
      if (body || fields.length)
        return {
          body: body ?? "",
          preview: body ?? fields.map((field) => field.label + "=" + field.value).join("  "),
          fields,
        };
    } catch {
      // Keep incomplete and non-standard messages readable.
    }
  }
  const fields: Field[] = [];
  const pairs = /(?:^|\s)([\w.-]+)=("(?:[^"\\]|\\.)*"|[^\s"]+)/g;
  for (const [, label, value] of text.slice(0, 8192).matchAll(pairs)) {
    if (label && value) fields.push({ label, value: value.replace(/^"|"$/g, "") });
    if (fields.length >= 64) break;
  }
  return { body: text, preview: text, fields };
}
