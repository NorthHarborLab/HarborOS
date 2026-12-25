import { expect, test } from "@playwright/test";
import { installSession, modulePort } from "./helpers/session";
import { minimizeAndRestore } from "./helpers/windowState";

test("minimize layout retains the iframe document, unsaved form and nested scroll positions through every restore entry", async ({
  page,
}) => {
  await installSession(page);
  await page.goto("/");
  await page.locator(".desktop-shortcut").filter({ hasText: "桌面实验室" }).dblclick();
  const win = page.locator('.desktop-window[aria-label="桌面实验室"]');
  const frame = page.frameLocator('iframe[aria-label="桌面实验室"]');
  await expect(frame.getByText("已连接桌面", { exact: true })).toBeVisible();
  const app = page.frames().find((frame) => frame.url().includes(`:${modulePort(5681)}/`))!;
  const originalDocument = await app.evaluateHandle(() => document);
  let navigations = 0;
  page.on("framenavigated", (frame) => {
    if (frame === app) navigations++;
  });
  await frame.getByRole("button", { name: "暂停事件监听", exact: true }).click();
  await frame.getByTestId("window.dirty").click();
  await expect(win.getByLabel("有未保存内容")).toBeVisible();
  await frame.getByTestId("window.open").click();
  const draft = Array.from({ length: 100 }, (_, i) => `未保存的表单第 ${i + 1} 行`).join("\n");
  await frame.getByLabel("打开参数 JSON").fill(draft);
  await expect(win.getByLabel("有未保存内容")).toBeVisible();
  await expect(frame.getByRole("dialog", { name: "打开模块并传参" })).not.toHaveAttribute(
    "data-motion",
  );
  const scrolls = await app.evaluate(() => {
    const elements = [
      ["experiments", document.querySelector<HTMLElement>(".experiments")],
      ["open-params", document.querySelector<HTMLElement>("textarea")],
    ] as const;
    return elements.map(([id, el]) => {
      if (!el || !/auto|scroll/.test(getComputedStyle(el).overflowY))
        throw new Error(`缺少可滚动容器: ${id}`);
      if (el.scrollHeight <= el.clientHeight) throw new Error(`容器没有可验证的滚动范围: ${id}`);
      el.dataset.scrollCheck = id;
      el.scrollTop = Math.min(180, el.scrollHeight - el.clientHeight);
      return { id, top: el.scrollTop, height: el.clientHeight };
    });
  });
  expect(scrolls).toHaveLength(2);
  expect(scrolls.some((item) => item.top > 0)).toBe(true);
  const liveEntries = await frame.locator(".result-list details").elementHandles();
  expect(liveEntries.length).toBeGreaterThan(0);
  for (const via of ["taskbar", "start", "desktop"] as const) {
    await minimizeAndRestore(page, win, "桌面实验室", via);
    expect(await originalDocument.evaluate((original) => original === document)).toBe(true);
    await expect(frame.getByLabel("打开参数 JSON")).toHaveValue(draft);
    await expect(win.getByLabel("有未保存内容")).toBeVisible();
    expect(
      await app.evaluate(() =>
        Array.from(document.querySelectorAll<HTMLElement>("[data-scroll-check]")).map((el) => ({
          id: el.dataset.scrollCheck,
          top: el.scrollTop,
          height: el.clientHeight,
        })),
      ),
    ).toEqual(scrolls);
    for (const entry of liveEntries)
      expect(
        await entry.evaluate(
          (element) => element.isConnected && element.ownerDocument === document,
        ),
      ).toBe(true);
  }
  expect(navigations).toBe(0);
});

test("minimize keeps builtin component state and handles interrupted animations", async ({
  page,
}) => {
  await installSession(page);
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "计算器" }).click();
  const win = page.locator('.desktop-window[aria-label="计算器"]');
  const calculator = page.locator(".calculator-app");
  await calculator.focus();
  await calculator.press("8");
  await calculator.press("+");
  await calculator.press("9");
  await calculator.press("Enter");
  await expect(calculator.locator("output")).toHaveText("17");
  const original = await calculator.elementHandle();
  await minimizeAndRestore(page, win, "计算器");
  expect(
    await original!.evaluate((element) => element === document.querySelector(".calculator-app")),
  ).toBe(true);
  await expect(calculator.locator("output")).toHaveText("17");
  const task = page.locator(".task-app").filter({ hasText: "计算器" });
  const point = (await task.boundingBox())!;
  for (let i = 0; i < 4; i++) await page.mouse.click(point.x + 15, point.y + 15, { delay: 10 });
  await expect(win).toBeVisible();
  await expect(win).not.toHaveAttribute("data-motion");
  await expect(calculator.locator("output")).toHaveText("17");
  await page.emulateMedia({ reducedMotion: "reduce" });
  await minimizeAndRestore(page, win, "计算器", "start");
  await expect(calculator.locator("output")).toHaveText("17");
});

test("layout retains the iframe document and unsaved input through minimization and Spotlight", async ({
  page,
}) => {
  await installSession(page);
  await page.goto("/");
  await page.locator(".desktop-shortcut").filter({ hasText: "桌面实验室" }).dblclick();
  const win = page.locator('.desktop-window[aria-label="桌面实验室"]');
  const frame = page.frameLocator('iframe[aria-label="桌面实验室"]');
  await expect(frame.getByText("已连接桌面", { exact: true })).toBeVisible();
  const app = page.frames().find((f) => f.url().includes(`:${modulePort(5681)}/`))!;
  const original = await app.evaluateHandle(() => document);
  await frame.getByTestId("window.open").click();
  const draft = frame.getByLabel("打开参数 JSON");
  await draft.fill("保留草稿");
  await win.getByRole("button", { name: "最小化", exact: true }).click();
  await expect(win).toBeHidden();
  await expect(page.locator(".task-app")).toHaveCount(1);
  await page.keyboard.press("Control+k");
  const search = page.getByRole("combobox", { name: "搜索应用与命令" });
  await search.fill("桌面实验室");
  await expect(
    page.locator(".command-results [role=option]").first().filter({ hasText: "已最小化" }),
  ).toBeVisible();
  await search.press("Enter");
  await expect(win).toBeVisible();
  expect(await original.evaluate((old) => old === document)).toBe(true);
  await expect(draft).toHaveValue("保留草稿");
});
