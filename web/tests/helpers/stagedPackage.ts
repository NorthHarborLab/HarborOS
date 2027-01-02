import { expect, test, type Page } from "@playwright/test";
import { existsSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { installSession, json, primary } from "./session";

const stage = process.env.MISTYBERRY_STAGE_PARENT;

export async function openStagedPackage(page: Page, id: string, windowMode = false) {
  test.skip(!stage || !existsSync(join(stage, id, "manifest.json")), "Missing staged " + id);
  const external = id.startsWith("mistyberry-");
  await installSession(page);
  const pkg = join(stage!, id);
  const manifest = JSON.parse(readFileSync(join(pkg, "manifest.json"), "utf8"));
  const packageOrigin = "http://127.0.0.1:18082";
  const prefix = `${packageOrigin}/packages/${id}/${manifest.version}/`;
  const app = {
    ...manifest,
    kind: external ? "package" : "system",
    mbpkgBackend: !!manifest.backend,
    showOnDesktopByDefault: true,
    protocolVersion: 1,
    entryUrl: prefix + "index.html",
    permissions: external ? [] : manifest.capabilities.slice(0, 1),
    optionalPermissions: external ? [] : manifest.capabilities.slice(1),
    hostMonitor: id === "host-monitor",
    hostLogs: id === "host-logs",
    ...(id === "ai-invocations" ? { aiManagement: "invocations" } : {}),
  };
  await page.route("**/desktop-config.json", (route) =>
    json(route, { osName: "MistyBerry", packageOrigin, devPreviewOrigin: "http://127.0.0.1:18083" }),
  );
  await page.route("**/api/auth/me", (route) =>
    json(route, { ...primary, isAdmin: false, allowedAppIds: [id] }),
  );
  await page.route("**/api/desktop/catalog**", (route) => json(route, { apps: [app] }));
  await page.route(prefix + "**", async (route) => {
    const path = new URL(route.request().url()).pathname.slice(new URL(prefix).pathname.length);
    if (!/^(index\.html|assets\/[\w.-]+)$/.test(path)) return route.abort();
    await route.fulfill({
      path: join(pkg, "web", path),
      headers: {
        "Access-Control-Allow-Origin": "*",
        "Cross-Origin-Resource-Policy": "cross-origin",
        "Cross-Origin-Embedder-Policy": "require-corp",
      },
    });
  });
  await page.route("**/api/system/events/stream**", (route) => route.fulfill({ status: 404 }));
  await page.route("**/api/desktop/events/stream**", (route) => route.fulfill({ status: 404 }));
  await page.route("**/api/desktop/presence", (route) => json(route, {}));
  await page.route("**/api/desktop/companion/snapshot", (route) => json(route, {}));
  await page.route("**/api/ai/jobs**", (route) => json(route, { items: [] }));
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeVisible();
  if (windowMode) {
    await page.getByRole("button", { name: "开始菜单", exact: true }).click();
    await page.locator(`.start-app[data-app-id="${id}"]`).click();
    return page.frameLocator(".desktop-window iframe");
  }
  await page.locator(".desktop-grid").click({ button: "right", position: { x: 650, y: 400 } });
  await page.getByRole("menuitem", { name: "添加小组件" }).click();
  await page.getByRole("button", { name: "添加", exact: true }).click();
  return page.frameLocator(".widget-card iframe");
}
