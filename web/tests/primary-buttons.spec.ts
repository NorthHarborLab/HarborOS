import { resolveAccentColor } from "../packages/ui/src/theme";
import { expect, test, type Locator, type Page } from "@playwright/test";
import { permissionFixture, openPermissions } from "./helpers/permissionManagement";
import { json } from "./helpers/session";

const gray = (value: number) => "#" + value.toString(16).repeat(3);
const accents = [
  "#0067c0",
  "#2674df",
  "#7c3aed",
  "#0f766e",
  "#be185d",
  "#c2410c",
  "#475569",
  "#ffeeaa",
  "#ffffff",
  "#000000",
  gray(119),
];

async function colors(button: Locator) {
  return button.evaluate((element) => {
    const style = getComputedStyle(element);
    const canvas = document.createElement("canvas");
    canvas.width = canvas.height = 1;
    const context = canvas.getContext("2d")!;
    function luminance(color: string) {
      context.clearRect(0, 0, 1, 1);
      context.fillStyle = color;
      context.fillRect(0, 0, 1, 1);
      const rgb = [...context.getImageData(0, 0, 1, 1).data].slice(0, 3).map((v) => {
        const value = v / 255;
        return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
      });
      return rgb[0]! * 0.2126 + rgb[1]! * 0.7152 + rgb[2]! * 0.0722;
    }
    const foreground = luminance(style.color),
      background = luminance(style.backgroundColor);
    return {
      color: style.color,
      background: style.backgroundColor,
      ratio: (Math.max(foreground, background) + 0.05) / (Math.min(foreground, background) + 0.05),
    };
  });
}

async function checkStates(page: Page, button: Locator) {
  await page.mouse.move(0, 0);
  await button.evaluate((e) => (e as HTMLButtonElement).blur());
  const normal = await colors(button);
  expect(normal.ratio, JSON.stringify(normal)).toBeGreaterThanOrEqual(4.5);
  await button.hover();
  const hover = await colors(button);
  expect(hover.ratio, JSON.stringify(hover)).toBeGreaterThanOrEqual(4.5);
  expect(hover.color).toBe(normal.color);
  await page.mouse.down();
  const active = await colors(button);
  expect(active.ratio, JSON.stringify(active)).toBeGreaterThanOrEqual(4.5);
  await page.mouse.move(0, 0);
  await page.mouse.up();
  await button.focus();
  const focus = await colors(button);
  expect(focus.ratio, JSON.stringify(focus)).toBeGreaterThanOrEqual(4.5);
  await button.evaluate((e) => {
    (e as HTMLButtonElement).blur();
    (e as HTMLButtonElement).disabled = true;
  });
  await button.hover({ force: true });
  const disabled = await colors(button);
  expect(disabled.background).toBe(normal.background);
  await button.evaluate((e) => {
    (e as HTMLButtonElement).disabled = false;
  });
}

for (const mode of ["light", "dark"] as const) {
  for (const accentColor of accents) {
    test(`primary button layout contrast: ${mode} ${accentColor}`, async ({ page }) => {
      await permissionFixture(page);
      await page.route("**/api/identity/auth/desktop-preferences", (route) =>
        json(route, {
          themeMode: mode,
          accentColor,
          wallpaperId: "aurora",
          backgroundColor: "#12243b",
          shortcutAppIds: [],
          version: 1,
        }),
      );
      await page.goto("/");
      const { frame } = await openPermissions(page);
      await expect(frame.locator("html")).toHaveAttribute("data-theme", mode);
      await expect(frame.locator("html")).toHaveCSS(
        "--accent",
        accentColor === gray(119) ? gray(118) : resolveAccentColor(accentColor, mode),
      );
      await checkStates(page, frame.getByTestId("create-role"));
      await frame.getByRole("button", { name: "筛选角色", exact: true }).click();
      const filter = frame.getByRole("dialog", { name: "筛选角色", exact: true });
      await checkStates(page, filter.getByRole("button", { name: "查询", exact: true }));
      await filter.getByRole("button", { name: "取消", exact: true }).click();
      await frame.getByTestId("create-role").click();
      const dialog = frame.getByRole("dialog", { name: "新建角色", exact: true });
      await dialog.getByLabel("角色代码", { exact: true }).fill("contrast");
      await dialog.getByLabel("角色名称", { exact: true }).fill("对比度测试");
      await checkStates(page, dialog.getByRole("button", { name: "保存", exact: true }));
      await dialog.getByRole("button", { name: "取消", exact: true }).click();
    });
  }
}
