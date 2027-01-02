import type { ComposerParameters } from "../definitions/types";
import type {
  DesktopDevEngineKind,
  DesktopDevQuoteReference,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
export type QuoteApi = Pick<DesktopDevWorkbench, "sessionDetail" | "previewQuote">;
export type DraftQuote = {
  target?: ComposerParameters;
  reference: DesktopDevQuoteReference;
  destination: DesktopDevEngineKind;
  label: string;
};
export function quoteSize(items: readonly DraftQuote[] = []) {
  return items.reduce((sum, item) => sum + item.reference.length, 0);
}
// textarea 把 CRLF 规范化为 LF, 服务端按原文的 UTF16 坐标取片段。
export function originalRange(text: string, start: number, end: number) {
  if (start === end) return { offset: 0, length: text.length };
  let offset = start,
    until = end;
  for (const match of text.matchAll(/\r\n/g)) {
    if (match.index < offset) offset++;
    if (match.index < until) until++;
    else break;
  }
  return { offset, length: until - offset };
}
export function quoteLabel(
  item: Pick<DesktopDevQuoteReference, "startSequence" | "endSequence" | "length">,
) {
  return (
    "摘录 #" +
    item.startSequence +
    (item.endSequence === item.startSequence ? "" : "–" + item.endSequence) +
    " · " +
    item.length +
    " 字符"
  );
}
export function eventQuotes(raw: unknown): string[] {
  if (!Array.isArray(raw)) return [];
  return raw.slice(0, 4).flatMap((item) => {
    if (
      !item ||
      !Number.isSafeInteger(item.startSequence) ||
      !Number.isSafeInteger(item.endSequence) ||
      !Number.isSafeInteger(item.length)
    )
      return [];
    return [quoteLabel(item)];
  });
}
