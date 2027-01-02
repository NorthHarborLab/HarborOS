import JSONbig from "json-bigint";
import type { AppManifest } from "@desktop/core";
import type {
  DesktopNotificationChannel,
  DesktopNotificationLevelPolicy,
  DesktopNotificationChannelEditableField,
  DesktopNotificationLevelPolicyUpdate,
  DesktopNotificationChannelTestInput,
} from "@desktop/contracts";
import { expect, type Page, type Route } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./session";
const lossless = JSONbig({ strict: true, alwaysParseAsBig: true });
const version = "9007199254740993";
const updatedAt = "2026-12-01T00:00:00Z";
export const accountId = "257324193587204101";
export function vaultRecordReference(path: string): string {
  return `vault:record:${Buffer.from(path, "utf8").toString("base64url")}`;
}

export function notificationManagementApp(): AppManifest {
  return {
    id: "notification-channels",
    packageName: "@mistyberry/notification-channels",
    menuId: "notification.channel",
    name: "通知配置",
    description: "维护全局外部通知发送渠道与按通知级别的目标用户分配策略",
    icon: "Radio",
    version: "1.0.48",
    entryUrl: process.env.MISTYBERRY_TEST_NOTIFICATION_CHANNELS_ORIGIN ?? "http://127.0.0.1:5694/",
    protocolVersion: 1,
    permissions: ["notification.channel/read"],
    optionalPermissions: [
      "notification.channel/edit",
      "notification.channel/test",
      "secret.vault/read",
    ],
    notificationManagement: "channels",
    defaultSize: { width: 1240, height: 760 },
    minSize: { width: 860, height: 540 },
  };
}

export async function openNotificationManagement(page: Page) {
  const name = notificationManagementApp().name;
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: name }).click();
  const win = page.locator(`.desktop-window[aria-label="${name}"]`);
  const frame = page.frameLocator(`iframe[aria-label="${name}"]`);
  await expect(frame.getByTestId("notification-management")).toBeVisible({ timeout: 15_000 });
  await expect(frame.getByTestId("notification-management")).toHaveAttribute(
    "data-kind",
    "channels",
  );
  return { frame, win };
}

function channelBody(row: DesktopNotificationChannel): Record<string, unknown> {
  const { settingsJson, version, ...fields } = row;
  return {
    ...fields,
    ...(settingsJson === undefined ? {} : { settings: lossless.parse(settingsJson) }),
    ...(version === undefined ? {} : { version: lossless.parse(version) }),
  };
}

function increment(value: string): string {
  return (BigInt(value) + 1n).toString();
}

function rawJson(route: Route, body: object, status = 200): Promise<void> {
  return route.fulfill({
    status,
    contentType: "application/json",
    body: lossless.stringify(body),
  });
}

function notificationError(
  route: Route,
  status: number,
  message: string,
  code = status === 409
    ? "notification-conflict"
    : status === 404
      ? "notification-not-found"
      : "permission_denied",
): Promise<void> {
  return json(route, { code, message }, status);
}
export async function notificationManagementFixture(
  page: Page,
  actions = ["read", "edit", "test"],
) {
  await installSession(page);
  const channels: DesktopNotificationChannel[] = ["email", "telegram"].map((id) => ({
    id,
    name: id === "email" ? "邮件 (SMTP)" : "Telegram 机器人",
    adapterCode: id,
    isAvailable: true,
    isEnabled: false,
    hasSecret: false,
    settingsJson: "{}",
    secretReference: null,
    version,
    updatedAt,
  }));
  const policies: DesktopNotificationLevelPolicy[] = (["info", "warning", "critical"] as const).map(
    (level, index) => ({
      level,
      name: ["普通通知", "重要警告", "紧急告警"][index]!,
      targetAccountIds: [],
      isEnabled: true,
      version,
      updatedAt,
    }),
  );
  const state = {
    channels,
    policies,
    actions,
    editableFields: [
      "name",
      "settings",
      "isEnabled",
      "secretReference",
    ] as DesktopNotificationChannelEditableField[],
    writes: [] as { path: string; method: string; text: string }[],
    writeStatus: 200,
    listStatus: 200,
    vaultRead: true,
    testSucceeded: true,
  };
  const app = notificationManagementApp();
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      ...fixtureCatalog,
      apps: [...fixtureCatalog.apps.filter((item) => item.id !== app.id), app],
    }),
  );
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [
        { resource: "notification.channel", actions: state.actions },
        ...(state.vaultRead ? [{ resource: "secret.vault", actions: ["read"] }] : []),
      ],
    }),
  );
  await page.route("**/api/secrets/records", (route) =>
    json(route, ["secrets/mail", "secrets/telegram"]),
  );
  await page.route("**/api/notification/**", (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname,
      method = request.method();
    const [, , , resource, key, action] = path.split("/");
    const channel = channels.find((row) => row.id === key);
    const policy = policies.find((row) => row.level === key);
    if (method === "GET") {
      if (state.listStatus !== 200)
        return notificationError(route, state.listStatus, "通知配置读取失败");
      if (path === "/api/notification/channels") return rawJson(route, channels.map(channelBody));
      if (channel && action === "edit-access")
        return json(route, { id: key, editableFields: state.editableFields });
      if (path === "/api/notification/channels/secret-options")
        return json(
          route,
          channels.flatMap((row) => (row.secretReference ? [row.secretReference] : [])),
        );
      if (path === "/api/notification/level-policies")
        return rawJson(
          route,
          policies.map((row) => ({ ...row, version: lossless.parse(row.version) })),
        );
      if (path === "/api/notification/level-policies/recipient-options")
        return json(route, [
          {
            accountId,
            username: "admin",
            displayName: "测试管理员",
            hasEmail: true,
            hasTelegram: false,
            hasPhoneNumber: true,
          },
          {
            accountId: "257324193587204102",
            username: "support",
            displayName: "客服",
            hasEmail: false,
            hasTelegram: true,
            telegramLabel: "Alice (@alice_tg)",
            hasPhoneNumber: false,
          },
        ]);
      return route.fallback();
    }
    const text = request.postData() ?? "";
    state.writes.push({ method, path, text });
    if (state.writeStatus !== 200)
      return notificationError(route, state.writeStatus, "渠道配置版本已变化");
    if (method === "POST" && action === "test" && channel) {
      const input = JSON.parse(text) as DesktopNotificationChannelTestInput;
      return json(route, {
        code: key,
        adapterCode: key,
        dryRun: input.dryRun,
        succeeded: state.testSucceeded,
        errorCode: null,
        errorMessage: state.testSucceeded ? null : "渠道不可达",
      });
    }
    if (method === "PUT" && channel && resource === "channels") {
      const input = lossless.parse(text) as {
        name: string;
        isEnabled: boolean;
        secretReference: string | null;
        settings: object;
        version: object;
      };
      if (String(input.version) !== channel.version)
        return notificationError(route, 409, "版本冲突");
      Object.assign(channel, {
        name: input.name,
        isEnabled: input.isEnabled,
        settingsJson: lossless.stringify(input.settings),
        secretReference: input.secretReference,
        hasSecret: !!input.secretReference,
        version: increment(channel.version!),
      });
      return rawJson(route, { code: key, updatedAt, version: lossless.parse(channel.version!) });
    }
    if (method === "PUT" && policy && resource === "level-policies") {
      const input = lossless.parse(text) as DesktopNotificationLevelPolicyUpdate;
      if (String(input.version) !== policy.version)
        return notificationError(route, 409, "版本冲突");
      Object.assign(policy, {
        targetAccountIds: input.targetAccountIds,
        isEnabled: input.isEnabled,
        version: increment(policy.version),
      });
      return rawJson(route, { level: key, updatedAt, version: lossless.parse(policy.version) });
    }
    return notificationError(route, 404, "未知通知接口");
  });
  return state;
}
