import { chromium, expect } from "@playwright/test";
import { resolve } from "node:path";
import { loadConfigFromFile } from "vite";
import { resolveApplication } from "./application-catalog.mjs";

export default async function prepareLayoutModules(config) {
  const names = JSON.parse(process.env.MISTYBERRY_LAYOUT_APPS ?? "[]");
  if (!Array.isArray(names) || names.length > 3 || names.some((name) => typeof name !== "string"))
    throw new Error("Layout warmup requires at most three module names");
  if (!names.length) return;
  const browser = await chromium.launch(config.projects[0]?.use.launchOptions);
  try {
    for (const name of names) {
      const app = resolveApplication(name);
      const loaded = await loadConfigFromFile(
        { command: "serve", mode: "development" },
        resolve(app.directory, "vite.config.ts"),
        app.directory,
      );
      const port = loaded?.config.server?.port;
      if (!Number.isInteger(port) || port < 1 || port > 65535)
        throw new Error(`${name}: layout warmup requires an explicit Vite server port`);
      const page = await browser.newPage();
      try {
        const url = `http://127.0.0.1:${port}/`;
        await expect
          .poll(
            async () => {
              try {
                const response = await page.request.get(url, { timeout: 5_000 });
                const available = response.ok();
                await response.dispose();
                return available;
              } catch {
                return false;
              }
            },
            { timeout: 120_000, message: `${name}: waiting for the Vite development server` },
          )
          .toBe(true);
        const response = await page.goto(url, {
          waitUntil: "domcontentloaded",
          timeout: 120_000,
        });
        if (!response?.ok()) throw new Error(`${name}: development entry is unavailable`);
        await page.locator("#app[data-v-app] > *").first().waitFor({
          state: "visible",
          timeout: 120_000,
        });
        await page.waitForLoadState("networkidle", { timeout: 120_000 });
        console.log(`Prepared layout module: ${name}`);
      } finally {
        await page.close();
      }
    }
  } finally {
    await browser.close();
  }
}
