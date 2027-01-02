import { expect, test } from "@playwright/test";
import { json } from "./helpers/session";
import { openStagedPackage } from "./helpers/stagedPackage";

test("profile dialog keeps title and actions visible when proxy fields expand", async ({
  page,
}) => {
  await page.route("**/api/apps/mistyberry-browser/state", (route) =>
    json(route, { profiles: [], sessions: [] }),
  );
  const browser = await openStagedPackage(page, "mistyberry-browser", true);
  const frame = page.locator(".desktop-window iframe");
  await frame.evaluate((el) => {
    el.style.width = "760px";
    el.style.height = "480px";
  });
  const start = browser.getByRole("button", { name: "新建加密个人仓" });
  await expect(start).toBeVisible();
  const actions = browser.locator(".live-workspace .mistyberry-empty-state__actions");
  await expect(actions.getByRole("button")).toHaveCount(3);
  expect(
    await actions.evaluate(
      (el) =>
        el.scrollWidth <= el.clientWidth && el.getBoundingClientRect().right <= window.innerWidth,
    ),
  ).toBe(true);
  await start.click();
  const dialog = browser.getByRole("dialog");
  await expect(dialog).toBeVisible();
  await dialog.getByRole("switch", { name: /绑定上游代理/ }).click();
  await expect(dialog.getByText(/上游代理地址/)).toBeVisible();

  for (const [width, height] of [
    [760, 480],
    [360, 320],
  ] as const) {
    await browser
      .locator("html")
      .evaluate(
        (el, theme) => el.setAttribute("data-theme", theme),
        width === 760 ? "dark" : "light",
      );
    await frame.evaluate(
      (el, size) => {
        el.style.width = size.width + "px";
        el.style.height = size.height + "px";
      },
      { width, height },
    );
    const layout = await dialog.evaluate((el) => {
      const rect = (selector: string) => el.querySelector(selector)!.getBoundingClientRect();
      const title = rect("h2"),
        close = rect(".window-chrome-close"),
        cancel = rect("footer button:nth-last-child(2)"),
        submit = rect("button[type=submit]");
      return {
        overflow: [el, ...el.querySelectorAll(".modal-body, .modal-title, .modal-footer")].some(
          (node) => node.scrollWidth > node.clientWidth,
        ),
        titleAligned:
          title.right <= close.left && title.top < close.bottom && title.bottom > close.top,
        actionsVisible:
          cancel.right < submit.left && submit.bottom <= window.innerHeight && close.top >= 0,
      };
    });

    expect(layout).toEqual({ overflow: false, titleAligned: true, actionsVisible: true });
  }
  await dialog.getByRole("button", { name: "重置" }).click();
  await expect(dialog.getByText(/上游代理地址/)).toBeHidden();
  await expect(dialog.getByRole("combobox")).toHaveValue("authenticated");
  await dialog.getByRole("button", { name: "关闭" }).click();
  await expect(dialog).toBeHidden();
});

test("remote canvas retains keyboard and IME focus and releases drags outside the stage", async ({
  page,
}) => {
  const session = {
    id: "viewport",
    tabs: [{ id: "tab", title: "Initial", url: "https://example.com/", active: true }],
    currentUrl: "https://example.com/",
    viewportWidth: 1280,
    viewportHeight: 720,
  };
  await page.route("**/api/apps/mistyberry-browser/state", (route) =>
    json(route, { sessions: [session] }),
  );
  await page.route("**/api/apps/mistyberry-browser/**/downloads", (route) =>
    json(route, { items: [] }),
  );
  await page.route("**/api/apps/mistyberry-browser/_stream-ticket", (route) =>
    json(route, { ticket: "test", expiresAtMs: Date.now() + 60000 }),
  );
  const events: Array<{ eventType?: string; type: string; text?: string; button?: string }> = [];
  let sendImage: (data: Buffer) => void;
  let updateTitle: () => void;
  await page.routeWebSocket("**/_stream/sessions/viewport**", (socket) => {
    sendImage = (data) => socket.send(data);
    updateTitle = () =>
      socket.send(
        JSON.stringify({
          type: "session",
          session: { ...session, tabs: [{ ...session.tabs[0], title: "Changed" }] },
        }),
      );
    socket.onMessage((data) => {
      const message = JSON.parse(data.toString());
      events.push(message);
      if (message.type === "viewport") {
        session.viewportWidth = message.width;
        session.viewportHeight = message.height;
        socket.send(JSON.stringify({ type: "session", session }));
      }
    });
  });
  const app = await openStagedPackage(page, "mistyberry-browser", true);
  const canvas = app.locator("canvas.viewport-canvas");
  const ime = app.locator(".viewport-ime-input");
  await expect.poll(() => events[0]?.type).toBe("viewport");
  const colors = await page.evaluate(() => {
    const img = document.createElement("canvas");
    img.width = 1280;
    img.height = 720;
    const ctx = img.getContext("2d")!;
    return ["red", "lime"].map((color) => {
      ctx.fillStyle = color;
      ctx.fillRect(0, 0, img.width, img.height);
      return img.toDataURL().split(",")[1]!;
    });
  });
  const initial = Buffer.from(colors[0]!, "base64");
  for (let i = 0; i < 12; i++) sendImage!(initial);
  sendImage!(Buffer.from(colors[1]!, "base64"));
  const readCenter = () =>
    canvas.evaluate((el: HTMLCanvasElement) => {
      const pixel = el.getContext("2d")!.getImageData(el.width / 2, el.height / 2, 1, 1).data;
      return [el.width, el.height, pixel[0], pixel[1]];
    });
  const stageSize = () => canvas.evaluate((el) => [el.clientWidth, el.clientHeight] as const);
  await expect.poll(readCenter).toEqual([...(await stageSize()), 0, 255]);
  await page.locator(".desktop-window iframe").evaluate((el) => {
    el.style.width = "800px";
    el.style.height = "580px";
  });
  const [width, height] = await stageSize();
  expect(height).toBe(580 - 42);
  await expect.poll(readCenter).toEqual([width, height, 0, 255]);
  const toolbar = app.locator(".live-toolbar");
  expect(
    await toolbar.evaluate((el) => el.scrollWidth <= el.clientWidth && el.clientHeight <= 34),
  ).toBe(true);
  expect(
    await toolbar.locator(".omnibox-input").evaluate((el) => el.clientWidth),
  ).toBeGreaterThanOrEqual(100);
  await toolbar.getByRole("button", { name: "更多工具" }).click();
  const tools = app.locator("#browser-tools");
  await expect(tools.getByRole("button")).toHaveCount(4);
  await page.keyboard.press("Escape");
  await expect(tools).toBeHidden();
  await canvas.click();
  await expect
    .poll(() => events.find((m) => m.eventType === "mousePressed"))
    .toMatchObject({ x: expect.closeTo(width / 2, -1), y: expect.closeTo(height / 2, -1) });
  await expect(ime).toBeFocused();
  await page.keyboard.type("a ");
  await page.keyboard.insertText("测试");
  await page.keyboard.press("Enter");
  await expect
    .poll(() => events.filter((m) => m.text).map((m) => m.text))
    .toEqual(["a", " ", "测试", "\r"]);
  const bounds = (await canvas.boundingBox())!;
  await page.mouse.move(bounds.x + 240, bounds.y + 190);
  await page.mouse.down();
  await page.mouse.move(bounds.x + 260, bounds.y - 15);
  await page.mouse.up();
  await expect
    .poll(() => events.filter((m) => m.eventType === "mouseReleased" && m.button === "left"))
    .toHaveLength(2);
  const address = app.locator(".omnibox-input");
  await address.fill("https://example.com/draft");
  updateTitle!();
  await expect(app.getByRole("tab", { name: "Changed" })).toBeVisible({ timeout: 2000 });
  await expect(address).toHaveValue("https://example.com/draft");
});
