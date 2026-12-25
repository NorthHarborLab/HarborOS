import { expect, test, type Page } from "@playwright/test";
import { fixtureCatalog, installSession, json, primary } from "./helpers/session";
import { minimizeAndRestore } from "./helpers/windowState";

async function fixture(page: Page) {
  await installSession(page);
  const account = { ...primary };
  const state = {
    status: 200,
    writes: [] as string[],
    reads: 0,
    delay: false,
    release: () => {},
    started: () => {},
  };
  await page.route("**/api/identity/auth/desktop-catalog", (route) => json(route, fixtureCatalog));
  await page.route("**/api/identity/auth/profile", async (route) => {
    if (route.request().method() === "PUT") {
      state.writes.push(route.request().postData() ?? "");
      if (state.delay)
        await new Promise<void>((resolve) => {
          state.release = resolve;
          state.started();
        });
      if (state.status !== 200)
        return json(
          route,
          { code: "profile_conflict", message: "资料已变化，请刷新后重试" },
          state.status,
        );
      account.displayName = (route.request().postDataJSON() as { displayName: string }).displayName;
      return json(route, { success: true });
    }
    state.reads++;
    return json(route, { ...account, email: "tester@example.test", hasAvatar: false });
  });
  await page.route("**/api/identity/auth/me", (route) =>
    json(route, {
      step: "authenticated",
      sessionId: "20000000-0000-0000-0000-000000000001",
      expiresAt: "2099-01-01T00:00:00Z",
      ...account,
      email: "tester@example.test",
      mfaEnabled: false,
      mfaRequired: false,
      mfaEmergencyDisabled: false,
      currentSessionLimit: 2,
      passwordPolicy: { minLength: 12, maxLength: 128 },
    }),
  );
  await page.route("**/api/identity/auth/avatar", (route) => route.fulfill({ status: 404 }));
  return state;
}
async function openProfile(page: Page) {
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.getByRole("button", { name: "我的资料", exact: true }).click();
  const frame = page.frameLocator('iframe[aria-label="个人中心"]');
  await expect(frame.getByTestId("personal-security")).toBeVisible();
  await expect(frame.getByText(primary.username, { exact: true })).toBeVisible();
  return frame;
}

test("personal center validates, resets and persists the current profile", async ({ page }) => {
  const state = await fixture(page);
  const frame = await openProfile(page);
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "编辑个人资料" });
  const input = dialog.getByLabel("显示名称");
  await input.fill("   ");
  await expect(dialog.getByRole("button", { name: "保存", exact: true })).toBeDisabled();
  expect(state.writes).toHaveLength(0);
  await input.fill("重置测试");
  await dialog.getByRole("button", { name: "重置", exact: true }).click();
  await expect(input).toHaveValue(primary.displayName);
  await input.fill("新的显示名称");
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog).not.toBeVisible();
  expect(JSON.parse(state.writes[0]!)).toEqual({ displayName: "新的显示名称" });
  await expect(frame.getByText("新的显示名称", { exact: true }).first()).toBeVisible();
});

test("write conflict keeps the editor draft and minimize does not submit", async ({ page }) => {
  const state = await fixture(page);
  const frame = await openProfile(page);
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "编辑个人资料" });
  const input = dialog.getByLabel("显示名称");
  await input.fill("冲突名称");
  state.status = 409;
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(frame.getByText(/资料已变化/)).toBeVisible();
  await expect(input).toHaveValue("冲突名称");
  const writes = state.writes.length;
  const win = page.locator('.desktop-window[aria-label="个人中心"]');
  await minimizeAndRestore(page, win, "个人中心");
  await expect(dialog).toBeVisible();
  await expect(input).toHaveValue("冲突名称");
  expect(state.writes).toHaveLength(writes);
});

test("saving locks close controls until the current-user write completes", async ({ page }) => {
  const state = await fixture(page);
  const frame = await openProfile(page);
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "编辑个人资料" });
  await dialog.getByLabel("显示名称").fill("延迟保存");
  state.delay = true;
  const started = new Promise<void>((resolve) => {
    state.started = resolve;
  });
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await started;
  await expect(dialog.getByRole("button", { name: "取消", exact: true })).toBeDisabled();
  await expect(dialog.getByRole("button", { name: "关闭", exact: true })).toBeDisabled();
  state.release();
  await expect(dialog).not.toBeVisible();
});
