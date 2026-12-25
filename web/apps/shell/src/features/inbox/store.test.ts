import { createPinia, setActivePinia } from "pinia";
import { reactive } from "vue";
import { beforeEach, describe, expect, it, vi } from "vitest";

const notifications = reactive({
  listRevision: 0,
  unread: 0,
  list: vi.fn(),
  markRead: vi.fn(),
  clearInbox: vi.fn(),
});
vi.mock("../notifications/store", () => ({ useNotificationStore: () => notifications }));
import { useInboxStore } from "./store";

describe("inbox manual updates", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    notifications.listRevision = 0;
    notifications.list
      .mockReset()
      .mockResolvedValue({ items: [], nextCursor: null, summary: { cursor: "1" } });
  });
  it("does not query on a change and retains the pending mark until manual load succeeds", async () => {
    const inbox = useInboxStore();
    await inbox.load();
    notifications.listRevision += 1;
    expect(inbox.pending).toBe(true);
    expect(notifications.list).toHaveBeenCalledTimes(1);
    notifications.list.mockRejectedValueOnce(new Error("offline"));
    await inbox.load();
    expect(inbox.pending).toBe(true);
    expect(inbox.error).toBe("offline");
    await inbox.load();
    expect(inbox.pending).toBe(false);
  });
  it("does not reload a closed panel when marking a message read finishes", async () => {
    const inbox = useInboxStore();
    const marking = inbox.markRead({
      id: "message-1",
      appId: "desktop-example",
      type: "module",
      title: "部署结果",
      body: null,
      reference: null,
      showToast: false,
      showInInbox: true,
      countsTowardBadge: true,
      createdAt: "2026-12-22T08:30:00Z",
      expiresAt: null,
      readAt: null,
    });
    expect(inbox.busy).toBe(true);
    inbox.reset();
    await marking;
    expect(notifications.list).not.toHaveBeenCalled();
    expect(inbox.busy).toBe(false);
    expect(inbox.loaded).toBe(false);
  });
  it("keeps new changes received while the query is running", async () => {
    const inbox = useInboxStore();
    await inbox.load();
    notifications.listRevision += 1;
    let finish: (value: {
      items: [];
      nextCursor: null;
      summary: { cursor: string };
    }) => void = () => undefined;
    notifications.list.mockReturnValueOnce(
      new Promise((resolve) => {
        finish = resolve;
      }),
    );
    const loading = inbox.load();
    notifications.listRevision += 1;
    finish({ items: [], nextCursor: null, summary: { cursor: "1" } });
    await loading;
    expect(inbox.pending).toBe(true);
    inbox.reset();
    expect(inbox.pending).toBe(false);
    expect(inbox.loaded).toBe(false);
  });
  it("rejects a stale cleanup and ignores a late reply after the panel closes", async () => {
    const inbox = useInboxStore();
    notifications.list.mockResolvedValueOnce({
      items: [{ id: "1", showInInbox: true }],
      nextCursor: "2",
      summary: { cursor: "12" },
    });
    await inbox.load();
    await inbox.clear("all", "11");
    expect(notifications.clearInbox).not.toHaveBeenCalled();
    expect(inbox.items).toHaveLength(1);
    notifications.clearInbox.mockRejectedValueOnce(new Error("站内信已更新"));
    await inbox.clear("all", "12");
    expect(inbox.error).toBe("站内信已更新");
    expect(inbox.items).toHaveLength(1);
    const pending = inbox.clear("read", "12");
    const duplicate = inbox.clear("all", "12");
    inbox.reset();
    await Promise.all([pending, duplicate]);
    expect(notifications.clearInbox).toHaveBeenCalledTimes(2);
    expect(notifications.list).toHaveBeenCalledTimes(1);
    expect(inbox.busy).toBe(false);
  });
});
