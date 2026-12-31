import { request as httpRequest } from "node:http";
import { fileURLToPath } from "node:url";
import { expect, test, type Page } from "@playwright/test";
import { fixtureCatalog, installSessionRoutes, json, primary } from "./helpers/session";
import type { BudgetPolicy } from "../apps/shell/src/features/aiAdmin/budgets";

test.afterEach(async ({ page }) => {
  expect((await page.pageErrors()).map((error) => error.message)).toEqual([]);
});

async function openAiWindow(
  page: Page,
  admin: boolean,
  elevated = admin,
  settings = false,
  playground = false,
  englishDark = false,
) {
  const name = playground ? "AI 测试" : settings ? "AI 配置" : "调用与用量";
  await page.addInitScript(() => {
    if (window === window.top) sessionStorage.setItem("harbor-desktop-session", "browser-fixture");
  });
  await installSessionRoutes(page);
  if (englishDark) {
    const valueJson = JSON.stringify({
      themeMode: "dark",
      timeZoneId: "Asia/Shanghai",
      accentColor: "#7c3aed",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: ["ai-settings"],
      version: 1,
    });
    await page.route("**/api/desktop/storage", (route) =>
      json(route, {
        entries: [{ appId: "__desktop__", key: "desktop-preferences:v1", valueJson }],
      }),
    );
  }
  await page.route("**/api/desktop/storage/mutate", (route) => json(route, { items: [] }));
  const id = playground ? "ai-playground" : settings ? "ai-settings" : "ai-invocations";
  const apps = [
    {
      ...fixtureCatalog.apps[0]!,
      id,
      name,
      aiManagement: playground ? "playground" : settings ? "settings" : "invocations",
      permissions: [
        playground ? "ai.model/read" : settings ? "ai.settings/read" : "ai.invocation/read",
      ],
      optionalPermissions: playground
        ? [
            "ai.embedding/invoke",
            "ai.invocation/invoke",
            "ai.media-test/create",
            "ai.media-test/read",
          ]
        : settings
          ? ["ai.model/read", "ai.settings/edit"]
          : ["ai.usage/read"],
      defaultSize: { width: 1120, height: 640 },
    },
    {
      ...fixtureCatalog.apps[0]!,
      id: "harbor-mind",
      name: "主脑",
      entryUrl: "http://127.0.0.1:5681/mind/",
    },
  ];
  await page.route("**/api/desktop/catalog**", (route) => json(route, { apps }));
  await page.route("**/api/identity/auth/desktop-catalog**", (route) => json(route, { apps }));
  await page.route(
    /\/api\/(?:desktop\/(?:presence|companion\/snapshot)|ai\/jobs|audit\/exports)/,
    (route) => json(route, { items: [] }),
  );
  await page.route("**/api/auth/me", (route) =>
    json(route, {
      ...primary,
      isAdmin: admin,
      preferredLocale: englishDark ? "en-US" : "zh-CN",
      allowSudo: admin,
      sudoActive: elevated,
      sudoExpiresAtMs: elevated ? Date.now() + 300000 : null,
      totpEnabled: false,
      allowedAppIds: apps.map((a) => a.id),
    }),
  );
  await page.route("http://127.0.0.1:5681/**", (route) => {
    const path = new URL(route.request().url()).pathname;
    if (path !== "/" && !/^\/assets\/[\w.-]+$/.test(path)) return route.abort();
    const asset = path === "/" ? "/index.html" : path;
    return route.fulfill({
      path: fileURLToPath(new URL(`../../apps/system/${id}/web/dist${asset}`, import.meta.url)),
      headers: {
        "Access-Control-Allow-Origin": "*",
        "Cross-Origin-Resource-Policy": "cross-origin",
        "Cross-Origin-Embedder-Policy": "require-corp",
      },
    });
  });
  await page.route("**/api/system/ai/config", (route) =>
    json(route, { providers: [], models: [], cliEngines: [] }),
  );
  await page.route("**/api/system/ai/invocations", (route) =>
    json(route, { items: [], totalCostDecimal: "0" }),
  );
  await page.route("**/api/system/ai/cli/**", (route) => json(route, { items: [], engines: [] }));
  await page.route("**/api/system/secrets**", (route) => json(route, { items: [] }));
  await page.route("**/api/apps/harbor-mind/overview**", (route) =>
    json(route, {
      persona: {
        brainCoreMode: "hybrid",
        voiceEnabled: false,
        moodPhrase: "",
        curfewEnabled: false,
      },
      modulators: [],
      physicalGate: {
        throttled: false,
        acousticCurfewActive: false,
        effectiveMaxOutputTokens: 4096,
      },
      activeConversation: { conversationId: "1", title: "测试" },
      turns: [],
    }),
  );
  await page.goto("/");
  if (settings) {
    await page.getByRole("button", { name, exact: true }).dblclick();
  } else {
    await page.getByRole("button", { name: "开始菜单", exact: true }).click();
    await page.locator(".start-app").filter({ hasText: name }).click();
  }
  const win = page.locator(`.desktop-window[aria-label="${name}"]`);
  await expect(win).toBeVisible();
  await expect(win.locator(".window-titlebar").getByText("设置限额")).toHaveCount(0);
  const frame = win.frameLocator("iframe");
  await expect(frame.getByRole("tab").first()).toBeVisible({ timeout: 12000 });
  return frame;
}

test("管理员从收起的用量侧栏保存限额，命令面板回读，处理版本冲突并确认删除", async ({ page }) => {
  let policies: BudgetPolicy[] = [];
  let conflict = false;
  let verified = false;
  await page.route("**/api/system/ai/budgets**", async (route) => {
    const request = route.request();
    if (request.method() === "GET") return json(route, policies);
    expect(verified).toBe(true);
    if (request.method() === "DELETE") {
      const params = new URL(request.url()).searchParams;
      expect(params.get("scopeKey")).toBe("app:harbor-mind");
      expect(params.get("updatedAtMs")).toBe("2");
      policies = [];
    } else {
      expect(request.method()).toBe("PUT");
      const policy = request.postDataJSON() as BudgetPolicy;
      if (conflict) {
        expect(policy.updatedAtMs).toBe(1);
        policies = [{ ...policy, dailyLimitUsd: "5", updatedAtMs: 2 }];
        return json(route, { error: "ai_budget_changed" }, 409);
      }
      expect(request.headers()["if-none-match"]).toBe("*");
      expect(policy).toEqual({
        scopeKey: "app:harbor-mind",
        dailyLimitUsd: "1.25",
        maxOutputTokens: 2048,
        maxConcurrency: 2,
        updatedAtMs: 0,
      });
      policies = [{ ...policy, updatedAtMs: 1 }];
    }
    return route.fulfill({ status: 204 });
  });
  await page.route("**/api/auth/sudo", (route) => {
    verified = true;
    return json(route, {
      isAdmin: true,
      allowSudo: true,
      sudoActive: true,
      sudoExpiresAtMs: Date.now() + 300000,
    });
  });
  const frame = await openAiWindow(page, true, false);
  const limits = frame.getByRole("tab", { name: "设置限额" });
  await expect(limits).toBeVisible();
  await frame.getByRole("button", { name: "收起侧栏" }).click();
  await expect(frame.getByRole("button", { name: "展开侧栏" })).toBeVisible();
  await limits.click();
  const save = page.getByRole("button", { name: "保存", exact: true });
  await expect(save).toBeDisabled();
  await page.getByLabel("适用范围").selectOption("app");
  await page.getByRole("combobox", { name: "选择应用" }).selectOption("harbor-mind");
  const usd = page.getByPlaceholder("0.00");
  await usd.fill("0");
  await expect(page.getByText(/预算为 0/)).toBeVisible();
  await usd.fill("1.25");
  await page.getByLabel("单次输出 Token 上限").fill("2048");
  await page.getByLabel("最大并发数").fill("2");
  await save.click();
  const sudo = page.getByTestId("sudo-elevation-modal");
  await expect(sudo).toBeVisible();
  expect(policies).toHaveLength(0);
  await sudo.locator("input[type=password]").fill("fixture");
  await page.getByRole("button", { name: "验证并提权" }).click();
  await expect(usd).toBeHidden();
  await expect(frame.getByRole("tab").first()).toHaveAttribute("aria-selected", "true");
  expect(verified).toBe(true);
  await page.keyboard.press("Control+k");
  await page.getByRole("combobox", { name: "搜索应用与命令" }).fill("限额");
  await page.getByText("AI 设置限额", { exact: true }).click();
  await page.getByLabel("已设置的限额").selectOption("app:harbor-mind");
  await expect(usd).toHaveValue("1.25");
  conflict = true;
  await usd.fill("3");
  await save.click();
  await page.getByRole("button", { name: "重新加载" }).click();
  await expect(usd).toHaveValue("5");
  await usd.fill("");
  await page.getByRole("button", { name: "删除限额" }).click();
  const confirm = page.getByRole("button", { name: "确认删除" });
  await confirm.click();
  await expect(confirm).toBeHidden();
  expect(policies).toHaveLength(0);
});

test("普通用户没有侧栏或命令面板限额入口", async ({ page }) => {
  const frame = await openAiWindow(page, false);
  await expect(frame.getByRole("tab", { name: "设置限额" })).toHaveCount(0);
  await expect(frame.getByRole("tab", { name: "路由记录" })).toHaveCount(0);
  await page.keyboard.press("Control+k");
  await page.getByRole("combobox", { name: "搜索应用与命令" }).fill("限额");
  await expect(page.getByText("AI 设置限额", { exact: true })).toHaveCount(0);
});

test("AI 配置侧栏回读长账号和带分隔符的任务，读取失败时不能提交", async ({ page }) => {
  const policy = {
    dailyLimitUsd: "0.001",
    maxOutputTokens: 1024,
    maxConcurrency: 1,
    updatedAtMs: 10,
  };
  let fail = true;
  await page.route("**/api/system/ai/budgets", (route) => {
    expect(route.request().method()).toBe("GET");
    if (fail) return json(route, {}, 503);
    return json(
      route,
      ["account:9223372036854775807", "task:harbor-mind:export:1"].map((scopeKey) => ({
        ...policy,
        scopeKey,
      })),
    );
  });
  const frame = await openAiWindow(page, true, true, true);
  const limits = frame.getByRole("tab", { name: "设置限额" });
  await expect(limits).toBeVisible();
  await limits.click();
  await expect(page.getByText(/读取限额失败/)).toBeVisible();
  const save = page.getByRole("button", { name: "保存", exact: true });
  await expect(save).toBeDisabled();
  fail = false;
  await page.getByRole("button", { name: "重新加载" }).click();
  const list = page.getByLabel("已设置的限额");
  await list.selectOption("account:9223372036854775807");
  await expect(page.getByLabel("账号 ID")).toHaveValue("9223372036854775807");
  await list.selectOption("task:harbor-mind:export:1");
  await expect(page.getByLabel("任务 ID")).toHaveValue("export:1");
  await expect(page.getByPlaceholder("0.00")).toHaveValue("0.001");
  await expect(save).toBeEnabled();
});

test("能力路由保存、回读及版本冲突不覆盖变更", async ({ page }) => {
  let saved: Record<string, unknown> | undefined;
  const key = "decision/local/local.exact/1";
  await page.route("**/api/system/ai/routing", (route) => {
    if (route.request().method() === "GET")
      return json(route, {
        accountId: "9007199254740993",
        channels: [
          { key, capability: "decision", priceUsd: 0, unit: "call" },
          {
            key: "decision/local/local.scope-zh/2",
            capability: "decision",
            purposes: ["playground", "preference-scope"],
            priceUsd: 0,
            unit: "call",
          },
        ],
        policies: saved ? [saved] : [],
      });
    const p = route.request().postDataJSON();
    if (saved) return route.fulfill({ status: 409, json: { error: "ai_policy_changed" } });
    saved = { ...p, revision: 1 };
    return json(route, saved);
  });
  const frame = await openAiWindow(page, true, true, true);
  const tab = frame.getByRole("tab", { name: "能力路由" });
  await tab.click();
  const choices = page.getByRole("combobox", { name: "首选渠道" }).locator("option");
  await expect(choices).toHaveCount(2);
  await page.getByRole("combobox", { name: "应用", exact: true }).selectOption("harbor-mind");
  await expect(choices).toHaveCount(1);
  await expect(page.getByLabel("用途", { exact: true })).toHaveValue("card-order");
  await page.getByRole("button", { name: "保存", exact: true }).click();
  await expect
    .poll(() => saved)
    .toMatchObject({
      appId: "harbor-mind",
      accountId: "9007199254740993",
      purpose: "card-order",
      revision: 1,
      channels: [key],
      allowTasks: false,
      allowRemote: false,
      maximumUsd: 0,
    });
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await tab.press("Enter");
  await page.getByRole("combobox", { name: "策略", exact: true }).selectOption("0");
  await page.getByLabel("启用策略").uncheck();
  await page.getByRole("button", { name: "保存", exact: true }).click();
  await expect(page.getByText(/策略已更改/)).toBeVisible();
  await page.getByRole("button", { name: "重新加载" }).click();
  await page.getByRole("combobox", { name: "策略", exact: true }).selectOption("0");
  await expect(page.getByLabel("启用策略")).toBeChecked();
});
test("试验场预览不执行，合成样例只发送一次", async ({ page }) => {
  let calls = 0;
  await page.route("**/api/system/ai/routing/test**", (route) => {
    const preview = route.request().url().endsWith("?preview=1");
    if (!preview) calls++;
    expect(route.request().postDataJSON()).toMatchObject({
      purpose: "playground",
      localOnly: true,
      maximumUsd: 0,
      query: "这次用英文",
    });
    return json(route, {
      status: preview ? "preview" : "abstained",
      ids: [],
      model: "local.exact",
      version: "1",
      durationMs: 3,
      policyVersion: 2,
      costUsd: 0,
    });
  });
  const frame = await openAiWindow(page, true, true, false, true);
  await frame.getByRole("tab", { name: "路由试验" }).click();
  await page.getByRole("button", { name: "预览选路" }).click();
  await expect(page.locator("output").filter({ hasText: "preview" })).toBeVisible();
  expect(calls).toBe(0);
  await page.getByRole("button", { name: "运行样例" }).click();
  await expect(page.locator("output").filter({ hasText: "abstained" })).toContainText(
    "local.exact",
  );
  expect(calls).toBe(1);
});
test("用量侧栏按能力过滤未确认费用", async ({ page }) => {
  await page.route("**/api/system/ai/routing/usage**", (route) =>
    json(
      route,
      route.request().url().endsWith("=rerank")
        ? [
            {
              id: "301",
              app: "app:ai-playground",
              account: "21",
              purpose: "playground",
              capability: "rerank",
              model: "demo",
              version: "1",
              revision: 4,
              location: "online",
              attempt: 1,
              status: "unconfirmed",
              error: "ai_timeout",
              cost: "0.02",
              durationMs: 500,
              units: 2,
              unit: "candidate",
              createdAtMs: 1000,
            },
          ]
        : [],
    ),
  );
  const frame = await openAiWindow(page, true);
  await frame.getByRole("tab", { name: "路由记录" }).click();
  await expect(page.getByText("暂无路由记录")).toBeVisible();
  await page.getByRole("combobox", { name: "能力", exact: true }).selectOption("rerank");
  await expect(page.locator("article").filter({ hasText: "ai_timeout" })).toContainText(
    "预占 0.02 USD",
  );
});

if (process.env.HARBOR_ROUTING_SOCKET) {
  test("CandidateRoutingBrowser 三个系统应用共享真实内核的同一条决策回执", async ({ context }) => {
    await context.route("**/api/system/ai/routing**", async (route) => {
      const r = route.request();
      const url = new URL(r.url());
      const result = await new Promise<{ status: number; body: string }>((resolve, reject) => {
        const req = httpRequest(
          {
            socketPath: process.env.HARBOR_ROUTING_SOCKET,
            path: url.pathname + url.search,
            method: r.method(),
          },
          (resp) => {
            let body = "";
            resp.setEncoding("utf8");
            resp.on("data", (part) => {
              body += part;
            });
            resp.on("end", () => resolve({ status: resp.statusCode ?? 500, body }));
            resp.on("error", reject);
          },
        );
        req.on("error", reject);
        req.end(r.postData() ?? undefined);
      });
      await route.fulfill({ ...result, contentType: "application/json" });
    });
    const settings = await context.newPage();
    async function savePolicy(enabled: boolean) {
      const saved = settings.waitForResponse(
        (r) => r.url().endsWith("/api/system/ai/routing") && r.request().method() === "PUT",
      );
      await settings.getByRole("button", { name: "保存", exact: true }).click();
      const response = await saved;
      expect(response.status()).toBe(200);
      expect(await response.json()).toMatchObject({ appId: "ai-playground", enabled });
      await expect(settings.getByRole("dialog")).toHaveCount(0);
    }
    const config = await openAiWindow(settings, true, true, true);
    const tab = config.getByRole("tab", { name: "能力路由" });
    await tab.click();
    await expect(settings.getByRole("combobox", { name: "首选渠道" })).toHaveValue(
      "decision/local/local.exact/1",
    );
    const online = process.env.HARBOR_ONLINE_DECISION === "1";
    const cpu = !!process.env.HARBOR_DECISION_STAGE && !online;
    if (online) {
      const primary = settings.getByRole("combobox", { name: "首选渠道" });
      const option = primary.locator("option").filter({ hasText: "结构化输出" });
      await primary.selectOption((await option.getAttribute("value"))!);
      const save = settings.getByRole("button", { name: "保存", exact: true });
      await expect(save).toBeDisabled();
      await settings.getByLabel("渠道单次预占").fill("0.1");
      await settings.getByLabel("单次上限").fill("0.1");
      await settings.getByLabel("允许线上渠道").check();
      await expect(save).toBeDisabled();
      await settings.getByLabel("已验证该模型").check();
      await expect(save).toBeEnabled();
    } else if (cpu) {
      await settings
        .getByRole("combobox", { name: "首选渠道" })
        .selectOption("decision/local/local.scope-zh/2");
    }
    await savePolicy(true);
    const playground = await context.newPage();
    const sample = await openAiWindow(playground, true, true, false, true);
    await sample.getByRole("tab", { name: "路由试验" }).click();
    if (online) {
      await playground.getByLabel("允许线上渠道").check();
      await playground.getByLabel("单次上限").fill("0.1");
    }
    await playground.getByRole("button", { name: "预览选路" }).click();
    const output = playground.getByRole("dialog").locator("output");
    await expect(output).toContainText("preview");
    await playground.getByRole("button", { name: "运行样例" }).click();
    await expect(output).toContainText(cpu || online ? "success" : "abstained");
    if (online) {
      await expect(output).toContainText("once");
      await expect(output).toContainText("online sample structured-");
      await expect(output).toContainText("0.000116 USD");
    } else if (cpu) {
      await expect(output).toContainText("once");
      await expect(output).toContainText("local.scope-zh 2");
    }
    const id = (await output.innerText()).match(/\d{10,}/)?.[0];
    expect(id).toBeTruthy();
    const inv = await context.newPage();
    const ledger = await openAiWindow(inv, true);
    await ledger.getByRole("tab", { name: "路由记录" }).click();
    const record = inv.getByRole("dialog").locator("article");
    await expect(record).toHaveCount(1);
    await expect(record).toContainText(id!);
    await expect(record).toContainText(
      online ? "sample structured-" : cpu ? "local.scope-zh 2" : "ai_abstained",
    );
    await tab.click();
    await settings.getByRole("combobox", { name: "策略", exact: true }).selectOption("0");
    await settings.getByLabel("启用策略").uncheck();
    await savePolicy(false);
    await playground.getByRole("button", { name: "运行样例" }).click();
    await expect(output).toContainText("no_route");
  });
}

test("英文深色模式下可用键盘打开策略并安全取消", async ({ page }) => {
  await page.route("**/api/system/ai/routing", (route) =>
    json(route, {
      accountId: "123",
      policies: [],
      channels: [
        { key: "decision/local/local.exact/1", capability: "decision", priceUsd: 0, unit: "call" },
      ],
    }),
  );
  const frame = await openAiWindow(page, true, true, true, false, true);
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
  await frame.getByRole("tab", { name: "Capability routing" }).press("Enter");
  const dialog = page.getByRole("dialog");
  await expect(dialog.getByRole("combobox", { name: "Primary channel" })).toHaveValue(
    "decision/local/local.exact/1",
  );
  await expect(dialog.getByRole("checkbox", { name: "Allow online" })).not.toBeChecked();
  await dialog.getByRole("button", { name: "Cancel", exact: true }).press("Enter");
  await expect(dialog).toHaveCount(0);
});
