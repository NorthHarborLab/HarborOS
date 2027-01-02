import type { createDesktopClient, DesktopNotification, DesktopDevTask } from "@mistyberry/desktop-sdk";

export type TaskInboxApi = Pick<
  ReturnType<typeof createDesktopClient>["notifications"],
  "list" | "markRead"
>;
type TaskApi = Pick<ReturnType<typeof createDesktopClient>["devWorkbench"], "taskCenter">;

function available(message: DesktopNotification) {
  return (
    message.appId === "dev-workbench" &&
    message.type === "module" &&
    message.showInInbox &&
    (message.expiresAt === null || Date.parse(message.expiresAt) > Date.now())
  );
}

export async function findTaskNotification(api: TaskInboxApi, id: string, current: () => boolean) {
  if (!/^[1-9]\d{0,18}$/.test(id)) throw new Error("通知标识无效");
  const seen = new Set<string>();
  let cursor: string | undefined;
  // 桌面只交付消息 ID, 原会话引用须通过当前应用收件箱获得
  while (current() && seen.size < 20) {
    const page = await api.list(cursor, 50, false);
    if (!current()) return;
    const item = page.items.find((row) => row.id === id && available(row));
    if (item) return item;
    if (!page.nextCursor || seen.has(page.nextCursor)) break;
    cursor = page.nextCursor;
    seen.add(cursor);
  }
  if (current()) throw new Error("未找到可用通知，请在任务中心查看消息或刷新权限");
}

export async function openTaskNotification(
  api: TaskApi,
  inbox: TaskInboxApi,
  item: DesktopNotification,
  custom: boolean,
  select: (task: DesktopDevTask) => Promise<void>,
  current: () => boolean,
  canMark: () => boolean,
) {
  const noticeEventId = item.reference?.entityId;
  if (!available(item) || !noticeEventId || !/^[1-9]\d{0,18}$/.test(noticeEventId))
    throw new Error("通知已失效，无法定位会话");
  if (!current()) return;
  const page = await api.taskCenter({
    scope: "notice",
    noticeEventId,
    custom,
    goals: false,
    page: 1,
    pageSize: 1,
  });
  if (!current()) return;
  const target = page.items[0];
  if (page.total !== 1 || target?.noticeSequence === undefined || !available(item))
    throw new Error("原会话已归档、通知已过期或当前无权查看");
  await select(target);
  if (current() && canMark() && !item.readAt) {
    try {
      await inbox.markRead([item.id]);
    } catch {
      throw new Error("已打开会话，标记已读失败，请在任务通知中重试");
    }
  }
}
