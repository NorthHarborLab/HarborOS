import { expect, test, type Page } from "@playwright/test";
import { openPersonalSecurity, personalSecurityFixture } from "./helpers/personalSecurity";
import { json } from "./helpers/session";

async function picture(page: Page) {
  const data = await page.evaluate(() => {
    const canvas = document.createElement("canvas");
    canvas.width = 800;
    canvas.height = 400;
    const context = canvas.getContext("2d")!;
    context.fillStyle = "#125b8c";
    context.fillRect(0, 0, 400, 400);
    context.fillStyle = "#f5b64c";
    context.fillRect(400, 0, 400, 400);
    context.fillStyle = "#a8d8bf";
    context.fillRect(300, 100, 200, 200);
    return canvas.toDataURL("image/png").split(",")[1]!;
  });
  return Buffer.from(data, "base64");
}

test("avatar cropping pans, zooms, rotates and saves a square PNG shown in start menu", async ({
  page,
}) => {
  const state = await personalSecurityFixture(page);
  await page.goto("/");
  const png = await picture(page);
  state.avatarBytes = png;
  state.account.hasAvatar = true;
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.getByRole("img", { name: "我的头像", exact: true })).toBeVisible();
  await page.getByRole("button", { name: "关闭开始菜单", exact: true }).click();
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "编辑个人资料", exact: true });
  await dialog.getByRole("button", { name: "调整当前头像", exact: true }).click();
  const stage = dialog.locator(".crop-stage");
  await expect(dialog.getByRole("button", { name: "保存", exact: true })).toBeEnabled();
  const original = await stage.evaluate((canvas: HTMLCanvasElement) => canvas.toDataURL());
  await dialog.getByRole("slider", { name: "头像缩放" }).fill("2");
  const bounds = (await stage.boundingBox())!;
  await page.mouse.move(bounds.x + bounds.width / 2, bounds.y + bounds.height / 2);
  await page.mouse.down();
  await page.mouse.move(bounds.x + bounds.width / 2 + 70, bounds.y + bounds.height / 2 + 30, {
    steps: 6,
  });
  await page.mouse.up();
  const moved = await stage.evaluate((canvas: HTMLCanvasElement) => canvas.toDataURL());
  expect(moved).not.toBe(original);
  await dialog.getByRole("button", { name: "向右旋转头像" }).click();
  await expect
    .poll(() => stage.evaluate((canvas: HTMLCanvasElement) => canvas.toDataURL()))
    .not.toBe(moved);
  await dialog.getByRole("button", { name: "复位图片", exact: true }).click();
  await expect
    .poll(() => stage.evaluate((canvas: HTMLCanvasElement) => canvas.toDataURL()))
    .toBe(original);
  await stage.focus();
  await page.keyboard.press("ArrowRight");
  await expect
    .poll(() => stage.evaluate((canvas: HTMLCanvasElement) => canvas.toDataURL()))
    .not.toBe(original);
  await page.screenshot({
    path: "../../.artifacts/avatar-editing/desktop-crop.png",
    fullPage: true,
  });
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog).not.toBeVisible();
  expect(state.avatarBytes?.readUInt32BE(16)).toBe(512);
  expect(state.avatarBytes?.readUInt32BE(20)).toBe(512);
  expect(state.avatarBytes?.equals(png)).toBe(false);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  const avatar = page.getByRole("img", { name: "我的头像", exact: true });
  await expect(avatar).toBeVisible();
  await expect
    .poll(() => avatar.evaluate((image: HTMLImageElement) => image.naturalWidth))
    .toBe(512);
  await page.reload();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect
    .poll(() =>
      page
        .getByRole("img", { name: "我的头像", exact: true })
        .evaluate((image: HTMLImageElement) => image.naturalWidth),
    )
    .toBe(512);
});

test("avatar selection validates files, resets and cancels without an upload", async ({ page }) => {
  const state = await personalSecurityFixture(page);
  await page.goto("/");
  const png = await picture(page);
  const frame = await openPersonalSecurity(page);
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "编辑个人资料", exact: true });
  const input = dialog.getByLabel("更新头像");
  await input.setInputFiles({
    name: "bad.png",
    mimeType: "image/png",
    buffer: Buffer.from("not an image"),
  });
  await expect(dialog.getByText(/无法读取图片/)).toBeVisible();
  await expect(dialog.getByRole("button", { name: "保存", exact: true })).toBeDisabled();
  await input.setInputFiles({ name: "avatar.png", mimeType: "image/png", buffer: png });
  await expect(dialog.getByRole("button", { name: "保存", exact: true })).toBeEnabled();
  await dialog.getByRole("button", { name: "重置", exact: true }).click();
  await expect(dialog.locator(".crop-stage")).toHaveCount(0);
  await input.setInputFiles({ name: "avatar.png", mimeType: "image/png", buffer: png });
  await expect(dialog.locator(".crop-stage")).toBeVisible();
  await dialog.getByRole("button", { name: "取消", exact: true }).click();
  expect(state.avatarBytes).toBeUndefined();
  expect(state.securityWrites).toEqual([]);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.getByRole("img", { name: "我的头像", exact: true })).toHaveCount(0);
});

test("avatar editor layout keeps crop controls and fixed actions reachable in a narrow dark window", async ({
  page,
}) => {
  await page.setViewportSize({ width: 1024, height: 900 });
  await personalSecurityFixture(page);
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      themeMode: "dark",
      accentColor: "#7c3aed",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: [],
      version: 1,
    }),
  );
  await page.goto("/");
  const png = await picture(page);
  const frame = await openPersonalSecurity(page);
  const window = page.locator('.desktop-window[aria-label="个人中心"]');
  const initial = (await window.boundingBox())!;
  const handle = (await window.locator(".resize-se").boundingBox())!;
  await page.mouse.move(handle.x + handle.width / 2, handle.y + handle.height / 2);
  await page.mouse.down();
  await page.mouse.move(
    handle.x + handle.width / 2 + 600 - initial.width,
    handle.y + handle.height / 2,
  );
  await page.mouse.up();
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "编辑个人资料", exact: true });
  await dialog
    .getByLabel("更新头像")
    .setInputFiles({ name: "avatar.png", mimeType: "image/png", buffer: png });
  await expect(dialog.getByRole("button", { name: "保存", exact: true })).toBeEnabled();
  await dialog.getByRole("slider", { name: "头像缩放" }).scrollIntoViewIfNeeded();
  const dimensions = await dialog.evaluate((element) => ({
    scroll: element.scrollWidth,
    width: element.clientWidth,
  }));
  expect(dimensions.scroll).toBeLessThanOrEqual(dimensions.width + 1);
  await expect(dialog.getByRole("button", { name: "保存", exact: true })).toBeInViewport();
  await expect(dialog.getByRole("button", { name: "关闭", exact: true })).toBeInViewport();
  await page.screenshot({
    path: "../../.artifacts/avatar-editing/narrow-dark-crop.png",
    fullPage: true,
  });
});
