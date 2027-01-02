export type StructuredNodeKind =
  | "object"
  | "array"
  | "element"
  | "string"
  | "number"
  | "boolean"
  | "null"
  | "text"
  | "comment";

export interface StructuredTreeAttribute {
  name: string;
  value: string;
}

export interface StructuredTreeNode {
  id: string;
  key: string;
  kind: StructuredNodeKind;
  summary?: string;
  valueText?: string;
  attributes?: StructuredTreeAttribute[];
  children: StructuredTreeNode[];
}

export type JsonFormatResult =
  | {
      ok: true;
      formatted: string;
      minified: string;
      root: StructuredTreeNode;
    }
  | {
      ok: false;
      error: string;
      line?: number;
      column?: number;
    };

export type XmlFormatResult =
  | {
      ok: true;
      formatted: string;
      root: StructuredTreeNode;
    }
  | {
      ok: false;
      error: string;
      line?: number;
    };

function offsetToLineColumn(text: string, offset: number): { line: number; column: number } {
  const clamped = Math.max(0, Math.min(offset, text.length));
  let line = 1;
  let lastNewline = -1;
  for (let i = 0; i < clamped; i++) {
    if (text[i] === "\n") {
      line++;
      lastNewline = i;
    }
  }
  return {
    line,
    column: clamped - lastNewline,
  };
}

/**
 * Strips JSONC `//` line comments, `/* ... *\/` block comments, and trailing commas
 * while replacing removed characters with spaces (preserving `\n`) so line/column
 * coordinates remain 1:1 with the original source text.
 */
function stripJsoncPreservingOffsets(
  source: string,
): { ok: true; stripped: string } | { ok: false; error: string; offset: number } {
  const chars = Array.from(source);
  const len = chars.length;
  let i = 0;

  while (i < len) {
    const ch = chars[i]!;

    if (ch === '"') {
      i++;
      while (i < len) {
        if (chars[i] === "\\") {
          i += 2;
          continue;
        }
        if (chars[i] === '"') {
          i++;
          break;
        }
        i++;
      }
      continue;
    }

    if (ch === "/" && chars[i + 1] === "/") {
      chars[i] = " ";
      chars[i + 1] = " ";
      i += 2;
      while (i < len && chars[i] !== "\n" && chars[i] !== "\r") {
        chars[i] = " ";
        i++;
      }
      continue;
    }

    if (ch === "/" && chars[i + 1] === "*") {
      const startOffset = i;
      chars[i] = " ";
      chars[i + 1] = " ";
      i += 2;
      let closed = false;
      while (i < len) {
        if (chars[i] === "*" && chars[i + 1] === "/") {
          chars[i] = " ";
          chars[i + 1] = " ";
          i += 2;
          closed = true;
          break;
        }
        if (chars[i] !== "\n" && chars[i] !== "\r") {
          chars[i] = " ";
        }
        i++;
      }
      if (!closed) {
        return {
          ok: false,
          error: "JSONC 多行注释未闭合",
          offset: startOffset,
        };
      }
      continue;
    }

    i++;
  }

  // Second pass on comment-free buffer: blank out trailing commas before `}` or `]`
  let j = 0;
  while (j < len) {
    const ch = chars[j]!;
    if (ch === '"') {
      j++;
      while (j < len) {
        if (chars[j] === "\\") {
          j += 2;
          continue;
        }
        if (chars[j] === '"') {
          j++;
          break;
        }
        j++;
      }
      continue;
    }
    if (ch === ",") {
      let look = j + 1;
      while (
        look < len &&
        (chars[look] === " " ||
          chars[look] === "\t" ||
          chars[look] === "\n" ||
          chars[look] === "\r")
      ) {
        look++;
      }
      if (look < len && (chars[look] === "}" || chars[look] === "]")) {
        chars[j] = " ";
      }
    }
    j++;
  }

  return { ok: true, stripped: chars.join("") };
}

/**
 * Deterministic RFC 8259 JSON syntax validator used to locate exact error offset
 * across all JavaScript engines regardless of V8 SyntaxError message formatting.
 */
function locateJsonSyntaxError(text: string): { message: string; offset: number } {
  const len = text.length;
  let pos = 0;

  function skipWs(): void {
    while (pos < len) {
      const c = text[pos];
      if (c === " " || c === "\t" || c === "\n" || c === "\r") {
        pos++;
      } else {
        break;
      }
    }
  }

  function parseString(): { message: string; offset: number } | null {
    const start = pos;
    pos++; // skip opening "
    while (pos < len) {
      const c = text[pos]!;
      const code = c.charCodeAt(0);
      if (code < 0x20) {
        return { message: "字符串内包含未转义的控制字符或换行", offset: pos };
      }
      if (c === "\\") {
        pos++;
        if (pos >= len) {
          return { message: "字符串转义序列未结束", offset: pos };
        }
        const esc = text[pos]!;
        if ('"\\/bfnrt'.includes(esc)) {
          pos++;
          continue;
        }
        if (esc === "u") {
          const hex = text.slice(pos + 1, pos + 5);
          if (!/^[0-9a-fA-F]{4}$/.test(hex)) {
            return { message: "无效的 Unicode 转义序列 \\uXXXX", offset: pos - 1 };
          }
          pos += 5;
          continue;
        }
        return { message: `无效的字符串转义字符 \\${esc}`, offset: pos - 1 };
      }
      if (c === '"') {
        pos++;
        return null;
      }
      pos++;
    }
    return { message: "未闭合的字符串字面量", offset: start };
  }

  function parseNumber(): { message: string; offset: number } | null {
    const start = pos;
    if (text[pos] === "-") pos++;
    if (pos >= len) return { message: "无效的数字字面量", offset: start };
    if (text[pos] === "0") {
      pos++;
      if (pos < len && text[pos]! >= "0" && text[pos]! <= "9") {
        return { message: "JSON 数字不允许包含前导零", offset: start };
      }
    } else if (text[pos]! >= "1" && text[pos]! <= "9") {
      while (pos < len && text[pos]! >= "0" && text[pos]! <= "9") pos++;
    } else {
      return { message: "无效的数字字面量", offset: pos };
    }
    if (pos < len && text[pos] === ".") {
      pos++;
      if (pos >= len || text[pos]! < "0" || text[pos]! > "9") {
        return { message: "小数点后必须包含数字", offset: pos };
      }
      while (pos < len && text[pos]! >= "0" && text[pos]! <= "9") pos++;
    }
    if (pos < len && (text[pos] === "e" || text[pos] === "E")) {
      pos++;
      if (pos < len && (text[pos] === "+" || text[pos] === "-")) pos++;
      if (pos >= len || text[pos]! < "0" || text[pos]! > "9") {
        return { message: "科学计数法指数部分缺少数字", offset: pos };
      }
      while (pos < len && text[pos]! >= "0" && text[pos]! <= "9") pos++;
    }
    return null;
  }

  function parseObject(): { message: string; offset: number } | null {
    const openOffset = pos;
    pos++; // skip {
    skipWs();
    if (pos < len && text[pos] === "}") {
      pos++;
      return null;
    }
    while (pos < len) {
      skipWs();
      if (pos >= len) {
        return { message: "对象未闭合，缺少 '}'", offset: openOffset };
      }
      if (text[pos] !== '"') {
        if (text[pos] === "}") {
          return { message: "JSON 对象不允许尾随逗号", offset: pos };
        }
        return { message: "JSON 对象属性名必须使用双引号字符串", offset: pos };
      }
      const keyErr = parseString();
      if (keyErr) return keyErr;
      skipWs();
      if (pos >= len || text[pos] !== ":") {
        return { message: "对象属性名后缺少冒号 ':'", offset: pos };
      }
      pos++; // skip :
      skipWs();
      const valErr = parseValue();
      if (valErr) return valErr;
      skipWs();
      if (pos < len && text[pos] === ",") {
        pos++;
        continue;
      }
      if (pos < len && text[pos] === "}") {
        pos++;
        return null;
      }
      return {
        message: pos >= len ? "对象未闭合，缺少 '}'" : "对象属性之间缺少逗号 ',' 或闭合 '}'",
        offset: pos >= len ? openOffset : pos,
      };
    }
    return { message: "对象未闭合，缺少 '}'", offset: openOffset };
  }

  function parseArray(): { message: string; offset: number } | null {
    const openOffset = pos;
    pos++; // skip [
    skipWs();
    if (pos < len && text[pos] === "]") {
      pos++;
      return null;
    }
    while (pos < len) {
      skipWs();
      if (pos < len && text[pos] === "]") {
        return { message: "JSON 数组不允许尾随逗号", offset: pos };
      }
      const valErr = parseValue();
      if (valErr) return valErr;
      skipWs();
      if (pos < len && text[pos] === ",") {
        pos++;
        continue;
      }
      if (pos < len && text[pos] === "]") {
        pos++;
        return null;
      }
      return {
        message: pos >= len ? "数组未闭合，缺少 ']'" : "数组元素之间缺少逗号 ',' 或闭合 ']'",
        offset: pos >= len ? openOffset : pos,
      };
    }
    return { message: "数组未闭合，缺少 ']'", offset: openOffset };
  }

  function parseValue(): { message: string; offset: number } | null {
    skipWs();
    if (pos >= len) {
      return { message: "JSON 内容意外结束", offset: pos };
    }
    const c = text[pos]!;
    if (c === "{") return parseObject();
    if (c === "[") return parseArray();
    if (c === '"') return parseString();
    if (c === "-" || (c >= "0" && c <= "9")) return parseNumber();
    if (text.startsWith("true", pos)) {
      pos += 4;
      return null;
    }
    if (text.startsWith("false", pos)) {
      pos += 5;
      return null;
    }
    if (text.startsWith("null", pos)) {
      pos += 4;
      return null;
    }
    if (c === "/" && (text[pos + 1] === "/" || text[pos + 1] === "*")) {
      return { message: "标准 JSON 不允许包含注释（请使用 JSONC 模式）", offset: pos };
    }
    return { message: `非法的 JSON 字符 '${c}'`, offset: pos };
  }

  skipWs();
  if (pos >= len) {
    return { message: "JSON 内容为空", offset: 0 };
  }
  const err = parseValue();
  if (err) return err;
  skipWs();
  if (pos < len) {
    return { message: `根节点之后存在多余内容 '${text[pos]!}'`, offset: pos };
  }
  return { message: "JSON 解析失败", offset: 0 };
}

function buildJsonTreeNode(value: unknown, key: string, id: string): StructuredTreeNode {
  if (value === null) {
    return {
      id,
      key,
      kind: "null",
      valueText: "null",
      children: [],
    };
  }

  if (typeof value === "boolean") {
    return {
      id,
      key,
      kind: "boolean",
      valueText: value ? "true" : "false",
      children: [],
    };
  }

  if (typeof value === "number") {
    return {
      id,
      key,
      kind: "number",
      valueText: String(value),
      children: [],
    };
  }

  if (typeof value === "string") {
    return {
      id,
      key,
      kind: "string",
      valueText: value,
      children: [],
    };
  }

  if (Array.isArray(value)) {
    const children = value.map((item, idx) => buildJsonTreeNode(item, `[${idx}]`, `${id}[${idx}]`));
    return {
      id,
      key,
      kind: "array",
      summary: `[${children.length} 项]`,
      children,
    };
  }

  if (typeof value === "object") {
    const entries = Object.entries(value as Record<string, unknown>);
    const children = entries.map(([propKey, propVal]) =>
      buildJsonTreeNode(propVal, propKey, `${id}.${propKey}`),
    );
    return {
      id,
      key,
      kind: "object",
      summary: `{${children.length} 项}`,
      children,
    };
  }

  return {
    id,
    key,
    kind: "string",
    valueText: String(value),
    children: [],
  };
}

export function formatAndValidateJson(text: string, allowComments = false): JsonFormatResult {
  const withoutBom = text.startsWith("\uFEFF") ? text.slice(1) : text;
  const normalized = withoutBom.replace(/\r\n?/g, "\n");

  let parseTarget = normalized;
  if (allowComments) {
    const stripped = stripJsoncPreservingOffsets(normalized);
    if (!stripped.ok) {
      const loc = offsetToLineColumn(normalized, stripped.offset);
      return {
        ok: false,
        error: stripped.error,
        line: loc.line,
        column: loc.column,
      };
    }
    parseTarget = stripped.stripped;
  }

  try {
    const parsed: unknown = JSON.parse(parseTarget);
    const formatted = JSON.stringify(parsed, null, 2);
    const minified = JSON.stringify(parsed);
    const root = buildJsonTreeNode(parsed, "root", "root");
    return {
      ok: true,
      formatted,
      minified,
      root,
    };
  } catch (err) {
    const located = locateJsonSyntaxError(parseTarget);
    const loc = offsetToLineColumn(normalized, located.offset);
    const fallbackMsg = err instanceof Error ? err.message : "JSON 语法错误";
    return {
      ok: false,
      error: located.message || fallbackMsg,
      line: loc.line,
      column: loc.column,
    };
  }
}

const XML_NAME_RE = /^[A-Za-z_:][A-Za-z0-9_.:-]*$/;
const XML_ENTITY_TOKEN_RE = /^&(?:#(\d+)|#x([0-9a-fA-F]+)|([A-Za-z_:][A-Za-z0-9_.:-]*));/;

const PREDEFINED_XML_ENTITIES: Readonly<Record<string, string>> = {
  lt: "<",
  gt: ">",
  amp: "&",
  quot: '"',
  apos: "'",
};

function decodeXmlEntities(
  raw: string,
  baseLine: number,
): { ok: true; value: string } | { ok: false; error: string; line: number } {
  let out = "";
  let i = 0;
  let line = baseLine;

  while (i < raw.length) {
    const ch = raw[i]!;
    if (ch === "\n") {
      line++;
      out += "\n";
      i++;
      continue;
    }
    if (ch === "<") {
      return { ok: false, error: "属性值或文本中不允许包含未转义的 '<'", line };
    }
    if (ch === "&") {
      const rest = raw.slice(i);
      const match = XML_ENTITY_TOKEN_RE.exec(rest);
      if (!match) {
        return { ok: false, error: "存在未转义的 '&' 或非法的 XML 实体引用", line };
      }
      if (match[1] !== undefined) {
        const codePoint = Number.parseInt(match[1], 10);
        if (codePoint <= 0 || codePoint > 0x10ffff) {
          return { ok: false, error: `无效的字符实体 &#${match[1]};`, line };
        }
        out += String.fromCodePoint(codePoint);
      } else if (match[2] !== undefined) {
        const codePoint = Number.parseInt(match[2], 16);
        if (codePoint <= 0 || codePoint > 0x10ffff) {
          return { ok: false, error: `无效的十六进制字符实体 &#x${match[2]};`, line };
        }
        out += String.fromCodePoint(codePoint);
      } else if (match[3] !== undefined) {
        const decoded = PREDEFINED_XML_ENTITIES[match[3]];
        out += decoded ?? `&${match[3]};`;
      }
      i += match[0].length;
      continue;
    }
    out += ch;
    i++;
  }

  return { ok: true, value: out };
}

function escapeXmlText(value: string): string {
  return value.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
}

function escapeXmlAttr(value: string): string {
  return escapeXmlText(value).replace(/"/g, "&quot;");
}

interface InternalXmlElement {
  kind: "element";
  name: string;
  line: number;
  attributes: StructuredTreeAttribute[];
  children: InternalXmlChild[];
}

type InternalXmlChild =
  | InternalXmlElement
  | { kind: "text"; value: string }
  | { kind: "comment"; value: string };

function countNewlines(segment: string): number {
  let count = 0;
  for (let i = 0; i < segment.length; i++) {
    if (segment[i] === "\n") count++;
  }
  return count;
}

function buildXmlStructuredNode(el: InternalXmlElement, id: string): StructuredTreeNode {
  const nonEmptyChildren: InternalXmlChild[] = [];
  const hasElementOrComment = el.children.some((c) => c.kind === "element" || c.kind === "comment");

  for (const child of el.children) {
    if (child.kind === "text") {
      const trimmed = child.value.trim();
      if (trimmed.length > 0) {
        nonEmptyChildren.push({
          kind: "text",
          value: hasElementOrComment ? trimmed : child.value.trim(),
        });
      }
    } else {
      nonEmptyChildren.push(child);
    }
  }

  // Compact single-text leaf element: `<Name>MistyBerry</Name>` -> inline valueText with empty children
  if (
    nonEmptyChildren.length === 1 &&
    nonEmptyChildren[0]!.kind === "text" &&
    !hasElementOrComment
  ) {
    const node: StructuredTreeNode = {
      id,
      key: el.name,
      kind: "element",
      valueText: nonEmptyChildren[0]!.value,
      children: [],
    };
    if (el.attributes.length > 0) {
      node.attributes = el.attributes;
    }
    return node;
  }

  const children: StructuredTreeNode[] = nonEmptyChildren.map((child, idx) => {
    const childId = `${id}/${idx}`;
    if (child.kind === "element") {
      return buildXmlStructuredNode(child, `${id}/${child.name}[${idx}]`);
    }
    if (child.kind === "comment") {
      return {
        id: childId,
        key: "#comment",
        kind: "comment",
        valueText: child.value,
        children: [],
      };
    }
    return {
      id: childId,
      key: "#text",
      kind: "text",
      valueText: child.value,
      children: [],
    };
  });

  const node: StructuredTreeNode = {
    id,
    key: el.name,
    kind: "element",
    children,
  };
  if (el.attributes.length > 0) {
    node.attributes = el.attributes;
  }
  if (children.length > 0) {
    node.summary = `${children.length} 项`;
  }
  return node;
}

function formatXmlElement(el: InternalXmlElement, depth: number): string {
  const indent = "  ".repeat(depth);
  const attrPart =
    el.attributes.length > 0
      ? " " + el.attributes.map((a) => `${a.name}="${escapeXmlAttr(a.value)}"`).join(" ")
      : "";

  const hasStructuredChild = el.children.some((c) => c.kind === "element" || c.kind === "comment");

  const meaningfulChildren = el.children.filter((c) => {
    if (c.kind === "text") return c.value.trim().length > 0;
    return true;
  });

  if (meaningfulChildren.length === 0) {
    return `${indent}<${el.name}${attrPart} />`;
  }

  if (
    !hasStructuredChild &&
    meaningfulChildren.length === 1 &&
    meaningfulChildren[0]!.kind === "text" &&
    !meaningfulChildren[0]!.value.includes("\n")
  ) {
    const textVal = escapeXmlText(meaningfulChildren[0]!.value.trim());
    return `${indent}<${el.name}${attrPart}>${textVal}</${el.name}>`;
  }

  const lines: string[] = [`${indent}<${el.name}${attrPart}>`];
  const childIndent = "  ".repeat(depth + 1);
  for (const child of meaningfulChildren) {
    if (child.kind === "element") {
      lines.push(formatXmlElement(child, depth + 1));
    } else if (child.kind === "comment") {
      const trimmedComment = child.value.trim();
      lines.push(
        trimmedComment ? `${childIndent}<!-- ${trimmedComment} -->` : `${childIndent}<!---->`,
      );
    } else {
      for (const textLine of child.value.trim().split("\n")) {
        lines.push(`${childIndent}${escapeXmlText(textLine.trim())}`);
      }
    }
  }
  lines.push(`${indent}</${el.name}>`);
  return lines.join("\n");
}

export function formatAndValidateXml(text: string): XmlFormatResult {
  const withoutBom = text.startsWith("\uFEFF") ? text.slice(1) : text;
  const src = withoutBom.replace(/\r\n?/g, "\n");
  const len = src.length;
  let i = 0;
  let line = 1;

  const prologLines: string[] = [];
  const stack: InternalXmlElement[] = [];
  let rootElement: InternalXmlElement | null = null;

  function isXmlWs(ch: string): boolean {
    return ch === " " || ch === "\t" || ch === "\n";
  }

  function advanceTo(target: number): void {
    while (i < target) {
      if (src[i] === "\n") line++;
      i++;
    }
  }

  function skipWs(): void {
    while (i < len && isXmlWs(src[i]!)) {
      if (src[i] === "\n") line++;
      i++;
    }
  }

  while (i < len) {
    if (src[i] !== "<") {
      const textStartLine = line;
      const nextLt = src.indexOf("<", i);
      const end = nextLt === -1 ? len : nextLt;
      const rawSegment = src.slice(i, end);

      if (stack.length === 0) {
        if (rawSegment.trim().length > 0) {
          return {
            ok: false,
            error: "XML 根元素外部不允许包含普通文本",
            line: textStartLine,
          };
        }
        advanceTo(end);
        continue;
      }

      if (rawSegment.includes("]]>")) {
        return {
          ok: false,
          error: "文本内容中不允许出现未转义的 ']]>'",
          line: textStartLine,
        };
      }

      const decoded = decodeXmlEntities(rawSegment, textStartLine);
      if (!decoded.ok) {
        return decoded;
      }
      const currentParent = stack[stack.length - 1]!;
      const prevChild = currentParent.children[currentParent.children.length - 1];
      if (prevChild && prevChild.kind === "text") {
        prevChild.value += decoded.value;
      } else {
        currentParent.children.push({ kind: "text", value: decoded.value });
      }
      advanceTo(end);
      continue;
    }

    // Comment `<!-- ... -->`
    if (src.startsWith("<!--", i)) {
      const startLine = line;
      const closeIdx = src.indexOf("-->", i + 4);
      if (closeIdx === -1) {
        return { ok: false, error: "未闭合的 XML 注释 '<!--'", line: startLine };
      }
      const commentBody = src.slice(i + 4, closeIdx);
      const doubleDashIdx = commentBody.indexOf("--");
      if (doubleDashIdx !== -1) {
        const errLine = startLine + countNewlines(commentBody.slice(0, doubleDashIdx));
        return { ok: false, error: "XML 注释内部不允许出现 '--'", line: errLine };
      }
      if (stack.length > 0) {
        stack[stack.length - 1]!.children.push({ kind: "comment", value: commentBody.trim() });
      } else if (!rootElement) {
        const trimmed = commentBody.trim();
        prologLines.push(trimmed ? `<!-- ${trimmed} -->` : "<!---->");
      }
      advanceTo(closeIdx + 3);
      continue;
    }

    // CDATA `<![CDATA[ ... ]]>`
    if (src.startsWith("<![CDATA[", i)) {
      const startLine = line;
      if (stack.length === 0) {
        return { ok: false, error: "CDATA 节点必须位于根元素内部", line: startLine };
      }
      const closeIdx = src.indexOf("]]>", i + 9);
      if (closeIdx === -1) {
        return { ok: false, error: "未闭合的 CDATA 节点 '<![CDATA['", line: startLine };
      }
      const cdataText = src.slice(i + 9, closeIdx);
      const currentParent = stack[stack.length - 1]!;
      const prevChild = currentParent.children[currentParent.children.length - 1];
      if (prevChild && prevChild.kind === "text") {
        prevChild.value += cdataText;
      } else {
        currentParent.children.push({ kind: "text", value: cdataText });
      }
      advanceTo(closeIdx + 3);
      continue;
    }

    // Processing instruction / XML declaration `<? ... ?>`
    if (src.startsWith("<?", i)) {
      const startLine = line;
      const closeIdx = src.indexOf("?>", i + 2);
      if (closeIdx === -1) {
        return { ok: false, error: "未闭合的 XML 处理指令 '<?'", line: startLine };
      }
      const piText = src.slice(i, closeIdx + 2).trim();
      if (stack.length === 0 && !rootElement) {
        prologLines.push(piText);
      }
      advanceTo(closeIdx + 2);
      continue;
    }

    // DOCTYPE `<!DOCTYPE ...>`
    if (src.startsWith("<!DOCTYPE", i) || src.startsWith("<!doctype", i)) {
      const startLine = line;
      if (stack.length > 0 || rootElement) {
        return { ok: false, error: "DOCTYPE 声明必须位于根元素之前", line: startLine };
      }
      let cursor = i + 9;
      let bracketDepth = 0;
      let quote: string | null = null;
      while (cursor < len) {
        const c = src[cursor]!;
        if (quote) {
          if (c === quote) quote = null;
        } else if (c === '"' || c === "'") {
          quote = c;
        } else if (c === "[") {
          bracketDepth++;
        } else if (c === "]") {
          bracketDepth = Math.max(0, bracketDepth - 1);
        } else if (c === ">" && bracketDepth === 0) {
          break;
        }
        cursor++;
      }
      if (cursor >= len) {
        return { ok: false, error: "未闭合的 DOCTYPE 声明", line: startLine };
      }
      prologLines.push(src.slice(i, cursor + 1).trim());
      advanceTo(cursor + 1);
      continue;
    }

    if (src.startsWith("<!", i)) {
      return { ok: false, error: "不支持或非法的 XML 声明标记 '<!'", line };
    }

    // Closing tag `</Tag>`
    if (src.startsWith("</", i)) {
      const closeLine = line;
      advanceTo(i + 2);
      const nameStart = i;
      while (i < len && !isXmlWs(src[i]!) && src[i] !== ">" && src[i] !== "/" && src[i] !== "<") {
        i++;
      }
      const closeName = src.slice(nameStart, i);
      if (!XML_NAME_RE.test(closeName)) {
        return { ok: false, error: `非法的闭合标签名 '</${closeName}>'`, line: closeLine };
      }
      skipWs();
      if (i >= len || src[i] !== ">") {
        return { ok: false, error: `闭合标签 '</${closeName}' 缺少 '>'`, line };
      }
      i++; // consume >

      if (stack.length === 0) {
        return { ok: false, error: `多余的闭合标签 '</${closeName}>'`, line: closeLine };
      }
      const top = stack.pop()!;
      if (top.name !== closeName) {
        return {
          ok: false,
          error: `标签不匹配: 期望 </${top.name}>（开启于第 ${top.line} 行），实际为 </${closeName}>`,
          line: closeLine,
        };
      }
      continue;
    }

    // Opening or self-closing tag `<Tag ...>`
    const openLine = line;
    i++; // consume <
    const nameStart = i;
    while (i < len && !isXmlWs(src[i]!) && src[i] !== ">" && src[i] !== "/" && src[i] !== "<") {
      i++;
    }
    const tagName = src.slice(nameStart, i);
    if (!XML_NAME_RE.test(tagName)) {
      return { ok: false, error: `非法的 XML 标签名 '<${tagName}'`, line: openLine };
    }

    if (stack.length === 0 && rootElement !== null) {
      return { ok: false, error: "XML 文档只能包含一个根元素", line: openLine };
    }

    const attributes: StructuredTreeAttribute[] = [];
    const seenAttrs = new Set<string>();
    let selfClosing = false;

    while (i < len) {
      const beforeWs = i;
      skipWs();
      const hadWs = i > beforeWs;

      if (i >= len) {
        return { ok: false, error: `未闭合的起始标签 '<${tagName}'`, line: openLine };
      }
      if (src.startsWith("/>", i)) {
        selfClosing = true;
        i += 2;
        break;
      }
      if (src[i] === ">") {
        i++;
        break;
      }
      if (!hadWs && attributes.length > 0) {
        return { ok: false, error: `标签 '<${tagName}>' 的属性之间缺少空白分隔`, line };
      }

      const attrLine = line;
      const attrStart = i;
      while (
        i < len &&
        !isXmlWs(src[i]!) &&
        src[i] !== "=" &&
        src[i] !== ">" &&
        src[i] !== "/" &&
        src[i] !== "<"
      ) {
        i++;
      }
      const attrName = src.slice(attrStart, i);
      if (!XML_NAME_RE.test(attrName)) {
        return {
          ok: false,
          error: `标签 '<${tagName}>' 包含非法属性名 '${attrName}'`,
          line: attrLine,
        };
      }
      if (seenAttrs.has(attrName)) {
        return {
          ok: false,
          error: `标签 '<${tagName}>' 存在重复属性 '${attrName}'`,
          line: attrLine,
        };
      }
      seenAttrs.add(attrName);

      skipWs();
      if (i >= len || src[i] !== "=") {
        return { ok: false, error: `属性 '${attrName}' 缺少 '='`, line };
      }
      i++; // consume =
      skipWs();
      if (i >= len || (src[i] !== '"' && src[i] !== "'")) {
        return { ok: false, error: `属性 '${attrName}' 的值必须使用引号包裹`, line };
      }
      const quote = src[i]!;
      const valStartLine = line;
      i++; // consume opening quote
      const valStart = i;
      const closeQuoteIdx = src.indexOf(quote, valStart);
      if (closeQuoteIdx === -1) {
        return { ok: false, error: `属性 '${attrName}' 的引号未闭合`, line: valStartLine };
      }
      const rawVal = src.slice(valStart, closeQuoteIdx);
      const decodedVal = decodeXmlEntities(rawVal, valStartLine);
      if (!decodedVal.ok) {
        return decodedVal;
      }
      attributes.push({ name: attrName, value: decodedVal.value });
      advanceTo(closeQuoteIdx + 1);
    }

    const element: InternalXmlElement = {
      kind: "element",
      name: tagName,
      line: openLine,
      attributes,
      children: [],
    };

    if (stack.length === 0) {
      rootElement = element;
    } else {
      stack[stack.length - 1]!.children.push(element);
    }

    if (!selfClosing) {
      stack.push(element);
    }
  }

  if (stack.length > 0) {
    const unclosed = stack[stack.length - 1]!;
    return {
      ok: false,
      error: `未闭合的标签 <${unclosed.name}>`,
      line: unclosed.line,
    };
  }

  if (!rootElement) {
    return {
      ok: false,
      error: "XML 文档缺少根元素",
      line: 1,
    };
  }

  const formattedBody = formatXmlElement(rootElement, 0);
  const formatted =
    prologLines.length > 0 ? `${prologLines.join("\n")}\n${formattedBody}` : formattedBody;
  const root = buildXmlStructuredNode(rootElement, `/${rootElement.name}`);

  return {
    ok: true,
    formatted,
    root,
  };
}
