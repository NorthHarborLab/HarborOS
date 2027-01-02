import type { DesktopNotification, DesktopDevTask } from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import { findTaskNotification, openTaskNotification } from "./taskNotifications";
const message: DesktopNotification = {
  id: "123",
  appId: "dev-workbench",
  type: "module",
  title: null,
  body: null,
  reference: { entityId: "234" },
  createdAt: "2026-12-20T00:00:00Z",
  showToast: false,
  showInInbox: true,
  countsTowardBadge: true,
  readAt: null,
  expiresAt: null,
};
const task: DesktopDevTask = {
  sessionId: "345",
  workspaceId: "456",
  projectId: "567",
  engine: "codex",
  status: "completed",
  queued: 0,
  paused: false,
  goal: null,
  noticeSequence: 14,
  projectName: "",
  workspaceName: "",
  title: "",
};
function setup() {
  const summary = { cursor: "1", inboxUnreadCount: 1, modules: [] };
  const api = { taskCenter: vi.fn(async () => ({ items: [task], total: 1 })) };
  const inbox = {
    list: vi.fn(async () => ({ items: [message], nextCursor: null as string | null, summary })),
    markRead: vi.fn(async () => summary),
  };
  const select = vi.fn(async () => {});
  const visit = (item = message) =>
    openTaskNotification(
      api,
      inbox,
      item,
      false,
      select,
      () => true,
      () => true,
    );
  return { api, inbox, summary, select, visit };
}
describe("任务通知", () => {
  it("未发言会话的到期提醒允许定位到会话起点", async () => {
    const { api, visit, select } = setup();
    const first = { ...task, noticeSequence: 0 };
    api.taskCenter.mockResolvedValueOnce({ items: [first], total: 1 });
    await visit();
    expect(select).toHaveBeenCalledWith(first);
  });
  it("只读用户可以定位且不会尝试写入已读", async () => {
    const { api, inbox, select } = setup();
    await openTaskNotification(
      api,
      inbox,
      message,
      false,
      select,
      () => true,
      () => false,
    );
    expect(select).toHaveBeenCalledWith(task);
    expect(inbox.markRead).not.toHaveBeenCalled();
  });
  it("只使用同应用消息的引用定位，打开成功才已读", async () => {
    const { api, inbox, summary, select, visit } = setup();
    inbox.list.mockResolvedValueOnce({
      items: [{ ...message, appId: "other" }],
      nextCursor: "opaque",
      summary,
    });
    expect(await findTaskNotification(inbox, message.id, () => true)).toEqual(message);
    expect(inbox.list).toHaveBeenLastCalledWith("opaque", 50, false);
    await visit();
    expect(api.taskCenter).toHaveBeenCalledWith({
      scope: "notice",
      noticeEventId: "234",
      page: 1,
      pageSize: 1,
      custom: false,
      goals: false,
    });
    expect(select).toHaveBeenCalledWith(task);
    expect(inbox.markRead).toHaveBeenCalledWith(["123"]);
    await visit({ ...message, readAt: message.createdAt });
    expect(inbox.markRead).toHaveBeenCalledTimes(1);
  });
  it("循环游标和窗口失效不会继续读取", async () => {
    const { inbox, summary } = setup();
    inbox.list.mockResolvedValue({ items: [], nextCursor: "same", summary });
    await expect(findTaskNotification(inbox, "123", () => true)).rejects.toThrow();
    expect(inbox.list).toHaveBeenCalledTimes(2);
    await findTaskNotification(inbox, "123", () => false);
    expect(inbox.list).toHaveBeenCalledTimes(2);
  });
  it("拒绝过期、无引用、无权限与会话切换冲突，不吞掉未读", async () => {
    const { api, inbox, select, visit } = setup();
    await expect(visit({ ...message, expiresAt: "2001-01-01" })).rejects.toThrow();
    await expect(visit({ ...message, reference: null })).rejects.toThrow();
    expect(api.taskCenter).not.toHaveBeenCalled();
    api.taskCenter.mockResolvedValueOnce({ items: [], total: 0 });
    await expect(visit()).rejects.toThrow();
    expect(select).not.toHaveBeenCalled();
    select.mockRejectedValueOnce(new Error("未保存"));
    await expect(visit()).rejects.toThrow("未保存");
    expect(inbox.markRead).not.toHaveBeenCalled();
  });
});
