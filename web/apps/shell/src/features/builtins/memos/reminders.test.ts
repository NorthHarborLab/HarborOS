import { describe, expect, it, vi } from "vitest";
import { MemoryStorageService } from "@desktop/storage";
import { loadAllMemos, parseMemo, writeMemo, type Memo } from "./memoStore";
import { dismissMemoReminder, parseReminderInput, reminderDue, reminderInput } from "./reminders";
const now = new Date("2026-10-13T09:00:00Z");
const memo: Memo = {
  id: "one",
  title: "周会准备",
  content: "资料",
  completed: false,
  createdAt: now.toISOString(),
  updatedAt: now.toISOString(),
  reminderAt: now.toISOString(),
};
describe("memo reminders", () => {
  it("defaults omitted reminderAt to null and rejects malformed reminder dates", () => {
    expect(
      parseMemo({
        key: "memo:one",
        value: { ...memo, reminderAt: undefined },
        revision: 1,
        expiresAt: null,
      })?.reminderAt,
    ).toBeNull();
    expect(
      parseMemo({
        key: "memo:one",
        value: { ...memo, reminderAt: "invalid" },
        revision: 1,
        expiresAt: null,
      }),
    ).toBeNull();
    expect(
      parseMemo({
        key: "memo:one",
        value: { ...memo, reminderDismissedAt: false },
        revision: 1,
        expiresAt: null,
      }),
    ).toBeNull();
  });
  it("converts local inputs without shifting the selected wall time", () => {
    const input = "2026-10-14T09:30";
    expect(reminderInput(parseReminderInput(input))).toBe(input);
    expect(parseReminderInput("")).toBeNull();
    expect(() => parseReminderInput("2026-02-30T09:30")).toThrow();
    expect(() => parseReminderInput("2026-10-14T25:30")).toThrow();
  });
  it("catches up overdue reminders and excludes future, completed and acknowledged reminders", () => {
    expect(reminderDue(memo, now.getTime() - 1)).toBe(false);
    expect(reminderDue(memo, now.getTime())).toBe(true);
    expect(reminderDue(memo, now.getTime() + 86400000)).toBe(true);
    expect(reminderDue({ ...memo, completed: true }, now.getTime())).toBe(false);
    expect(reminderDue({ ...memo, reminderAt: null }, now.getTime())).toBe(false);
    expect(reminderDue({ ...memo, reminderDismissedAt: now.toISOString() }, now.getTime())).toBe(
      false,
    );
  });
  it("acknowledges once, preserves a newer edit and never acknowledges a rescheduled reminder", async () => {
    const storage = new MemoryStorageService();
    await writeMemo(storage, memo, null);
    const original = (await loadAllMemos(storage)).items[0]!;
    await writeMemo(storage, { ...memo, title: "其他页面改了标题" }, original.revision);
    await dismissMemoReminder(storage, original, now);
    const updated = (await loadAllMemos(storage)).items[0]!;
    expect(updated.title).toBe("其他页面改了标题");
    expect(reminderDue(updated, now.getTime())).toBe(false);
    await dismissMemoReminder(storage, original, now);
    expect((await loadAllMemos(storage)).items[0]!.revision).toBe(updated.revision);
    await writeMemo(
      storage,
      { ...memo, reminderAt: "2026-10-13T08:59:00Z", reminderDismissedAt: null },
      updated.revision,
    );
    await dismissMemoReminder(storage, original, now);
    expect(reminderDue((await loadAllMemos(storage)).items[0]!, now.getTime())).toBe(true);
  });
  it("retries a real compare-and-swap race without overwriting concurrent content", async () => {
    const storage = new MemoryStorageService();
    await writeMemo(storage, memo, null);
    const original = (await loadAllMemos(storage)).items[0]!;
    const set = storage.set.bind(storage);
    let raced = false;
    vi.spyOn(storage, "set").mockImplementation(async (key, value, options) => {
      if (!raced) {
        raced = true;
        await set(
          key,
          { ...memo, content: "并发保存的内容" },
          { expectedRevision: original.revision },
        );
      }
      return set(key, value, options);
    });
    await dismissMemoReminder(storage, original, now);
    const updated = (await loadAllMemos(storage)).items[0]!;
    expect(updated.content).toBe("并发保存的内容");
    expect(reminderDue(updated, now.getTime())).toBe(false);
  });
  it("does not resurrect a deleted memo and surfaces persistence failures", async () => {
    const storage = new MemoryStorageService();
    await writeMemo(storage, memo, null);
    const original = (await loadAllMemos(storage)).items[0]!;
    vi.spyOn(storage, "set").mockRejectedValueOnce(new Error("Storage unavailable"));
    await expect(dismissMemoReminder(storage, original, now)).rejects.toThrow(
      "Storage unavailable",
    );
    await storage.remove(original.key);
    await dismissMemoReminder(storage, original, now);
    expect((await loadAllMemos(storage)).items).toEqual([]);
  });
});
