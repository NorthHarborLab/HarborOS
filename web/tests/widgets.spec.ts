import { test, expect, type Page } from "@playwright/test";
import { readFileSync } from "node:fs";
import { fixtureCatalog, installSession, json } from "./helpers/session";
import { chooseDesktopMessage } from "./helpers/desktopFeedback";
import { sampleSnapshot } from "./helpers/monitorSample";

const manifest = JSON.parse(
  readFileSync(
    new URL(
      "../../../src/services/Harbor.Host/management/host-monitor/desktop-package.jsonc",
      import.meta.url,
    ),
    "utf8",
  ),
);

test("widget thumbnail layout supports pointer and keyboard selection in dark mode", async ({
  page,
}) => {
  await installSession(page);
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource: "host.monitor", actions: ["read"] }],
    }),
  );
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      themeMode: "dark",
      timeZoneId: "Asia/Shanghai",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: [],
      version: 1,
    }),
  );
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      apps: [
        ...fixtureCatalog.apps,
        {
          ...manifest,
          entryUrl: "http://127.0.0.1:5732/",
          widgets: [
            ...manifest.widgets,
            { ...manifest.widgets[0], id: "another", name: "第二个小组件" },
          ],
        },
      ],
    }),
  );
  await page.goto("/");
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
  await page.locator(".desktop-grid").click({ button: "right", position: { x: 300, y: 200 } });
  await page.getByRole("menuitem", { name: "添加小组件" }).click();
  const dialog = page.getByRole("dialog", { name: "添加小组件" });
  const first = dialog.getByRole("radio", { name: /资源监控/ });
  const second = dialog.getByRole("radio", { name: /第二个小组件/ });
  await expect(first).toBeFocused();
  await first.press("ArrowRight");
  await expect(second).toBeChecked();
  await dialog.screenshot({ path: test.info().outputPath("widget-gallery-dark.png") });
  await first.click({ position: { x: 60, y: 50 } });
  await expect(first).toBeChecked();
  await expect(dialog.locator("iframe")).toHaveCount(0);
  await dialog.getByRole("button", { name: "取消" }).click();
  await expect(dialog).not.toBeVisible();
  await expect(page.locator(".widget-card")).toHaveCount(0);
});

test("resource widget layout, click details, resize, navigation and push-only monitoring", async ({
  page,
}) => {
  test.setTimeout(100000);
  await installSession(page);
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource: "host.monitor", actions: ["read", "manage"] }],
    }),
  );
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      apps: [...fixtureCatalog.apps, { ...manifest, entryUrl: "http://127.0.0.1:5732/" }],
    }),
  );
  let requests = 0;
  const subscriptions: number[] = [];
  await page.route("**/api/host/monitor/snapshot**", (route) => {
    requests++;
    return json(route, sampleSnapshot);
  });
  await page.route("**/api/identity/desktop/events?**", async (route) => {
    const header = route.request().headers()["x-desktop-monitor"];
    if (!header) {
      subscriptions.push(0);
      return route.fulfill({ contentType: "text/event-stream", body: ": connected\n\n" });
    }
    const subscription = JSON.parse(Buffer.from(header, "base64").toString());
    subscriptions.push(subscription.interval);
    const data = Buffer.from(JSON.stringify(sampleSnapshot)).toString("base64");
    await route.fulfill({
      contentType: "text/event-stream",
      body:
        "data: " +
        JSON.stringify({
          monitor: subscription.query ? "snapshot" : "summary",
          sequence: 1,
          index: 0,
          count: 1,
          data,
        }) +
        "\n\n",
    });
  });
  // Keep the mocked server stream open until the shell cancels its subscription.
  await page.addInitScript(() => {
    const fetch = window.fetch.bind(window);
    window.fetch = async (input, init) => {
      const response = await fetch(input, init);
      if (!response.headers.get("content-type")?.includes("text/event-stream")) return response;
      const bytes = new Uint8Array(await response.arrayBuffer());
      return new Response(
        new ReadableStream({
          start(controller) {
            controller.enqueue(bytes);
            init?.signal?.addEventListener("abort", () => controller.close(), { once: true });
          },
        }),
        { headers: response.headers },
      );
    };
  });
  await page.goto("/");
  const grid = page.locator(".desktop-grid");
  await grid.click({ button: "right", position: { x: 300, y: 200 } });
  await page.getByRole("menuitem", { name: "添加小组件" }).click();
  const picker = page.getByRole("dialog", { name: "添加小组件" });
  const thumbnail = picker.getByRole("radio", { name: /资源监控.*Harbor Resources/ });
  await expect(thumbnail).toBeChecked();
  await expect(picker.getByText("CPU", { exact: true })).toBeVisible();
  await expect(picker.getByText(/3 × 2/)).toBeVisible();
  await picker.screenshot({ path: test.info().outputPath("widget-gallery-light.png") });
  expect(subscriptions.some((interval) => interval > 0)).toBe(false);
  await page.getByRole("button", { name: "添加", exact: true }).click();
  const card = page.locator(".widget-card");
  await expect(card).toHaveCount(1);
  const content = page.frameLocator('iframe[aria-label="资源监控小组件"]');
  await expect(content.getByText("18.4%")).toBeVisible({ timeout: 30000 });
  await expect(content.locator(".resource-widget [title]")).toHaveCount(0);
  await expect(card).toHaveCSS("width", "280px");
  await expect(content.getByRole("button", { name: "查看网络性能" })).toContainText("↑ 32.0 KiB/s");
  await expect(content.getByRole("button", { name: "查看网络性能" })).toContainText("↓ 64.0 KiB/s");
  await grid.click({ button: "right", position: { x: 300, y: 200 } });
  await page.getByRole("menuitem", { name: "添加小组件" }).click();
  await expect(thumbnail).toBeDisabled();
  await expect(picker.getByText("已添加")).toBeVisible();
  await expect(picker.getByRole("button", { name: "添加", exact: true })).toBeDisabled();
  await picker.getByRole("button", { name: "取消" }).click();
  await expect(picker).not.toBeVisible();
  const popup = page.getByRole("dialog", { name: "资源监控详情" });
  const expand = card.getByRole("button", { name: "展开详情" });
  const title = card.getByText("资源监控", { exact: true });
  await card.hover();
  // Stay past the former hover delay, then verify the popup only follows clicks.
  await page.waitForTimeout(500);
  await expect(popup).toHaveCount(0);
  await expand.click();
  const details = page.frameLocator('iframe[aria-label="资源监控详情"]');
  await expect(details.getByText(/nvme0n1/)).toBeVisible({ timeout: 15000 });
  await expect(details.getByText("enp1s0")).toBeVisible();
  await expect(details.getByText("wg99")).toHaveCount(0);
  await details.getByText(/nvme0n1/).hover();
  await page.mouse.move(300, 200);
  await page.waitForTimeout(400);
  await expect(popup).toBeVisible();
  await page.screenshot({ path: test.info().outputPath("resource-widget.png") });
  await card.getByRole("button", { name: "收起详情" }).click();
  await expect(popup).toHaveCount(0);
  await title.click();
  await expect(popup).toBeVisible();
  await grid.click({ position: { x: 300, y: 200 } });
  await expect(popup).toHaveCount(0);
  await expand.press("Enter");
  await expect(popup).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(popup).toHaveCount(0);
  await expect(expand).toBeFocused();
  await title.dragTo(title, { sourcePosition: { x: 4, y: 6 }, targetPosition: { x: 24, y: 6 } });
  await expect(popup).toHaveCount(0);
  const leftCorner = card.locator(".widget-resize-left");
  const corner = card.locator(".widget-resize");
  await expect(leftCorner).toBeEmpty();
  await expect(corner).toBeEmpty();
  await expect(leftCorner).toHaveCSS("cursor", "nesw-resize");
  await expect(corner).toHaveCSS("cursor", "nwse-resize");
  await leftCorner.hover();
  await page.mouse.down();
  await page.mouse.move(100, 650, { steps: 4 });
  await page.mouse.up();
  await expect(card).toHaveCSS("width", "568px");
  await expect(card).toHaveCSS("height", "408px");
  await expect(popup).toHaveCount(0);
  await corner.hover();
  await page.mouse.down();
  await page.mouse.move(100, 40, { steps: 4 });
  await page.mouse.up();
  await expect(card).toHaveCSS("width", "184px");
  await page.route("**/api/identity/auth/desktop-preferences", async (route) => {
    if (route.request().method() === "PUT") return json(route, route.request().postDataJSON());
    return json(route, {
      themeMode: "dark",
      timeZoneId: "Asia/Shanghai",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: [],
      version: 2,
    });
  });
  await page.reload();
  await expect(card).toHaveCSS("width", "184px");
  await expect(content.getByText("37.5%")).toBeVisible({ timeout: 15000 });
  await expect(content.getByRole("button", { name: "查看网络性能" })).toBeInViewport({
    ratio: 0.95,
  });
  await card.screenshot({ path: test.info().outputPath("small-card.png") });
  await content.getByRole("button", { name: "查看网络性能" }).click();
  const main = page.frameLocator('iframe[aria-label="Harbor Resources"]');
  await expect(main.locator("html")).toHaveAttribute("data-theme", "dark", { timeout: 15000 });
  await expect(main.getByTestId("toolbar-badge-memory")).toContainText("37.5%", { timeout: 15000 });
  await expect(main.getByTestId("host-monitor-nav-performance")).toHaveAttribute(
    "aria-selected",
    "true",
  );
  await expect(main.getByTestId("perf-item-network-enp1s0")).toHaveAttribute(
    "aria-selected",
    "true",
  );
  await expect(main.getByTestId("perf-item-network-wg99")).toHaveCount(0);
  const toggle = main.getByLabel("显示虚拟网卡");
  await toggle.check();
  await main.getByTestId("perf-item-network-wg99").click();
  await expect(content.getByRole("button", { name: "查看网络性能" })).toContainText("↓ 96.0 KiB/s");
  await toggle.uncheck();
  await expect(main.getByTestId("perf-item-network-enp1s0")).toHaveAttribute(
    "aria-selected",
    "true",
  );
  await main.getByTestId("perf-item-gpu").click();
  await expect(main.getByText("AMD Radeon")).toBeVisible();
  await expect(main.getByText("47.5 °C", { exact: true })).toBeVisible();
  await page.screenshot({ path: test.info().outputPath("gpu.png") });
  await main.getByTestId("perf-item-temperature").click();
  await expect(main.getByText("k10temp · Tctl")).toBeVisible();
  await main.getByTestId("host-monitor-nav-processes").click();
  await expect(
    main
      .getByTestId("processes-workspace")
      .getByRole("button", { name: "Harbor.Workbench", exact: true })
      .filter({ visible: true })
      .first(),
  ).toBeVisible();
  const actions = main.locator(".table-row-actions:visible").last();
  await expect(actions.getByRole("button")).toHaveCount(3);
  await expect(actions.getByText("结束任务")).toBeDisabled();
  await actions.getByText("更多").click();
  const menu = main.getByRole("group", { name: "更多进程操作" });
  await expect(menu.getByText("打开所在目录")).toBeVisible();
  await expect(menu.getByText("强制结束")).toBeDisabled();
  await page.screenshot({ path: test.info().outputPath("process-menu.png") });
  await actions.getByText("更多").click();
  await expect(menu).not.toBeVisible();
  await actions.getByText("更多").click();
  await expect(menu).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(menu).not.toBeVisible();
  await main.getByTestId("host-monitor-nav-users").click();
  await expect(
    main.getByText("hope", { exact: true }).filter({ visible: true }).first(),
  ).toBeVisible();
  await main.getByTestId("host-monitor-rate-switcher").getByText("5秒").click();
  await expect.poll(() => subscriptions.at(-1)).toBe(5000);
  await main.getByTestId("host-monitor-rate-switcher").getByText("暂停", { exact: true }).click();
  await expect(content.getByText("已暂停")).toBeVisible();
  await expect.poll(() => subscriptions.at(-1)).toBe(0);
  await main.getByTestId("host-monitor-rate-switcher").getByText("继续").click();
  await expect.poll(() => subscriptions.at(-1)).toBe(5000);
  await page.getByRole("button", { name: "关闭窗口", exact: true }).click();
  await expect.poll(() => subscriptions.at(-1)).toBe(2000);
  await expect(content.getByText("已暂停")).toHaveCount(0);
  await card.getByRole("button", { name: "小组件菜单" }).click();
  await card.getByRole("button", { name: "移除小组件" }).click();
  await expect(card).toHaveCount(0);
  await expect.poll(() => subscriptions.at(-1)).toBe(0);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "Harbor Resources" }).click();
  await main.getByRole("button", { name: "添加到桌面" }).click();
  await chooseDesktopMessage(page, "确认", "请确认");
  await expect(card).toHaveCount(1);
  await expect(content.getByText("18.4%")).toBeVisible({ timeout: 15000 });
  expect(requests).toBe(0);
});

test("widget layout uses custom grid dimensions for placement and pointer resize", async ({
  page,
}) => {
  await installSession(page);
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource: "host.monitor", actions: ["read"] }],
    }),
  );
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      apps: [...fixtureCatalog.apps, { ...manifest, entryUrl: "http://127.0.0.1:5732/" }],
    }),
  );
  await page.goto("/");
  const grid = page.locator(".desktop-grid");
  await grid.click({ button: "right", position: { x: 300, y: 200 } });
  await page.getByRole("menuitem", { name: "图标和网格" }).click();
  const settings = page.getByRole("dialog", { name: "图标和网格" });
  await settings.getByRole("slider", { name: "网格宽度" }).press("End");
  await settings.getByRole("slider", { name: "网格高度" }).press("End");
  await settings.getByRole("button", { name: "保存" }).click();
  await expect(settings).not.toBeVisible();
  await grid.click({ button: "right", position: { x: 300, y: 200 } });
  await page.getByRole("menuitem", { name: "添加小组件" }).click();
  await page
    .getByRole("dialog", { name: "添加小组件" })
    .getByRole("button", { name: "添加", exact: true })
    .click();
  const card = page.locator(".widget-card");
  await expect(card).toHaveCSS("width", "472px");
  await expect(card).toHaveCSS("height", "344px");
  const left = card.locator(".widget-resize-left");
  const corner = (await left.boundingBox())!;
  await left.hover();
  await page.mouse.down();
  await page.mouse.move(corner.x - 158, corner.y + 172, { steps: 5 });
  await page.mouse.up();
  await expect(card).toHaveCSS("width", "632px");
  await expect(card).toHaveCSS("height", "520px");
});

async function addTestWidget(page: Page, snapToGrid?: boolean, contentOnly = true) {
  await installSession(page);
  const size = { columns: 1, rows: 1 };
  const widget = {
    ...manifest.widgets[0],
    contentOnly,
    snapToGrid,
    ...(contentOnly ? { minSize: size, defaultSize: size, maxSize: size } : {}),
  };
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource: "host.monitor", actions: ["read"] }],
    }),
  );
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      apps: [
        ...fixtureCatalog.apps,
        { ...manifest, entryUrl: "http://127.0.0.1:5732/", widgets: [widget] },
      ],
    }),
  );
  await page.goto("/");
  await page.locator(".desktop-grid").click({ button: "right", position: { x: 300, y: 200 } });
  await page.getByRole("menuitem", { name: "添加小组件" }).click();
  await page
    .getByRole("dialog", { name: "添加小组件" })
    .getByRole("button", { name: "添加", exact: true })
    .click();
  return widget;
}

test("content-only widget layout fills one cell and keeps management accessible", async ({
  page,
}) => {
  const widget = await addTestWidget(page);
  const card = page.getByRole("region", { name: widget.name });
  const frame = card.locator("iframe.ready");
  await expect(frame).toBeVisible({ timeout: 30000 });
  await expect(card.locator("header")).toHaveCount(0);
  await expect(card).toHaveCSS("background-color", "rgba(0, 0, 0, 0)");
  await expect(card).toHaveCSS("box-shadow", "none");
  await expect(card.locator(".widget-resize, .widget-resize-left")).toHaveCount(0);
  expect(await frame.boundingBox()).toEqual(await card.boundingBox());
  const grip = card.getByRole("button", { name: "小组件菜单" });
  await expect(grip).toHaveCSS("opacity", "0");
  const start = (await grip.boundingBox())!;
  await grip.hover();
  await expect(grip).toHaveCSS("opacity", "1");
  await grip.click();
  await expect(card.getByRole("button", { name: "移除小组件" })).toBeInViewport({ ratio: 1 });
  await grip.press("Escape");
  await page.mouse.down();
  await page.mouse.move(start.x - 76, start.y + 112, { steps: 5 });
  await page.mouse.up();
  await expect(grip).toHaveAttribute("aria-expanded", "false");
  expect((await grip.boundingBox())!.x).toBe(start.x - 96);
  await grip.click();
  await card.getByRole("button", { name: "展开详情" }).click();
  const details = page.getByRole("dialog", { name: widget.name + "详情" });
  await expect(details).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(details).not.toBeVisible();
  await expect(grip).toBeFocused();
  await grip.press("Enter");
  await page.keyboard.press("Tab");
  await page.keyboard.press("Tab");
  await expect(card.getByRole("button", { name: "移除小组件" })).toBeFocused();
  await page.keyboard.press("Enter");
  await expect(card).toHaveCount(0);
});

test("free widget layout keeps exact drag coordinates across reload and viewport changes", async ({
  page,
}) => {
  const widget = await addTestWidget(page, false);
  const card = page.getByRole("region", { name: widget.name });
  const grip = card.getByRole("button", { name: "小组件菜单" });
  await expect(card.locator("iframe.ready")).toBeVisible({ timeout: 30000 });
  const original = (await card.boundingBox())!;
  const start = (await grip.boundingBox())!;
  await page.mouse.move(start.x + 10, start.y + 8);
  await page.mouse.down();
  await page.mouse.move(start.x + 10 - 37, start.y + 8 + 23, { steps: 4 });
  const moved = { ...original, x: original.x - 37, y: original.y + 23 };
  await expect.poll(() => card.boundingBox()).toEqual(moved);
  await page.mouse.up();
  await expect(grip).toHaveAttribute("aria-expanded", "false");
  await expect.poll(() => card.boundingBox()).toEqual(moved);
  await page.reload();
  await expect(card.locator("iframe.ready")).toBeVisible({ timeout: 30000 });
  await expect.poll(() => card.boundingBox()).toEqual(moved);
  const viewport = page.viewportSize()!;
  await page.setViewportSize({ width: 780, height: 600 });
  await expect(card).toBeInViewport({ ratio: 1 });
  await page.setViewportSize(viewport);
  await expect.poll(() => card.boundingBox()).toEqual(moved);
  await grip.hover();
  await page.mouse.down();
  await page.mouse.move(1, 1, { steps: 4 });
  await page.mouse.up();
  const desktop = (await page.locator(".desktop-grid-scroll").boundingBox())!;
  await expect
    .poll(() => card.boundingBox())
    .toEqual({ ...original, x: desktop.x + 4, y: desktop.y + 4 });
  await grip.click();
  await expect(card.getByRole("button", { name: "移除小组件" })).toBeInViewport({ ratio: 1 });
});

test("free widget layout supports title dragging and preserves the right edge on resize", async ({
  page,
}) => {
  const widget = await addTestWidget(page, false, false);
  const card = page.getByRole("region", { name: widget.name });
  await expect(card.locator("iframe.ready")).toBeVisible({ timeout: 30000 });
  const original = (await card.boundingBox())!;
  const header = (await card.locator("header").boundingBox())!;
  await page.mouse.move(header.x + 30, header.y + 12);
  await page.mouse.down();
  await page.mouse.move(header.x + 11, header.y + 47, { steps: 3 });
  await page.mouse.up();
  const moved = { ...original, x: original.x - 19, y: original.y + 35 };
  await expect.poll(() => card.boundingBox()).toEqual(moved);
  const left = card.locator(".widget-resize-left");
  const corner = (await left.boundingBox())!;
  await left.hover();
  await page.mouse.down();
  await page.mouse.move(corner.x - 85, corner.y + 11, { steps: 4 });
  await page.mouse.up();
  await expect
    .poll(() => card.boundingBox())
    .toEqual({ ...moved, x: moved.x - 96, width: moved.width + 96 });
  await card.getByRole("button", { name: "小组件菜单" }).click();
  await card.getByRole("button", { name: "恢复默认大小" }).click();
  await expect.poll(() => card.boundingBox()).toEqual({ ...moved, x: moved.x - 96 });
});
