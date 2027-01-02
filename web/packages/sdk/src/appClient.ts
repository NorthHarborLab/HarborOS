import { createDesktopClient, type DesktopClientOptions } from "./client";

type FullDesktopClient = ReturnType<typeof createDesktopClient>;

/** 面向第三方独立 .mbpkg 应用公开暴露的通用桌面客户端能力集合（隐藏 30+ 系统私有管理接口）。 */
export type MistyBerryAppClientKeys =
  | "ready"
  | "resources"
  | "appBackend"
  | "storage"
  | "window"
  | "onWindowOpened"
  | "navigation"
  | "theme"
  | "timeZone"
  | "locale"
  | "dialogs"
  | "clipboard"
  | "intents"
  | "fileHandlers"
  | "widgets"
  | "tasks"
  | "commands"
  | "buckets"
  | "message"
  | "tip"
  | "badge"
  | "notifications"
  | "reminders"
  | "attachments"
  | "dataLinks"
  | "permissions"
  | "profile"
  | "on"
  | "destroy";

export type MistyBerryAppClient = Pick<FullDesktopClient, MistyBerryAppClientKeys>;

/**
 * 创建面向第三方应用开发者的精简公开桌面客户端门面。
 * 底层复用完整桌面桥接与共享表格/存储/枚举生命周期绑定，同时在类型和运行时隐藏所有系统私有管理接口。
 */
export function createAppClient(options: DesktopClientOptions = {}): MistyBerryAppClient {
  const full = createDesktopClient(options);
  return {
    ready: full.ready,
    resources: full.resources,
    appBackend: full.appBackend,
    storage: full.storage,
    window: full.window,
    onWindowOpened: full.onWindowOpened,
    navigation: full.navigation,
    theme: full.theme,
    timeZone: full.timeZone,
    locale: full.locale,
    dialogs: full.dialogs,
    clipboard: full.clipboard,
    intents: full.intents,
    fileHandlers: full.fileHandlers,
    widgets: full.widgets,
    tasks: full.tasks,
    commands: full.commands,
    buckets: full.buckets,
    message: full.message,
    tip: full.tip,
    badge: full.badge,
    notifications: full.notifications,
    reminders: full.reminders,
    attachments: full.attachments,
    dataLinks: full.dataLinks,
    permissions: full.permissions,
    profile: full.profile,
    on: full.on,
    destroy: full.destroy,
  };
}
