import { expect, test } from "@playwright/test";
import { fixtureCatalog, installSession, json, modulePort } from "./helpers/session";
import { directCall } from "./helpers/sdk";
import { chooseDesktopMessage } from "./helpers/desktopFeedback";

test("repeated module close releases frames, channels and listeners while sharing one SQLite worker", async ({
  page,
}) => {
  test.setTimeout(60_000);
  await installSession(page);
  await page.addInitScript(() => {
    if (window !== window.top) return;
    const workers = new Set<Worker>(),
      channels = new Set<BroadcastChannel>();
    const messages = new Set<EventListenerOrEventListenerObject>();
    const NativeWorker = window.Worker,
      NativeChannel = window.BroadcastChannel;
    window.Worker = class extends NativeWorker {
      constructor(url: string | URL, options?: WorkerOptions) {
        super(url, options);
        workers.add(this);
      }
      override terminate() {
        workers.delete(this);
        super.terminate();
      }
    };
    window.BroadcastChannel = class extends NativeChannel {
      constructor(name: string) {
        super(name);
        channels.add(this);
      }
      override close() {
        channels.delete(this);
        super.close();
      }
    };
    const add = window.addEventListener.bind(window),
      remove = window.removeEventListener.bind(window);
    window.addEventListener = ((
      type: string,
      listener: EventListenerOrEventListenerObject,
      options?: boolean | AddEventListenerOptions,
    ) => {
      if (type === "message") messages.add(listener);
      add(type, listener, options);
    }) as typeof window.addEventListener;
    window.removeEventListener = ((
      type: string,
      listener: EventListenerOrEventListenerObject,
      options?: boolean | EventListenerOptions,
    ) => {
      if (type === "message") messages.delete(listener);
      remove(type, listener, options);
    }) as typeof window.removeEventListener;
    Object.defineProperty(window, "resourceCounts", {
      get: () => ({ workers: workers.size, channels: channels.size, messages: messages.size }),
    });
  });
  await page.goto("/");
  const shortcut = page.locator(".desktop-shortcut").filter({ hasText: "桌面实验室" });
  await expect(shortcut).toBeVisible();
  const counts = () =>
    page.evaluate(
      () =>
        (
          window as unknown as {
            resourceCounts: { workers: number; channels: number; messages: number };
          }
        ).resourceCounts,
    );
  await expect.poll(async () => (await counts()).workers).toBe(1);
  const baseline = await counts();
  for (let cycle = 0; cycle < 12; cycle++) {
    await shortcut.dblclick();
    const win = page.locator('.desktop-window[aria-label="桌面实验室"]');
    const frame = page.frameLocator('iframe[aria-label="桌面实验室"]');
    await expect(frame.getByText("已连接桌面", { exact: true })).toBeVisible();
    expect(await counts()).toEqual({
      workers: 1,
      channels: baseline.channels + 2,
      messages: baseline.messages + 1,
    });
    const app = page.frames().find((item) => item.url().includes(`:${modulePort(5681)}/`))!;
    if (cycle === 0) {
      await directCall(app, "storage.set", {
        key: "lifecycle-test",
        value: "saved value",
        options: { ttlMs: null },
      });
      await directCall(app, "window.setDirty", { dirty: true });
      await expect(win.getByLabel("有未保存内容")).toBeVisible();
      await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
      await chooseDesktopMessage(page, "取消", "请确认");
      await expect(win.getByLabel("有未保存内容")).toBeVisible();
      expect(await counts()).toEqual({
        workers: 1,
        channels: baseline.channels + 2,
        messages: baseline.messages + 1,
      });
    } else {
      expect(await directCall(app, "storage.get", { key: "lifecycle-test" })).toMatchObject({
        ok: true,
        result: { value: "saved value" },
      });
    }
    await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
    if (cycle === 0) await chooseDesktopMessage(page, "确认", "请确认");
    await expect(page.locator("iframe")).toHaveCount(0);
    await expect(win).toHaveCount(0);
    await expect.poll(counts).toEqual(baseline);
  }
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "计算器" }).click();
  await shortcut.dblclick();
  await expect(
    page.frameLocator('iframe[aria-label="桌面实验室"]').getByText("已连接桌面", { exact: true }),
  ).toBeVisible();
  expect(await counts()).toMatchObject({ workers: 1, channels: baseline.channels + 4 });
  for (const name of ["桌面实验室", "计算器"]) {
    const win = page.locator(`.desktop-window[aria-label="${name}"]`);
    await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
    await expect(win).toHaveCount(0);
  }
  await expect.poll(counts).toEqual(baseline);
});

test("closing a module aborts its pending host HTTP request and reopening creates a fresh connection", async ({
  page,
}) => {
  await installSession(page);
  await page.addInitScript(() => {
    if (window !== window.top) return;
    const counters = { started: 0, aborted: 0 };
    Object.defineProperty(window, "profileRequests", { value: counters });
    const nativeFetch = window.fetch;
    window.fetch = (input, options) => {
      if (String(input) !== "/api/identity/auth/profile") return nativeFetch(input, options);
      counters.started++;
      return new Promise<Response>((_resolve, reject) => {
        options?.signal?.addEventListener(
          "abort",
          () => {
            counters.aborted++;
            reject(new DOMException("Module closed", "AbortError"));
          },
          { once: true },
        );
      });
    };
  });
  await page.goto("/");
  const counters = () =>
    page.evaluate(
      () =>
        (window as unknown as { profileRequests: { started: number; aborted: number } })
          .profileRequests,
    );
  for (let cycle = 1; cycle <= 3; cycle++) {
    await page.getByRole("button", { name: "开始菜单", exact: true }).click();
    await page.locator(".start-app").filter({ hasText: "个人中心" }).click();
    await expect.poll(counters).toEqual({ started: cycle, aborted: cycle - 1 });
    const win = page.locator('.desktop-window[aria-label="个人中心"]');
    await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
    await expect.poll(counters).toEqual({ started: cycle, aborted: cycle });
    await expect(page.locator("iframe")).toHaveCount(0);
    await expect(win).toHaveCount(0);
  }
});

test("catalog removal force-closes a dirty module and aborts its pending host request", async ({
  page,
}) => {
  await installSession(page);
  let available = true;
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      apps: fixtureCatalog.apps.filter((app) => available || app.id !== "user-management"),
    }),
  );
  await page.addInitScript(() => {
    if (window !== window.top) return;
    const counters = { started: 0, aborted: 0 };
    Object.defineProperty(window, "catalogRemovalRequests", { value: counters });
    const nativeFetch = window.fetch;
    window.fetch = (input, options) => {
      if (String(input) !== "/api/identity/auth/profile") return nativeFetch(input, options);
      counters.started++;
      return new Promise<Response>((_resolve, reject) => {
        options?.signal?.addEventListener(
          "abort",
          () => {
            counters.aborted++;
            reject(new DOMException("Module removed", "AbortError"));
          },
          { once: true },
        );
      });
    };
  });
  await page.goto("/");
  const counters = () =>
    page.evaluate(
      () =>
        (
          window as typeof window & {
            catalogRemovalRequests: { started: number; aborted: number };
          }
        ).catalogRemovalRequests,
    );
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "个人中心" }).click();
  await expect.poll(counters).toEqual({ started: 1, aborted: 0 });
  const win = page.locator('.desktop-window[aria-label="个人中心"]');
  const app = page.frames().find((entry) => entry.parentFrame() === page.mainFrame())!;
  expect(await directCall(app, "window.setDirty", { dirty: true })).toMatchObject({ ok: true });
  await expect(win.getByLabel("有未保存内容")).toBeVisible();
  available = false;
  await page.evaluate(() => document.dispatchEvent(new Event("visibilitychange")));
  await expect(win).toHaveCount(0);
  await expect(page.locator(".desktop-window iframe")).toHaveCount(0);
  await expect(page.getByRole("dialog", { name: "请确认", exact: true })).toHaveCount(0);
  await expect.poll(counters).toEqual({ started: 1, aborted: 1 });
});
