import type { StorageListEntry, StorageService } from "@desktop/contracts";

export const MEMO_PREFIX = "memo:";

export interface Memo {
  id: string;
  title: string;
  content: string;
  completed: boolean;
  reminderAt?: string | null;
  reminderDismissedAt?: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface StoredMemo extends Memo {
  key: string;
  revision: number;
}

export interface MemoLoadResult {
  items: StoredMemo[];
  invalidCount: number;
}

export function writeMemo(storage: StorageService, memo: Memo, expectedRevision: number | null) {
  return storage.set(`${MEMO_PREFIX}${memo.id}`, memo, { ttlMs: null, expectedRevision });
}

export function deleteMemo(storage: StorageService, memo: Pick<StoredMemo, "key" | "revision">) {
  return storage.remove(memo.key, { expectedRevision: memo.revision });
}

export async function loadAllMemos(storage: StorageService): Promise<MemoLoadResult> {
  const items: StoredMemo[] = [];
  const cursors = new Set<string>();
  let invalidCount = 0;
  let cursor: string | undefined;

  while (true) {
    const page = await storage.list<unknown>({ prefix: MEMO_PREFIX, cursor, limit: 100 });
    for (const entry of page.items) {
      const memo = parseMemo(entry);
      if (memo) items.push(memo);
      else invalidCount += 1;
    }
    if (page.cursor === null) break;
    if (cursors.has(page.cursor)) throw new Error("备忘数据分页游标重复，无法继续读取");
    cursors.add(page.cursor);
    cursor = page.cursor;
  }

  return {
    items: items.sort((left, right) => right.updatedAt.localeCompare(left.updatedAt)),
    invalidCount,
  };
}

export function parseMemo(entry: StorageListEntry<unknown>): StoredMemo | null {
  if (!entry.key.startsWith(MEMO_PREFIX) || !isRecord(entry.value)) return null;
  const value = entry.value;
  const id = entry.key.slice(MEMO_PREFIX.length);
  if (
    !id ||
    value.id !== id ||
    typeof value.title !== "string" ||
    value.title.trim().length === 0 ||
    value.title.length > 100 ||
    typeof value.content !== "string" ||
    value.content.length > 2000 ||
    typeof value.completed !== "boolean" ||
    !isDateString(value.createdAt) ||
    !isDateString(value.updatedAt) ||
    (value.reminderAt != null && !isDateString(value.reminderAt)) ||
    (value.reminderDismissedAt != null && !isDateString(value.reminderDismissedAt)) ||
    !Number.isInteger(entry.revision) ||
    entry.revision < 1
  )
    return null;

  return {
    id,
    title: value.title,
    content: value.content,
    completed: value.completed,
    reminderAt: typeof value.reminderAt === "string" ? value.reminderAt : null,
    reminderDismissedAt:
      typeof value.reminderDismissedAt === "string" ? value.reminderDismissedAt : null,
    createdAt: value.createdAt,
    updatedAt: value.updatedAt,
    key: entry.key,
    revision: entry.revision,
  };
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function isDateString(value: unknown): value is string {
  return typeof value === "string" && Number.isFinite(Date.parse(value));
}
