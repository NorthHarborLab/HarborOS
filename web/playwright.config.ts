import { defineConfig, devices } from "@playwright/test";
import { existsSync } from "node:fs";

const configuredChrome = process.env.MISTYBERRY_TEST_CHROME;
const systemChrome = "/opt/google/chrome/chrome";
const executablePath = configuredChrome ?? (existsSync(systemChrome) ? systemChrome : undefined);
const webServerCommand = process.env.MISTYBERRY_TEST_WEB_SERVER_COMMAND ?? "corepack pnpm dev:all";
const baseURL = process.env.MISTYBERRY_TEST_BASE_URL ?? "http://127.0.0.1:5680";

export default defineConfig({
  globalSetup: process.env.MISTYBERRY_LAYOUT_APPS ? "./scripts/prepare-layout-modules.mjs" : undefined,
  testDir: "./tests",
  outputDir: "test-results",
  fullyParallel: false,
  forbidOnly: true,
  retries: 0,
  reporter: [["list"], ["html", { open: "never", outputFolder: "playwright-report" }]],
  use: {
    baseURL,
    screenshot: "only-on-failure",
    trace: "retain-on-failure",
    viewport: { width: 1440, height: 900 },
    launchOptions: { executablePath, ignoreDefaultArgs: ["--hide-scrollbars"] },
  },
  projects: [{ name: "chromium", use: { ...devices["Desktop Chrome"] } }],
  webServer: {
    command: webServerCommand,
    url: baseURL,
    reuseExistingServer: process.env.MISTYBERRY_TEST_WEB_SERVER_COMMAND === undefined,
    timeout: 120_000,
  },
});
