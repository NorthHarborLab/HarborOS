import { expect, test } from "@playwright/test";

test("independent development preview survives refresh without a desktop host", async ({
  page,
}) => {
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));
  await page.goto("http://127.0.0.1:5687");
  await expect(page.locator("[data-desktop-preview]")).toHaveCount(1);
  await expect(page.locator('[data-testid="configuration-management"]')).toBeVisible();
  await expect(page.getByText("没有系统参数查看权限")).toBeVisible();
  for (let attempt = 0; attempt < 2; attempt++) {
    await page.reload();
    await expect(page.locator("[data-desktop-preview]")).toHaveCount(1);
    await expect(page.locator('[data-testid="configuration-management"]')).toBeVisible();
  }
  expect(errors).toEqual([]);
});
