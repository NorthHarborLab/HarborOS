import type { StorageListEntry, StorageService } from "@desktop/contracts";

export const CALENDAR_SCHEDULE_PREFIX = "schedule:";
export const CALENDAR_VIEW_KEY = "view:v1";

export interface CalendarSchedule {
  id: string;
  title: string;
  date: string;
  time?: string | null;
  notes?: string;
  createdAt: string;
  updatedAt: string;
}

export interface StoredCalendarSchedule extends CalendarSchedule {
  key: string;
  revision: number;
}

export interface CalendarViewState {
  selectedDate?: string;
}

export function writeCalendarSchedule(
  storage: StorageService,
  schedule: CalendarSchedule,
  expectedRevision: number | null,
) {
  return storage.set(`${CALENDAR_SCHEDULE_PREFIX}${schedule.id}`, schedule, {
    ttlMs: null,
    expectedRevision,
  });
}

export function deleteCalendarSchedule(
  storage: StorageService,
  schedule: Pick<StoredCalendarSchedule, "key" | "revision">,
) {
  return storage.remove(schedule.key, { expectedRevision: schedule.revision });
}

export async function readCalendarViewState(
  storage: StorageService,
): Promise<CalendarViewState | null> {
  const entry = await storage.get<unknown>(CALENDAR_VIEW_KEY);
  if (!entry || !isRecord(entry.value)) return null;
  return typeof entry.value.selectedDate === "string"
    ? { selectedDate: entry.value.selectedDate }
    : {};
}

export function writeCalendarViewState(storage: StorageService, state: CalendarViewState) {
  return storage.set(CALENDAR_VIEW_KEY, state, { ttlMs: null });
}

export async function loadAllCalendarSchedules(
  storage: StorageService,
): Promise<StoredCalendarSchedule[]> {
  const items: StoredCalendarSchedule[] = [];
  const cursors = new Set<string>();
  let cursor: string | undefined;

  while (true) {
    const page = await storage.list<unknown>({
      prefix: CALENDAR_SCHEDULE_PREFIX,
      cursor,
      limit: 100,
    });
    for (const entry of page.items) {
      const parsed = parseCalendarSchedule(entry);
      if (parsed) items.push(parsed);
    }
    if (page.cursor === null) break;
    if (cursors.has(page.cursor)) break;
    cursors.add(page.cursor);
    cursor = page.cursor;
  }

  return items.sort((left, right) => {
    const dateCompare = left.date.localeCompare(right.date);
    if (dateCompare !== 0) return dateCompare;
    return (left.time ?? "99:99").localeCompare(right.time ?? "99:99");
  });
}

export function parseCalendarSchedule(
  entry: StorageListEntry<unknown>,
): StoredCalendarSchedule | null {
  if (!entry.key.startsWith(CALENDAR_SCHEDULE_PREFIX) || !isRecord(entry.value)) return null;
  const value = entry.value;
  const id = entry.key.slice(CALENDAR_SCHEDULE_PREFIX.length);
  if (
    !id ||
    value.id !== id ||
    typeof value.title !== "string" ||
    !value.title.trim() ||
    value.title.length > 100 ||
    typeof value.date !== "string" ||
    !/^\d{4}-\d{2}-\d{2}$/.test(value.date) ||
    typeof value.createdAt !== "string" ||
    typeof value.updatedAt !== "string" ||
    !Number.isInteger(entry.revision) ||
    entry.revision < 1
  ) {
    return null;
  }

  return {
    id,
    title: value.title.trim(),
    date: value.date,
    time: typeof value.time === "string" && /^\d{2}:\d{2}$/.test(value.time) ? value.time : null,
    notes: typeof value.notes === "string" ? value.notes.slice(0, 1000) : "",
    createdAt: value.createdAt,
    updatedAt: value.updatedAt,
    key: entry.key,
    revision: entry.revision,
  };
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}
