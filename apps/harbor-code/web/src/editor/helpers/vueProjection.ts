import { decodeHTML } from "entities/decode";
import type { SourceLocation } from "@vue/compiler-dom";

// Monaco 的位置以 UTF-16 代码单元为单位。只把模板表达式暴露给诊断与补全，
// 脚本副本和自动解包的变量只允许作为定义跳转的目的地。
interface Segment {
  source: number;
  generated: number;
  length: number;
  offsets?: number[];
  expression: boolean;
}

function decodedOffsets(raw: string, content: string) {
  const offsets: number[] = [];
  let cursor = 0;
  for (const match of raw.matchAll(/&(?:#(?:x[\da-fA-F]+|\d+)|[A-Za-z][A-Za-z0-9]*);/gi)) {
    while (cursor < match.index!) offsets.push(cursor++);
    const decoded = decodeHTML(match[0]);
    if (!content.startsWith(decoded, offsets.length)) return;
    for (let i = 0; i < decoded.length; i++) offsets.push(cursor);
    cursor += match[0].length;
  }
  while (cursor <= raw.length) offsets.push(cursor++);
  return offsets.length === content.length + 1 ? offsets : undefined;
}

export class VueProjection {
  text = "";
  private readonly spans: Segment[] = [];
  private readonly newline: string;
  constructor(private readonly source: string) {
    this.newline = source.includes("\r\n") ? "\r\n" : "\n";
  }
  append(text: string) {
    this.text += this.newline === "\n" ? text : text.replace(/\r?\n/g, this.newline);
  }
  origin(start: number, length: number) {
    this.spans.push({ source: start, generated: this.text.length, length, expression: false });
    this.text += this.source.slice(start, start + length);
  }
  expression(loc: SourceLocation, content: string) {
    const raw = loc.source;
    const delta = raw === "[" + content + "]" ? 1 : 0;
    const start = loc.start.offset + delta;
    const offsets = raw === content || delta ? undefined : decodedOffsets(raw, content);
    if (raw !== content && !delta && !offsets) {
      this.append("undefined");
      return;
    }
    this.spans.push({
      source: start,
      generated: this.text.length,
      length: content.length,
      offsets,
      expression: true,
    });
    this.text += content;
  }
  generatedPosition(offset: number) {
    for (const span of this.spans) {
      if (!span.expression || offset < span.source) continue;
      const relative = offset - span.source;
      if (relative > (span.offsets?.[span.length] ?? span.length)) continue;
      if (!span.offsets) return span.generated + relative;
      const index = span.offsets.indexOf(relative);
      if (index >= 0) return span.generated + index;
    }
  }
  sourceRange(start: number, end: number, definition = false) {
    for (const span of this.spans) {
      if (span.generated > start) break;
      const from = start - span.generated;
      if ((!span.expression && !definition) || from > span.length) continue;
      const to = Math.min(end - span.generated, span.length);
      if (from === span.length && end > start) continue;
      return {
        start: span.source + (span.offsets?.[from] ?? from),
        end: span.source + (span.offsets?.[to] ?? to),
      };
    }
  }
}
