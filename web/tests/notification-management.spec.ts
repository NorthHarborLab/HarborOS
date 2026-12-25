import { expectChannelLayout } from "./helpers/channelLayout";
import { expect, test } from "@playwright/test";
import {
  accountId,
  notificationManagementFixture,
  openNotificationManagement,
  vaultRecordReference,
} from "./helpers/notificationManagement";
import { json } from "./helpers/session";
import { shellColors } from "./helpers/theme";
for (const mode of ["light", "dark"] as const) {
  test(`notification configuration ${mode} layout shows projected read-only rows and built-in inbox`, async ({
    page,
  }) => {
    const state = await notificationManagementFixture(page, ["read"]);
    for (const row of state.channels) delete row.adapterCode;
    await page.route("**/api/identity/auth/desktop-preferences", (route) =>
      json(route, {
        themeMode: mode,
        accentColor: "#7c3aed",
        wallpaperId: "aurora",
        backgroundColor: "#12243b",
        timeZoneId: "Asia/Shanghai",
        shortcutAppIds: [],
        version: 1,
      }),
    );
    await page.goto("/");
    const { frame } = await openNotificationManagement(page);
    await expect(frame.locator("html")).toHaveAttribute("data-theme", mode);
    await expect(frame.getByTestId("notification-management")).toHaveCSS(
      "background-color",
      (await shellColors(page)).surface,
    );
    await expect(frame.getByText(/桌面站内信/)).toBeVisible();
    await expect(frame.getByText("邮件 (SMTP)").first()).toBeVisible();
    await expect(frame.getByText("适配器")).toHaveCount(0);
    await expect(frame.locator(".table-row-action")).toHaveCount(0);
    await frame.getByRole("tab", { name: "级别投递策略" }).click();
    await expect(frame.getByText("紧急告警").first()).toBeVisible();
    await expect(frame.locator(".table-row-action")).toHaveCount(0);
  });
}
test("SMTP layout, access, reset, write payload and refreshed data", async ({ page }) => {
  const state = await notificationManagementFixture(page);
  await page.goto("/");
  const { frame } = await openNotificationManagement(page);
  const configure = frame.getByTestId("configure-email").first();
  await configure.click();
  const dialog = frame.getByRole("dialog", { name: /配置邮件/ });
  await expectChannelLayout(dialog, [
    "渠道名称",
    "渠道状态",
    "SMTP 主机",
    "端口",
    "发件地址",
    "发件名称",
    "SMTP 用户名",
    "传输加密",
    "密钥库引用",
  ]);
  await expect(dialog.locator("select + small.field-hint")).toContainText("SMTP");
  await dialog.getByLabel("SMTP 主机").fill("smtp.test");
  await dialog.getByRole("button", { name: "重置" }).click();
  await expect(dialog.getByLabel("SMTP 主机")).toHaveValue("");
  await dialog.getByLabel("SMTP 主机").fill("smtp.example.org");
  await dialog.getByLabel("发件地址").fill("ops@example.org");
  await dialog.getByLabel("SMTP 用户名").fill("ops");
  await dialog.getByLabel("密钥库引用").selectOption(vaultRecordReference("secrets/mail"));
  await dialog.getByLabel("启用该发送渠道").check();
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect(dialog).toBeHidden();
  expect(state.writes[0]).toMatchObject({
    path: "/api/notification/channels/email",
    method: "PUT",
  });
  expect(state.writes[0]?.text).toContain('"version":9007199254740993');
  expect(JSON.parse(state.writes[0]!.text)).toMatchObject({
    isEnabled: true,
    settings: {
      host: "smtp.example.org",
      fromAddress: "ops@example.org",
      enableSsl: true,
      port: 587,
      username: "ops",
    },
    secretReference: vaultRecordReference("secrets/mail"),
  });
  await expect(frame.getByText("已绑定", { exact: true }).first()).toBeVisible();
  await configure.click();
  await expect(dialog.getByLabel("SMTP 主机")).toHaveValue("smtp.example.org");
  state.writeStatus = 409;
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect(dialog.getByRole("alert")).toContainText("刷新");
  await dialog.getByRole("button", { name: "取消" }).click();
  state.editableFields = ["name"];
  await configure.click();
  await expect(frame.getByText(/没有查看或编辑完整渠道配置/)).toBeVisible();
  await expect(dialog).toBeHidden();
});
test("policy layout filters active recipients and retains string IDs across reload", async ({
  page,
}) => {
  const state = await notificationManagementFixture(page);
  await page.goto("/");
  const { frame } = await openNotificationManagement(page);
  await frame.getByRole("tab", { name: "级别投递策略" }).click();
  const assign = frame.getByTestId("assign-warning").first();
  await assign.click();
  const dialog = frame.getByRole("dialog", { name: /分配目标/ });
  await expectChannelLayout(dialog, ["策略状态", "搜索活跃用户"]);
  await expect(dialog.getByText("Telegram · Alice (@alice_tg)")).toBeVisible();
  await expect(dialog.getByText("Telegram 未绑定")).toBeVisible();
  const search = dialog.getByLabel("搜索活跃用户");
  await search.fill("ADMIN");
  await expect(dialog.getByText("邮箱就绪")).toBeVisible();
  await expect(dialog.getByText(/客服/)).toHaveCount(0);
  const checkbox = dialog.getByRole("checkbox", { name: /测试管理员/ });
  await checkbox.check();
  await dialog.getByRole("button", { name: "重置" }).click();
  await expect(search).toHaveValue("");
  await expect(checkbox).not.toBeChecked();
  await checkbox.check();
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect(dialog).toBeHidden();
  expect(state.writes[0]).toEqual({
    method: "PUT",
    path: "/api/notification/level-policies/warning",
    text: `{"isEnabled":true,"targetAccountIds":["${accountId}"],"version":9007199254740993}`,
  });
  await expect(frame.getByText("1 人 · 测试管理员").first()).toBeVisible();
  await assign.click();
  await expect(checkbox).toBeChecked();
});

test("Telegram layout keeps the bound secret without vault access and submits only timeout", async ({
  page,
}) => {
  const state = await notificationManagementFixture(page, ["read", "edit"]);
  state.vaultRead = false;
  const reference = vaultRecordReference("secrets/telegram");
  Object.assign(
    state.channels.find((row) => row.id === "telegram")!,
    { secretReference: reference, hasSecret: true },
  );
  const reads: string[] = [];
  page.on("request", (request) => {
    const path = new URL(request.url()).pathname;
    if (path === "/api/secrets/records" || path.endsWith("/secret-options")) reads.push(path);
  });
  await page.goto("/");
  const { frame } = await openNotificationManagement(page);
  await frame.getByTestId("configure-telegram").first().click();
  const dialog = frame.getByRole("dialog", { name: /配置 Telegram/ });
  await expectChannelLayout(dialog, ["渠道名称", "渠道状态", "请求超时（秒）", "密钥库引用"]);
  await expect(dialog.getByLabel("密钥库引用")).toHaveValue(reference);
  expect(reads).toEqual(["/api/notification/channels/secret-options"]);
  await expect(dialog.getByLabel("SMTP 主机")).toHaveCount(0);
  await dialog.getByLabel("请求超时（秒）").fill("20");
  await dialog.getByLabel("启用该发送渠道").check();
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect(dialog).toBeHidden();
  expect(JSON.parse(state.writes[0]!.text)).toEqual({
    name: "Telegram 机器人",
    isEnabled: true,
    secretReference: reference,
    settings: { timeoutSeconds: 20 },
    version: expect.any(Number),
  });
  expect(state.writes[0]?.text).toContain('"version":9007199254740993');
});

test("SMTP stays in two columns when maximized and stacks at 720px", async ({ page }, testInfo) => {
  await notificationManagementFixture(page);
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      themeMode: "dark",
      accentColor: "#7c3aed",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      timeZoneId: "Asia/Shanghai",
      shortcutAppIds: [],
      version: 1,
    }),
  );
  await page.goto("/");
  const { frame } = await openNotificationManagement(page);
  await expect(frame.locator("html")).toHaveAttribute("data-theme", "dark");
  await frame.getByTestId("configure-email").first().click();
  const dialog = frame.getByRole("dialog", { name: /配置邮件/ });
  await dialog.getByLabel("渠道名称").fill("一个很长的渠道名称用来确认内容不会改变控件跨列或行高");
  await dialog.getByRole("button", { name: "最大化" }).click();
  const grid = dialog.locator(".channel-form-grid");
  const columns = () =>
    grid.evaluate((element) => getComputedStyle(element).gridTemplateColumns.split(" ").length);
  await expect.poll(() => grid.evaluate((element) => element.clientWidth)).toBeGreaterThan(1100);
  await expect.poll(columns).toBe(2);
  await expect(dialog.locator(".toggle-box").first()).toHaveCSS(
    "background-color",
    (await shellColors(page)).muted,
  );
  await dialog.screenshot({ path: testInfo.outputPath("smtp-dark.png") });
  // The desktop has a larger minimum window. Set iframe viewport widths to exercise both sides of the breakpoint.
  const viewport = frame.owner();
  await viewport.evaluate((iframe) => {
    iframe.style.width = "720px";
  });
  await expect.poll(columns).toBe(1);
  await expect
    .poll(() => grid.evaluate((element) => element.scrollWidth <= element.clientWidth))
    .toBe(true);
  await viewport.evaluate((iframe) => {
    iframe.style.width = "721px";
  });
  await expect.poll(columns).toBe(2);
});
