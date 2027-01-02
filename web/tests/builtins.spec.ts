import { expect, test, type Page } from "@playwright/test";
import { installSession, json, primary } from "./helpers/session";
import { chooseDesktopMessage } from "./helpers/desktopFeedback";

test.use({ timezoneId: "Asia/Shanghai" });

async function prepare(page: Page, dark = false) {
  await installSession(page);
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, { isHighestAdministrator: false, permissions: [], menus: [] }),
  );
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      themeMode: dark ? "dark" : "light",
      accentColor: "#2674df",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: ["desktop-example"],
      version: 1,
    }),
  );
}
async function openTool(page: Page, name: string) {
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: name }).click();
  const win = page.getByRole("region", { name, exact: true });
  await expect(win).toBeVisible();
  await expect(win).not.toHaveAttribute("data-motion");
  return win;
}
async function requestLock(page: Page) {
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".account-actions").getByRole("button", { name: "锁屏", exact: true }).click();
}
const password = "local-test-286";
async function configureLock(page: Page, confirmDirty = false) {
  await requestLock(page);
  if (confirmDirty) await chooseDesktopMessage(page, "仍然锁定", "锁定桌面");
  const setup = page.getByRole("dialog", { name: "设置锁屏密码" });
  await setup.getByLabel("锁屏密码", { exact: true }).fill(password);
  await setup.getByLabel("确认密码", { exact: true }).fill(password);
  await setup.getByRole("button", { name: "保存并锁定", exact: true }).click();
  await expect(page.locator(".lock-screen")).toBeVisible();
}
async function unlock(page: Page, value = password) {
  const lock = page.locator(".lock-screen");
  await lock.getByLabel("锁屏密码", { exact: true }).fill(value);
  await lock.getByRole("button", { name: "解锁", exact: true }).click();
}

test("builtin layout works without business permissions or a reachable package catalog", async ({
  page,
}) => {
  await prepare(page);
  await page.route("**/api/identity/auth/desktop-catalog", (route) => json(route, {}, 503));
  let unavailable = true;
  await page.route("**/desktop-config.json", (route) =>
    unavailable ? json(route, {}, 503) : route.continue(),
  );
  await page.goto("/");
  await expect(page.getByRole("heading", { name: "桌面暂时无法加载" })).toBeVisible();
  await expect(page.locator("main.desktop")).toHaveCount(0);
  unavailable = false;
  await page.getByRole("button", { name: "重新连接", exact: true }).click();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-app")).toHaveCount(4);
  await page.getByRole("button", { name: "基础工具", exact: true }).click();
  await expect(page.locator(".start-app")).toHaveCount(4);
  await page.locator(".start-app").filter({ hasText: "计算器" }).click();
  const calculator = page.locator(".calculator-app");
  await calculator.focus();
  await calculator.press("0");
  await calculator.press(".");
  await calculator.press("1");
  await calculator.press("+");
  await calculator.press("0");
  await calculator.press(".");
  await calculator.press("2");
  await calculator.press("Enter");
  await expect(calculator.locator("output")).toHaveText("0.3");
  await calculator.press("/");
  await calculator.press("0");
  await calculator.press("Enter");
  await expect(calculator.locator("output")).toHaveText("无法除以零");
  await page.screenshot({ path: "test-results/Builtin calculator.png" });
  await page
    .getByRole("region", { name: "计算器", exact: true })
    .getByRole("button", { name: "关闭窗口" })
    .click();
  const calendar = await openTool(page, "日历");
  const title = await calendar.locator("h2").textContent();
  await expect(calendar.locator(".day")).toHaveCount(42);
  await calendar.getByRole("button", { name: "下个月" }).click();
  await expect(calendar.locator("h2")).not.toHaveText(title!);
  await calendar.getByRole("button", { name: "今天", exact: true }).click();
  await expect(calendar.locator("h2")).toHaveText(title!);
  await expect(calendar.locator(".day.today")).toHaveAttribute("aria-pressed", "true");
  await page.screenshot({ path: "test-results/Builtin calendar.png" });
  expect(await page.locator("iframe").count()).toBe(0);
});

test("memo layout saves in browser SQLite, edits, filters and isolates accounts", async ({
  page,
}) => {
  await prepare(page, true);
  await page.goto("/");
  let win = await openTool(page, "备忘列表");
  await win.getByRole("button", { name: "新建备忘" }).click();
  let editor = page.getByRole("dialog", { name: "新建备忘" });
  await expect(editor.getByRole("button", { name: "保存", exact: true })).toBeDisabled();
  await editor.getByPlaceholder("要记录什么？").fill("本机待办");
  await editor.getByPlaceholder("补充详细内容（可选）").fill("仅保存在当前浏览器");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  await expect(win.locator(".memo-card")).toHaveCount(1);
  await page.reload();
  win = await openTool(page, "备忘列表");
  await expect(win.getByText("本机待办", { exact: true })).toBeVisible();
  await win.getByRole("button", { name: "编辑备忘", exact: true }).click();
  editor = page.getByRole("dialog", { name: "编辑备忘" });
  await editor.getByPlaceholder("要记录什么？").fill("修改后的备忘");
  await editor.getByRole("button", { name: "重置", exact: true }).click();
  await expect(editor.getByPlaceholder("要记录什么？")).toHaveValue("本机待办");
  await editor.getByPlaceholder("要记录什么？").fill("修改后的备忘");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  await win.getByRole("button", { name: "标记为已完成", exact: true }).click();
  await expect(win.getByRole("button", { name: "标记为未完成", exact: true })).toBeVisible();
  await win.getByRole("button", { name: "未完成", exact: true }).click();
  await expect(win.locator(".memo-card")).toHaveCount(0);
  await win.getByRole("button", { name: "已完成", exact: true }).click();
  await expect(win.locator(".memo-card")).toHaveCount(1);
  await page.setViewportSize({ width: 1024, height: 768 });
  await expect(win.getByRole("button", { name: "新建备忘" })).toBeInViewport();
  await page.screenshot({ path: "test-results/Builtin dark memos.png" });
  await installSession(page, { ...primary, id: "other-account", username: "other" });
  await page.reload();
  win = await openTool(page, "备忘列表");
  await expect(win.getByText("还没有备忘", { exact: true })).toBeVisible();
  await installSession(page);
  await page.reload();
  win = await openTool(page, "备忘列表");
  await expect(win.getByText("修改后的备忘", { exact: true })).toBeVisible();
  await expect(win.getByRole("button", { name: "标记为未完成", exact: true })).toBeVisible();
  await win.getByRole("button", { name: "删除备忘", exact: true }).click();
  await chooseDesktopMessage(page, "删除", "删除备忘");
  await expect(win.locator(".memo-card")).toHaveCount(0);
  await page.reload();
  win = await openTool(page, "备忘列表");
  await expect(win.getByText("还没有备忘", { exact: true })).toBeVisible();
});

test("lock unmounts desktop and iframes, validates password and survives removing the lock DOM and refresh", async ({
  page,
}) => {
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));
  await prepare(page);
  await page.goto("/");
  await page.getByRole("button", { name: "桌面实验室", exact: true }).dblclick();
  const frame = page.frameLocator('iframe[aria-label="桌面实验室"]');
  await expect(frame.getByRole("heading", { name: /^桌面实验室/ })).toBeVisible();
  await frame.getByRole("button", { name: "标记未保存", exact: true }).click();
  await expect(page.getByLabel("有未保存内容")).toBeVisible();
  await requestLock(page);
  await chooseDesktopMessage(page, "取消", "锁定桌面");
  await expect(page.locator(".lock-screen")).toHaveCount(0);
  await expect(page.getByLabel("有未保存内容")).toBeVisible();
  await page.getByRole("button", { name: "关闭开始菜单", exact: true }).click();
  await configureLock(page, true);
  await expect(page.locator("main.desktop, .desktop-window, iframe")).toHaveCount(0);
  await page.keyboard.press("Escape");
  await expect(page.locator(".lock-screen")).toBeVisible();
  await unlock(page, "wrong-password");
  await expect(page.locator(".lock-screen").getByRole("alert")).toHaveText("密码不正确，请重试。");
  await expect(page.locator("main.desktop, iframe")).toHaveCount(0);
  await page.screenshot({ path: "test-results/Builtin lock screen.png" });
  await unlock(page);
  await expect(frame.getByRole("heading", { name: /^桌面实验室/ })).toBeVisible();
  await requestLock(page);
  await expect(page.locator(".lock-screen")).toBeVisible();
  await page.locator(".lock-screen").evaluate((element) => element.remove());
  await expect(page.locator("main.desktop, .desktop-window, iframe, .lock-screen")).toHaveCount(0);
  await page.reload();
  await expect(page.locator(".lock-screen")).toBeVisible();
  await expect(page.locator("main.desktop, iframe")).toHaveCount(0);
  await unlock(page);
  await expect(frame.getByRole("heading", { name: /^桌面实验室/ })).toBeVisible();
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  await requestLock(page);
  await page.route("**/api/identity/auth/logout", (route) => json(route, {}));
  await page.getByRole("button", { name: "忘记密码？退出重新登录" }).click();
  await expect(page.locator("main.desktop, .lock-screen")).toHaveCount(0);
  expect(
    await page.evaluate(() =>
      Object.keys(sessionStorage).filter((key) => key.startsWith("mistyberry:screen-lock:")),
    ),
  ).toEqual([]);
  expect(errors).toEqual([]);
});

test("taskbar clock layout shows year and opens a live calendar flyout with dismissal and midnight rollover", async ({
  page,
}) => {
  await prepare(page, true);
  await page.clock.setSystemTime(new Date("2026-12-31T23:58:20+08:00"));
  await page.goto("/");
  const clock = page.getByRole("button", { name: "日期和时间", exact: true });
  await expect(clock.locator("time")).toHaveText("23:58");
  await expect(clock.locator("span")).toHaveText("2026/12/31");
  await clock.click();
  const panel = page.getByRole("dialog", { name: "日期和时间", exact: true });
  await expect(panel).toBeVisible();
  await expect(clock).toHaveAttribute("aria-expanded", "true");
  await expect(panel.locator(".clock-panel-time")).toHaveText(/23:58:\d{2}/);
  await expect(panel.locator(".day")).toHaveCount(42);
  await expect(panel.getByRole("region", { name: "站内信" })).toHaveCount(0);
  await page.clock.setSystemTime(new Date("2027-01-01T00:00:01+08:00"));
  await expect(clock.locator("span")).toHaveText("2027/01/01");
  await expect(panel.locator(".clock-panel-time")).toHaveText(/00:00:\d{2}/);
  await expect(panel.locator("h2")).toHaveText("2027年1月");
  await expect(panel.locator(".day.today > span")).toHaveText("1");
  await expect(panel.locator(".day.today small")).toHaveText("元旦");
  await panel.getByRole("button", { name: "上个月" }).click();
  await expect(panel.locator("h2")).toHaveText("2026年12月");
  await panel.getByRole("button", { name: "今天", exact: true }).click();
  await expect(panel.locator(".day.today")).toHaveAttribute("aria-pressed", "true");
  await page.setViewportSize({ width: 1024, height: 640 });
  await expect(panel).not.toHaveAttribute("data-motion");
  await expect(panel.getByRole("button", { name: "开始专注" })).toBeInViewport();
  const panelBox = await panel.boundingBox();
  const clockBox = await clock.boundingBox();
  expect(panelBox!.y).toBeGreaterThanOrEqual(0);
  expect(panelBox!.y + panelBox!.height).toBeLessThan(clockBox!.y);
  await page.screenshot({ path: "test-results/Taskbar calendar dark.png" });
  await panel.press("Escape");
  await expect(panel).toHaveCount(0);
  await expect(clock).toBeFocused();
  await clock.press("Enter");
  await expect(panel).toBeVisible();
  await page.locator(".clock-dismiss").click({ position: { x: 30, y: 100 } });
  await expect(panel).toHaveCount(0);
  await clock.click();
  await expect(panel).toBeVisible();
  await clock.click();
  await expect(panel).toHaveCount(0);
  await clock.click();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(panel).toHaveCount(0);
  await expect(page.locator(".start-menu")).toBeVisible();
});

test("memo reminder layout schedules, catches up, opens details and acknowledges durably", async ({
  page,
}) => {
  await prepare(page);
  await page.setViewportSize({ width: 1487, height: 1058 });
  await page.clock.setSystemTime(new Date("2026-10-13T10:24:00+08:00"));
  await page.goto("/");
  let win = await openTool(page, "备忘列表");
  await win.getByRole("button", { name: "新建备忘" }).click();
  const editor = page.getByRole("dialog", { name: "新建备忘", exact: true });
  await editor.getByPlaceholder("要记录什么？").fill("准备项目周会");
  await editor
    .getByPlaceholder("补充详细内容（可选）")
    .fill(
      "本周项目周会准备：\n1. 汇报核心功能开发进度与阶段计划；\n2. 整理测试环境问题与风险项；\n3. 准备演示材料；\n4. 确认需要协助的事项。",
    );
  await editor.getByLabel("设置日期和时间提醒").check();
  const reminder = editor.getByRole("textbox", { name: "提醒时间", exact: true });
  await reminder.click();
  const picker = editor.locator(".calendar-panel");
  await expect(picker).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(picker).toHaveCount(0);
  await expect(editor).toBeVisible();
  await reminder.click();
  await picker.getByRole("button", { name: "2026-10-14" }).click();
  await picker.getByLabel("时间").fill("09:30");
  await picker.getByRole("button", { name: "确定" }).click();
  await expect(reminder).toHaveValue("2026-10-14T09:30");
  const schedule = editor.locator(".memo-schedule");
  await expect(schedule.locator(".day.selected")).toHaveText("14");
  await schedule.getByRole("button", { name: "选择月份", exact: true }).click();
  await schedule.getByRole("button", { name: "选择年份", exact: true }).click();
  await schedule.getByRole("button", { name: "2027 年", exact: true }).click();
  await schedule.getByRole("button", { name: "2 月", exact: true }).click();
  await schedule.locator(".day:not(.outside)").filter({ hasText: /^18$/ }).click();
  await expect(editor.getByLabel("提醒时间", { exact: true })).toHaveValue("2027-02-18T09:30");
  await editor.getByLabel("提醒时间", { exact: true }).fill("2026-10-14T09:30");
  await expect(editor).not.toHaveAttribute("data-motion");
  for (const width of [1487, 1024, 740, 600]) {
    await page.setViewportSize({ width, height: 1058 });
    expect(
      await editor.locator(".modal-body").evaluate((el) => el.scrollWidth <= el.clientWidth + 1),
    ).toBe(true);
    await expect(editor.getByRole("button", { name: "保存", exact: true })).toBeInViewport();
  }
  await page.setViewportSize({ width: 1487, height: 1058 });
  await page.screenshot({ path: "../../.artifacts/memo-reminders/editor-light.png" });
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  await expect(win.locator(".memo-card")).toHaveCount(1);
  await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
  await expect(page.locator(".memo-reminder")).toHaveCount(0);
  const clock = page.getByRole("button", { name: "日期和时间", exact: true });
  await clock.click();
  const panel = page.getByRole("dialog", { name: "日期和时间", exact: true });
  await panel.locator(".day:not(.outside) > span").filter({ hasText: /^14$/ }).click();
  await expect(panel.locator(".day.selected .reminder-dot")).toHaveCount(1);
  await panel
    .locator(".agenda")
    .getByRole("button", { name: /准备项目周会/ })
    .click();
  const detail = page.getByRole("dialog", { name: "备忘详情", exact: true });
  await expect(detail.getByRole("heading", { name: "准备项目周会" })).toBeVisible();
  await detail.getByRole("button", { name: "关闭", exact: true }).last().click();
  await page.clock.setSystemTime(new Date("2026-10-14T09:31:00+08:00"));
  await page.reload();
  await expect(page.locator(".memo-reminder")).toContainText("准备项目周会");
  await page.screenshot({ path: "../../.artifacts/memo-reminders/reminder-light.png" });
  await page.getByRole("button", { name: "查看备忘：准备项目周会", exact: true }).click();
  await expect(detail).toBeVisible();
  await expect(page.locator(".memo-reminder")).toHaveCount(0);
  await detail.getByRole("button", { name: "关闭", exact: true }).last().click();
  await page.reload();
  await page.locator(".desktop-grid").waitFor();
  await expect(page.locator(".memo-reminder")).toHaveCount(0);
  const calendar = await openTool(page, "日历");
  await expect(calendar.locator(".day.today .reminder-dot")).toHaveCount(1);
  await calendar.getByRole("button", { name: "选择月份", exact: true }).click();
  await calendar.getByRole("button", { name: "选择年份", exact: true }).click();
  await calendar.getByRole("button", { name: "2026 年", exact: true }).click();
  await calendar.getByRole("button", { name: "10 月", exact: true }).click();
  await calendar
    .locator(".agenda")
    .getByRole("button", { name: /准备项目周会/ })
    .click();
  await expect(detail).toBeVisible();
  await detail.getByRole("button", { name: "关闭", exact: true }).last().click();
  await calendar.getByRole("button", { name: "关闭窗口", exact: true }).click();
  win = await openTool(page, "备忘列表");
  await win.getByRole("button", { name: "标记为已完成", exact: true }).click();
  await clock.click();
  await expect(panel.locator(".reminder-dot")).toHaveCount(0);
});

test("memo reminder layout keeps drafts, resets scheduling and hides locked or other-account reminders", async ({
  page,
}) => {
  await prepare(page, true);
  await page.clock.setSystemTime(new Date("2026-10-13T10:24:00+08:00"));
  await page.goto("/");
  let win = await openTool(page, "备忘列表");
  await win.getByRole("button", { name: "新建备忘" }).click();
  const create = page.getByRole("dialog", { name: "新建备忘", exact: true });
  await create.getByPlaceholder("要记录什么？").fill("账号内的提醒");
  await create.getByLabel("设置日期和时间提醒").check();
  await create.getByLabel("提醒时间", { exact: true }).fill("2026-10-13T10:25");
  await create.getByRole("button", { name: "保存", exact: true }).click();
  await expect(create).not.toBeVisible();
  await win.getByRole("button", { name: "编辑备忘", exact: true }).click();
  const editor = page.getByRole("dialog", { name: "编辑备忘", exact: true });
  await editor.getByLabel("提醒时间", { exact: true }).fill("2026-11-18T11:00");
  await editor.getByRole("button", { name: "重置", exact: true }).click();
  await expect(editor.getByLabel("提醒时间", { exact: true })).toHaveValue("2026-10-13T10:25");
  await editor.getByPlaceholder("要记录什么？").fill("未保存草稿");
  await editor
    .locator(".agenda")
    .getByRole("button", { name: /账号内的提醒/ })
    .click();
  const detail = page.getByRole("dialog", { name: "备忘详情", exact: true });
  await expect(detail).toBeVisible();
  await detail.getByRole("button", { name: "关闭", exact: true }).last().click();
  await expect(editor.getByPlaceholder("要记录什么？")).toHaveValue("未保存草稿");
  await expect(detail).not.toBeVisible();
  await page.screenshot({ path: "../../.artifacts/memo-reminders/editor-dark.png" });
  await editor.getByRole("button", { name: "取消（保留草稿）", exact: true }).click();
  await configureLock(page);
  await page.clock.setSystemTime(new Date("2026-10-13T10:26:00+08:00"));
  await expect(page.locator(".memo-reminders")).toHaveCount(0);
  await unlock(page);
  await expect(page.locator(".memo-reminder")).toContainText("账号内的提醒");
  await installSession(page, { ...primary, id: "other-account", username: "other" });
  await page.reload();
  await page.locator(".desktop-grid").waitFor();
  await expect(page.locator(".memo-reminder")).toHaveCount(0);
  await installSession(page);
  await page.reload();
  await expect(page.locator(".memo-reminder")).toContainText("账号内的提醒");
  await page.getByRole("button", { name: "关闭提醒：账号内的提醒", exact: true }).click();
  await expect(page.locator(".memo-reminder")).toHaveCount(0);
  win = await openTool(page, "备忘列表");
  await win.getByRole("button", { name: "编辑备忘", exact: true }).click();
  await editor.getByLabel("提醒时间", { exact: true }).fill("2026-10-13T10:27");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  await page.clock.setSystemTime(new Date("2026-10-13T10:28:00+08:00"));
  await expect(page.locator(".memo-reminder")).toHaveCount(1);
  await win.getByRole("button", { name: "编辑备忘", exact: true }).click();
  await editor.getByLabel("设置日期和时间提醒").uncheck();
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  await expect(page.locator(".memo-reminder")).toHaveCount(0);
  await page.reload();
  await page.locator(".desktop-grid").waitFor();
  await expect(page.locator(".memo-reminder")).toHaveCount(0);
});

test("calendar agenda layout keeps multiple reminders reachable in a short window", async ({
  page,
}) => {
  await prepare(page);
  await page.clock.setSystemTime(new Date("2026-10-13T10:24:00+08:00"));
  await page.goto("/");
  const win = await openTool(page, "备忘列表");
  for (let index = 0; index < 8; index++) {
    await win.getByRole("button", { name: "新建备忘", exact: true }).click();
    const editor = page.getByRole("dialog", { name: "新建备忘", exact: true });
    await editor.getByPlaceholder("要记录什么？").fill(`当天备忘 ${index + 1}`);
    await editor.getByLabel("设置日期和时间提醒").check();
    await editor.getByLabel("提醒时间", { exact: true }).fill(`2026-10-13T11:0${index}`);
    await editor.getByRole("button", { name: "保存", exact: true }).click();
    await expect(editor).not.toBeVisible();
  }
  await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
  await page.setViewportSize({ width: 1024, height: 640 });
  const calendar = await openTool(page, "日历");
  const last = calendar.locator(".agenda button").last();
  await expect(calendar.locator(".agenda button")).toHaveCount(8);
  await last.scrollIntoViewIfNeeded();
  await expect(last).toBeInViewport();
  await last.click();
  await expect(
    page
      .getByRole("dialog", { name: "备忘详情", exact: true })
      .getByRole("heading", { name: "当天备忘 8" }),
  ).toBeVisible();
});
