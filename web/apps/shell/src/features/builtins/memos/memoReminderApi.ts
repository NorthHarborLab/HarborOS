import { request } from "../../auth/api";

export interface MemoReminderMetadata {
  memoId: string;
  title: string;
  reminderAtUtc: string;
  completed: boolean;
  dismissedAtUtc: string | null;
}

export interface MemoReminderRemoteItem extends MemoReminderMetadata {
  firedAtUtc: string | null;
  revision: string;
  updatedAt: string;
}

const APP_ID = "builtin-memos-reminders";

function clampTitle(title: string): string {
  const trimmed = title.trim();
  if (!trimmed) return "备忘提醒";
  return trimmed.length > 100 ? trimmed.slice(0, 100) : trimmed;
}

export async function listMemoReminders(): Promise<MemoReminderRemoteItem[]> {
  const snapshot = await request<{
    entries?: Array<{
      appId: string;
      key: string;
      valueJson?: string;
      revision: number;
      updatedAtMs: number;
    }>;
  }>("/api/desktop/storage").catch(() => undefined);
  const items: MemoReminderRemoteItem[] = [];
  for (const entry of snapshot?.entries ?? []) {
    if (entry.appId !== APP_ID || !entry.valueJson) continue;
    try {
      const parsed = JSON.parse(entry.valueJson) as Partial<MemoReminderMetadata> & {
        firedAtUtc?: string | null;
      };
      if (!parsed.reminderAtUtc) continue;
      items.push({
        memoId: entry.key,
        title: clampTitle(parsed.title ?? ""),
        reminderAtUtc: parsed.reminderAtUtc,
        completed: Boolean(parsed.completed),
        dismissedAtUtc: parsed.dismissedAtUtc ?? null,
        firedAtUtc: parsed.firedAtUtc ?? null,
        revision: String(entry.revision),
        updatedAt: new Date(entry.updatedAtMs || Date.now()).toISOString(),
      });
    } catch {
      // skip invalid entry
    }
  }
  return items;
}

export async function upsertMemoReminder(item: MemoReminderMetadata): Promise<void> {
  await request("/api/desktop/storage/mutate", {
    method: "POST",
    body: JSON.stringify({
      mutations: [
        {
          appId: APP_ID,
          key: item.memoId,
          valueJson: JSON.stringify({
            title: clampTitle(item.title),
            reminderAtUtc: item.reminderAtUtc,
            completed: item.completed,
            dismissedAtUtc: item.dismissedAtUtc,
          }),
        },
      ],
    }),
  });
}

export async function removeMemoReminder(memoId: string): Promise<void> {
  await request("/api/desktop/storage/mutate", {
    method: "POST",
    body: JSON.stringify({
      mutations: [{ appId: APP_ID, key: memoId, valueJson: null }],
    }),
  });
}

export async function reconcileMemoReminders(
  items: MemoReminderMetadata[],
): Promise<MemoReminderRemoteItem[]> {
  if (items.length > 0) {
    await request("/api/desktop/storage/mutate", {
      method: "POST",
      body: JSON.stringify({
        mutations: items.slice(0, 200).map((item) => ({
          appId: APP_ID,
          key: item.memoId,
          valueJson: JSON.stringify({
            title: clampTitle(item.title),
            reminderAtUtc: item.reminderAtUtc,
            completed: item.completed,
            dismissedAtUtc: item.dismissedAtUtc,
          }),
        })),
      }),
    });
  }
  return listMemoReminders();
}
