import { formatDesktopDateTime } from "@harbor/desktop-sdk/ui/dateTime";

export function shanghaiDateTimeCell({ cellValue }: { cellValue: unknown }): string {
  if (typeof cellValue !== "string" || !cellValue) return "—";
  const instant = new Date(cellValue);
  if (Number.isNaN(instant.getTime())) return cellValue;
  return formatDesktopDateTime(instant, { includeZoneLabel: false });
}
