import { expect, test } from "@playwright/test";
import { sampleSnapshot } from "./helpers/monitorSample";
import { json } from "./helpers/session";
import { openStagedPackage as setup } from "./helpers/stagedPackage";

test("monitor widget and performance window receive new samples after rate changes", async ({
  page,
}) => {
  let samples = 0;
  await page.route("**/api/system/host/monitor/snapshot**", (route) => {
    samples++;
    return json(route, {
      ...sampleSnapshot,
      sampledAtUtc: new Date().toISOString(),
      cpu: { ...sampleSnapshot.cpu, utilizationPercent: samples },
    });
  });
  const widget = await setup(page, "host-monitor");
  await expect(widget.getByText("1.0%")).toBeVisible();
  await widget.getByRole("button", { name: /CPU/ }).click();
  const main = page.frameLocator('iframe[aria-label="资源监控"]');
  const rate = main.getByTestId("host-monitor-rate-switcher");
  await rate.getByText("1秒").click();
  const before = samples;
  await expect
    .poll(() => samples, { intervals: [100], timeout: 3800 })
    .toBeGreaterThanOrEqual(before + 3);
  await expect(main.getByTestId("toolbar-badge-cpu")).toContainText(`${samples}.0%`);
  await rate.getByText("暂停", { exact: true }).click();
  await expect(widget.getByText("已暂停")).toBeVisible();
  await rate.getByText("5秒").click();
  await expect(widget.getByText("已暂停")).toBeHidden();
});

test("billing and first CLI reading are visible while the second engine is pending", async ({
  page,
}) => {
  let release!: () => void;
  const gate = new Promise<void>((resolve) => {
    release = resolve;
  });
  await page.route("**/api/system/ai/invocations**", (route) => json(route, { items: [] }));
  await page.route("**/api/system/ai/cli/quotas**", async (route) => {
    const engine = new URL(route.request().url()).searchParams.get("engine");
    if (engine === "agy" && route.request().url().includes("refresh=true"))
      return json(route, { capturedAt: new Date().toISOString(), engines: [] });
    if (engine === "codex") await gate;
    const capturedAt = new Date().toISOString();
    await json(route, {
      capturedAt,
      engines: [
        {
          engine,
          displayName: engine,
          capturedAt,
          enabled: true,
          available: true,
          warnings: [],
          quotas: [{ label: "5h", remainingPercent: engine === "agy" ? 42 : 75 }],
        },
      ],
    });
  });
  const widget = await setup(page, "ai-invocations");
  await expect(widget.getByTestId("widget-today-amount")).toBeVisible();
  await expect(widget.getByTestId("widget-cli-agy")).toContainText("42.0%");
  release();
  await expect(widget.getByTestId("widget-cli-codex")).toContainText("75.0%");
  await expect(widget.getByTestId("widget-cli-agy")).toBeVisible();
  await widget.getByTestId("widget-refresh").click();
  await expect(widget.getByTestId("widget-cli-agy")).toContainText("缓存");
  await expect(widget.getByTestId("widget-cli-agy")).toContainText("42.0%");
  await expect(widget.getByTestId("widget-cli-codex")).toContainText("75.0%");
});

test("live logs keep the previous entry through a temporary error and resume", async ({ page }) => {
  let queries = 0;
  await page.route("**/api/system/host/logs**", (route) => {
    const n = ++queries;
    if (n === 3) return json(route, { message: "offline" }, 503);
    return json(route, {
      entries: [
        {
          timestampMs: Date.now(),
          unit: "sample",
          priority: "6",
          pid: 123,
          message: n < 3 ? "before" : "after",
        },
      ],
      collectedAtMs: Date.now(),
    });
  });
  const app = await setup(page, "host-logs", true);
  await expect(app.getByText("before", { exact: true })).toBeVisible();
  const live = app.getByRole("checkbox", { name: "实时跟踪" });
  await live.check();
  await expect(app.getByText(/更新失败，正在重试/)).toBeVisible();
  await expect(live).toBeChecked();
  await expect(app.getByText("before", { exact: true })).toBeVisible();
  await expect(app.getByText("after", { exact: true })).toBeVisible();
});

for (const sample of [
  {
    id: "mistyberry-apiman",
    path: "workspace",
    loading: "正在读取请求记录…",
    item: "sample.test",
    data: {
      history: [
        {
          id: "h",
          statusCode: 200,
          resolvedUrl: "https://sample.test/",
          method: "GET",
          durationMs: 10,
        },
      ],
      collections: [],
      environments: [],
      secretReferences: [],
    },
  },
  {
    id: "mistyberry-agent",
    path: "sessions",
    loading: "正在读取最近会话…",
    item: "Sample session",
    data: [{ id: "s", title: "Sample session", engine: "codex", status: "idle" }],
  },
  {
    id: "mistyberry-devkit",
    path: "snippets",
    loading: "正在读取代码片段…",
    item: "Sample snippet",
    data: [{ id: "s", title: "Sample snippet", kind: "code" }],
  },
]) {
  test(sample.id + " distinguishes loading from empty data and recovers", async ({ page }) => {
    let release!: () => void;
    const pending = new Promise<void>((resolve) => {
      release = resolve;
    });
    let requests = 0;
    await page.route("**/api/apps/" + sample.id + "/" + sample.path + "**", async (route) => {
      const first = ++requests === 1;
      await pending;
      if (first) return json(route, { message: "offline" }, 503);
      return json(route, sample.data);
    });
    const widget = await setup(page, sample.id);
    await expect(widget.getByText(sample.loading)).toBeVisible();
    await expect(widget.getByText(/^暂无(请求记录|最近会话|保存的代码片段)$/)).toHaveCount(0);
    release();
    const retry = widget.getByRole("button", { name: /重试/ });
    await expect(retry).toBeVisible();
    if (sample.id !== "mistyberry-devkit") await retry.click();
    await expect(widget.getByText(sample.item)).toBeVisible({ timeout: 8000 });
    await expect(retry).toHaveCount(0);
  });
}

test("Docker keeps the last reading across failed polls and clears it on denial", async ({
  page,
}) => {
  await page.clock.install();
  let requests = 0;
  await page.route("**/api/apps/mistyberry-docker/overview**", (route) => {
    const n = ++requests;
    if (n === 2 || n === 4) return json(route, { message: "offline" }, n === 2 ? 503 : 403);
    return json(route, {
      available: true,
      containersRunning: n,
      containersTotal: 9,
      serverVersion: "1.0",
    });
  });
  const widget = await setup(page, "mistyberry-docker");
  await expect(widget.getByText(/1 \/ 9/)).toBeVisible();
  await page.clock.fastForward(30000);
  await expect(widget.getByText(/显示上次结果/)).toBeVisible();
  await expect(widget.getByText(/1 \/ 9/)).toBeVisible();
  await page.clock.fastForward(30000);
  await expect(widget.getByText(/3 \/ 9/)).toBeVisible();
  await page.clock.fastForward(30000);
  await expect(widget.getByText("无法连接")).toBeVisible();
  await expect(widget.getByText(/3 \/ 9/)).toHaveCount(0);
});

test("Ladder recovers a failed initial read and starts sampling without a click", async ({
  page,
}) => {
  const runtime = {
    installed: true,
    running: false,
    tun: false,
    conflict: "",
    message: "",
    pending: "",
    activeVersion: 3,
    apps: [],
    upload: 0,
    download: 0,
    delays: {},
    connections: [],
  };
  let reads = 0;
  let samples = 0;
  await page.route("**/api/apps/mistyberry-ladder/state", (route) => {
    if (++reads === 1) return json(route, { message: "offline" }, 503);
    return json(route, {
      version: 3,
      nodes: [],
      subscriptions: [],
      runtime,
      policy: {
        schema: 2,
        sets: [],
        groups: [],
        bindings: [],
        rules: [],
        settings: {
          tun: false,
          dns: true,
          fakeIp: true,
          ipv6: true,
          mixedPort: 17890,
          exclusions: [],
          resolver: "1.1.1.1",
          outbound: "DIRECT",
        },
      },
    });
  });
  await page.route("**/api/apps/mistyberry-ladder/traffic/history", (route) =>
    json(route, { now: Date.now(), points: [] }),
  );
  await page.route("**/api/apps/mistyberry-ladder/snapshot", (route) => {
    samples++;
    return json(route, runtime);
  });
  const app = await setup(page, "mistyberry-ladder", true);
  await expect(app.getByText("正在重试连接…")).toBeVisible();
  await expect.poll(() => samples, { timeout: 6500 }).toBeGreaterThanOrEqual(2);
  expect(reads).toBe(2);
  await expect(app.getByText("正在重试连接…")).toBeHidden();
});
