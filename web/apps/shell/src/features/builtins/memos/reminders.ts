import { formatUtcToDatetimeLocal, parseDatetimeLocalToUtcIso } from "@desktop/ui/dateTime";
import type { StorageService } from "@desktop/contracts";
import { parseMemo, writeMemo, type Memo, type StoredMemo } from "./memoStore";

export function reminderInput(value?: string | null, timeZone?: string): string {
  return formatUtcToDatetimeLocal(value, timeZone);
}

export function parseReminderInput(value: string, timeZone?: string): string | null {
  if (!value) return null;
  const iso = parseDatetimeLocalToUtcIso(value, timeZone);
  if (!iso) throw new Error("请选择有效的提醒日期和时间");
  return iso;
}

export function reminderDue(memo: Memo, now: number): boolean {
  if (memo.completed || !memo.reminderAt) return false;
  const due = Date.parse(memo.reminderAt);
  return (
    Number.isFinite(due) &&
    due <= now &&
    (!memo.reminderDismissedAt || Date.parse(memo.reminderDismissedAt) < due)
  );
}

/** Acknowledge only this scheduled reminder, preserving concurrent content edits. */
export async function dismissMemoReminder(
  storage: StorageService,
  target: StoredMemo,
  now = new Date(),
) {
  for (let attempt = 0; attempt < 3; attempt++) {
    const entry = await storage.get<unknown>(target.key);
    const current = entry && parseMemo({ ...entry, key: target.key });
    if (
      !current ||
      current.completed ||
      current.reminderAt !== target.reminderAt ||
      !reminderDue(current, now.getTime())
    )
      return;
    const revision = current.revision;
    const value: Memo = {
      id: current.id,
      title: current.title,
      content: current.content,
      completed: current.completed,
      createdAt: current.createdAt,
      updatedAt: current.updatedAt,
      reminderAt: current.reminderAt,
      reminderDismissedAt: current.reminderDismissedAt,
    };
    try {
      await writeMemo(storage, { ...value, reminderDismissedAt: now.toISOString() }, revision);
      return;
    } catch (error) {
      if (
        attempt === 2 ||
        !(error && typeof error === "object" && "code" in error && error.code === "CONFLICT")
      )
        throw error;
    }
  }
}
