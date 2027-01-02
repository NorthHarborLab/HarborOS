import type { DesktopResourceSort } from "@mistyberry/desktop-sdk";
import type { PersonRow } from "./types";

export function selectedUserId(rows: PersonRow[], previous?: string) {
  return rows.find((row) => row.id === previous)?.id ?? rows[0]?.id;
}

export function directorySort(
  field: string,
  direction: DesktopResourceSort["direction"] = "asc",
): DesktopResourceSort[] {
  return field ? [{ field, direction }] : [];
}

export function directoryIndex(key: string, index: number, length: number) {
  switch (key) {
    case "Home":
      return 0;
    case "End":
      return length - 1;
    case "ArrowUp":
      return Math.max(0, index - 1);
    case "ArrowDown":
      return Math.min(length - 1, index + 1);
  }
}
