import { fileURLToPath } from "node:url";
import { expect, test, type Page } from "@playwright/test";
import { fixtureCatalog, installSessionRoutes, json, primary } from "./helpers/session";
import type { BudgetPolicy } from "../apps/shell/src/features/aiAdmin/budgets";

test.afterEach(async ({ page }) => {
  expect((await page.pageErrors()).map((error) => error.message)).toEqual([]);
});

async function openAiWindow(page: Page, admin: boolean, elevated = admin, settings = false) {
  const name = settings ? "AI 配置" : "调用与用量";
  await page.addInitScript(() => {
    if (window === window.top) sessionStorage.setItem("harbor-desktop-session", "browser-fixture");
  });
  await installSessionRoutes(page);
  await page.route("**/api/desktop/storage/mutate", (route) => json(route, { items: [] }));
  const id = settings ? "ai-settings" : "ai-invocations";
  const apps = [
    {
      ...fixtureCatalog.apps[0]!,
      id,
      name,
      aiManagement: settings ? "settings" : "invocations",
      permissions: [settings ? "ai.settings/read" : "ai.invocation/read"],
      optionalPermissions: settings ? ["ai.model/read", "ai.settings/edit"] : ["ai.usage/read"],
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
