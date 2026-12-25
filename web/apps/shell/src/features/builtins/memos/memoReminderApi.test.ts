import { beforeEach, describe, expect, it, vi } from "vitest";

const requestMock = vi.fn();

vi.mock("../../auth/api", () => ({
  request: (...args: unknown[]) => requestMock(...args),
}));

import {
  listMemoReminders,
  reconcileMemoReminders,
  removeMemoReminder,
  upsertMemoReminder,
} from "./memoReminderApi";

describe("memoReminderApi metadata-only sync", () => {
  beforeEach(() => {
    requestMock.mockReset();
  });

  it("clamps titles to 100 chars and strips extra fields such as memo content", async () => {
    requestMock.mockResolvedValueOnce(undefined);
    const input = {
      memoId: "memo-1",
      title: "标".repeat(120),
      reminderAtUtc: "2027-01-01T08:00:00Z",
      completed: false,
      dismissedAtUtc: null,
      content: "敏感正文不得同步",
    };

    await upsertMemoReminder(input);

    expect(requestMock).toHaveBeenCalledTimes(1);
    const [path, init] = requestMock.mock.calls[0] as [string, { method: string; body: string }];
    expect(path).toBe("/api/desktop/storage/mutate");
    expect(init.method).toBe("POST");
    const parsed = JSON.parse(init.body) as {
      mutations: Array<{ appId: string; key: string; valueJson: string }>;
    };
    expect(parsed.mutations).toHaveLength(1);
    expect(parsed.mutations[0]?.appId).toBe("builtin-memos-reminders");
    expect(parsed.mutations[0]?.key).toBe("memo-1");
    const payload = JSON.parse(parsed.mutations[0]!.valueJson) as Record<string, unknown>;
    expect(payload).toEqual({
      title: "标".repeat(100),
      reminderAtUtc: "2027-01-01T08:00:00Z",
      completed: false,
      dismissedAtUtc: null,
    });
    expect("content" in payload).toBe(false);
  });

  it("lists, reconciles, and deletes reminders via desktop storage endpoints", async () => {
    requestMock
      .mockResolvedValueOnce({
        entries: [
          {
            appId: "builtin-memos-reminders",
            key: "memo-a",
            valueJson: JSON.stringify({
              title: "提醒 A",
              reminderAtUtc: "2027-01-01T08:00:00Z",
              completed: false,
              dismissedAtUtc: null,
            }),
            revision: 1,
            updatedAtMs: 1_700_000_000_000,
          },
          {
            appId: "other-app",
            key: "ignored",
            valueJson: "{}",
            revision: 1,
            updatedAtMs: 1_700_000_000_000,
          },
        ],
      })
      .mockResolvedValueOnce(undefined)
      .mockResolvedValueOnce({
        entries: [
          {
            appId: "builtin-memos-reminders",
            key: "memo-b",
            valueJson: JSON.stringify({
              title: "备忘提醒",
              reminderAtUtc: "2027-01-02T08:00:00Z",
              completed: true,
              dismissedAtUtc: "2027-01-02T09:00:00Z",
            }),
            revision: 2,
            updatedAtMs: 1_700_000_001_000,
          },
        ],
      })
      .mockResolvedValueOnce(undefined);

    const listed = await listMemoReminders();
    expect(listed).toEqual([
      {
        memoId: "memo-a",
        title: "提醒 A",
        reminderAtUtc: "2027-01-01T08:00:00Z",
        completed: false,
        dismissedAtUtc: null,
        firedAtUtc: null,
        revision: "1",
        updatedAt: new Date(1_700_000_000_000).toISOString(),
      },
    ]);

    const reconciled = await reconcileMemoReminders([
      {
        memoId: "memo-b",
        title: "   ",
        reminderAtUtc: "2027-01-02T08:00:00Z",
        completed: true,
        dismissedAtUtc: "2027-01-02T09:00:00Z",
      },
    ]);
    expect(reconciled).toMatchObject([{ memoId: "memo-b", title: "备忘提醒", completed: true }]);
    const [reconcilePath, reconcileInit] = requestMock.mock.calls[1] as [
      string,
      { method: string; body: string },
    ];
    expect(reconcilePath).toBe("/api/desktop/storage/mutate");
    expect(reconcileInit.method).toBe("POST");
    const reconcileBody = JSON.parse(reconcileInit.body) as {
      mutations: Array<{ appId: string; key: string; valueJson: string }>;
    };
    expect(JSON.parse(reconcileBody.mutations[0]!.valueJson)).toEqual({
      title: "备忘提醒",
      reminderAtUtc: "2027-01-02T08:00:00Z",
      completed: true,
      dismissedAtUtc: "2027-01-02T09:00:00Z",
    });

    await removeMemoReminder("memo/with space");
    expect(requestMock.mock.calls[3]).toEqual([
      "/api/desktop/storage/mutate",
      {
        method: "POST",
        body: JSON.stringify({
          mutations: [
            { appId: "builtin-memos-reminders", key: "memo/with space", valueJson: null },
          ],
        }),
      },
    ]);
  });
});
