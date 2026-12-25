import { readFileSync } from "node:fs";
import type { AppManifest } from "@desktop/core";
import { expect, test, type Page } from "@playwright/test";
import { securityFixture, initialSecurity } from "./helpers/security";
import { fixtureCatalog, json } from "./helpers/session";
import { minimizeAndRestore } from "./helpers/windowState";

const manifest = JSON.parse(
  readFileSync(
    new URL("../applications/harbor-info/desktop-package.jsonc", import.meta.url),
    "utf8",
  ),
) as AppManifest;

const modules = [
  "harbor-identity",
  "harbor-secrets",
  "harbor-packages",
  "harbor-audit",
  "harbor-notification",
  "harbor-ai",
  "harbor-storage",
  "harbor-tasks",
  "harbor-host",
  "harbor-dev-agent",
];

async function openHarborInfo(
  page: Page,
  actions: ("read" | "edit")[],
  themeMode: "light" | "dark" = "light",
) {
  const state = await securityFixture(page, actions);
  await page.route("**/api/identity/auth/capabilities", (route) =>
    json(route, {
      webPasswordlessEnabled: false,
      passwordLoginEnabled: true,
      cibaLoginEnabled: true,
      passkeyLoginEnabled: true,
      requirePasswordlessForAdmins: false,
      stepUpApprovalEnabled: true,
      sshCaEnabled: false,
    }),
  );
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      themeMode,
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      timeZoneId: "Asia/Shanghai",
      shortcutAppIds: [],
      version: 1,
    }),
  );
  const app = { ...manifest, entryUrl: "http://127.0.0.1:5721/" };
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, { ...fixtureCatalog, apps: [...fixtureCatalog.apps, app] }),
  );
  const status = { ready: true, reads: 0 };
  await page.route("**/api/system/status", (route) => {
    status.reads++;
    return json(
      route,
      {
        project: "Harbor",
        ready: status.ready,
        services: modules.map((appId) => ({
          appId,
          ready: status.ready || appId !== "harbor-identity",
        })),
      },
      status.ready ? 200 : 503,
    );
  });
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "Harbor Info" }).click();
  const win = page.getByRole("region", { name: "Harbor Info", exact: true, includeHidden: true });
  const frame = page.frameLocator('iframe[aria-label="Harbor Info"]');
  const statusTab = frame.getByRole("tab", { name: "服务状态" });
  const securityTab = frame.getByRole("tab", { name: "安全策略" });
  await expect(statusTab).toHaveAttribute("aria-selected", "true", { timeout: 15_000 });
  await expect(frame.locator("html")).toHaveAttribute("data-theme", themeMode);
  await expect(frame.getByTestId("foundation-ready-counter")).toHaveText("10 / 10");
  expect(state.securityReads).toBe(0);
  return { state, status, frame, win, statusTab, securityTab };
}

test("Harbor Info keeps degraded status across restore and tab changes without security access", async ({
  page,
}) => {
  const { state, status, frame, win, statusTab, securityTab } = await openHarborInfo(page, []);
  const sidebar = frame.getByRole("tablist");
  const panel = frame.getByRole("tabpanel", { name: "服务状态" });
  await expect(sidebar).toHaveAttribute("aria-orientation", "vertical");
  await expect(panel.getByText("全部内嵌基础模块运行正常")).toBeVisible();
  const left = await sidebar.boundingBox();
  const right = await panel.boundingBox();
  expect(left!.x + left!.width).toBeLessThanOrEqual(right!.x);
  status.ready = false;
  await panel.getByRole("button", { name: "刷新" }).click();
  await expect(panel.getByText("部分内嵌基础模块尚未就绪")).toBeVisible();
  await expect(panel.getByTestId("foundation-ready-counter")).toHaveText("9 / 10");
  await expect(panel.getByTestId("module-card-harbor-identity")).toContainText("未就绪");
  await minimizeAndRestore(page, win, "Harbor Info");
  await expect(panel.getByText("部分内嵌基础模块尚未就绪")).toBeVisible();
  await statusTab.press("ArrowDown");
  await expect(securityTab).toBeFocused();
  await expect(securityTab).toHaveAttribute("aria-selected", "true");
  await expect(frame.getByText("没有安全策略查看权限")).toBeVisible();
  expect(state.securityReads).toBe(0);
  await statusTab.click();
  await expect(panel.getByTestId("foundation-ready-counter")).toHaveText("9 / 10");
  expect(status.reads).toBe(2);
});

test("Harbor Info loads the complete read-only policy on demand", async ({ page }) => {
  const { state, frame, securityTab } = await openHarborInfo(page, ["read"], "dark");
  await securityTab.click();
  const panel = frame.getByRole("tabpanel", { name: "安全策略" });
  await expect(panel.locator(".security-card")).toHaveCount(Object.keys(initialSecurity).length);
  for (const label of [
    "密码最小长度",
    "密码最大长度",
    "登录失败统计窗口",
    "账号失败次数上限",
    "登录锁定时长",
    "来源失败次数上限",
    "新会话有效期",
    "新设备信任期",
    "Sudo 提权有效期",
    "Passkey 通行密钥登录",
  ]) {
    await expect(panel.getByText(label, { exact: true })).toBeVisible();
  }
  await expect(panel.getByTestId("edit-security-settings")).toHaveCount(0);
  expect(state.securityReads).toBe(1);
  expect(state.editAccessReads).toBe(0);
});

test("security edit preflights fields, validates, restores the draft, patches changes and honors 403 revocation", async ({
  page,
}) => {
  const { state, frame, win, securityTab } = await openHarborInfo(page, ["read", "edit"]);
  await securityTab.click();
  const edit = frame.getByTestId("edit-security-settings");
  await expect(edit).toBeEnabled();
  state.editableFields = ["passwordMinLength", "passwordMaxLength", "sessionDurationHours"];
  await edit.click();
  const editor = frame.getByRole("dialog", { name: "编辑安全策略", exact: true });
  await expect(editor).toBeVisible();
  expect(state.editAccessReads).toBe(1);
  await expect(editor.getByLabel("登录锁定时长", { exact: true })).toBeDisabled();
  const min = editor.getByLabel("密码最小长度", { exact: true });
  const max = editor.getByLabel("密码最大长度", { exact: true });
  const save = editor.getByRole("button", { name: "保存", exact: true });
  await max.fill("10");
  await save.click();
  await expect(frame.getByRole("alert")).toContainText("密码最小长度不能大于最大长度");
  await expect(editor).toBeVisible();
  expect(state.securityPatches).toEqual([]);
  await max.fill("128");
  await min.fill("14");
  await minimizeAndRestore(page, win, "Harbor Info");
  await expect(securityTab).toHaveAttribute("aria-selected", "true");
  await expect(min).toHaveValue("14");
  await save.click();
  await expect(editor).not.toBeVisible();
  expect(state.securityPatches).toEqual([{ passwordMinLength: 14 }]);
  expect(state.securityReads).toBe(2);
  const minimum = frame
    .locator(".security-card")
    .filter({ hasText: "密码最小长度" })
    .locator("strong");
  await expect(minimum).toHaveText("14");

  await edit.click();
  await editor.getByLabel("新会话有效期", { exact: true }).fill("12");
  state.updateStatus = 403;
  await save.click();
  await expect(frame.getByRole("alert")).toContainText("安全策略编辑权限已收回");
  await expect(editor).not.toBeVisible();
  await expect(edit).toHaveCount(0);
  await expect(minimum).toHaveText("14");
  state.securityStatus = 403;
  await frame.getByTestId("refresh-security-settings").click();
  await expect(frame.getByText("没有安全策略查看权限")).toBeVisible();
  await expect(frame.locator(".security-card")).toHaveCount(0);
});
