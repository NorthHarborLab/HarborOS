import { readFileSync } from "node:fs";
import type { AppManifest } from "@desktop/core";
import type { BrowserContext, Page, Route } from "@playwright/test";
import type {
  DesktopStorageItem,
  DesktopStorageMutation,
} from "../../apps/shell/src/features/localData/types";
import { enumDictionaryFixture } from "./enumDictionarySeed";
export const fixtureCatalog = JSON.parse(
  readFileSync(new URL("../../apps/shell/public/desktop-catalog.json", import.meta.url), "utf8"),
) as { apps: AppManifest[] };
const desktopConfig = JSON.parse(
  readFileSync(new URL("../../apps/shell/public/desktop-config.json", import.meta.url), "utf8"),
) as { allowedAppOrigins: string[] } & Record<string, unknown>;
const modulePortOffset = Number.parseInt(process.env.MISTYBERRY_TEST_MODULE_PORT_OFFSET ?? "0", 10);
if (!Number.isSafeInteger(modulePortOffset) || modulePortOffset < 0)
  throw new Error("MISTYBERRY_TEST_MODULE_PORT_OFFSET 必须是非负整数");

export function modulePort(port: number): number {
  return port + modulePortOffset;
}
export interface MockAccount {
  displayName: string;
  id: string;
  username: string;
}

export const primary: MockAccount = {
  displayName: "桌面测试员",
  id: "10000000-0000-0000-0000-000000000001",
  username: "desktop-tester",
};

export async function json(route: Route, body: unknown, status = 200): Promise<void> {
  await route.fulfill({
    status,
    contentType: "application/json",
    body: JSON.stringify(modulePortOffset ? shiftEntryUrls(body) : body),
  });
}

export async function installSession(
  page: Page,
  account: MockAccount = primary,
  storage?: MockDesktopStorage,
): Promise<void> {
  if (storage) {
    const accounts = sessionStorageByAccount.get(page) ?? new Map<string, MockDesktopStorage>();
    accounts.set(account.id, storage);
    sessionStorageByAccount.set(page, accounts);
  }
  await page.addInitScript(() =>
    sessionStorage.setItem("mistyberry-desktop-session", "browser-fixture"),
  );
  await installSessionRoutes(page, account);
}

// Reinstalling session routes for an account switch must preserve that account's server data.
export interface MockDesktopStorage {
  rows: Map<string, DesktopStorageItem>;
  updatedAt: string | null;
}
const sessionStorageByAccount = new WeakMap<
  Page | BrowserContext,
  Map<string, MockDesktopStorage>
>();

export async function installSessionRoutes(
  page: Page | BrowserContext,
  account: MockAccount = primary,
) {
  // 当前微内核从启动状态、账号和已安装应用目录构造桌面会话
  await page.route("**/api/auth/bootstrap-status", (route) => json(route, { initialized: true }));
  await page.route("**/api/desktop/inbox**", (route) => json(route, { items: [], unreadCount: 0 }));
  await page.route(/\/api\/host\/desktop\/(?:audio|wifi)/, (route) =>
    json(route, { available: false }),
  );
  await page.route(/\/api\/system\/(?:status|settings|tpm\/status)$/, (route) => json(route, {}));
  await page.route("**/api/auth/me", (route) =>
    json(route, {
      ...account,
      isAdmin: false,
      allowSudo: false,
      sudoActive: false,
      totpEnabled: false,
      allowedAppIds: fixtureCatalog.apps.map((app) => app.id),
    }),
  );
  await page.route("**/api/auth/profile", (route) =>
    json(route, { ...account, email: "fixture@example.test", hasAvatar: false }),
  );
  await page.route("**/api/desktop/catalog**", (route) => json(route, fixtureCatalog));
  await page.route("**/api/identity/auth/capabilities", (route) =>
    json(route, {
      webPasswordlessEnabled: false,
      passwordLoginEnabled: true,
      cibaLoginEnabled: false,
      passkeyLoginEnabled: false,
      requirePasswordlessForAdmins: false,
      stepUpApprovalEnabled: false,
      sshCaEnabled: false,
    }),
  );
  // 个人中心会在启动后查询提权状态。夹具保持普通用户身份，避免请求落到本地后端。
  await page.route("**/api/identity/auth/sudo/status", (route) =>
    json(route, {
      allowSudo: false,
      isSuperAdmin: false,
      elevated: false,
      elevatedUntil: null,
      remainingSeconds: 0,
      requireMfa: false,
      hostAgentConnected: false,
    }),
  );
  // 开始菜单会读取当前头像, 默认使用未设置头像的状态, 专项夹具可覆盖
  await page.route("**/api/identity/auth/avatar", (route) => route.fulfill({ status: 404 }));
  await page.route("**/desktop-config.json", (route) => {
    const config = structuredClone(desktopConfig);
    const fileManagementUrl = process.env.MISTYBERRY_TEST_FILE_MANAGEMENT_URL;
    if (fileManagementUrl) config.allowedAppOrigins.push(new URL(fileManagementUrl).origin);
    const secretManagementUrl = process.env.MISTYBERRY_SECRET_MANAGEMENT_URL;
    if (secretManagementUrl) config.allowedAppOrigins.push(new URL(secretManagementUrl).origin);
    const notificationOrigin = process.env.MISTYBERRY_TEST_NOTIFICATION_CHANNELS_ORIGIN;
    if (notificationOrigin) config.allowedAppOrigins.push(new URL(notificationOrigin).origin);
    if (modulePortOffset) config.allowedAppOrigins = config.allowedAppOrigins.map(shiftedModuleUrl);
    return json(route, config);
  });
  await page.route("**/api/identity/auth/desktop-catalog", (route) => json(route, fixtureCatalog));
  await page.route("**/api/workbench/enum-dictionaries/*", (route) => {
    const key = decodeURIComponent(new URL(route.request().url()).pathname.split("/").at(-1) ?? "");
    const dictionary = enumDictionaryFixture(key);
    return dictionary
      ? json(route, dictionary)
      : json(route, { code: "dictionary_not_found", message: "枚举字典不存在" }, 404);
  });
  await page.route(/\/api\/(?:identity\/desktop\/versions|desktop\/events\/versions)/, (route) =>
    json(route, { version: 1, cursor: "0", resources: [], versions: [] }),
  );
  await page.route(
    /\/api\/(?:identity\/desktop\/events|(?:desktop|system)\/events\/stream)/,
    (route) =>
      route.fulfill({
        status: 200,
        contentType: "text/event-stream",
        body: `data: ${JSON.stringify({
          version: 1,
          eventId: "desktop-heartbeat",
          cursor: "0",
          type: "heartbeat",
          occurredAt: "2026-10-14T00:00:00Z",
          resources: [],
        })}\n\n`,
      }),
  );
  const accounts = sessionStorageByAccount.get(page) ?? new Map<string, MockDesktopStorage>();
  sessionStorageByAccount.set(page, accounts);
  const storage = accounts.get(account.id) ?? {
    rows: new Map<string, DesktopStorageItem>(),
    updatedAt: null,
  };
  accounts.set(account.id, storage);
  const desktopStorageRows = storage.rows;
  await page.route(/\/api\/desktop\/storage(?:\?|$)/, (route) =>
    json(route, {
      entries: Array.from(desktopStorageRows.values(), (item) => ({
        ...item,
        valueJson: JSON.stringify(item.value),
      })),
    }),
  );
  await page.route("**/api/desktop/storage/mutate", (route) => {
    const { mutations, clearAccount, clearAppIds } = route.request().postDataJSON() as {
      mutations: Array<{ appId: string; key: string; valueJson?: string }>;
      clearAccount?: boolean;
      clearAppIds?: string[];
    };
    if (clearAccount) desktopStorageRows.clear();
    if (clearAppIds?.length) {
      for (const [key, entry] of desktopStorageRows) {
        if (clearAppIds.includes(entry.appId)) desktopStorageRows.delete(key);
      }
    }
    for (const item of mutations) {
      const key = item.appId + "\u0000" + item.key;
      if (!item.valueJson) desktopStorageRows.delete(key);
      else
        desktopStorageRows.set(key, {
          appId: item.appId,
          key: item.key,
          value: JSON.parse(item.valueJson),
          revision: (desktopStorageRows.get(key)?.revision ?? 0) + 1,
          expiresAt: null,
        });
    }
    storage.updatedAt = new Date().toISOString();
    return json(route, { applied: mutations.length, updatedAt: storage.updatedAt });
  });
  await page.route("**/api/identity/auth/desktop-storage/mutate?**", (route) => {
    const body = route.request().postDataJSON() as { operations?: DesktopStorageMutation[] };
    const operations = Array.isArray(body?.operations) ? body.operations : [];
    for (const op of operations) {
      if (op.type === "clearAccount") {
        desktopStorageRows.clear();
      } else if (op.type === "clearApp") {
        for (const [key, item] of desktopStorageRows) {
          if (item.appId === op.appId) desktopStorageRows.delete(key);
        }
      } else if (op.type === "remove") {
        desktopStorageRows.delete(`${op.appId}\u0000${op.key}`);
      } else if (op.type === "set") {
        const mapKey = `${op.appId}\u0000${op.key}`;
        const prev = desktopStorageRows.get(mapKey);
        desktopStorageRows.set(mapKey, {
          appId: op.appId,
          key: op.key,
          value: op.value,
          revision: (prev?.revision ?? 0) + 1,
          expiresAt: op.expiresAt ?? null,
        });
      }
    }
    storage.updatedAt = new Date().toISOString();
    return json(route, { applied: operations.length, updatedAt: storage.updatedAt });
  });
  await page.route("**/api/identity/auth/desktop-storage?**", (route) =>
    json(route, {
      entries: [...desktopStorageRows.values()],
      updatedAt: storage.updatedAt,
    }),
  );
  await page.route("**/api/identity/auth/memo-reminders**", (route) => json(route, { items: [] }));
  await page.route("**/api/identity/auth/me", (route) =>
    json(route, {
      ...account,
      email: `${account.username}@example.test`,
      mfaEnabled: true,
      mfaRequired: false,
      mfaEmergencyDisabled: false,
      currentSessionLimit: 3,
      passwordPolicy: { minLength: 12, maxLength: 128 },
      step: "authenticated",
      sessionId: "20000000-0000-0000-0000-000000000001",
      expiresAt: "2099-01-01T00:00:00Z",
    }),
  );
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource: "notification.inbox", actions: ["read", "mark-read"] }],
    }),
  );
  await page.route("**/api/identity/auth/desktop-preferences", async (route) => {
    if (route.request().method() === "PUT") {
      const body = route.request().postDataJSON() as Record<string, unknown>;
      return json(route, {
        ...body,
        timeZoneId: typeof body.timeZoneId === "string" ? body.timeZoneId : "Asia/Shanghai",
      });
    }
    return json(route, {
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      timeZoneId: "Asia/Shanghai",
      shortcutAppIds: ["desktop-example"],
      version: 1,
    });
  });
  const summary = { cursor: "1", inboxUnreadCount: 0, modules: [] };
  await page.route("**/api/notification/desktop/summary", (route) => json(route, summary));
  await page.route("**/api/notification/desktop/messages?**", (route) =>
    json(route, { items: [], nextCursor: null, summary }),
  );
  await page.route("**/api/notification/desktop/read", (route) =>
    json(route, { updated: 0, summary }),
  );
  await page.route("**/api/notification/desktop/events?**", (route) =>
    route.fulfill({ status: 200, contentType: "text/event-stream", body: "" }),
  );
}

function shiftedModuleUrl(value: string): string {
  // Store icon URLs are relative to the Shell, not independent module origins.
  if (!/^https?:\/\//iu.test(value)) return value;
  const url = new URL(value);
  if (url.hostname === "127.0.0.1" && url.port)
    url.port = String(Number.parseInt(url.port, 10) + modulePortOffset);
  return url.href.replace(/\/$/u, value.endsWith("/") ? "/" : "");
}

function shiftEntryUrls(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(shiftEntryUrls);
  if (!value || typeof value !== "object") return value;
  return Object.fromEntries(
    Object.entries(value).map(([key, item]) => [
      key,
      (key === "entryUrl" || key === "iconUrl") && typeof item === "string"
        ? shiftedModuleUrl(item)
        : shiftEntryUrls(item),
    ]),
  );
}
