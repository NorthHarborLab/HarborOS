import { expect, test, type Page } from "@playwright/test";
import { openPersonalSecurity, personalSecurityFixture } from "./helpers/personalSecurity";
import { shellColors } from "./helpers/theme";
import { json } from "./helpers/session";

const bindingPath = "**/api/identity/auth/telegram-binding";
const botUsername = "fixture_bot";
async function bindingFixture(page: Page, themeMode: "light" | "dark" = "light") {
  const { account } = await personalSecurityFixture(page);
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      themeMode,
      accentColor: "#7c3aed",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      timeZoneId: "Asia/Shanghai",
      shortcutAppIds: [],
      version: 1,
    }),
  );
  const state = {
    starts: 0,
    checks: 0,
    deletes: 0,
    configured: true,
    matched: false,
    expired: false,
    lifetime: 600000,
  };
  await page.route(bindingPath + "/start", (route) => {
    expect(route.request().method()).toBe("POST");
    expect(route.request().postData()).toBeNull();
    if (!state.configured)
      return json(
        route,
        {
          code: "telegram-bot-unconfigured",
          message: "管理员尚未配置全局 Telegram 机器人，请联系管理员先完成渠道配置",
        },
        409,
      );
    const bindingCode = "fixture-" + ++state.starts;
    return json(route, {
      botUsername,
      botDisplayName: "Fixture Bot",
      bindingCode,
      startCommand: "/start " + bindingCode,
      deepLinkUrl: `https://t.me/${botUsername}?start=${bindingCode}`,
      expiresAt: new Date(Date.now() + state.lifetime).toISOString(),
    });
  });
  await page.route(bindingPath + "/verify", (route) => {
    expect(route.request().method()).toBe("POST");
    expect(route.request().postData()).toBeNull();
    state.checks++;
    if (state.expired)
      return json(
        route,
        { code: "telegram-binding-expired", message: "绑定口令不存在或已过期，请重新生成绑定口令" },
        409,
      );
    const identity = {
      telegramDisplayName: state.matched ? "Alice" : null,
      telegramUsername: state.matched ? "alice_tg" : null,
      telegramBoundAt: state.matched ? new Date().toISOString() : null,
    };
    if (state.matched) Object.assign(account, { telegramBound: true, ...identity });
    return json(route, { bound: state.matched, ...identity });
  });
  await page.route(bindingPath, (route) => {
    expect(route.request().method()).toBe("DELETE");
    state.deletes++;
    Object.assign(account, {
      telegramBound: false,
      telegramUsername: null,
      telegramDisplayName: null,
      telegramBoundAt: null,
    });
    return json(route, { unbound: true });
  });
  await page.goto("/");
  const frame = await openPersonalSecurity(page);
  const dialog = frame.getByRole("dialog", { name: "绑定 Telegram 机器人" });
  return {
    state,
    frame,
    dialog,
    verify: dialog.getByRole("button", { name: "我已发送，立即验证" }),
  };
}

test("Telegram binding opens the right bot, copies values, verifies, refreshes and confirms removal", async ({
  page,
  context,
}) => {
  await context.route("https://t.me/**", (route) =>
    route.fulfill({ contentType: "text/html", body: "Fixture" }),
  );
  await page.addInitScript(() => {
    Object.defineProperty(navigator, "clipboard", {
      value: {
        writeText: async (value: string) => {
          document.documentElement.dataset.copied = value;
        },
      },
    });
  });
  const { state, frame, dialog, verify } = await bindingFixture(page);
  const bind = frame.getByRole("button", { name: "绑定 Telegram", exact: true });
  await bind.click();
  await expect(dialog.getByText("Fixture Bot (@fixture_bot)")).toBeVisible();
  await expect(dialog.getByRole("button", { name: /最大化|重置/ })).toHaveCount(0);
  const link = dialog.getByRole("link", { name: "打开 Telegram 机器人" });
  await expect(link).toHaveAttribute("rel", "noopener noreferrer");
  const popup = context.waitForEvent("page");
  await link.click();
  const bot = await popup;
  await expect(bot).toHaveURL("https://t.me/fixture_bot?start=fixture-1");
  await bot.close();
  await dialog.getByRole("button", { name: "复制机器人账号" }).click();
  await expect(frame.locator("html")).toHaveAttribute("data-copied", "@fixture_bot");
  await dialog.getByRole("button", { name: "重新生成" }).click();
  await expect(dialog.locator("code")).toHaveText("fixture-2");
  await dialog.getByRole("button", { name: "复制口令" }).click();
  await expect(frame.locator("html")).toHaveAttribute("data-copied", "fixture-2");
  await verify.click();
  await expect(dialog.getByRole("status")).toContainText("向 @fixture_bot 发送口令 fixture-2");
  state.matched = true;
  await verify.click();
  await expect(dialog).toBeHidden();
  await expect(frame.getByText("Telegram 绑定成功")).toBeVisible();
  await frame.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(frame.getByText("Alice (@alice_tg)")).toBeVisible();
  await frame.getByRole("button", { name: "重新绑定" }).click();
  await expect(dialog.locator("code")).toHaveText("fixture-3");
  await dialog.getByRole("button", { name: "取消" }).click();
  await frame.getByRole("button", { name: "解除绑定" }).click();
  await frame
    .getByRole("dialog", { name: "解除 Telegram 绑定" })
    .getByRole("button", { name: "取消" })
    .click();
  expect(state.deletes).toBe(0);
  await frame.getByRole("button", { name: "解除绑定" }).click();
  await frame.getByRole("button", { name: "确认解除" }).click();
  await expect(bind).toBeVisible();
  expect(state.deletes).toBe(1);
  await frame.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(bind).toBeVisible();
});

test("Telegram policy shortcut pauses checks while hidden, polls after four seconds and preserves draft", async ({
  page,
}) => {
  await page.clock.install();
  const { state, frame, dialog } = await bindingFixture(page, "dark");
  await frame.getByRole("button", { name: "通知策略" }).click();
  const toggle = frame.getByRole("checkbox", { name: "普通通知 邮件" });
  await toggle.check();
  await frame.getByRole("button", { name: "立即绑定" }).click();
  await expect(dialog.locator("code")).toBeVisible();
  await expect(frame.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(dialog.locator(".modal-body")).toHaveCSS(
    "background-color",
    (await shellColors(page)).surface,
  );
  await dialog.screenshot({ path: test.info().outputPath("telegram-dark.png") });
  await dialog.evaluate(() => {
    Object.defineProperty(document, "hidden", { value: true, configurable: true });
  });
  await page.clock.fastForward(4000);
  expect(state.checks).toBe(0);
  await dialog.evaluate(() => Reflect.deleteProperty(document, "hidden"));
  state.matched = true;
  await page.clock.fastForward(4000);
  await expect(dialog).toBeHidden({ timeout: 6000 });
  expect(state.checks).toBe(1);
  await expect(frame.getByText("Alice (@alice_tg)")).toBeVisible();
  await expect(toggle).toBeChecked();
  await expect(frame.getByRole("button", { name: "保存", exact: true })).toBeEnabled();
  await expect(frame.getByRole("button", { name: "重新绑定" })).toBeVisible();
  await expect(frame.getByRole("button", { name: "解除绑定" })).toBeVisible();
});

test("Telegram binding retries unconfigured bots and stops on local and server expiry", async ({
  page,
}) => {
  const { state, frame, dialog, verify } = await bindingFixture(page);
  state.configured = false;
  await frame.getByRole("button", { name: "绑定 Telegram", exact: true }).click();
  await expect(dialog.getByRole("alert")).toContainText("管理员尚未配置全局 Telegram 机器人");
  state.configured = true;
  state.lifetime = 500;
  await dialog.getByRole("button", { name: "重试" }).click();
  await expect(dialog.getByRole("alert")).toContainText("已过期");
  await expect(verify).toBeDisabled();
  state.lifetime = 600000;
  state.expired = true;
  await dialog.getByRole("button", { name: "重新生成" }).click();
  await verify.click();
  await expect(dialog.getByRole("alert")).toContainText("已过期");
  await expect(verify).toBeDisabled();
  await expect(dialog.locator("code")).toHaveCount(0);
  await dialog.getByRole("button", { name: "取消" }).click();
  await expect(dialog).toBeHidden();
  expect(state.checks).toBe(1);
});
