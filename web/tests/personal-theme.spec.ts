import { shellColors } from "./helpers/theme";
import { expect, test } from "@playwright/test";
import { openPersonalSecurity, personalSecurityFixture } from "./helpers/personalSecurity";
import { json } from "./helpers/session";

for (const mode of ["dark", "light"] as const) {
  test(`personal center ${mode} theme layout covers tabs, security card and MFA controls`, async ({
    page,
  }) => {
    const state = await personalSecurityFixture(page);
    state.account.mfaEnabled = true;
    await page.route("**/api/identity/auth/desktop-preferences", (route) =>
      json(route, {
        themeMode: mode,
        accentColor: "#7c3aed",
        wallpaperId: "aurora",
        backgroundColor: "#12243b",
        shortcutAppIds: ["personal-center"],
        version: 1,
      }),
    );
    await page.goto("/");
    const frame = await openPersonalSecurity(page);
    await expect(frame.locator("html")).toHaveAttribute("data-theme", mode);
    const { surface, control, accent, muted } = await shellColors(page);
    await expect(frame.locator(".personal-workspace")).toHaveCSS("background-color", surface);
    await frame.getByRole("button", { name: "账号安全", exact: true }).click();
    const contrast = await frame.locator(".profile-content").evaluate((element) => {
      const luminance = (color: string) => {
        const channels = color
          .match(/[\d.]+/g)!
          .slice(0, 3)
          .map(Number)
          .map((channel) => {
            const value = channel / (color.startsWith("color(srgb") ? 1 : 255);
            return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
          });
        return channels[0]! * 0.2126 + channels[1]! * 0.7152 + channels[2]! * 0.0722;
      };
      const ratio = (foreground: string, background: string) => {
        const first = luminance(foreground);
        const second = luminance(background);
        return (Math.max(first, second) + 0.05) / (Math.min(first, second) + 0.05);
      };
      const card = getComputedStyle(element);
      const tabs = document.querySelector(".profile-nav")!;
      const background = getComputedStyle(
        document.querySelector(".profile-sidebar")!,
      ).backgroundColor;
      return {
        body: ratio(card.color, card.backgroundColor),
        heading: ratio(getComputedStyle(element.querySelector("h3")!).color, card.backgroundColor),
        tabs: [...tabs.querySelectorAll("button")].map((button) =>
          ratio(getComputedStyle(button).color, background),
        ),
      };
    });
    expect(contrast.body).toBeGreaterThanOrEqual(4.5);
    expect(contrast.heading).toBeGreaterThanOrEqual(4.5);
    for (const ratio of contrast.tabs) expect(ratio).toBeGreaterThanOrEqual(4.5);
    await frame.getByRole("button", { name: "管理 MFA", exact: true }).click();
    const mfa = frame.getByRole("dialog", {
      name: "管理多因素认证",
      exact: true,
    });
    await expect(mfa.locator(".action-switch button:not(.active)")).toHaveCSS(
      "background-color",
      control,
    );
    await expect(mfa.locator(".action-switch button.active")).toHaveCSS("background-color", accent);
    await mfa.getByRole("button", { name: "取消", exact: true }).click();
    await frame.getByRole("button", { name: "我的会话", exact: true }).click();
    const currentSession = frame.locator(
      '.vxe-table--main-wrapper [data-dictionary="enum.identity-session-state"]',
    );
    await expect(currentSession).toHaveText("当前会话");
    await expect(currentSession).toHaveClass(/desktop-enum-tag--primary/);
    await frame.getByRole("button", { name: "个人资料", exact: true }).click();
    await page.screenshot({
      path: `test-results/personal-${mode}-desktop.png`,
    });
    await page.setViewportSize({ width: 1024, height: 640 });
    const window = page.getByRole("region", { name: "个人中心", exact: true });
    await expect
      .poll(async () => {
        const box = await window.boundingBox();
        return box && box.y + box.height <= 600;
      })
      .toBe(true);
    const bounds = await window.boundingBox();
    const handle = await window.locator(".resize-se").boundingBox();
    if (!bounds || !handle) throw new Error("个人中心窗口无法调整尺寸");
    await page.mouse.move(handle.x + handle.width / 2, handle.y + handle.height / 2);
    await page.mouse.down();
    await page.mouse.move(bounds.x, handle.y + handle.height / 2);
    await page.mouse.up();
    await expect.poll(async () => (await window.boundingBox())?.width).toBe(560);
    await expect(frame.getByTestId("personal-security")).toBeVisible();
    await expect(frame.locator(".profile-content")).toHaveCSS("background-color", surface);
    const fits = await frame.locator(".personal-center").evaluate((element) => ({
      width: document.documentElement.scrollWidth <= innerWidth,
      height: document.documentElement.scrollHeight <= innerHeight,
      contentScrolls:
        element.querySelector(".profile-content")!.scrollHeight >=
        element.querySelector(".profile-content")!.clientHeight,
    }));
    expect(fits).toEqual({ width: true, height: true, contentScrolls: true });
    await page.screenshot({ path: `test-results/personal-${mode}-narrow.png` });
    await frame.getByRole("button", { name: "通知策略", exact: true }).click();
    const policy = frame.getByRole("region", { name: "通知策略" });
    await expect(policy.getByRole("checkbox")).toHaveCount(9);
    await expect(policy.locator(".contacts > div").first()).toHaveCSS("background-color", muted);
    await expect(policy.getByText(/Android 短信通道待接入/)).toBeVisible();
    expect(
      await policy.locator(".matrix").evaluate((node) => node.scrollWidth <= node.clientWidth),
    ).toBe(true);
    await page.screenshot({ path: `test-results/personal-${mode}-policy.png` });
  });
}
