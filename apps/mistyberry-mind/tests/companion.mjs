import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const { chromium } = createRequire(new URL("../../../web/package.json", import.meta.url))(
  "@playwright/test",
);
const { createServer } = createRequire(new URL("../web/package.json", import.meta.url))("vite");
const root = fileURLToPath(new URL("../web/", import.meta.url));
const server = await createServer({
  root,
  server: { host: "127.0.0.1", port: 0, hmr: false, watch: null },
});
let browser;

async function checkReplay(locale, theme, width) {
  const page = await browser.newPage({ viewport: { width, height: 720 } });
  page.setDefaultTimeout(7500);
  const errors = [];
  page.on("pageerror", (error) => errors.push(error.message));
  await page.goto(server.resolvedUrls.local[0] + "?theme=" + theme + "&locale=" + locale);
  await page.getByRole("tab", { name: /历史与复盘|History & review/ }).click();
  const panel = page.locator(".replay-page");
  const button = (name, scope = panel) => scope.getByRole("button", { name, exact: true });
  const confirm = () => button(/^(确认|Confirm)$/, page.getByRole("alertdialog")).click();
  const form = page.locator(".form-modal[open] .replay-form");
  const submit = page.locator(".form-modal-form button[type=submit]:visible");
  const card = panel.locator("article");
  await button(/开启预测|Enable predictions/).click();
  await confirm();
  await button(/退出预测|Opt out/).waitFor();
  await button(/新建重演|New replay/).click();
  await form.locator("select").selectOption("preview-note");
  await form.getByPlaceholder("a47c10f").fill("abcd1234");
  await form.getByPlaceholder("OPS-123").fill("OPS-789");
  await form.locator("input[type=date]").first().fill("2024-05-10");
  await form.locator("input[type=date]").last().fill("2024-05-11");
  const samples = form.getByPlaceholder("80,40,40,80");
  await samples.fill("80,,40");
  assert.ok(await submit.isDisabled());
  await samples.fill("80,40,40,80");
  await form.locator("input[type=number]").last().fill("160");
  await submit.click();
  await card.getByText("240 ms", { exact: true }).waitFor();
  assert.equal(await card.getByText(/事前预测|Predicted/).count(), 0);
  await button(/保留原方案|Keep original/, card).click();
  await card.getByText(/未命中|Miss/).waitFor();
  assert.equal(await card.getByText(/事前预测|Predicted/).count(), 1);
  assert.equal(await card.getByText(/实际选择|Chosen/).count(), 1);
  assert.ok(await panel.evaluate((node) => node.scrollWidth <= node.clientWidth + 1));
  await button(/纠错|Correct/, card).click();
  await samples.fill("50,50");
  await submit.click();
  await card.getByText("100 ms", { exact: true }).waitFor();
  assert.equal(await card.getByText(/事前预测|Predicted/).count(), 0);
  await button(/退出预测|Opt out/).click();
  await confirm();
  await button(/开启预测|Enable predictions/).waitFor();
  await button(/退出并清空历史|Exit and clear history/).click();
  await confirm();
  await card.waitFor({ state: "detached" });
  assert.deepEqual(errors, []);
  await page.close();
  console.log("history replay and review", locale, theme, width, "passed");
}

try {
  await server.listen();
  browser = await chromium.launch({
    executablePath: process.env.MISTYBERRY_TEST_CHROME ?? "/opt/google/chrome/chrome",
  });
  await checkReplay("en-US", "light", 640);
  await checkReplay("zh-CN", "dark", 1248);
} finally {
  await browser?.close();
  await server.close();
}
