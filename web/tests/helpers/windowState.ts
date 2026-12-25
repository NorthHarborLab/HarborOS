import { expect, type Page, type Locator } from "@playwright/test";
export async function minimizeAndRestore(
  page: Page,
  win: Locator,
  name: string,
  via: "taskbar" | "start" | "desktop" = "taskbar",
) {
  const size = await win.evaluate((element) => ({
    width: element.clientWidth,
    height: element.clientHeight,
  }));
  if (via === "desktop") await page.getByRole("button", { name: "显示桌面", exact: true }).click();
  else await win.getByRole("button", { name: "最小化", exact: true }).click();
  await expect(win).toBeHidden();
  await expect(win).toHaveAttribute("inert", "");
  expect(
    await win.evaluate((element) => ({ width: element.clientWidth, height: element.clientHeight })),
  ).toEqual(size);
  if (via === "start") {
    await page.getByRole("button", { name: "开始菜单", exact: true }).click();
    await page.locator(".start-app").filter({ hasText: name }).click();
  } else if (via === "desktop")
    await page.getByRole("button", { name: "显示桌面", exact: true }).click();
  else await page.locator(".task-app").filter({ hasText: name }).click();
  await expect(win).toBeVisible();
  await expect(win).not.toHaveAttribute("data-motion");
  await expect(win).not.toHaveAttribute("inert");
}
