export interface JsonHighlightToken {
  text: string;
  kind: "plain" | "key" | "string" | "number" | "literal";
}
export function highlightJson(value: string): JsonHighlightToken[] {
  const pattern =
    /"(?:[^"\\]|\\.)*"|-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?|\b(?:true|false|null)\b/g;
  const tokens: JsonHighlightToken[] = [];
  let offset = 0;
  for (const match of value.matchAll(pattern)) {
    if (match.index > offset)
      tokens.push({ text: value.slice(offset, match.index), kind: "plain" });
    const text = match[0];
    offset = match.index + text.length;
    const kind = text.startsWith('"')
      ? /^\s*:/.test(value.slice(offset))
        ? "key"
        : "string"
      : /^(true|false|null)$/.test(text)
        ? "literal"
        : "number";
    tokens.push({ text, kind });
  }
  if (offset < value.length) tokens.push({ text: value.slice(offset), kind: "plain" });
  return tokens;
}
