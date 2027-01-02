import { createTranslator } from "@mistyberry/desktop-sdk";

export const t = createTranslator({
  appName: {
    "zh-CN": "通知中心",
    "en-US": "Notifications",
  },
  navAriaLabel: {
    "zh-CN": "通知筛选导航",
    "en-US": "Notification filter navigation",
  },
  navAll: {
    "zh-CN": "全部通知",
    "en-US": "All Notifications",
  },
  navUnread: {
    "zh-CN": "未读通知",
    "en-US": "Unread",
  },
  unreadCount: {
    "zh-CN": "{count} 条未读",
    "en-US": "{count} unread",
  },
  toolbarHint: {
    "zh-CN": "集中查看系统消息与业务通知",
    "en-US": "System messages and application notifications",
  },
  newUpdatesRefresh: {
    "zh-CN": "有新通知 · 刷新",
    "en-US": "New updates · Refresh",
  },
  refresh: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  refreshAria: {
    "zh-CN": "刷新通知",
    "en-US": "Refresh notifications",
  },
  footerConnected: {
    "zh-CN": "消息与阅读状态由服务器保存",
    "en-US": "Messages and read status are saved on the server",
  },
  footerConnecting: {
    "zh-CN": "正在连接桌面…",
    "en-US": "Connecting to desktop…",
  },
  footerVersion: {
    "zh-CN": "通知中心 v{version}",
    "en-US": "Notifications v{version}",
  },
  listAria: {
    "zh-CN": "通知列表",
    "en-US": "Notification list",
  },
  loadingNotifications: {
    "zh-CN": "正在加载通知…",
    "en-US": "Loading notifications…",
  },
  emptyListTitle: {
    "zh-CN": "暂无通知",
    "en-US": "No notifications",
  },
  emptyListDesc: {
    "zh-CN": "新的通知将在这里显示",
    "en-US": "New notifications will appear here",
  },
  unreadBadgeAria: {
    "zh-CN": "未读",
    "en-US": "Unread",
  },
  unauthorizedTitle: {
    "zh-CN": "标题未授权展示",
    "en-US": "Title unavailable",
  },
  unauthorizedBody: {
    "zh-CN": "此内容未授权展示",
    "en-US": "Content unavailable",
  },
  prevPage: {
    "zh-CN": "上一页",
    "en-US": "Previous page",
  },
  nextPage: {
    "zh-CN": "下一页",
    "en-US": "Next page",
  },
  pageIndicator: {
    "zh-CN": "第 {page} 页",
    "en-US": "Page {page}",
  },
  detailAria: {
    "zh-CN": "通知详情",
    "en-US": "Notification detail",
  },
  selectPromptTitle: {
    "zh-CN": "选择一条通知",
    "en-US": "Select a notification",
  },
  selectPromptDesc: {
    "zh-CN": "查看详情后，可手动标记为已读",
    "en-US": "View details and mark as read",
  },
  statusUnread: {
    "zh-CN": "未读",
    "en-US": "Unread",
  },
  statusRead: {
    "zh-CN": "已读",
    "en-US": "Read",
  },
  readOnlyPermission: {
    "zh-CN": "只读权限",
    "en-US": "Read-only",
  },
  readAtNote: {
    "zh-CN": "已于 {time} 阅读",
    "en-US": "Read at {time}",
  },
  saving: {
    "zh-CN": "正在保存…",
    "en-US": "Saving…",
  },
  markRead: {
    "zh-CN": "标记已读",
    "en-US": "Mark as Read",
  },
  backToList: {
    "zh-CN": "返回列表",
    "en-US": "Back to list",
  },
  operationFailed: {
    "zh-CN": "操作失败，请重试",
    "en-US": "Operation failed. Please try again.",
  },
  loadFailed: {
    "zh-CN": "加载通知失败",
    "en-US": "Failed to load notifications",
  },
  markReadFailed: {
    "zh-CN": "标记已读失败",
    "en-US": "Failed to mark notification as read",
  },
  permissionRevoked: {
    "zh-CN": "当前通知查看权限已撤销",
    "en-US": "Notification read permission has been revoked",
  },
  completeCurrentAction: {
    "zh-CN": "请先完成或取消当前操作",
    "en-US": "Please complete or cancel the current action first",
  },
  filterSaveFailed: {
    "zh-CN": "筛选偏好未保存：{reason}",
    "en-US": "Filter preference not saved: {reason}",
  },
});
