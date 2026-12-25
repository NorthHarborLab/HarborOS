import { expect, test } from "@playwright/test";
import {
  openPersonalSecurity,
  personalSecurityFixture,
  trustedDeviceId,
} from "./helpers/personalSecurity";
test("personal center edits only the current profile and pages own sessions", async ({ page }) => {
  const state = await personalSecurityFixture(page);
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await expect(frame.getByText("桌面测试员", { exact: true }).first()).toBeVisible();
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const editor = frame.getByRole("dialog", { name: "编辑个人资料", exact: true });
  await editor.getByLabel("显示名称").fill("更新后的测试员");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect.poll(() => state.writes.length).toBe(1);
  expect(state.writes[0]).not.toContain("accountId");
  await frame.getByRole("button", { name: "我的会话", exact: true }).click();
  await expect(
    frame.locator(".vxe-table--main-wrapper").getByText("127.0.0.1", { exact: true }),
  ).toBeVisible();
  await expect(frame.locator(".vxe-pager--total")).toContainText("21");
});

test("uploads and removes the current user's PNG avatar", async ({ page }) => {
  const state = await personalSecurityFixture(page);
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const editor = frame.getByRole("dialog", { name: "编辑个人资料", exact: true });
  const png = Buffer.from(
    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=",
    "base64",
  );
  await editor.getByLabel("更新头像").setInputFiles({
    name: "avatar.png",
    mimeType: "image/png",
    buffer: png,
  });
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect.poll(() => state.avatarBytes?.readUInt32BE(16)).toBe(512);
  expect(state.avatarBytes?.readUInt32BE(20)).toBe(512);
  await expect(frame.getByRole("img", { name: "个人头像" })).toBeVisible();
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const remove = frame.getByRole("dialog", { name: "编辑个人资料", exact: true });
  await remove.getByLabel("移除现有头像").check();
  await remove.getByRole("button", { name: "保存", exact: true }).click();
  await expect.poll(() => state.avatarBytes).toBeUndefined();
  expect(state.securityWrites.map((item) => item.path)).toEqual([
    "/api/identity/auth/avatar",
    "/api/identity/auth/avatar",
  ]);
});

test("password change sends only the current user's credentials and signs out", async ({
  page,
}) => {
  const state = await personalSecurityFixture(page);
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "账号安全", exact: true }).click();
  await frame.getByRole("button", { name: "修改密码", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "修改密码", exact: true });
  await dialog.getByLabel("当前密码").fill("old-password");
  await dialog.getByLabel("新密码", { exact: true }).fill("new-password-123");
  await dialog.getByLabel("确认新密码").fill("new-password-123");
  await dialog.getByRole("button", { name: "更新密码并退出", exact: true }).click();
  await expect(page.getByRole("heading", { name: "登录你的 Linux 桌面" })).toBeVisible();
  expect(state.securityWrites).toContainEqual({
    path: "/api/identity/auth/password/change",
    body: JSON.stringify({ currentPassword: "old-password", newPassword: "new-password-123" }),
  });
});

test("MFA enable performs setup and six-digit confirmation before sign-out", async ({ page }) => {
  const state = await personalSecurityFixture(page);
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "账号安全", exact: true }).click();
  await frame.getByRole("button", { name: "管理 MFA", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "管理多因素认证", exact: true });
  await dialog.getByLabel("当前密码").fill("current-password");
  await dialog.getByRole("button", { name: "继续", exact: true }).click();
  await expect(dialog.getByLabel("身份验证器密钥")).toHaveText("JBSWY3DPEHPK3PXP");
  await dialog.getByLabel("新身份验证器动态码").fill("123456");
  await dialog.getByRole("button", { name: "确认绑定并退出", exact: true }).click();
  await expect(page.getByRole("heading", { name: "登录你的 Linux 桌面" })).toBeVisible();
  expect(state.securityWrites.map((item) => item.path)).toEqual([
    "/api/identity/auth/mfa/setup",
    "/api/identity/auth/mfa/confirm",
  ]);
  expect(state.securityWrites[1]?.body).toBe(JSON.stringify({ code: "123456" }));
});

test("MFA replacement requires the current code before confirming the new authenticator", async ({
  page,
}) => {
  const state = await personalSecurityFixture(page);
  state.account.mfaEnabled = true;
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "账号安全", exact: true }).click();
  await frame.getByRole("button", { name: "管理 MFA", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "管理多因素认证", exact: true });
  await dialog.getByLabel("当前密码").fill("current-password");
  await dialog.getByLabel("当前六位动态码").fill("654321");
  await dialog.getByRole("button", { name: "继续", exact: true }).click();
  await dialog.getByLabel("新身份验证器动态码").fill("123456");
  await dialog.getByRole("button", { name: "确认绑定并退出", exact: true }).click();
  expect(state.securityWrites[0]?.body).toBe(
    JSON.stringify({ currentPassword: "current-password", code: "654321", purpose: "replace" }),
  );
});

test("MFA can be disabled without signing out when policy permits", async ({ page }) => {
  const state = await personalSecurityFixture(page);
  state.account.mfaEnabled = true;
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "账号安全", exact: true }).click();
  await frame.getByRole("button", { name: "管理 MFA", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "管理多因素认证", exact: true });
  await dialog.locator(".action-switch").getByRole("button", { name: "关闭", exact: true }).click();
  await dialog.getByLabel("当前密码").fill("current-password");
  await dialog.getByLabel("当前六位动态码").fill("654321");
  await dialog.getByRole("button", { name: "继续", exact: true }).click();
  await expect(frame.getByRole("status")).toContainText("MFA 已关闭");
  expect(state.securityWrites.at(-1)?.path).toBe("/api/identity/auth/mfa/disable");
});

test("MFA emergency restore verifies credentials and signs out", async ({ page }) => {
  const state = await personalSecurityFixture(page);
  state.account.mfaEnabled = true;
  state.account.mfaEmergencyDisabled = true;
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "账号安全", exact: true }).click();
  await frame.getByRole("button", { name: "管理 MFA", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "管理多因素认证", exact: true });
  await dialog.getByLabel("当前密码").fill("current-password");
  await dialog.getByLabel("当前六位动态码").fill("654321");
  await dialog.getByRole("button", { name: "继续", exact: true }).click();
  await expect(page.getByRole("heading", { name: "登录你的 Linux 桌面" })).toBeVisible();
  expect(state.securityWrites.at(-1)?.path).toBe("/api/identity/auth/mfa/restore");
});

test("revokes a non-current trusted device and refreshes the server page", async ({ page }) => {
  const state = await personalSecurityFixture(page);
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "受信任设备", exact: true }).click();
  await expect(
    frame.locator(".vxe-table--main-wrapper").getByText("测试设备", { exact: true }),
  ).toBeVisible();
  const revoke = frame
    .getByRole("group", { name: "行操作", exact: true })
    .getByRole("button", { name: "撤销信任", exact: true });
  await expect(revoke).toBeVisible();
  await revoke.click();
  await expect.poll(() => state.revoked).toEqual([`/api/identity/auth/devices/${trustedDeviceId}`]);
  await expect(revoke).toBeDisabled();
});
