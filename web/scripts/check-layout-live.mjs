import { chromium } from "@playwright/test";
import { createHash, X509Certificate } from "node:crypto";
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { resolve } from "node:path";
import readline from "node:readline";
import { discoverApplications, desktopRoot } from "./application-catalog.mjs";

// 凭据只从标准输入读取, 不写进检查结果、截图名称或浏览器追踪。
console.log("Waiting for live environment configuration on stdin");
const input = readline.createInterface({ input: process.stdin, terminal: false });
const configuration = JSON.parse((await input[Symbol.asyncIterator]().next()).value);
input.close();
const origin = new URL(configuration.origin);
if (!["https:", "http:"].includes(origin.protocol) || origin.username || origin.password) {
  throw new Error("A plain HTTP(S) origin is required");
}
const args = ["--no-sandbox", "--disable-dev-shm-usage"];
if (configuration.caFile) {
  const certificate = new X509Certificate(readFileSync(configuration.caFile));
  const pin = createHash("sha256")
    .update(certificate.publicKey.export({ format: "der", type: "spki" }))
    .digest("base64");
  args.push(`--ignore-certificate-errors-spki-list=${pin}`);
}
const output = resolve(
  configuration.outputDirectory ?? resolve(desktopRoot, ".artifacts/layout-live"),
);
mkdirSync(output, { recursive: true });
const browser = await chromium.launch({
  headless: true,
  executablePath: process.env.MISTYBERRY_TEST_CHROME ?? "/opt/google/chrome/chrome",
  args,
});
const context = await browser.newContext({
  viewport: { width: 1920, height: 900 },
  ...(configuration.timezone ? { timezoneId: configuration.timezone } : {}),
});
const page = await context.newPage();
page.setDefaultTimeout(30_000);
const results = configuration.resumeFrom
  ? JSON.parse(readFileSync(configuration.resumeFrom, "utf8")).results.filter(
      (result) => result.passed,
    )
  : [];
const errors = [];
page.on("pageerror", (error) => errors.push(error.message.split("\n")[0]));
const save = () =>
  writeFileSync(resolve(output, "summary.json"), JSON.stringify({ results, errors }, null, 2));

try {
  await page.goto(origin.origin, { waitUntil: "domcontentloaded" });
  await page.getByLabel("用户名或邮箱").fill(configuration.username);
  await page.locator("#login-password").fill(configuration.password);
  delete configuration.password;
  await page.getByRole("button", { name: "登录", exact: true }).click();
  await page.locator("#login-password").waitFor({ state: "hidden", timeout: 45_000 });
  await page.locator(".desktop-grid").waitFor();
  await page.waitForTimeout(2000);
  const packages = await page.evaluate(async () => {
    const headers = {
      Authorization: "Bearer " + sessionStorage.getItem("mistyberry-desktop-session"),
    };
    const items = [];
    for (let offset = 0; ; offset += 100) {
      const response = await fetch(`/api/packages/desktop-packages?offset=${offset}&limit=100`, {
        headers,
      });
      if (!response.ok) throw new Error(`Package list HTTP ${response.status}`);
      const result = await response.json();
      items.push(
        ...result.items.map(({ appId, name, version, installed, enabled }) => ({
          appId,
          name,
          version,
          installed,
          enabled,
        })),
      );
      if (items.length >= result.total) return items;
    }
  });

  for (const application of discoverApplications()) {
    const expected = JSON.parse(
      readFileSync(resolve(application.directory, "package.json"), "utf8"),
    );
    const installed = packages.find((item) => item.appId === application.id);
    const previousIndex = results.findIndex((result) => result.id === application.id);
    if (previousIndex >= 0) {
      const previous = results[previousIndex];
      if (
        previous.expectedVersion === expected.version &&
        installed?.version === expected.version
      ) {
        previous.reused = true;
        console.log(JSON.stringify({ id: previous.id, passed: true, reused: true }));
        continue;
      }
      results.splice(previousIndex, 1);
    }
    const result = {
      id: application.id,
      expectedVersion: expected.version,
      installedVersion: installed?.version,
      layouts: [],
      passed: false,
    };
    results.push(result);
    try {
      if (!installed?.installed || !installed.enabled || installed.version !== expected.version) {
        throw new Error("Installed package does not match the source release");
      }
      await page.setViewportSize({ width: 1920, height: 900 });
      let menu = page.getByRole("region", { name: "开始菜单", exact: true });
      if (!(await menu.isVisible())) {
        await page.getByRole("button", { name: "开始菜单", exact: true }).click();
      }
      menu = page.getByRole("region", { name: "开始菜单", exact: true });
      await menu.locator(".start-categories > button").first().click();
      const launcher = menu
        .locator(`.start-app[data-app-id=${JSON.stringify(application.id)}]`)
        .first();
      if (await launcher.count()) {
        await launcher.click();
      } else {
        // 系统应用可能只出现在命令面板, 仍通过真实授权入口打开。
        await page.getByRole("button", { name: "开始菜单", exact: true }).click();
        await page.keyboard.press("Control+k");
        await page
          .getByRole("combobox", { name: "搜索应用与命令", exact: true })
          .fill(application.id);
        await page.getByRole("option").first().click();
      }
      const iframe = page.locator(
        `iframe[src*="/packages/${application.id}/${expected.version}/"]`,
      );
      await iframe.waitFor();
      const win = iframe.locator("xpath=ancestor::section[contains(@class,'desktop-window')][1]");
      await win.dispatchEvent("pointerdown", { button: 0 });
      if (await win.getByRole("button", { name: "最大化", exact: true }).count()) {
        await win.getByRole("button", { name: "最大化", exact: true }).click();
      }
      await page
        .frameLocator(`iframe[src*="/packages/${application.id}/${expected.version}/"]`)
        .locator("#app > *")
        .first()
        .waitFor();
      const frame = page
        .frames()
        .find(
          (candidate) =>
            new URL(candidate.url()).pathname ===
            `/packages/${application.id}/${expected.version}/index.html`,
        );
      if (!frame) throw new Error("The installed module frame did not load");
      await frame.locator("#app").waitFor();
      await frame.waitForTimeout(1200);
      for (const width of [1920, 1024]) {
        await page.setViewportSize({ width, height: 900 });
        await frame.waitForFunction(
          (expectedWidth) => innerWidth <= expectedWidth && innerWidth > expectedWidth - 40,
          width,
        );
        await frame.waitForFunction(
          () =>
            !/正在载入|正在读取|正在加载|加载中/.test(document.body.innerText) &&
            ![...document.querySelectorAll(".vxe-table")].some(
              (table) =>
                table.classList.contains("is--loading") && table.getBoundingClientRect().width,
            ),
        );
        await frame.waitForTimeout(250);
        const layout = await frame.evaluate((appId) => {
          const controls = [...document.querySelectorAll(".table-row-action")].filter(
            (button) =>
              button.getBoundingClientRect().width > 0 &&
              getComputedStyle(button).visibility === "visible",
          );
          const violations = controls.flatMap((button) => {
            const style = getComputedStyle(button);
            const cell = button.closest("td");
            const bounds = button.getBoundingClientRect();
            const issues = [];
            if (!button.textContent.trim()) issues.push("empty action label");
            const arrow = button.querySelector("svg");
            if (
              arrow &&
              !(
                appId === "user-management" &&
                button.matches(".more-trigger[aria-haspopup=menu]") &&
                button.textContent.trim() === "更多" &&
                arrow.getAttribute("width") === "12" &&
                arrow.getAttribute("height") === "12"
              )
            )
              issues.push("action icon");
            if (
              style.borderWidth !== "0px" ||
              !["transparent", "rgba(0, 0, 0, 0)"].includes(style.backgroundColor)
            )
              issues.push("boxed action");
            if (cell && bounds.right > cell.getBoundingClientRect().right + 1)
              issues.push("action clipped by its column");
            return issues.map((issue) => ({ issue, label: button.textContent.trim() }));
          });
          return {
            width: innerWidth,
            bodyWidth: document.documentElement.scrollWidth,
            grids: [...document.querySelectorAll(".vxe-table")].filter(
              (table) => table.getBoundingClientRect().width,
            ).length,
            rows: [...document.querySelectorAll(".vxe-body--row")].filter(
              (row) => row.getBoundingClientRect().width,
            ).length,
            actions: controls.length,
            oldMenus: document.querySelectorAll("[data-row-more-trigger]").length,
            violations,
          };
        }, application.id);
        result.layouts.push(layout);
        await page.screenshot({ path: resolve(output, `${application.id}-${width}.png`) });
        if (layout.oldMenus || layout.violations.length || layout.bodyWidth > layout.width + 1) {
          throw new Error("Live row-action layout assertions failed");
        }
      }
      result.rowActionsExercised = result.layouts.some((layout) => layout.actions > 0);
      result.passed = true;
      await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
    } catch (error) {
      result.error = error.message.split("Call log:")[0].split("\n")[0];
    }
    save();
    console.log(
      JSON.stringify({
        id: result.id,
        passed: result.passed,
        dataRows: result.layouts[0]?.rows,
        actions: result.layouts[0]?.actions,
        error: result.error,
      }),
    );
  }
} catch (error) {
  const message = error.message.split("\n")[0];
  errors.push(
    configuration.password ? message.split(configuration.password).join("[redacted]") : message,
  );
  delete configuration.password;
} finally {
  const logoutStatus = await page
    .evaluate(async () => {
      const token = sessionStorage.getItem("mistyberry-desktop-session");
      if (!token) return undefined;
      return (
        await fetch("/api/identity/auth/logout", {
          method: "POST",
          headers: { Authorization: "Bearer " + token },
        })
      ).status;
    })
    .catch(() => undefined);
  save();
  await browser.close();
  console.log(JSON.stringify({ logoutStatus }));
}
if (!results.length || results.some((result) => !result.passed) || errors.length)
  process.exitCode = 1;
