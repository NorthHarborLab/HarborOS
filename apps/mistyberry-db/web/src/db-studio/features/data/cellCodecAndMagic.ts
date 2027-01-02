import type { DesktopDbCellValue } from "./dataTypes";

export const CELL_TRUNCATION_THRESHOLD_BYTES = 64 * 1024;
export const MAX_RAW_CELL_UPLOAD_BYTES = 8 * 1024 * 1024;

export type SemanticTypeCategory =
  | "number"
  | "text"
  | "datetime"
  | "boolean"
  | "structured"
  | "binary";

export interface SemanticTypeBadge {
  symbol: "#" | "ABC" | "◷" | "⊙" | "{}";
  category: SemanticTypeCategory;
}

/**
 * Maps SQL column types across PostgreSQL, MySQL, and SQLite to Navicat 18 semantic badges:
 * `#` (numeric), `ABC` (text/char), `◷` (date/time), `⊙` (boolean/bit), `{}` (json/xml/array/blob).
 */
export function resolveSemanticTypeBadge(dataType: string | null | undefined): SemanticTypeBadge {
  const normalized = (dataType ?? "").trim().toLowerCase();

  if (/\b(bool|boolean)\b|^bit(\(1\))?$/.test(normalized)) {
    return { symbol: "⊙", category: "boolean" };
  }

  if (/\b(date|time|timestamp|timestamptz|datetime|year|interval)\b/.test(normalized)) {
    return { symbol: "◷", category: "datetime" };
  }

  if (/\b(json|jsonb|xml|hstore|point|line|polygon|geometry|geography)\b|\[\]$/.test(normalized)) {
    return { symbol: "{}", category: "structured" };
  }

  if (/\b(blob|bytea|binary|varbinary|longblob|mediumblob|tinyblob|raw)\b/.test(normalized)) {
    return { symbol: "{}", category: "binary" };
  }

  if (
    /\b(int|int2|int4|int8|integer|bigint|smallint|tinyint|mediumint|serial|bigserial|numeric|decimal|real|float|float4|float8|double|money|number)\b/.test(
      normalized,
    )
  ) {
    return { symbol: "#", category: "number" };
  }

  return { symbol: "ABC", category: "text" };
}

export function utf8ByteLength(text: string): number {
  if (typeof TextEncoder !== "undefined") {
    return new TextEncoder().encode(text).byteLength;
  }
  return encodeURIComponent(text).replace(/%[A-F\d]{2}/g, "U").length;
}

export function textToUtf8Bytes(text: string): Uint8Array {
  return new TextEncoder().encode(text);
}

export function utf8BytesToText(bytes: Uint8Array): string {
  return new TextDecoder("utf-8", { fatal: false }).decode(bytes);
}

export function bytesToBase64(bytes: Uint8Array): string {
  if (bytes.byteLength === 0) return "";
  let binary = "";
  const chunkSize = 0x8000;
  for (let offset = 0; offset < bytes.byteLength; offset += chunkSize) {
    const slice = bytes.subarray(offset, Math.min(offset + chunkSize, bytes.byteLength));
    binary += String.fromCharCode(...slice);
  }
  if (typeof btoa === "function") {
    return btoa(binary);
  }
  return Buffer.from(bytes).toString("base64");
}

export function tryParseBase64ToBytes(raw: string): Uint8Array | null {
  const trimmed = raw.trim();
  if (!trimmed) return null;

  const prefixedMatch = /^base64:([A-Za-z0-9+/=\s]*)$/i.exec(trimmed);
  const dataUrlMatch = prefixedMatch
    ? null
    : /^data:([^;,]+)?;base64,([A-Za-z0-9+/=\s]+)$/i.exec(trimmed);
  const payload = prefixedMatch
    ? (prefixedMatch[1] ?? "").replace(/\s+/g, "")
    : dataUrlMatch?.[2]
      ? dataUrlMatch[2].replace(/\s+/g, "")
      : trimmed;

  if (!prefixedMatch && !dataUrlMatch) {
    if (payload.length < 8 || payload.length % 4 !== 0) {
      return null;
    }
    if (!/^[A-Za-z0-9+/]+={0,2}$/.test(payload)) {
      return null;
    }
  } else if (payload.length === 0) {
    return new Uint8Array(0);
  }

  try {
    if (typeof atob === "function") {
      const bin = atob(payload);
      const out = new Uint8Array(bin.length);
      for (let i = 0; i < bin.length; i += 1) {
        out[i] = bin.charCodeAt(i);
      }
      return out;
    }
    return new Uint8Array(Buffer.from(payload, "base64"));
  } catch {
    return null;
  }
}

export function tryParseHexLiteralToBytes(raw: string): Uint8Array | null {
  const trimmed = raw.trim();
  let hex = "";
  if (/^(\\x|0x)[0-9a-fA-F]+$/.test(trimmed)) {
    hex = trimmed.slice(2);
  } else if (/^X'[0-9a-fA-F]+'$/i.test(trimmed)) {
    hex = trimmed.slice(2, -1);
  } else {
    return null;
  }
  if (hex.length === 0 || hex.length % 2 !== 0) return null;
  const out = new Uint8Array(hex.length / 2);
  for (let i = 0; i < hex.length; i += 2) {
    out[i / 2] = parseInt(hex.slice(i, i + 2), 16);
  }
  return out;
}

export function isCellLikelyTruncated(value: DesktopDbCellValue): boolean {
  if (typeof value !== "string") return false;
  if (utf8ByteLength(value) >= CELL_TRUNCATION_THRESHOLD_BYTES) {
    return true;
  }
  return (
    value.endsWith("… [truncated]") ||
    value.endsWith("... [truncated]") ||
    (value.length >= 65535 && value.endsWith("…"))
  );
}

export interface HexInspectorLine {
  rowIndex: number;
  offsetHex: string;
  hexLeft: string;
  hexRight: string;
  ascii: string;
}

/**
 * Generates virtualized 16-bytes-per-row Hex Inspector lines (`Offset | Hex | ASCII`)
 * for `[startRow, endRow)` so multi-megabyte payloads render smoothly without DOM bloat.
 */
export function buildHexInspectorSlice(
  bytes: Uint8Array,
  startRow: number,
  endRow: number,
): HexInspectorLine[] {
  const totalRows = Math.ceil(bytes.byteLength / 16);
  const safeStart = Math.max(0, Math.min(startRow, totalRows));
  const safeEnd = Math.max(safeStart, Math.min(endRow, totalRows));
  const lines: HexInspectorLine[] = [];

  for (let row = safeStart; row < safeEnd; row += 1) {
    const byteOffset = row * 16;
    const offsetHex = byteOffset.toString(16).toUpperCase().padStart(8, "0");
    const leftHexParts: string[] = [];
    const rightHexParts: string[] = [];
    let ascii = "";

    for (let col = 0; col < 16; col += 1) {
      const idx = byteOffset + col;
      if (idx < bytes.byteLength) {
        const b = bytes[idx]!;
        const hex = b.toString(16).toUpperCase().padStart(2, "0");
        if (col < 8) leftHexParts.push(hex);
        else rightHexParts.push(hex);
        ascii += b >= 32 && b <= 126 ? String.fromCharCode(b) : ".";
      } else {
        if (col < 8) leftHexParts.push("  ");
        else rightHexParts.push("  ");
        ascii += " ";
      }
    }

    lines.push({
      rowIndex: row,
      offsetHex,
      hexLeft: leftHexParts.join(" "),
      hexRight: rightHexParts.join(" "),
      ascii,
    });
  }

  return lines;
}

export type SupportedImageMime =
  | "image/png"
  | "image/jpeg"
  | "image/webp"
  | "image/gif"
  | "image/svg+xml"
  | "image/bmp";

/**
 * Inspects leading magic bytes to identify PNG, JPEG, WebP, GIF, BMP, or UTF-8 SVG.
 */
export function detectImageMimeFromBytes(bytes: Uint8Array): SupportedImageMime | null {
  if (bytes.byteLength < 2) return null;

  // PNG: 89 50 4E 47 0D 0A 1A 0A
  if (
    bytes.byteLength >= 8 &&
    bytes[0] === 0x89 &&
    bytes[1] === 0x50 &&
    bytes[2] === 0x4e &&
    bytes[3] === 0x47 &&
    bytes[4] === 0x0d &&
    bytes[5] === 0x0a &&
    bytes[6] === 0x1a &&
    bytes[7] === 0x0a
  ) {
    return "image/png";
  }

  // JPEG: FF D8 FF
  if (bytes.byteLength >= 3 && bytes[0] === 0xff && bytes[1] === 0xd8 && bytes[2] === 0xff) {
    return "image/jpeg";
  }

  // GIF: "GIF87a" or "GIF89a"
  if (
    bytes.byteLength >= 6 &&
    bytes[0] === 0x47 &&
    bytes[1] === 0x49 &&
    bytes[2] === 0x46 &&
    bytes[3] === 0x38 &&
    (bytes[4] === 0x37 || bytes[4] === 0x39) &&
    bytes[5] === 0x61
  ) {
    return "image/gif";
  }

  // WebP: "RIFF" .... "WEBP"
  if (
    bytes.byteLength >= 12 &&
    bytes[0] === 0x52 &&
    bytes[1] === 0x49 &&
    bytes[2] === 0x46 &&
    bytes[3] === 0x46 &&
    bytes[8] === 0x57 &&
    bytes[9] === 0x45 &&
    bytes[10] === 0x42 &&
    bytes[11] === 0x50
  ) {
    return "image/webp";
  }

  // BMP: "BM" (42 4D)
  if (bytes.byteLength >= 14 && bytes[0] === 0x42 && bytes[1] === 0x4d) {
    return "image/bmp";
  }

  // SVG: XML or <svg tag in leading UTF-8 head
  const headText = utf8BytesToText(bytes.subarray(0, Math.min(bytes.byteLength, 512))).trimStart();
  if (/^(<\?xml[\s\S]*?<svg\b|<svg\b)/i.test(headText)) {
    return "image/svg+xml";
  }

  return null;
}

export interface DetectedImagePayload {
  mimeType: SupportedImageMime;
  dataUrl: string;
  bytes: Uint8Array;
  extension: string;
}

function mimeExtension(mime: SupportedImageMime): string {
  switch (mime) {
    case "image/png":
      return "png";
    case "image/jpeg":
      return "jpg";
    case "image/webp":
      return "webp";
    case "image/gif":
      return "gif";
    case "image/svg+xml":
      return "svg";
    case "image/bmp":
      return "bmp";
  }
}

export function detectCellImagePayload(
  rawText: string | null,
  rawBytes?: Uint8Array | null,
): DetectedImagePayload | null {
  if (rawBytes && rawBytes.byteLength > 0) {
    const mime = detectImageMimeFromBytes(rawBytes);
    if (mime) {
      return {
        mimeType: mime,
        dataUrl: `data:${mime};base64,${bytesToBase64(rawBytes)}`,
        bytes: rawBytes,
        extension: mimeExtension(mime),
      };
    }
  }

  if (!rawText) return null;
  const trimmed = rawText.trim();
  if (!trimmed) return null;

  // Direct SVG markup
  if (/^(<\?xml[\s\S]*?<svg\b|<svg\b)/i.test(trimmed)) {
    const svgBytes = textToUtf8Bytes(trimmed);
    return {
      mimeType: "image/svg+xml",
      dataUrl: `data:image/svg+xml;base64,${bytesToBase64(svgBytes)}`,
      bytes: svgBytes,
      extension: "svg",
    };
  }

  // Hex literal (\x89504e47... or X'89504E47...')
  const hexBytes = tryParseHexLiteralToBytes(trimmed);
  if (hexBytes) {
    const mime = detectImageMimeFromBytes(hexBytes);
    if (mime) {
      return {
        mimeType: mime,
        dataUrl: `data:${mime};base64,${bytesToBase64(hexBytes)}`,
        bytes: hexBytes,
        extension: mimeExtension(mime),
      };
    }
  }

  // Data URL or bare Base64
  const b64Bytes = tryParseBase64ToBytes(trimmed);
  if (b64Bytes) {
    const mime = detectImageMimeFromBytes(b64Bytes);
    if (mime) {
      return {
        mimeType: mime,
        dataUrl: `data:${mime};base64,${bytesToBase64(b64Bytes)}`,
        bytes: b64Bytes,
        extension: mimeExtension(mime),
      };
    }
  }

  return null;
}

export type CellTextSyntax = "json" | "xml" | "sql" | "html" | "plain";

export function detectCellTextSyntax(text: string, columnType?: string): CellTextSyntax {
  const typeNorm = (columnType ?? "").toLowerCase();
  if (typeNorm.includes("json")) return "json";
  if (typeNorm.includes("xml")) return "xml";

  const trimmed = text.trim();
  if (!trimmed) return "plain";

  if (
    (trimmed.startsWith("{") && trimmed.endsWith("}")) ||
    (trimmed.startsWith("[") && trimmed.endsWith("]"))
  ) {
    try {
      JSON.parse(trimmed);
      return "json";
    } catch {
      // May still be malformed JSON user wants to validate
      if (trimmed.includes(":") || trimmed.startsWith("[")) return "json";
    }
  }

  if (
    /^<!DOCTYPE\s+html\b|^<html\b|<\/(div|span|p|table|body|section|article|h[1-6])>/i.test(trimmed)
  ) {
    return "html";
  }

  if (/^<\?xml\b|^<([A-Za-z_][\w:.-]*)(\s[^>]*)?>[\s\S]*<\/\1>$/.test(trimmed)) {
    return "xml";
  }

  if (
    /^\s*(SELECT|INSERT\s+INTO|UPDATE|DELETE\s+FROM|CREATE\s+TABLE|ALTER\s+TABLE|WITH)\b/i.test(
      trimmed,
    )
  ) {
    return "sql";
  }

  return "plain";
}

function formatXmlPretty(
  xml: string,
): { ok: true; formatted: string } | { ok: false; error: string } {
  const trimmed = xml.trim();
  if (!trimmed.startsWith("<") || !trimmed.endsWith(">")) {
    return { ok: false, error: "Invalid XML root delimiters" };
  }

  const tokens = trimmed.replace(/>\s*</g, ">\n<").split("\n");
  let depth = 0;
  const lines: string[] = [];

  for (const rawLine of tokens) {
    const line = rawLine.trim();
    if (!line) continue;

    const isClosing = /^<\//.test(line);
    const isDeclarationOrComment = /^<\?|^<!/.test(line);
    const isSelfClosing =
      /\/>$/.test(line) || /^<([A-Za-z_][\w:.-]*)(\s[^>]*)?>.*<\/\1>$/.test(line);

    if (isClosing) {
      depth = Math.max(0, depth - 1);
    }

    lines.push(`${"  ".repeat(depth)}${line}`);

    if (!isClosing && !isDeclarationOrComment && !isSelfClosing && /^<[A-Za-z_]/.test(line)) {
      depth += 1;
    }
  }

  if (depth !== 0) {
    return { ok: false, error: `Unbalanced XML tags (remaining depth ${depth})` };
  }

  return { ok: true, formatted: lines.join("\n") };
}

function formatSqlPretty(sql: string): string {
  const majorClauses = [
    "SELECT",
    "FROM",
    "LEFT JOIN",
    "RIGHT JOIN",
    "INNER JOIN",
    "OUTER JOIN",
    "JOIN",
    "WHERE",
    "GROUP BY",
    "HAVING",
    "ORDER BY",
    "LIMIT",
    "OFFSET",
    "VALUES",
    "SET",
  ];
  let out = sql.trim().replace(/\s+/g, " ");
  for (const clause of majorClauses) {
    const pattern = new RegExp(`\\s+\\b(${clause.replace(" ", "\\s+")})\\b`, "gi");
    out = out.replace(pattern, (_, m: string) => `\n${m.toUpperCase()}`);
  }
  return out.replace(/^(select|insert|update|delete|with|create|alter)\b/i, (m) => m.toUpperCase());
}

export function formatAndValidateCellText(
  text: string,
  syntax: CellTextSyntax,
): { ok: true; formatted: string } | { ok: false; error: string } {
  if (syntax === "json") {
    try {
      const parsed = JSON.parse(text);
      return { ok: true, formatted: JSON.stringify(parsed, null, 2) };
    } catch (err) {
      return {
        ok: false,
        error: err instanceof Error ? err.message : "Invalid JSON",
      };
    }
  }

  if (syntax === "xml" || syntax === "html") {
    return formatXmlPretty(text);
  }

  if (syntax === "sql") {
    return { ok: true, formatted: formatSqlPretty(text) };
  }

  return { ok: true, formatted: text };
}

export function formatByteLengthHuman(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KiB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MiB`;
}

export function triggerBinaryDownload(
  bytes: Uint8Array,
  fileName: string,
  mimeType = "application/octet-stream",
): void {
  if (typeof document === "undefined" || typeof Blob === "undefined") return;
  const copy = new Uint8Array(bytes.byteLength);
  copy.set(bytes);
  const blob = new Blob([copy], { type: mimeType });
  const objectUrl = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = objectUrl;
  anchor.download = fileName;
  anchor.style.display = "none";
  document.body.appendChild(anchor);
  try {
    anchor.click();
  } finally {
    anchor.remove();
    window.setTimeout(() => URL.revokeObjectURL(objectUrl), 1000);
  }
}
