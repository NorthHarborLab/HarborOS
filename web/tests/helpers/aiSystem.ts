import { fileURLToPath } from "node:url";
import { expect, type Page } from "@playwright/test";
import { fixtureCatalog, installSessionRoutes, json, primary } from "./session";

export async function openAiWindow(
  page: Page,
  admin: boolean,
  elevated = admin,
  settings = false,
  playground = false,
  englishDark = false,
) {
  const name = playground ? "AI 测试" : settings ? "AI 配置" : "调用与用量";
  await page.addInitScript(() => {
    if (window === window.top) sessionStorage.setItem("mistyberry-desktop-session", "browser-fixture");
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
      mbpkgBackend: settings,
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
      id: "mistyberry-mind",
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
      path: fileURLToPath(new URL(`../../../apps/system/${id}/web/dist${asset}`, import.meta.url)),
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
  await page.route("**/api/apps/mistyberry-mind/overview**", (route) =>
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
