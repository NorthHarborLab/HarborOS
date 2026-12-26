import { MAX_EXPORT_HISTORY } from "./constants";
import type { AuditExportRow } from "./types";

export function retainCurrentExports(items: AuditExportRow[], now = Date.now()): AuditExportRow[] {
  return items
    .filter((item) => new Date(item.expiresAt).getTime() > now)
    .slice(0, MAX_EXPORT_HISTORY);
}
