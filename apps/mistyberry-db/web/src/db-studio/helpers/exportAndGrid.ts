import type { DesktopDbCellValue, DesktopDbResultColumn, GridFlatRow } from "../definitions/types";

export function columnFieldKey(columnIndex: number): string {
  return `c_${columnIndex}`;
}

export function mapPositionalRowsToFlatRecords(
  columns: readonly DesktopDbResultColumn[],
  rows: readonly (readonly DesktopDbCellValue[])[],
  rowKeyPrefix = "r",
): GridFlatRow[] {
  return rows.map((row, rowIndex) => {
    const flat: GridFlatRow = {
      __rowKey: `${rowKeyPrefix}_${rowIndex}`,
    };
    for (let colIndex = 0; colIndex < columns.length; colIndex += 1) {
      const cell = row[colIndex];
      flat[columnFieldKey(colIndex)] = cell === undefined ? null : cell;
    }
    return flat;
  });
}

export function resolveOriginalColumnName(
  field: string | null | undefined,
  columns: readonly DesktopDbResultColumn[],
): string | null {
  if (!field) return null;
  const match = /^c_(\d+)$/.exec(field);
  if (match?.[1]) {
    const index = Number(match[1]);
    return columns[index]?.name ?? null;
  }
  const direct = columns.find((col) => col.name === field);
  return direct?.name ?? null;
}

export function escapeCsvCell(value: DesktopDbCellValue | undefined): string {
  if (value === null || value === undefined) {
    return "";
  }
  const text = typeof value === "string" ? value : String(value);
  if (/[",\r\n]/.test(text)) {
    return `"${text.replace(/"/g, '""')}"`;
  }
  return text;
}

export function serializeRowsToCsv(
  columns: readonly DesktopDbResultColumn[],
  rows: readonly (readonly DesktopDbCellValue[])[],
  includeUtf8Bom = true,
): string {
  const headerLine = columns.map((col) => escapeCsvCell(col.name)).join(",");
  const dataLines = rows.map((row) =>
    columns.map((_, colIndex) => escapeCsvCell(row[colIndex] ?? null)).join(","),
  );
  const body = [headerLine, ...dataLines].join("\r\n");
  return includeUtf8Bom ? `\uFEFF${body}` : body;
}

export function buildDisambiguatedColumnKeys(columns: readonly DesktopDbResultColumn[]): string[] {
  const seen = new Map<string, number>();
  return columns.map((col, idx) => {
    const base = col.name.trim() || `column_${idx + 1}`;
    const count = seen.get(base) ?? 0;
    seen.set(base, count + 1);
    return count === 0 ? base : `${base}_${count + 1}`;
  });
}

export function serializeRowsToJson(
  columns: readonly DesktopDbResultColumn[],
  rows: readonly (readonly DesktopDbCellValue[])[],
): string {
  const keys = buildDisambiguatedColumnKeys(columns);
  const objects = rows.map((row) => {
    const record: Record<string, DesktopDbCellValue> = {};
    for (let i = 0; i < keys.length; i += 1) {
      record[keys[i]!] = row[i] === undefined ? null : row[i]!;
    }
    return record;
  });
  return JSON.stringify(objects, null, 2);
}

export function triggerTextFileDownload(content: string, fileName: string, mimeType: string): void {
  if (typeof document === "undefined" || typeof Blob === "undefined") return;
  const blob = new Blob([content], { type: mimeType });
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

export function sanitizeExportFileName(raw: string, extension: "csv" | "json"): string {
  const cleaned = raw
    .trim()
    .replace(/[^A-Za-z0-9._\u4e00-\u9fa5-]+/g, "_")
    .replace(/^_+|_+$/g, "");
  const stem = cleaned || "query_result";
  return `${stem}.${extension}`;
}
