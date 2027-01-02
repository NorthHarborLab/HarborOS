import { expect, test } from "@playwright/test";
import {
  type ActiveAiManagementKind,
  aiApp,
  aiManagementFixture,
  installAiStreamingFixture,
  openAiManagement,
} from "./helpers/aiManagement";
import { fixtureCatalog, json } from "./helpers/session";
import { minimizeAndRestore } from "./helpers/windowState";

const kinds: ActiveAiManagementKind[] = ["settings", "playground", "invocations"];
async function expectLoadedData(
  frame: Awaited<ReturnType<typeof openAiManagement>>["frame"],
  kind: ActiveAiManagementKind,
) {
  if (kind === "playground") {
    await expect(frame.getByTestId("test-type-text")).toHaveAttribute("aria-selected", "true");
    const model = frame.getByTestId("test-model");
    await expect(model).toHaveValue("auto");
    await expect(model.locator('option[value="gpt"]')).toHaveCount(1);
    await expect(model.locator('option[value="video-model"]')).toHaveCount(0);
    return;
  }
  if (kind === "invocations") {
    await frame.getByTestId("records-tab").click();
    await expect(frame.getByTestId("invocation-records-grid")).toBeVisible();
  }
  await expect(frame.locator(".vxe-body--row").filter({ hasText: "gpt" }).first()).toBeVisible();
}
for (const kind of kinds)
  test(`${kind} opens with real non-empty data and survives minimization`, async ({ page }) => {
    await aiManagementFixture(page, kind);
    await page.goto("/");
    const { frame, name } = await openAiManagement(page, kind);
    await expectLoadedData(frame, kind);
    const win = page.locator(".desktop-window").filter({ hasText: name });
    await minimizeAndRestore(page, win, name);
    await expect(frame.getByTestId(`ai-management-${kind}`)).toBeVisible();
  });

test("playground restores and initializes its iframe after a page refresh", async ({ page }) => {
  await aiManagementFixture(page, "playground");
  await page.goto("/");
  await openAiManagement(page, "playground");
  await page.waitForTimeout(500);

  await page.reload();

  const restored = page.frameLocator('iframe[aria-label="AI 测试"]');
  await expect(restored.getByTestId("ai-management-playground")).toBeVisible({ timeout: 15_000 });
  await expect(restored.getByTestId("test-type-text")).toHaveAttribute("aria-selected", "true");
});

test("invocation records load when selected before usage initialization finishes", async ({
  page,
}) => {
  const state = await aiManagementFixture(page, "invocations");
  state.usageDelayMs = 1_000;
  await page.goto("/");
  const { frame } = await openAiManagement(page, "invocations");

  await frame.getByTestId("records-tab").click();

  await expect(frame.getByTestId("invocation-records-grid")).toBeVisible();
  await expect(frame.locator(".vxe-body--row").filter({ hasText: "gpt" }).first()).toBeVisible();
  await expect
    .poll(() => state.queries.some((item) => item.path.includes("/invocations")))
    .toBe(true);
});

test("multiple AI windows restore without resetting their iframe documents", async ({ page }) => {
  const state = await aiManagementFixture(page, "playground");
  state.permissions["ai.settings"] = ["read", "edit"];
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      ...fixtureCatalog,
      apps: [...fixtureCatalog.apps, aiApp("playground"), aiApp("settings")],
    }),
  );
  await page.goto("/");
  await openAiManagement(page, "playground");
  await openAiManagement(page, "settings");
  await page.waitForTimeout(500);

  await page.reload();

  const playground = page.frameLocator('iframe[aria-label="AI 测试"]');
  await expect(playground.getByTestId("ai-management-playground")).toBeVisible({
    timeout: 15_000,
  });
  await expect(
    page.frameLocator('iframe[aria-label="AI 设置"]').getByTestId("ai-management-settings"),
  ).toBeVisible({ timeout: 15_000 });
  await playground.getByTestId("test-message-input").fill("切换窗口后仍应保留");
  await page.locator('.task-app[aria-label="AI 设置"]').click();
  await page.locator('.task-app[aria-label="AI 测试"]').click();
  await expect(playground.getByTestId("test-message-input")).toHaveValue("切换窗口后仍应保留");
});

test("invocation list uses backend paging", async ({ page }) => {
  const state = await aiManagementFixture(page, "invocations");
  await page.goto("/");
  const { frame } = await openAiManagement(page, "invocations");
  await frame.getByTestId("records-tab").click();
  await expect(frame.locator(".vxe-pager--total")).toContainText("41");
  await frame.locator(".vxe-pager--next-btn").click();
  await expect
    .poll(() =>
      state.queries.some((item) => item.path.includes("/invocations") && item.page === "2"),
    )
    .toBe(true);
});

test("settings preserves credentials and conflict draft", async ({ page }) => {
  const state = await aiManagementFixture(page, "settings");
  await page.goto("/");
  const { frame } = await openAiManagement(page, "settings");
  await expect
    .poll(() => state.queries.some((item) => item.path.endsWith("/settings/edit-access")))
    .toBe(true);
  const providerCard = frame.getByTestId("provider-item-openai");
  await expect(providerCard).toBeVisible();
  await expect(frame.getByTestId("selected-provider-header")).toContainText("OpenAI");
  await frame.getByTestId("edit-selected-provider").click();
  const dialog = frame.getByRole("dialog", { name: "编辑供应商" });
  await dialog.getByLabel("显示名称").fill("OpenAI 更新");
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect.poll(() => state.writes.some((x) => x.path.endsWith("/settings"))).toBe(true);
  const body = state.writes.find((x) => x.path.endsWith("/settings"))!.body;
  expect(JSON.stringify(body)).not.toContain("apiKey");
  await frame.getByRole("button", { name: "刷新", exact: true }).first().click();
  await expect(frame.getByRole("button", { name: "接入供应商", exact: true })).toBeEnabled();
  await expect(providerCard).toContainText("OpenAI 更新");
  await frame.getByTestId("edit-selected-provider").click();
  await dialog.getByLabel("API Key 密钥记录", { exact: true }).selectOption("secrets/ai/openai");
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect(dialog).not.toBeVisible();
  const secretWrite = state.writes.filter((item) => item.path.endsWith("/settings")).at(-1)!.body;
  expect(JSON.stringify(secretWrite)).not.toContain("apiKey");
  expect(secretWrite).toMatchObject({
    providers: [{ code: "openai", secretReference: "secrets/ai/openai" }],
  });
  await frame.getByRole("button", { name: "刷新", exact: true }).first().click();
  await frame.getByTestId("edit-selected-provider").click();
  await expect(dialog.getByLabel("API Key 密钥记录", { exact: true })).toHaveValue(
    "secrets/ai/openai",
  );
  await dialog.getByRole("button", { name: "取消" }).click();
  state.writeStatus = 409;
  await frame.getByTestId("edit-selected-provider").click();
  await dialog.getByLabel("显示名称").fill("冲突草稿");
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect(dialog.getByLabel("显示名称")).toHaveValue("冲突草稿");
  await dialog.getByRole("button", { name: "取消" }).click();
  state.writeStatus = 200;
  const modelAction = frame
    .locator(".vxe-table--fixed-right-wrapper .vxe-body--row")
    .first()
    .locator(".table-row-actions");
  await expect(modelAction).toBeVisible();
  await modelAction.getByRole("button", { name: "编辑" }).click();
  const modelDialog = frame.getByRole("dialog", { name: "编辑模型" });
  await modelDialog.getByRole("spinbutton", { name: /每身份最大并发/ }).fill("3");
  await modelDialog.getByRole("checkbox", { name: "启用 Token 成本估算" }).check();
  await modelDialog.getByLabel("币种").selectOption("CNY");
  await modelDialog.getByTestId("token-pricing-mode").selectOption("scheduled");
  await modelDialog.getByLabel("缓存命中输入价（每百万 Tokens）").first().fill("1.25");
  await modelDialog.getByLabel("缓存未命中输入价（每百万 Tokens）").first().fill("4.25");
  await modelDialog.getByLabel("输出价（每百万 Tokens）").first().fill("12.50");
  await modelDialog.getByTestId("token-pricing-time-zone").fill("Asia/Shanghai");
  await modelDialog.getByTestId("token-pricing-excluded-dates").fill("2026-10-01");
  const period = modelDialog.getByTestId("token-pricing-period").first();
  await period.getByLabel("规则名称").fill("夜间优惠");
  await period.getByLabel("开始时间").fill("23:00");
  await period.getByLabel("结束时间").fill("06:00");
  await period.getByLabel("缓存命中输入价（每百万 Tokens）").fill("0.625");
  await period.getByLabel("缓存未命中输入价（每百万 Tokens）").fill("2.125");
  await period.getByLabel("输出价（每百万 Tokens）").fill("6.25");
  await modelDialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(modelDialog).not.toBeVisible();
  const modelWrite = state.writes.filter((item) => item.path.endsWith("/settings")).at(-1)!;
  expect(JSON.stringify(modelWrite.body)).not.toContain('"pricing"');
  const writtenModel = (modelWrite.body.models as Array<Record<string, unknown>>).find(
    (item) => item.id === "gpt",
  );
  expect(writtenModel).toMatchObject({
    tokenPricing: {
      currency: "CNY",
      inputCacheHitPerMillion: "1.25",
      inputCacheMissPerMillion: "4.25",
      outputPerMillion: "12.50",
      timeOfUse: {
        timeZone: "Asia/Shanghai",
        excludedDates: ["2026-10-01"],
        periods: [
          {
            name: "夜间优惠",
            daysOfWeek: [1, 2, 3, 4, 5],
            startTime: "23:00",
            endTime: "06:00",
            prices: {
              inputCacheHitPerMillion: "0.625",
              inputCacheMissPerMillion: "2.125",
              outputPerMillion: "6.25",
            },
          },
        ],
      },
    },
  });
  await frame.getByRole("button", { name: "刷新", exact: true }).first().click();
  await expect(modelAction).toBeVisible();
  await modelAction.getByRole("button", { name: "编辑" }).click();
  await expect(modelDialog.getByTestId("token-pricing-mode")).toHaveValue("scheduled");
  await expect(modelDialog.getByTestId("token-pricing-time-zone")).toHaveValue("Asia/Shanghai");
  await expect(
    modelDialog.getByTestId("token-pricing-period").first().getByLabel("输出价（每百万 Tokens）"),
  ).toHaveValue("6.25");
});

test("invocations display estimated costs and currency-separated usage totals", async ({
  page,
}) => {
  await aiManagementFixture(page, "invocations");
  await page.goto("/");
  const { frame } = await openAiManagement(page, "invocations");
  await expect(frame.getByTestId("usage-kpi-requests")).toContainText("41");
  await expect(frame.getByTestId("usage-kpi-reliability")).toContainText("95.12%");
  await expect(frame.getByTestId("usage-kpi-cache")).toContainText("60%");
  await expect(frame.getByTestId("daily-traffic-chart").locator("canvas")).toBeVisible();
  await expect(frame.getByTestId("daily-token-chart").locator("canvas")).toBeVisible();
  await frame.getByTestId("daily-token-chart").getByRole("button", { name: "缓存拆分" }).click();
  await expect(frame.getByTestId("cost-trend")).toBeVisible();
  await frame.getByTestId("cost-trend").getByRole("button", { name: "堆叠柱状" }).click();
  await expect(frame.getByTestId("usage-distribution-chart").locator("canvas")).toBeVisible();
  await frame
    .getByTestId("usage-distribution-chart")
    .getByRole("button", { name: "Token 结构构成" })
    .click();
  await expect(frame.getByTestId("dimension-ranking-chart").locator("canvas")).toBeVisible();
  await frame
    .getByTestId("dimension-ranking-chart")
    .getByRole("button", { name: "按供应商" })
    .click();
  await expect(frame.getByTestId("model-summary-grid")).toContainText("gpt");
  await expect(frame.getByText("AI 估算")).toBeVisible();
  await frame.getByTestId("records-tab").click();
  const row = frame.locator(".vxe-body--row").filter({ hasText: "gpt" }).first();
  await expect(row).toContainText("0.000036");
  await expect(row).toContainText("CNY");
  await row.locator(".vxe-table--expand-btn").click();
  const expanded = frame.getByTestId("invocation-row-summary");
  await expect(expanded).toContainText("计价摘要");
  await expect(expanded).toContainText("夜间优惠");
  await row.getByRole("button", { name: "查看详情" }).click();
  const drawer = frame.getByTestId("invocation-detail-drawer");
  await expect(drawer).toContainText("0.25");
  await expect(drawer).toContainText("CNY");
  await drawer.getByRole("button", { name: "关闭调用详情" }).click();
});

test("invocation filters send a shared half-open range and record status", async ({ page }) => {
  await page.clock.setFixedTime(new Date("2026-10-18T06:00:00Z"));
  const state = await aiManagementFixture(page, "invocations");
  await page.goto("/");
  const { frame } = await openAiManagement(page, "invocations");
  await frame.getByTestId("usage-from-date").click();
  const calendar = frame.getByRole("dialog", { name: "调用日期范围" });
  await expect(calendar.locator(".calendar-month")).toHaveCount(2);
  await calendar.getByRole("button", { name: "2026-10-01" }).click();
  await calendar.getByRole("button", { name: "2026-10-07" }).click();
  await expect(frame.getByTestId("usage-from-date")).toHaveText("2026-10-01");
  await expect(frame.getByTestId("usage-to-date")).toHaveText("2026-10-07");
  await expect(frame.getByRole("button", { name: "自定义", exact: true })).toHaveClass(/active/);
  await frame.getByLabel("业务").fill("chat");
  await frame.getByLabel("模型").fill("gpt");
  await frame.getByRole("button", { name: "查询", exact: true }).click();
  await expect
    .poll(() =>
      state.queries.some(
        (item) =>
          item.path.endsWith("/usage") &&
          item.from === "2026-09-30T16:00:00.000Z" &&
          item.to === "2026-10-07T16:00:00.000Z",
      ),
    )
    .toBe(true);
  await frame.getByTestId("records-tab").click();
  await frame.getByLabel("状态").selectOption("succeeded");
  await frame.getByRole("button", { name: "查询", exact: true }).click();
  await expect
    .poll(() =>
      state.queries.some(
        (item) =>
          item.path.endsWith("/invocations") &&
          item.from === "2026-09-30T16:00:00.000Z" &&
          item.to === "2026-10-07T16:00:00.000Z" &&
          item.status === "succeeded",
      ),
    )
    .toBe(true);
});

test("usage aggregate projections stay hidden when field access is absent", async ({ page }) => {
  const state = await aiManagementFixture(page, "invocations");
  state.usageReadableFields.splice(0, state.usageReadableFields.length, "requestCount", "costs");
  await page.goto("/");
  const { frame } = await openAiManagement(page, "invocations");
  await expect(frame.getByText("无查看成本分类汇总的权限")).toBeVisible();
  await expect(frame.getByTestId("daily-traffic-chart")).toContainText("无查看每日请求趋势的权限");
  await expect(frame.getByTestId("daily-token-chart")).toContainText("无查看每日 Token 趋势的权限");
  await expect(frame.getByTestId("cost-trend")).toContainText("无查看每日成本趋势的权限");
  await expect(frame.getByTestId("usage-distribution-chart")).toContainText("无查看占比分布的权限");
  await expect(frame.getByTestId("dimension-ranking-chart")).toContainText(
    "无查看多维排行统计的权限",
  );
  await expect(frame.getByTestId("model-summary-grid")).toContainText("无查看模型汇总的权限");
  await expect(frame.getByText("0.75")).toHaveCount(0);
});

test("settings master-detail layout scopes models to the selected provider", async ({ page }) => {
  const state = await aiManagementFixture(page, "settings");
  await page.goto("/");
  const { frame } = await openAiManagement(page, "settings");
  await frame.getByTestId("create-provider").click();
  const providerDialog = frame.getByRole("dialog", { name: "新建供应商" });
  await providerDialog.getByLabel("供应商代码").fill("backup");
  await providerDialog.getByLabel("显示名称").fill("备用供应商");
  await providerDialog.getByLabel("基础地址").fill("https://backup.example/v1");
  await providerDialog
    .getByLabel("API Key 密钥记录", { exact: true })
    .selectOption("secrets/ai/backup");
  await providerDialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(providerDialog).not.toBeVisible();
  await expect(frame.getByTestId("provider-item-backup")).toHaveAttribute("aria-selected", "true");
  await expect(
    frame.locator(".vxe-table--empty-placeholder > .vxe-table--empty-content"),
  ).toContainText("当前供应商下尚未登记模型");
  await frame.getByTestId("provider-item-openai").click();
  await expect(frame.locator(".vxe-body--row").filter({ hasText: "gpt" }).first()).toBeVisible();
  expect(state.writes.some((item) => item.path.endsWith("/settings"))).toBe(true);
});

test("AI test submits bounded text generation with thinking and blocks unmatched media capabilities", async ({
  page,
}) => {
  const state = await aiManagementFixture(page, "playground");
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await expect(frame.getByTestId("test-type-image-generation")).toBeEnabled();
  await expect(frame.getByTestId("test-type-video-generation")).toBeEnabled();
  await frame.getByTestId("test-type-text").click();
  await expect(frame.getByTestId("test-type-text")).toHaveAttribute("aria-selected", "true");
  await frame.getByTestId("test-model").selectOption("gpt");
  await frame.getByTestId("test-thinking-enabled").check();
  await frame.getByTestId("test-max-output-tokens").fill("512");
  await frame.getByTestId("test-system-prompt").fill("回答要简洁");
  await frame.getByTestId("test-message-input").fill("生成一句欢迎语");
  await frame.getByTestId("run-test").click();
  await expect(frame.getByTestId("test-reasoning")).toContainText("先确认测试输入");
  await expect(frame.getByTestId("test-answer")).toContainText("普通请求测试成功");
  await expect(frame.getByText("openai", { exact: true })).toBeVisible();
  const write = state.writes.find((item) => item.path.endsWith("/completions"))?.body;
  expect(write).toMatchObject({
    maxOutputTokens: 512,
    thinkingEnabled: true,
    messages: [
      { role: "System", parts: [{ type: "text", text: "回答要简洁" }] },
      { role: "User", parts: [{ type: "text", text: "生成一句欢迎语" }] },
    ],
  });
  await frame.getByTestId("test-type-image-generation").click();
  await frame.getByTestId("test-message-input").fill("无可用路由时不发送生成请求");
  await expect(frame.getByTestId("media-submit")).toBeDisabled();
  expect(state.writes.filter((item) => item.path.endsWith("/media-tests"))).toHaveLength(0);

  await expect(frame.getByTestId("playground-inspector")).toBeVisible();
  await frame.getByTestId("toggle-inspector").click();
  await expect(frame.getByTestId("playground-inspector")).toBeHidden();
  await frame.getByTestId("toggle-inspector").click();
  await expect(frame.getByTestId("playground-inspector")).toBeVisible();

  await page.setViewportSize({ width: 1440, height: 960 });
  await page
    .locator(".desktop-window")
    .filter({ hasText: "AI 测试" })
    .getByRole("button", { name: "最大化" })
    .click();
  await page.waitForTimeout(300);
  for (const tabId of [
    "text",
    "vision",
    "translation",
    "embedding",
    "image-generation",
    "video-generation",
    "3d-generation",
  ]) {
    await frame.getByTestId(`test-type-${tabId}`).click();
    const heights = await frame.locator(".ai-test-page").evaluate(() => ({
      inner: window.innerHeight,
      rail: document.querySelector(".test-nav-rail")!.getBoundingClientRect().height,
      chat: document.querySelector(".chat-pane")!.getBoundingClientRect().height,
      sidebar: document.querySelector(".workspace-sidebar")!.getBoundingClientRect().height,
    }));
    expect(heights.inner).toBeGreaterThan(800);
    expect(Math.abs(heights.rail - heights.inner)).toBeLessThanOrEqual(1);
    expect(Math.abs(heights.chat - heights.inner)).toBeLessThanOrEqual(1);
    expect(Math.abs(heights.sidebar - heights.inner)).toBeLessThanOrEqual(1);
  }
});

test("streaming renders the first SSE frame while pending and abort isolates the next request", async ({
  page,
}) => {
  await installAiStreamingFixture(page);
  await aiManagementFixture(page, "playground");
  await page.goto("/");
  const { frame } = await openAiManagement(page, "playground");
  await frame.getByTestId("test-stream-enabled").check();
  await frame.getByTestId("test-thinking-enabled").check();
  await frame.getByTestId("test-message-input").fill("测试流式输出");
  await frame.getByTestId("run-test").click();
  await expect(frame.getByTestId("test-reasoning")).toContainText("先分析输入");
  await expect(frame.getByText("第一段", { exact: true })).toBeVisible();
  await expect(frame.getByTestId("stop-test")).toBeVisible();
  await frame.getByTestId("stop-test").click();
  await expect(frame.getByTestId("run-test")).toBeVisible();
  await page.waitForTimeout(1_400);
  await expect(frame.getByText("不应出现", { exact: false })).toHaveCount(0);

  await frame.getByTestId("test-message-input").fill("测试第二轮输出");
  await frame.getByTestId("run-test").click();
  const latestAnswer = frame.getByTestId("test-answer").last();
  await expect(latestAnswer).toContainText("新流");
  await expect(latestAnswer).not.toContainText("第一段");
  await expect(latestAnswer).not.toContainText("不应出现");
  await frame.getByTestId("stop-test").click();
});

test("settings manages local CLI engines, discovers catalogs and executes two-step extension review", async ({
  page,
}) => {
  const state = await aiManagementFixture(page, "settings");
  await page.goto("/");
  const { frame } = await openAiManagement(page, "settings");

  await expect(frame.getByTestId("cli-engine-list")).toBeVisible();
  await frame.getByTestId("cli-engine-item-agy").click();
  await expect(frame.getByTestId("selected-cli-pane")).toBeVisible();
  await expect(frame.getByTestId("cli-quota-list")).toContainText("86.0%");
  await expect(frame.getByTestId("cli-model-list")).toContainText("Gemini 2.5 Pro");
  await expect(frame.getByTestId("cli-extensions-list")).toContainText("codegraph");

  await frame.getByTestId("cli-extensions-list").getByRole("button", { name: "停用" }).click();
  const reviewDialog = frame.getByRole("dialog", { name: "确认停用 CLI 扩展" });
  await expect(reviewDialog).toContainText("codegraph");
  await reviewDialog.getByRole("button", { name: "确认执行" }).click();
  await expect(reviewDialog).not.toBeVisible();
  await expect(
    frame.getByTestId("cli-extensions-list").getByRole("button", { name: "启用" }),
  ).toBeVisible();

  await frame.getByTestId("cli-edit-setting").click();
  const configDialog = frame.getByRole("dialog", { name: "配置 Antigravity CLI" });
  await configDialog
    .getByLabel("可执行文件绝对路径覆盖（留空则自动探测）")
    .fill("/opt/mistyberry/bin/agy");
  await configDialog.getByRole("button", { name: "保存配置" }).click();
  await expect(configDialog).not.toBeVisible();

  const cliWrite = state.writes.filter((item) => item.path.endsWith("/settings")).at(-1)!;
  expect(cliWrite.body).toMatchObject({
    cliEngines: [
      { code: "agy", enabled: true, executablePath: "/opt/mistyberry/bin/agy" },
      { code: "codex", enabled: true, executablePath: null },
    ],
  });
});

test("invocations refreshes CLI quotas and adds the AI usage desktop widget", async ({ page }) => {
  const state = await aiManagementFixture(page, "invocations");
  await page.goto("/");
  const { frame } = await openAiManagement(page, "invocations");

  await expect(frame.getByTestId("usage-tab")).toHaveAttribute("aria-selected", "true");
  await expect(frame.getByTestId("today-billing-card")).toContainText("12.50");
  await expect(frame.getByTestId("today-billing-card")).toContainText("0.85");
  await expect(frame.getByTestId("alltime-billing-card")).toContainText("328.75");
  await expect(frame.getByTestId("alltime-billing-card")).toContainText("19.40");

  await expect(frame.getByTestId("cli-tab")).toHaveText("用量指南");
  await frame.getByTestId("cli-tab").click();
  await expect(frame.getByTestId("cli-tab")).toHaveAttribute("aria-selected", "true");
  const agyCard = frame.getByTestId("cli-quota-card-agy");
  await expect(agyCard).toContainText("86.0%");
  await expect(agyCard).toContainText("当日缓存 · 2026-12-24 09:05:00");
  await expect(agyCard).not.toContainText("北京时间");
  const codexCard = frame.getByTestId("cli-quota-card-codex");
  const agyBottom = await agyCard.evaluate((card) => card.getBoundingClientRect().bottom);
  expect(await codexCard.evaluate((card) => card.getBoundingClientRect().top)).toBeGreaterThan(
    agyBottom,
  );
  const pace = agyCard.locator(".cli-gauge-summary .cli-status-pill");
  await expect(pace).toHaveText("精打细算");
  await agyCard.getByRole("button", { name: /Gemini · 5h 额度/ }).click();
  await expect(agyCard.getByRole("meter")).toHaveAttribute("aria-valuetext", "86.0%");
  await expect(pace).toHaveText("节奏合适");

  await frame.getByTestId("refresh-cli-quotas").click();
  await expect(agyCard).toContainText("92.4%");
  await expect(agyCard.getByRole("meter")).toHaveAttribute("aria-valuetext", "92.4%");
  await expect(agyCard).not.toContainText("北京时间");
  expect(
    state.queries.some(
      (item) => item.path.endsWith("/usage/cli-quotas") && item.refresh === "true",
    ),
  ).toBe(true);

  await frame.getByTestId("toggle-usage-widget").click();
  await page.getByRole("dialog").getByRole("button", { name: "确认" }).click();
  await page
    .locator(".desktop-window")
    .filter({ hasText: "调用与用量" })
    .getByRole("button", { name: "最小化" })
    .click();

  const widgetFrame = page.frameLocator('iframe[aria-label="AI 余量与账单小组件"]');
  await expect(widgetFrame.getByTestId("ai-usage-widget")).toBeVisible({ timeout: 15_000 });
  await expect(widgetFrame.getByTestId("widget-today-amount")).toContainText("12.50");
  await expect(widgetFrame.locator("[title]")).toHaveCount(0);
  await expect(widgetFrame.getByTestId("widget-cli-prev-agy")).toHaveAccessibleName("上一个余量池");
  await expect(widgetFrame.getByTestId("widget-total-amount")).toContainText("328.75");
  await widgetFrame.getByTestId("widget-cli-agy").getByRole("meter").waitFor();
  await expect(widgetFrame.getByTestId("widget-cli-agy").getByRole("meter")).toContainText("62.4%");
  await expect(widgetFrame.getByTestId("widget-cli-agy").getByRole("meter")).toHaveAttribute(
    "data-tone",
    "yellow",
  );
  await expect(widgetFrame.getByTestId("widget-cli-reset-agy")).toContainText("距重置");
  await expect(widgetFrame.getByTestId("widget-cli-active-agy")).toHaveText("Gemini 周");
  await expect(widgetFrame.getByTestId("widget-cli-codex").getByRole("meter")).toHaveAttribute(
    "data-tone",
    "cyan",
  );
  await expect(widgetFrame.getByTestId("widget-cli-reset-codex")).toContainText("距重置");

  await widgetFrame.getByTestId("widget-cli-prev-agy").click();
  await expect(widgetFrame.getByTestId("widget-cli-agy").getByRole("meter")).toContainText("86.0%");
  await expect(widgetFrame.getByTestId("widget-cli-agy").getByRole("meter")).toHaveAttribute(
    "data-tone",
    "green",
  );
  await expect(widgetFrame.getByTestId("widget-cli-active-agy")).toHaveText("Gemini 5h");

  await widgetFrame.getByTestId("widget-cli-prev-agy").click();
  await expect(widgetFrame.getByTestId("widget-cli-agy").getByRole("meter")).toContainText("0.0%");
  await expect(widgetFrame.getByTestId("widget-cli-agy").getByRole("meter")).toHaveAttribute(
    "data-tone",
    "red",
  );
  await expect(widgetFrame.getByTestId("widget-cli-reset-agy")).toContainText("距重置");
  await expect(widgetFrame.getByTestId("widget-cli-active-agy")).toHaveText("Claude/GPT 周");

  await widgetFrame.getByTestId("widget-cli-next-agy").click();
  await expect(widgetFrame.getByTestId("widget-cli-agy").getByRole("meter")).toContainText("86.0%");

  await widgetFrame.getByTestId("widget-cli-agy").locator(".gauge-dial-trigger").click();
  const detailFrame = page.frameLocator('iframe[aria-label="AI 余量与账单详情"]');
  await expect(detailFrame.getByTestId("ai-usage-widget")).toBeVisible({ timeout: 15_000 });
  await expect(detailFrame.getByTestId("widget-cli-active-agy")).toHaveText("Gemini 5h");
  await expect(detailFrame.getByTestId("widget-cli-agy").getByRole("meter")).toContainText("86.0%");

  await detailFrame.getByTestId("widget-refresh").click();
  await expect(detailFrame.getByTestId("widget-cli-agy").getByRole("meter")).toContainText("92.4%");
  await expect(widgetFrame.getByTestId("widget-cli-agy").getByRole("meter")).toContainText("92.4%");
});
